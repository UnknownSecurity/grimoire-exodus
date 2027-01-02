import { randomUUID } from 'node:crypto';
import { MAX_MESSAGE } from './security.mjs';
import {FarmEvents}from './farm-events.mjs';

export class NativePreviewError extends Error {
  constructor(message,code='NATIVE_PREVIEW_UNAVAILABLE'){super(message);this.code=code;}
}
const options={infiniteRange:false,provokeCell:false,provokeMap:false,targetMagnet:false,lagKiller:false,hidePlayers:false,skipCutscenes:false,disableAnimations:false,untargetSelf:false,autoSaveState:false,fastWalk:false};
export const previewNotice='Linux native preview: saved accounts use your desktop keyring; supported GBot commands and SDK C# plugins run through the native backend. Review unsupported bot commands before starting. Multi-client and legacy Windows plugins remain unavailable.';

export class NativeController {
  constructor({host,serverMap,send,windowAction,backend,vault,invokeGame,fileAction}) {
    Object.assign(this,{host,serverMap,send,windowAction,backend,vault,invokeGame,fileAction});
    this.sequence=0;this.session=null;this.frame=null;this.operations=new Map();this.workspace=null;this.homeVisible=true;
    this.windowState='Normal';this.lastError='';this.bridgeReady=false;
    this.botState={running:false,name:'Untitled Bot',index:0,commandCount:0,activeAction:null,runtime:'00:00:00'};
    this.accountId=null;this.accountLoginPending=false;
    this.farmEvents=backend?new FarmEvents(backend,()=>this.backendSession,message=>{this.botState={...this.botState,running:false,error:message};this.publish();}):null;
    backend?.on('bot',state=>{this.botState=state;if(this.session){this.session.botRunning=Boolean(state.running||state.paused);this.session.botIndex=state.index;this.session.commandCount=state.commandCount;}this.publish();});
    backend?.on('unavailable',()=>{this.botState={...this.botState,running:false,error:'Native backend unavailable.'};if(this.session)this.session.botRunning=false;this.publish();});
  }
  event(event,payload){this.send({protocol:'1.0',event,sequence:++this.sequence,payload});}
  snapshot(){return {version:'1.10.1',onboardingRequired:false,homeVisible:this.homeVisible,workspace:this.workspace,
    hideDeviceStats:true,windowState:this.windowState,activeSessionId:this.session?.id??null,multiClientEnabled:false,
    canCreateClient:false,nativeTooltips:false,sessions:this.session?[{...this.session}]:[],accountsRuntime:this.session&&this.accountId?[{sessionId:this.session.id,accountId:this.accountId,loggedIn:this.session.isLoggedIn,active:true,master:true,support:false}]:[],accountPreviews:{},
    activeBot:this.botState,
    update:{available:false,version:'',isPrerelease:true,installing:false},location:{available:false,cell:'',pad:'',cells:[],pads:[]},
    options:{...options},legionnaire:{enabled:false,supportType:'requested',roomId:10000,master:null,canSummon:false,hasCharacters:false,slots:[]}};}
  publish(){this.event('app.stateChanged',this.snapshot());}
  openGame(){
    if(!this.session){
      this.serverMap.clear();
      const id=randomUUID();
      this.session={id,title:'AQW client',engine:'Ruffle',isActive:true,supportControlled:false,isLoggedIn:false,
        state:'Initializing',loadProgress:0,botRunning:false,botName:'',botIndex:0,commandCount:0,ping:null};
      this.frame={name:`grimoire-ruffle-${id}`,sessionId:id,source:this.host.gameUrl(id)};
      this.bridgeReady=false;this.lastError='';this.event('engine.ruffle.mount',this.frame);
      this.backendSession=this.backend?.request('session.open',{sessionId:id}).then(()=>true,()=>false);
      this.farmEvents?.open(id);
    }
    this.homeVisible=false;this.workspace=null;this.publish();return {accepted:true};
  }
  async request(method,params={}){
    if(typeof method!=='string'||method.length>128||!params||typeof params!=='object'||Array.isArray(params))throw new NativePreviewError('Invalid host request.','INVALID_REQUEST');
    if(method.startsWith('bots.'))return this.botRequest(method,params);
    if(method.startsWith('plugins.'))return this.pluginRequest(method,params);
    if(['accounts.save','accounts.edit','accounts.remove','accounts.use'].includes(method))return this.accountRequest(method,params);
    switch(method){
      case 'app.getBootstrap':return this.snapshot();
      case 'ui.ready':this.publish();if(this.frame)this.event('engine.ruffle.mount',this.frame);return {accepted:true};
      case 'ui.gameViewport':case 'ui.toastViewport':case 'ui.tooltip.hide':case 'window.drag':return {accepted:true};
      case 'ui.tooltip.show':throw new NativePreviewError('Native tooltips are unavailable.');
      case 'navigation.home':this.homeVisible=true;this.workspace=null;this.publish();return {accepted:true};
      case 'navigation.client':case 'sessions.create':return this.openGame();
      case 'sessions.activate':if(params.sessionId!==this.session?.id)throw new NativePreviewError('This client is no longer open.','SESSION_NOT_FOUND');return this.openGame();
      case 'sessions.close':{
        if(params.sessionId!==this.session?.id)throw new NativePreviewError('This client is no longer open.','SESSION_NOT_FOUND');
        const id=this.session.id,frame=this.frame;
        await this.backendSession;
        await this.backend?.request('session.end',{sessionId:id});
        if(this.session?.id!==id)return {accepted:true};
        this.farmEvents?.close();
        this.host.releaseGame(id);this.event('engine.ruffle.unmount',frame);this.session=null;this.frame=null;
        this.accountId=null;
        this.homeVisible=true;this.workspace=null;this.publish();return {accepted:true};
      }
      case 'workspace.open':
        if(!['accounts','repository','settings','plugins','legionnaire'].includes(params.workspace))throw new NativePreviewError('Unknown workspace.','INVALID_REQUEST');
        this.workspace=params.workspace;this.homeVisible=true;this.publish();return {accepted:true};
      case 'home.getState':return {success:true,accounts:this.vault?await this.vault.list():[],quickBots:[],quickBotsLoading:false,message:previewNotice};
      case 'accounts.getState':return this.accountState();
      case 'accounts.previews':return {accepted:true};
      case 'workspace.focus':return {accepted:true};
      case 'location.refresh':return this.snapshot().location;
      case 'window.minimize':case 'window.toggleMaximize':case 'window.close':return this.windowAction(method);
      case 'home.link.open':return this.windowAction(method,params.address);
      case 'home.content.releases':return this.beginReleases();
      case 'workspace.operation':{
        const operation=this.operations.get(params.operationId);
        if(!operation)throw new NativePreviewError('This operation has expired.','OPERATION_NOT_FOUND');
        if(!operation.complete)return {complete:false};
        this.operations.delete(params.operationId);
        if(operation.error)throw new NativePreviewError('The workspace operation failed. Try again.','OPERATION_FAILED');
        return {complete:true,result:operation.result};
      }
      case 'settings.load':return {preferences:{InterfaceMode:1,EnableMultiClient:false,AllowUnlimitedClients:false,
        UsePrereleaseUpdates:true,GameEngine:1,RenderingProfile:0,SkipHomePage:false,HideDeviceStats:true,ConfirmOnClose:true,
        ThrottleInactiveClients:true,InactiveClientFramesPerSecond:10,UseActiveClientFrameRate:false,ActiveClientFramesPerSecond:30},
        bindings:[],currentVersion:'1.10.1'};
      default:throw new NativePreviewError('This feature is not yet available in the Linux native preview.');
    }
  }
  async accountState(){return {accounts:this.vault?await this.vault.list():[],support:this.snapshot().legionnaire};}
  async accountRequest(method,params){
    if(!this.vault)throw new NativePreviewError('The native account vault is unavailable.');
    if(method==='accounts.use'){
      if(this.accountLoginPending||this.botState.paused||this.session?.botRunning||this.session?.isLoggedIn)throw new NativePreviewError('Log out the active account and stop its bot before using another saved account.','ACCOUNTS_CLIENT_IN_USE');
      this.accountLoginPending=true;
      try{
        if(!(await this.vault.list()).some(account=>account.id===params.id))throw new NativePreviewError('This saved account no longer exists.','ACCOUNTS_NOT_FOUND');
        this.openGame();const id=this.session.id,deadline=Date.now()+90000;
        while(this.session?.id===id&&(this.session.state!=='Ready'||!this.bridgeReady)&&Date.now()<deadline)await new Promise(resolve=>setTimeout(resolve,100));
        if(this.session?.id!==id||this.session.state!=='Ready'||!this.bridgeReady)throw new NativePreviewError('AQW login is not ready. Try again after the game finishes loading.');
        if(!await this.invokeGame(id,'LoginLabel',[]))throw new NativePreviewError('Return to the AQW login screen before using a saved account.');
        await this.vault.use(params.id,async credentials=>{
          if(this.session?.id!==id||this.session.isLoggedIn||this.session.botRunning)throw new NativePreviewError('The active client changed.');
          await this.invokeGame(id,'setGameObject',['mcLogin.ni.text',credentials.username]);
          await this.invokeGame(id,'setGameObject',['mcLogin.pi.text',credentials.password]);
          await this.invokeGame(id,'OnLoginExecute',[]);
        });
        if(this.session?.id===id){this.accountId=params.id;this.publish();}
      }finally{this.accountLoginPending=false;}
    }else{
      if(params.id===this.accountId)throw new NativePreviewError('Close this account’s client before editing or removing it.','ACCOUNTS_CLIENT_IN_USE');
      if(method==='accounts.remove'){if(params.confirmed!==true)throw new NativePreviewError('Confirm account removal.');await this.vault.remove(params.id);}
      else await this.vault[method==='accounts.save'?'save':'edit'](params);
    }
    return this.accountState();
  }
  async botRequest(method,params){
    if(!this.backend)throw new NativePreviewError('The native bot backend is unavailable.');
    if(['bots.load','bots.import'].includes(method)&&(this.botState.running||this.botState.paused))throw new NativePreviewError('Stop the active bot before loading another file.','BOT_RUNNING');
    if(['bots.start','bots.resume','bots.pause','bots.stop'].includes(method)&&params.sessionId&&params.sessionId!==this.session?.id)throw new NativePreviewError('The selected client has ended.','SESSION_NOT_FOUND');
    if(['bots.start','bots.resume'].includes(method)&&(!this.session||params.sessionId!==this.session.id||this.session.state!=='Ready'||this.accountLoginPending))throw new NativePreviewError('Select the ready native client before starting a bot.','SESSION_NOT_FOUND');
    if(['bots.import','bots.export','bots.importSet'].includes(method))return this.fileAction(method,params);
    if(['bots.start','bots.resume'].includes(method)&&!await this.backendSession)throw new NativePreviewError('The native backend could not open this client.');
    if(!['bots.state','bots.load','bots.document','bots.start','bots.resume','bots.pause','bots.stop'].includes(method))throw new NativePreviewError('This bot action is not supported.');
    const result=await this.backend.request(method,params);if(method!=='bots.document'){this.botState=result;this.publish();}return result;
  }
  beginOperation(action){
    if(this.operations.size>=8)throw new NativePreviewError('Too many pending operations.','BUSY');
    const operationId=randomUUID(),operation={complete:false};this.operations.set(operationId,operation);
    void action().then(result=>{operation.result=result;},()=>{operation.error=true;}).finally(()=>{operation.complete=true;});return {operationId};
  }
  async pluginRequest(method,params){
    if(!this.backend)throw new NativePreviewError('The native plugin backend is unavailable.');
    if(method==='plugins.run'&&(!this.session||params.sessionId!==this.session.id||this.session.state!=='Ready'||this.accountLoginPending))throw new NativePreviewError('Select the ready native client.','SESSION_NOT_FOUND');
    if(method==='plugins.run'&&!await this.backendSession)throw new NativePreviewError('The native backend could not open this client.');
    if(['plugins.import','plugins.export','plugins.exportSdk','plugins.install'].includes(method)||method==='plugins.project'&&params.example)return this.fileAction(method,params);
    if(method==='plugins.check')return this.beginOperation(()=>this.backend.request(method,params));
    if(!['plugins.project','plugins.save','plugins.compile','plugins.buildStatus','plugins.run','plugins.test','plugins.stop','plugins.status','plugins.installed','plugins.useInstalled','plugins.removeInstalled'].includes(method))throw new NativePreviewError('Legacy Windows plugins must be ported to the native SDK.');
    const result=await this.backend.request(method,params);
    if(['plugins.status','plugins.run','plugins.test','plugins.stop'].includes(method))this.pluginRunning=['Running','Stopping'].includes(result.state);
    return result;
  }
  beginReleases(){
    if(this.operations.size>=8)throw new NativePreviewError('Too many pending operations.','BUSY');
    const id=randomUUID(), operation={complete:false};this.operations.set(id,operation);
    void (async()=>{
      try{
        const response=await fetch('https://api.github.com/repos/UnknownSecurity/grimoire-exodus/releases?per_page=5',{
          redirect:'error',headers:{Accept:'application/vnd.github+json','User-Agent':'Grimoire-Exodus-Native-Preview'},signal:AbortSignal.timeout(15000)});
        if(!response.ok)throw new Error('Feed failed.');
        const content=await response.text();if(content.length>2*1024*1024)throw new Error('Feed too large.');
        const releases=JSON.parse(content);
        if(!Array.isArray(releases))throw new Error('Feed invalid.');
        operation.result={releases:releases.filter(item=>!item.draft).map(item=>({tag:item.tag_name,name:item.name||item.tag_name,
          body:String(item.body||'').slice(0,150000),url:item.html_url,publishedAt:item.published_at,prerelease:Boolean(item.prerelease)})),
          source:'https://github.com/UnknownSecurity/grimoire-exodus/releases',fetchedAt:new Date().toISOString(),hasMore:false};
      }catch{operation.error=true;}finally{operation.complete=true;}
    })();
    return {operationId:id};
  }
  dispatch(sessionId,name,json){
    if(!this.session||sessionId!==this.session.id)throw new NativePreviewError('The game session has ended.','SESSION_NOT_FOUND');
    if(typeof name!=='string'||name.length>128||typeof json!=='string'||json.length>MAX_MESSAGE)throw new NativePreviewError('Invalid game callback.','INVALID_REQUEST');
    const args=JSON.parse(json);if(!Array.isArray(args)||args.length>32)throw new NativePreviewError('Invalid game arguments.','INVALID_REQUEST');
    if(name==='modifyServers')return this.serverMap.rewrite(String(args[0]??''));
    if(name==='progress'){
      const progress=Number(args[0]);if(Number.isFinite(progress))this.session.loadProgress=Math.max(0,Math.min(100,Math.round(progress)));
      this.publish();return null;
    }
    if(name==='bridgeReady'){this.bridgeReady=true;return null;}
    if(name==='gameReady'){this.session.state='Ready';this.session.loadProgress=100;this.publish();return null;}
    if(name==='loadError'){this.lastError='The Ruffle game client could not finish loading.';this.session.state='Faulted';this.publish();return null;}
    if(name==='disconnect'){this.session.isLoggedIn=false;this.farmEvents?.open(sessionId);this.publish();return null;}
    if(name==='packetFromServer'){this.farmEvents?.accept(sessionId,args[0]);return null;}
    if(['packetFromClient','packetFromServer','xtPacket','packet','debug','pext','ping','performanceStats','rendererReady','chatCommand','openWebsite'].includes(name))return null;
    throw new NativePreviewError('Unknown game callback.','INVALID_REQUEST');
  }
}
