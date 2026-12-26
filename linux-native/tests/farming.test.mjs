import test from 'node:test';
import assert from 'node:assert/strict';
import {once}from 'node:events';
import {Duplex}from 'node:stream';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath}from 'node:url';
import {WebSocket}from 'ws';
import {FarmEvents}from '../src/farm-events.mjs';
import {GameAdmissions}from '../src/game-admissions.mjs';
import {backendGameMethods}from '../src/game-methods.mjs';
import {createLocalHost}from '../src/local-host.mjs';
import {ServerMap}from '../src/security.mjs';
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
test('native game callback allowlist matches the checked-in bridge',async()=>{
  const source=await fs.readFile(path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../../game-client/AS3/grimoire/Externalizer.as'),'utf8');
  const callbacks=new Set([...source.matchAll(/this\.addCallback\("([^"]+)"/g)].map(match=>match[1]));
  for(const method of backendGameMethods)if(!method.startsWith('native.'))assert.ok(callbacks.has(method),'Missing checked-in callback: '+method);
  const backend=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../backend');
  for(const file of ['BotEngine.cs','CommandActions.cs','GameData.cs','Statements.cs','Farming.cs']){
    const code=await fs.readFile(path.join(backend,file),'utf8');
    for(const call of code.matchAll(/Call\(\w+,"([^"]+)"/g))assert.ok(backendGameMethods.has(call[1]),'Backend callback is blocked by the host: '+call[1]);
  }
});
test('drop ingress coalesces metadata, revokes old owners, and can reopen after pending work',async()=>{
  const calls=[];const events=new FarmEvents({request:async(method,params)=>{calls.push({method,params});return{};}});
  const packet=name=>JSON.stringify({t:'xt',b:{o:{cmd:'dropItem',items:{1:{ItemID:1,sName:name,bCoins:1}}}}});
  events.open('old');events.accept('old',packet('Synthetic-old'));events.open('new');events.accept('old',packet('discarded'));events.accept('new',packet('Synthetic-new'));await delay(160);
  assert.equal(calls.length,1);assert.equal(calls[0].params.sessionId,'new');assert.deepEqual(calls[0].params.drops,[{id:1,name:'Synthetic-new',ac:true}]);events.close();
});
test('drop ingress overflow stops only its captured session and never forwards opaque packets',async()=>{
  const calls=[];let failures=0;const events=new FarmEvents({request:async(method,params)=>{calls.push({method,params});}},async()=>{},()=>failures++);events.open('owner');
  events.accept('owner',JSON.stringify({b:{o:{cmd:'unrelated',password:'synthetic-secret'}}}));
  for(let batch=0;batch<5;batch++){const items={};for(let index=1;index<=128;index++){const id=batch*128+index;items[id]={ItemID:id,sName:'Synthetic'};}events.accept('owner',JSON.stringify({b:{o:{cmd:'dropItem',items}}}));}
  await delay(20);assert.equal(failures,1);assert.equal(calls.length,1);assert.equal(calls[0].method,'bots.stop');assert.equal(calls[0].params.sessionId,'owner');events.close();
});
test('renderer admission rejects cancelled or superseded calls at execution time',()=>{
  const registry=new GameAdmissions(),abort=new AbortController(),ticket=registry.create('owner',abort.signal);assert.equal(registry.admit(ticket,'owner'),true);abort.abort();assert.equal(registry.admit(ticket,'owner'),false);
  const next=registry.create('owner');assert.equal(registry.admit(next,'replacement'),false);registry.release(next);assert.equal(registry.admit(next,'owner'),false);
  assert.equal(backendGameMethods.has('Password'),false);assert.equal(backendGameMethods.has('setGameObject'),false);
});
test('native packets are framed, cancelled, and tied to the existing owned TCP channel',async t=>{
  const directory=await fs.mkdtemp(path.join(os.tmpdir(),'native-channel-test-'));const sent=[];
  class Channel extends Duplex{_read(){} _write(chunk,_encoding,callback){sent.push(Buffer.from(chunk));callback();}get readyState(){return this.destroyed?'closed':'open';}}
  const map=new ServerMap();map.rewrite(JSON.stringify({servers:[{sIP:'synthetic.aq.com',iPort:5588}]}));
  const host=await createLocalHost(directory,map,{resolveEndpoint:async()=>({address:'8.8.8.8',family:4}),connect:options=>{assert.equal(options.host,'8.8.8.8');const channel=new Channel();queueMicrotask(()=>channel.emit('connect'));return channel;}});
  t.after(async()=>{await host.close();await fs.rm(directory,{recursive:true,force:true});});
  const game=host.gameUrl('owner');const socket=new WebSocket(game.replace('http:','ws:').replace('index.html','socket/0'),{origin:host.origin});await once(socket,'open');
  await assert.rejects(host.sendServerPacket('foreign','synthetic'));
  await host.sendServerPacket('owner','synthetic\0');assert.equal(sent[0].toString(),'synthetic\0');
  const abort=new AbortController();const pending=host.sendServerPacket('owner','cancelled',abort.signal);abort.abort();await assert.rejects(pending);assert.equal(sent.length,1);
  const revoked=host.sendServerPacket('owner','revoked');host.releaseGame('owner');await assert.rejects(revoked);assert.equal(sent.length,1);
});
