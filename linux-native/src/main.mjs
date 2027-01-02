import {app,BrowserWindow,ipcMain,shell,session,dialog,safeStorage} from 'electron';
import path from 'node:path';
import fs from 'node:fs/promises';
import os from 'node:os';
import {fileURLToPath} from 'node:url';
import {ServerMap} from './security.mjs';
import {createLocalHost} from './local-host.mjs';
import {NativeController} from './controller.mjs';
import {BackendClient}from './backend-client.mjs';
import {AccountVault,keyringProvider}from './account-vault.mjs';
import {createFileActions}from './file-actions.mjs';
import {backendGameMethods,allowsGameObjectQuery}from './game-methods.mjs';
import {gameServiceUnavailable}from './smoke-policy.mjs';
import {GameAdmissions}from './game-admissions.mjs';
import {Buyback}from './buyback.mjs';
import {homeLink}from './home-links.mjs';

const directory=path.dirname(fileURLToPath(import.meta.url));
const smoke=process.argv.includes('--smoke-test');
app.setName('Grimoire Exodus Native Preview');
if(process.platform!=='linux'){console.error('This experimental host is Linux-only. Use the existing Windows build on Windows.');app.exit(1);}
if(smoke)app.setPath('userData',await fs.mkdtemp(path.join(os.tmpdir(),'grimoire-native-smoke-')));
else app.setPath('userData',path.join(app.getPath('appData'),'grimoire-exodus-native-preview'));
app.enableSandbox();
const primary=app.requestSingleInstanceLock();
if(!primary){app.quit();}
let window,host,controller,backend,quitting=false,closeApproved=false,closePrompt=false;
let pendingRequests=0;
const serverMap=new ServerMap();
const admissions=new GameAdmissions();
function trustedSender(event){return window&&!window.isDestroyed()&&event.sender===window.webContents&&event.senderFrame===window.webContents.mainFrame&&event.senderFrame.url===host.shell;}
function respond(message){if(window&&!window.isDestroyed())window.webContents.send('grimoire:response',message);}
ipcMain.on('grimoire:request',async(event,message)=>{
  if(!trustedSender(event))return;
  if(!message||message.protocol!=='1.0'||typeof message.id!=='string'||message.id.length>100||typeof message.method!=='string')return;
  if(pendingRequests>=64){respond({protocol:'1.0',id:message.id,ok:false,error:{code:'BUSY',message:'Too many pending host requests.',retryable:true}});return;}
  pendingRequests++;
  try{
    if(JSON.stringify(message).length>256*1024)throw new Error('Host message too large.');
    const result=await controller.request(message.method,message.params??{});
    respond({protocol:'1.0',id:message.id,ok:true,result});
  }catch(error){respond({protocol:'1.0',id:message.id,ok:false,error:{code:error.code||'NATIVE_HOST_ERROR',message:error.code?error.message:'The native host action failed.',retryable:false}});}finally{pendingRequests--;}
});
ipcMain.on('grimoire:game',(event,sessionId,name,args)=>{
  if(!trustedSender(event)){event.returnValue=null;return;}
  try{event.returnValue=controller.dispatch(sessionId,name,args);}catch{event.returnValue=null;}
});
ipcMain.on('grimoire:admit',(event,id)=>{event.returnValue=Boolean(trustedSender(event)&&typeof id==='string'&&admissions.admit(id,controller?.session?.id));});
async function startNative(){
if(smoke)console.log('Native smoke: Electron ready.');
try{
  host=await createLocalHost(path.resolve(directory,'../generated'),serverMap);
  session.defaultSession.setPermissionRequestHandler((_contents,_permission,callback)=>callback(false));
  session.defaultSession.setPermissionCheckHandler(()=>false);
  session.defaultSession.webRequest.onBeforeRequest((details,callback)=>{
    let allowed=host.allowsUrl(details.url);
    if(details.url.startsWith(`blob:${host.origin}/`))allowed=true;
    if(details.url.startsWith('data:')&&['image','font','media'].includes(details.resourceType))allowed=true;
    callback({cancel:!allowed});
  });
  window=new BrowserWindow({width:960,height:620,minWidth:960,minHeight:620,frame:false,backgroundColor:'#111317',
    title:'Grimoire Exodus Native Preview',icon:path.resolve(directory,'../generated/brand/grimoire-emblem.png'),webPreferences:{preload:path.join(directory,'preload.cjs'),contextIsolation:true,
      nodeIntegration:false,sandbox:true,webSecurity:true,spellcheck:false}});
  window.on('page-title-updated',event=>event.preventDefault());
  window.webContents.setWindowOpenHandler(()=>({action:'deny'}));
  window.webContents.on('preload-error',()=>{if(smoke)console.error('Native smoke: preload failed.');});
  window.webContents.on('did-fail-load',(_event,code)=>{if(smoke)console.error(`Native smoke: page load failed (${code}).`);});
  window.webContents.on('console-message',(...args)=>{
    if(!smoke)return;
    const details=args.find(value=>value&&typeof value==='object'&&typeof value.message==='string');
    const text=details?.message??(typeof args[2]==='string'?args[2]:'');
    if(text.includes('Content Security Policy'))console.error('Native smoke: content policy violation.');
    for(const category of ['ReferenceError','TypeError','VerifyError','SecurityError','panicked','ERR_BLOCKED_BY_CLIENT','ERR_CONNECTION_RESET','ERR_FAILED'])
      if(text.includes(category))console.error('Native smoke renderer category: '+category);
    const code=/Error #(\d{3,5})/.exec(text);if(code)console.error('Native smoke ActionScript error code: '+code[1]);
  });
  window.webContents.on('will-navigate',(event,url)=>{if(url!==host.shell)event.preventDefault();});
  window.webContents.on('will-frame-navigate',(event)=>{if(!host.allowsUrl(event.url))event.preventDefault();});
  const generated=path.resolve(directory,'../generated');
  await fs.mkdir(app.getPath('userData'),{recursive:true,mode:0o700});await fs.chmod(app.getPath('userData'),0o700);
  const data=path.join(app.getPath('userData'),'backend');
  const vault=new AccountVault(app.getPath('userData'),keyringProvider(safeStorage));
  const buyback=new Buyback({vault,account:id=>controller?.session?.id===id?controller.accountId:null,username:(id,signal)=>invokeGame(id,'Username',[],signal)});
  const gameMethods=new Set([...backendGameMethods,'setGameObject','OnLoginExecute']);
  async function invokeGame(id,name,args,signal){
    signal?.throwIfAborted();
    if(!gameMethods.has(name)||!Array.isArray(args)||args.length>8||JSON.stringify(args).length>65536||controller?.session?.id!==id||controller.session.state!=='Ready'||!controller.bridgeReady)throw new Error('Game session unavailable.');
    if(name==='getGameObject'&&!allowsGameObjectQuery(args))throw new Error('Unsupported game query.');
    if(name==='native.buybackReady')return buyback.ready(id,signal);
    if(name==='native.buybackStart')return buyback.start(id,args[0],args[1],signal);
    if(name==='native.buybackStep')return buyback.step(id,args[0],signal);
    if(name==='native.buybackCancel'){buyback.cancel(id,args[0]);return null;}
    if(name==='native.sendServerPacket'){await host.sendServerPacket(id,args[0],signal);return null;}
    if(name==='native.beep'){shell.beep();return null;}
    if(name==='native.alert'){if(typeof args[0]!=='string'||args[0].length>1024)throw new Error('Invalid bot notice.');void dialog.showMessageBox(window,{type:'info',message:args[0]});return null;}
    const frame=controller.frame.name,request=JSON.stringify({name,args});
    const ticket=admissions.create(id,signal);let abort;
    let reply;
    try{
      const execution=window.webContents.executeJavaScript(`(()=>{if(!window.grimoireNative.game.admit(${JSON.stringify(ticket)}))throw new Error('Game call expired.');const frame=Array.from(document.querySelectorAll('iframe')).find(item=>item.name===${JSON.stringify(frame)});if(!frame)throw new Error('Game frame unavailable.');return frame.contentWindow.grimoireInvoke(${JSON.stringify(request)});})()`);
      reply=signal?await Promise.race([execution,new Promise((_,reject)=>{abort=()=>reject(new Error('Game call cancelled.'));signal.addEventListener('abort',abort,{once:true});if(signal.aborted)abort();})]):await execution;
    }finally{admissions.release(ticket);if(abort)signal.removeEventListener('abort',abort);}
    if(controller.session?.id!==id)throw new Error('Game session ended.');
    const result=JSON.parse(reply);if(!result.ok)throw new Error('Game callback failed.');
    if(typeof result.value==='string'){try{return JSON.parse(result.value);}catch{return result.value;}}
    return result.value??null;
  }
  backend=new BackendClient(path.join(generated,'backend'),data,(id,name,args,signal)=>{if(!backendGameMethods.has(name))throw new Error('Unsupported backend callback.');return invokeGame(id,name,args,signal);});
  await backend.request('backend.ready');
  backend.on('unavailable',()=>buyback.clear());
  controller=new NativeController({host,serverMap,send:respond,backend,vault,invokeGame,
    fileAction:createFileActions({dialog,window:()=>window,backend,data,generated}),windowAction:async(method,address)=>{
    if(method==='window.close'){window.close();return {accepted:true};}
    if(method==='window.minimize')window.minimize();
    if(method==='window.toggleMaximize'){if(window.isMaximized())window.unmaximize();else window.maximize();controller.windowState=window.isMaximized()?'Maximized':'Normal';controller.publish();}
    if(method==='home.link.open'){
      await shell.openExternal(homeLink(address));return {success:true};
    }
    return {accepted:true};
  }});
  window.on('close',event=>{
    if(closeApproved||!(controller.botState.running||controller.botState.paused||controller.pluginRunning))return;
    event.preventDefault();if(closePrompt)return;closePrompt=true;
    void dialog.showMessageBox(window,{type:'question',buttons:['Keep open','Stop and close'],defaultId:0,cancelId:0,message:'A native bot or plugin is active. Stop it and close this preview?'}).then(result=>{if(result.response===1){closeApproved=true;window?.close();}}).finally(()=>{closePrompt=false;});
  });
  let polling=false;
  const gamePoll=setInterval(()=>{if(polling||!controller.session||controller.session.state!=='Ready')return;const id=controller.session.id;polling=true;void invokeGame(id,'IsLoggedIn',[]).then(async loggedIn=>{if(controller.session?.id!==id)return;if(controller.session.isLoggedIn!==Boolean(loggedIn)){controller.session.isLoggedIn=Boolean(loggedIn);controller.publish();}await backend.request('game.state',{sessionId:id,isReady:true,isLoggedIn:Boolean(loggedIn)});}).catch(()=>{}).finally(()=>{polling=false;});},1000);
  window.on('closed',()=>clearInterval(gamePoll));
  window.on('closed',()=>controller.farmEvents?.close());
  window.on('closed',()=>buyback.clear());
  window.on('closed',()=>{window=null;});
  app.on('second-instance',()=>{if(window){window.restore();window.focus();}});
  await window.loadURL(host.shell);
  if(smoke)console.log('Native smoke: shell document loaded.');
  if(smoke){
    const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
    try{
      await delay(1500);
      const ready=await window.webContents.executeJavaScript('Boolean(document.querySelector(".app-shell"))&&typeof window.grimoireNative==="object"');
      if(!ready)throw new Error('Native Vue shell did not mount.');
      console.log('Native smoke: Vue shell mounted.');
      const clicked=await window.webContents.executeJavaScript(`(()=>{const button=document.querySelector('button[aria-label="Open AQW"]');if(!button)return false;button.click();return true;})()`);
      if(!clicked)throw new Error('Native AQW launch button is missing.');
      await delay(2000);
      const surface=await window.webContents.executeJavaScript(`(()=>{const frame=document.querySelector('iframe');const page=frame?.contentDocument;const player=page?.querySelector('ruffle-player');const canvas=player?.shadowRoot?.querySelector('canvas');const api=player?.ruffle();return {frameWidth:frame?.clientWidth,frameHeight:frame?.clientHeight,visibility:page?.visibilityState,playerWidth:player?.clientWidth,canvasWidth:canvas?.width,canvasHeight:canvas?.height,playing:typeof api?.isPlaying==='function'?api.isPlaying():api?.isPlaying};})()`);
      console.log('Native smoke surface: '+JSON.stringify(surface));
      const deadline=Date.now()+90000;
      while(controller.session?.state!=='Ready'&&!controller.lastError&&Date.now()<deadline)await delay(250);
      console.log(`Native smoke: game state ${controller.session?.state}, progress ${controller.session?.loadProgress}, host bridge ${controller.bridgeReady}.`);
      console.log('Native smoke network: '+JSON.stringify(host.diagnostics));
      const unavailable=process.argv.includes('--allow-unavailable-game')&&gameServiceUnavailable(host.diagnostics);
      if(!unavailable&&(!controller.bridgeReady||controller.session?.state!=='Ready'||controller.lastError))throw new Error('Real AQW startup did not complete.');
      const boundary=await window.webContents.executeJavaScript('({node:typeof window.require,frame:!!document.querySelector("iframe")?.contentWindow?.grimoireInvoke})');
      if(boundary.node!=='undefined'||!boundary.frame)throw new Error('Renderer boundary failed.');
      if(!unavailable){
      const callback=await window.webContents.executeJavaScript('JSON.parse(document.querySelector("iframe").contentWindow.grimoireInvoke(JSON.stringify({name:"GetBridgeStatus",args:[]})))');
      if(!callback.ok||typeof callback.value!=='string'||JSON.parse(callback.value).ready!==true)throw new Error('Synchronous game callback failed.');
      }
      const pluginBuild=await backend.request('plugins.compile',{name:'SmokePlugin',source:'using System.Threading; using System.Threading.Tasks; using Grimoire.PluginSdk; [PluginEntry] public sealed class SmokePlugin : PluginBase { public override string Name => "SmokePlugin"; public override Task RunAsync(CancellationToken token) => Task.CompletedTask; public override Task TestAsync(CancellationToken token) => Task.CompletedTask; }'});
      if(!(await backend.request('plugins.buildStatus',pluginBuild)).success)throw new Error('Native SDK compilation failed.');
      await backend.request('plugins.test',pluginBuild);
      for(let attempt=0;attempt<100&&(await backend.request('plugins.status')).state==='Running';attempt++)await delay(50);
      if((await backend.request('plugins.status')).state!=='Completed')throw new Error('Native SDK self-test failed.');
      await window.webContents.executeJavaScript(`document.querySelector('button[aria-label="Native bot engine"]').click()`);
      await delay(700);
      if(!await window.webContents.executeJavaScript('Boolean(document.querySelector("dialog.native-bots")?.open)'))throw new Error('Native bot controls did not open.');
      await backend.request('bots.load',{name:'Synthetic smoke fixture',text:JSON.stringify({$type:'Grimoire.Botting.Configuration, Grimoire',BotDelay:0,Commands:[{$type:'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire',Delay:60000}]})});
      await delay(700);
      const clickBot=async label=>{const clicked=await window.webContents.executeJavaScript(`(()=>{const button=Array.from(document.querySelectorAll('dialog.native-bots nav button')).find(item=>item.textContent.trim()===${JSON.stringify(label)});if(!button||button.disabled)return false;button.click();return true;})()`);if(!clicked)throw new Error('Native bot control unavailable.');await delay(700);};
      if(!unavailable){
      await clickBot('Start');if(!(await backend.request('bots.state')).running)throw new Error('Visible bot start failed.');
      await clickBot('Pause');if(!(await backend.request('bots.state')).paused)throw new Error('Visible bot pause failed.');
      await clickBot('Resume');if(!(await backend.request('bots.state')).running)throw new Error('Visible bot resume failed.');
      await clickBot('Stop');if((await backend.request('bots.state')).running)throw new Error('Visible bot cancellation failed.');
      }
      await window.webContents.executeJavaScript(`document.querySelector('button[aria-label="Close bot engine"]').click()`);
      await window.webContents.executeJavaScript(`document.querySelector('button[aria-label="Native plugins"]').click()`);await delay(700);
      if(!await window.webContents.executeJavaScript('Boolean(document.querySelector("dialog.native-plugins")?.open)'))throw new Error('Native plugin manager did not open.');
      await window.webContents.executeJavaScript(`document.querySelector('dialog.native-plugins header button').click()`);
      const capture=await window.webContents.capturePage();
      const artifact=process.env.GRIMOIRE_NATIVE_SMOKE_OUTPUT?path.resolve(process.env.GRIMOIRE_NATIVE_SMOKE_OUTPUT):path.join(app.getPath('userData'),'native-smoke.png');
      await fs.mkdir(path.dirname(artifact),{recursive:true});
      await fs.writeFile(artifact,capture.toPNG(),{mode:0o600});
      if(unavailable){
        console.log('PASS: native Electron/Vue, renderer boundary, visible managers, and C# SDK self-test.');
        console.warn('UNAVAILABLE: AQW login, synchronous game callback, and visible bot lifecycle checks; the game metadata service returned HTTP 403.');
        app.exitCode=78;
      }else{
        console.log('PASS: native Electron/Vue, AQW login, synchronous callback, visible bot lifecycle controls, native plugin manager, and C# SDK self-test.');
        app.exitCode=0;
      }
    }catch(error){console.error('FAIL: native Linux preview smoke check ('+error.name+').');app.exitCode=1;}
    window?.close();
  }
}catch{console.error('The Linux native preview could not start.');app.exitCode=1;app.quit();}
}
if(primary)void app.whenReady().then(startNative).catch(()=>{console.error('Native startup initialization failed.');app.exit(1);});
app.on('window-all-closed',()=>app.quit());
app.on('before-quit',event=>{if(!quitting&&host){event.preventDefault();quitting=true;void (async()=>{await backend?.close();await host.close();})().finally(()=>app.exit(app.exitCode||0));}});
