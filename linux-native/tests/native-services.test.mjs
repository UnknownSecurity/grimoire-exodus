import test from 'node:test';
import assert from 'node:assert/strict';
import {EventEmitter}from 'node:events';
import {NativeController}from '../src/controller.mjs';
import {ServerMap}from '../src/security.mjs';
function fixture(){const calls=[],backend=new EventEmitter();backend.request=async(method,params)=>{calls.push({method,params});if(method==='bots.start')return{running:true,name:'Synthetic',index:0,commandCount:1};return {accepted:true};};const vault={list:async()=>[{id:'synthetic-id',label:'Synthetic',username:'synthetic'}],use:async(_id,consume)=>consume({username:'synthetic',password:'synthetic-secret'})};const controller=new NativeController({backend,vault,serverMap:new ServerMap(),host:{gameUrl:()=> 'http://127.0.0.1:1/game',releaseGame:()=>{}},send:()=>{},windowAction:async()=>{},invokeGame:async(id,method,args)=>{calls.push({id,method,args});return true;}});return {controller,backend,calls};}
test('saved-account use follows the private game path and single-client guards',async()=>{
  const{controller,calls}=fixture();controller.openGame();const id=controller.session.id;controller.dispatch(id,'gameReady','[]');controller.dispatch(id,'bridgeReady','[]');
  const state=await controller.request('accounts.use',{id:'synthetic-id'});assert.equal(JSON.stringify(state).includes('synthetic-secret'),false);assert.equal(JSON.stringify(controller.snapshot()).includes('synthetic-secret'),false);
  assert.deepEqual(calls.filter(call=>call.method==='setGameObject').map(call=>call.args[0]),['mcLogin.ni.text','mcLogin.pi.text']);assert.equal(calls.some(call=>call.method==='OnLoginExecute'),true);
  controller.session.isLoggedIn=true;await assert.rejects(controller.request('accounts.use',{id:'other'}),{code:'ACCOUNTS_CLIENT_IN_USE'});
  controller.session.isLoggedIn=false;controller.botState.paused=true;await assert.rejects(controller.request('accounts.use',{id:'other'}),{code:'ACCOUNTS_CLIENT_IN_USE'});
});
test('native bot requests enforce active-session ownership and loading guards',async()=>{
  const{controller,calls}=fixture();controller.openGame();const id=controller.session.id;controller.dispatch(id,'gameReady','[]');
  await assert.rejects(controller.request('bots.start',{sessionId:'foreign'}),{code:'SESSION_NOT_FOUND'});
  await controller.request('bots.start',{sessionId:id});assert.equal(controller.snapshot().activeBot.running,true);
  await assert.rejects(controller.request('bots.load',{text:'{}'}),{code:'BOT_RUNNING'});
  assert.equal(calls.filter(call=>call.method==='bots.start').length,1);
  await controller.request('sessions.close',{sessionId:id});assert.equal(calls.some(call=>call.method==='session.end'&&call.params.sessionId===id),true);
});
test('an account callback cannot fill a superseded client',async()=>{
  const{controller,calls}=fixture();controller.openGame();const id=controller.session.id;controller.dispatch(id,'gameReady','[]');controller.dispatch(id,'bridgeReady','[]');
  controller.vault.use=async(_id,consume)=>{await controller.request('sessions.close',{sessionId:id});controller.openGame();await consume({username:'synthetic',password:'synthetic-secret'});};
  await assert.rejects(controller.request('accounts.use',{id:'synthetic-id'}));assert.equal(calls.some(call=>call.method==='setGameObject'),false);
});
