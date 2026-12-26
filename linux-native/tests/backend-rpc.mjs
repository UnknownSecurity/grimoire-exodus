import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import {randomUUID}from 'node:crypto';
import {fileURLToPath}from 'node:url';
import {BackendClient}from '../src/backend-client.mjs';
import {GameAdmissions}from '../src/game-admissions.mjs';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),data=await fs.mkdtemp(path.join(os.tmpdir(),'native-rpc-test-'));
const registry=new GameAdmissions();let signal,release,ticket,effects=0;
const backend=new BackendClient(path.join(root,'generated/backend'),data,async(session,method,_args,abort)=>{
  if(method==='native.sendServerPacket'){signal=abort;ticket=registry.create(session,abort);return new Promise(resolve=>{release=()=>{if(registry.admit(ticket,session))effects++;registry.release(ticket);resolve(null);};});}
  return method==='State'?1:method==='GetServerName'?'SyntheticServer':true;
});
try{
  await backend.request('backend.ready');const sessionId=randomUUID();await backend.request('session.open',{sessionId});
  await backend.request('bots.load',{name:'Synthetic RPC fixture',text:JSON.stringify({$type:'Grimoire.Botting.Configuration, Grimoire',BotDelay:0,Commands:[{$type:'Grimoire.Botting.Commands.Misc.CmdPacket2, Grimoire',Packet:'synthetic',Delay:10000}]})});
  await backend.request('bots.start',{sessionId});const deadline=Date.now()+5000;while(!signal&&Date.now()<deadline)await new Promise(resolve=>setTimeout(resolve,10));assert.ok(signal);
  await backend.request('bots.stop',{sessionId});assert.equal(signal.aborted,true);release();await new Promise(resolve=>setTimeout(resolve,20));assert.equal(effects,0);
  console.log('PASS: real native backend cancellation revokes a delayed game RPC before its side effect.');
}finally{release?.();await backend.close();await fs.rm(data,{recursive:true,force:true});}
