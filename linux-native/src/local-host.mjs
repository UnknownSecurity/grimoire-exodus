import http from 'node:http';
import https from 'node:https';
import net from 'node:net';
import fs from 'node:fs/promises';
import path from 'node:path';
import { randomBytes } from 'node:crypto';
import { WebSocketServer, WebSocket } from 'ws';
import { pipeline } from 'node:stream/promises';
import { Transform } from 'node:stream';
import {setTimeout as wait}from 'node:timers/promises';
import { MAX_MESSAGE, resolvePublic } from './security.mjs';
import {SessionCookies}from './session-cookies.mjs';

const types = {'.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.css':'text/css; charset=utf-8','.wasm':'application/wasm','.png':'image/png','.svg':'image/svg+xml','.jpg':'image/jpeg','.swf':'application/x-shockwave-flash','.woff2':'font/woff2','.json':'application/json'};
export async function createLocalHost(generated, serverMap,{resolveEndpoint=resolvePublic,connect=options=>net.connect(options)}={}) {
  const token = randomBytes(24).toString('base64url'), nonce = randomBytes(24).toString('base64');
  const clients = new Map(), upstreamRequests = new Set(), games = new Map(), channels=new Map();
  let origin = '', active = 0, pendingUpgrades=0;
  const diagnostics={versionRequests:0,movieRequests:0,upstreamFailures:0,lastStatus:0};
  const sockets = new WebSocketServer({ noServer:true, maxPayload:MAX_MESSAGE, perMessageDeflate:false });
  const csp = `default-src 'none'; script-src 'self' 'nonce-${nonce}' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; frame-src 'self'; worker-src 'self' blob:; media-src 'self' blob:; object-src 'none'; base-uri 'self'; form-action 'none'`;
  const staticRoots = [['shell/', 'shell'], ['Brand/', 'brand'], ['Home/images/', 'home-images'], ['ruffle/','runtime/ruffle']];
  const server = http.createServer(async(req,res)=> {
    if (++active > 32) { active--; res.writeHead(503).end(); return; }
    res.on('close',()=>active--);
    res.setHeader('Content-Security-Policy',csp);
    res.setHeader('X-Content-Type-Options','nosniff');
    res.setHeader('Referrer-Policy','no-referrer');
    res.setHeader('Cross-Origin-Opener-Policy','same-origin');
    try {
      if (req.headers.host !== new URL(origin).host) { res.writeHead(403).end(); return; }
      const pathname = new URL(req.url,origin).pathname;
      const routeToken=pathname.split('/')[1];
      const game=games.get(routeToken);
      const publicAsset=/^\/(Brand|Home\/images)\//.test(pathname);
      if ((!publicAsset && routeToken!==token && !game) || /%2f|%5c|%00/i.test(req.url)) { res.writeHead(404).end(); return; }
      const relative = decodeURIComponent(publicAsset?pathname.slice(1):pathname.slice(routeToken.length+2));
      if (relative.split('/').some(part=>part==='..') || relative.includes('\\')) { res.writeHead(400).end(); return; }
      if (relative.startsWith('game/')) {
        if(!game){res.writeHead(403).end();return;}
        await proxy(req,res,relative.slice(5),game); return;
      }
      if (req.method !== 'GET' && req.method !== 'HEAD') { res.writeHead(405).end(); return; }
      let content;
      if (relative === 'index.html') {
        if(!game){res.writeHead(404).end();return;}
        // Ruffle's ExternalInterface invokes ActionScript-selected JS callbacks
        // through Function(). Only the trusted game frame needs this capability;
        // the Vue shell keeps the stricter policy and Node remains unavailable.
        res.setHeader('Content-Security-Policy',csp.replace("script-src 'self'", "script-src 'self' 'unsafe-eval'"));
        const template=await fs.readFile(path.join(generated,'runtime/game-template.html'),'utf8');
        content=Buffer.from(template.replaceAll('__BASE_URL__',`${origin}/${routeToken}/`).replaceAll('__NATIVE_SESSION__',JSON.stringify(game.id)).replaceAll('<script>',`<script nonce="${nonce}">`));
      } else if (relative === 'client.swf' && game) content=await fs.readFile(path.join(generated,'runtime/client.swf'));
      else {
        const route=staticRoots.find(([prefix])=>relative.startsWith(prefix));
        if (!route || game&&route[0]!=='ruffle/') { res.writeHead(404).end(); return; }
        const suffix=relative.slice(route[0].length);
        if (!suffix || suffix.startsWith('/') || suffix.includes(':') || !types[path.extname(suffix)]) { res.writeHead(404).end(); return; }
        const directory=path.resolve(generated,route[1]), filename=path.resolve(directory,suffix);
        if (!filename.startsWith(directory+path.sep)) { res.writeHead(404).end(); return; }
        content=await fs.readFile(filename);
      }
      res.setHeader('Content-Type',types[path.extname(relative)]||'application/octet-stream');
      res.setHeader('Content-Length',content.length);
      res.setHeader('Cache-Control','no-store');
      res.end(req.method==='HEAD'?undefined:content);
    } catch { if (!res.headersSent) res.writeHead(502); res.end(); }
  });
  async function proxy(req,res,asset,game) {
    if (!['GET','HEAD','POST'].includes(req.method) || !asset || asset.includes('..') || asset.includes('\\') || asset.startsWith('/') || asset.includes(':')) { res.writeHead(400).end(); return; }
    const target=new URL(`https://game.aq.com/game/${asset}`);
    if(asset==='api/data/gameversion')diagnostics.versionRequests++;
    if(/\.swf$/i.test(asset))diagnostics.movieRequests++;
    // Preserve the official game endpoint and query; never forward browser cookies or authorization.
    target.search=new URL(req.url,origin).search;
    if(target.hostname!=='game.aq.com'||!target.pathname.startsWith('/game/')) {res.writeHead(403).end();return;}
    const headers={'User-Agent':'Grimoire-Exodus-Native-Preview','Accept':req.headers.accept||'*/*'};
    const cookie=await game.cookies.header(target.href);if(cookie)headers.Cookie=cookie;
    if(req.headers['content-type'])headers['Content-Type']=req.headers['content-type'];
    if(req.headers.range&&/^bytes=\d*-\d*$/.test(req.headers.range))headers.Range=req.headers.range;
    let requestBytes=0,responseBytes=0;
    const requestLimit=new Transform({transform(chunk,encoding,callback){requestBytes+=chunk.length;callback(requestBytes>MAX_MESSAGE?new Error('Request too large.'):null,chunk);}});
    const responseLimit=new Transform({transform(chunk,encoding,callback){responseBytes+=chunk.length;callback(responseBytes>128*1024*1024?new Error('Response too large.'):null,chunk);}});
    await new Promise((resolve,reject)=>{
      const upstream=https.request(target,{method:req.method,headers,timeout:30000},response=>{void(async()=>{
        diagnostics.lastStatus=response.statusCode;
        await game.cookies.accept(target.href,response.headers['set-cookie']);
        if(response.statusCode>=300&&response.statusCode<400){response.destroy();res.writeHead(502).end();resolve();return;}
        res.statusCode=response.statusCode;
        for(const name of ['content-type','content-range','accept-ranges'])if(response.headers[name])res.setHeader(name,response.headers[name]);
        res.setHeader('Cache-Control','no-store');
        pipeline(response,responseLimit,res).then(resolve,reject);
      })().catch(error=>{response.destroy();reject(error);});});
      upstreamRequests.add(upstream);
      upstream.on('close',()=>upstreamRequests.delete(upstream));
      upstream.on('timeout',()=>upstream.destroy(new Error('Game request timed out.')));
      upstream.on('error',error=>{diagnostics.upstreamFailures++;reject(error);});
      res.on('close',()=>upstream.destroy());
      pipeline(req,requestLimit,upstream).catch(reject);
    });
  }
  server.on('upgrade',async(req,socket,head)=>{
    let admitted=false;
    try {
      if(req.headers.host!==new URL(origin).host || req.headers.origin!==origin || clients.size+pendingUpgrades>=8)throw new Error('Invalid socket origin.');
      pendingUpgrades++;admitted=true;
      const match=/^\/([A-Za-z0-9_-]{32})\/socket\/(\d{1,2})$/.exec(req.url);
      const game=match&&games.get(match[1]);
      const endpoint=game&&serverMap.endpoint(Number(match[2]));
      if(!endpoint)throw new Error('Unmapped game slot.');
      const resolved=await resolveEndpoint(endpoint.host);
      if(socket.destroyed||games.get(match[1])!==game||serverMap.endpoint(Number(match[2]))!==endpoint){socket.destroy();return;}
      sockets.handleUpgrade(req,socket,head,ws=>{
        clients.set(ws,game.id);
        const tcp=connect({host:resolved.address,port:endpoint.port,family:resolved.family});
        const channel={tcp,session:game.id,tail:Promise.resolve(),pending:0,last:0};channels.set(ws,channel);
        const close=()=>{tcp.destroy();ws.terminate();clients.delete(ws);channels.delete(ws);};
        const timer=setTimeout(close,10000);
        tcp.once('connect',()=>clearTimeout(timer));
        tcp.on('error',close);tcp.on('close',close);ws.on('error',close);ws.on('close',()=>{clearTimeout(timer);tcp.destroy();clients.delete(ws);channels.delete(ws);});
        ws.on('message',(data,binary)=>{if(!binary||data.length>MAX_MESSAGE||tcp.writableLength>MAX_MESSAGE){close();return;}if(!tcp.write(data))ws.pause();});
        tcp.on('drain',()=>ws.resume());
        tcp.on('data',data=>{if(ws.readyState!==WebSocket.OPEN||ws.bufferedAmount>MAX_MESSAGE){close();return;}tcp.pause();ws.send(data,{binary:true},error=>{if(error)close();else tcp.resume();});});
      });
    } catch {socket.destroy();}finally{if(admitted)pendingUpgrades--;}
  });
  server.headersTimeout=10000;server.requestTimeout=40000;server.maxConnections=48;
  await new Promise((resolve,reject)=>{server.once('error',reject);server.listen(0,'127.0.0.1',resolve);});
  origin=`http://127.0.0.1:${server.address().port}`;
  return {origin,token,diagnostics,shell:`${origin}/${token}/shell/index.html`,
    sendServerPacket(id,text,signal){
      if(typeof text==='string'&&text.endsWith('\0'))text=text.slice(0,-1);
      if(typeof text!=='string'||Buffer.byteLength(text)>65536||text.includes('\0'))return Promise.reject(new Error('Invalid native packet.'));
      const matches=[...channels.entries()].filter(([,channel])=>channel.session===id&&channel.tcp.readyState==='open');
      if(matches.length!==1)return Promise.reject(new Error('No unique connected game channel.'));
      const [ws,channel]=matches[0];if(channel.pending>=16)return Promise.reject(new Error('Game channel is busy.'));channel.pending++;
      const operation=channel.tail.then(async()=>{const delay=100-(Date.now()-channel.last);if(delay>0)await wait(delay,undefined,{signal});signal?.throwIfAborted();if(![...games.values()].some(game=>game.id===id)||channels.get(ws)!==channel||!clients.has(ws)||channel.tcp.readyState!=='open'||channel.tcp.writableLength>MAX_MESSAGE)throw new Error('Game channel ended.');channel.last=Date.now();await new Promise((resolve,reject)=>channel.tcp.write(Buffer.from(text+'\0','utf8'),error=>error?reject(error):resolve()));});
      channel.tail=operation.catch(()=>{});return operation.finally(()=>{channel.pending--;});
    },
    gameUrl(id){const gameToken=randomBytes(24).toString('base64url');games.set(gameToken,{id,cookies:new SessionCookies()});return `${origin}/${gameToken}/index.html`;},
    releaseGame(id){for(const [key,game]of games)if(game.id===id){void game.cookies.clear().catch(()=>{});games.delete(key);}for(const[ws,owner]of clients)if(owner===id)ws.terminate();serverMap.clear();},
    allowsUrl(value){try{const url=new URL(value);return url.origin===origin&&(url.pathname.startsWith(`/${token}/`)||games.has(url.pathname.split('/')[1])||/^\/(Brand|Home\/images)\//.test(url.pathname));}catch{return false;}},
    close:async()=>{for(const request of upstreamRequests)request.destroy();for(const ws of clients.keys())ws.terminate();sockets.close();server.closeAllConnections();await new Promise(resolve=>server.close(resolve));}};
}
