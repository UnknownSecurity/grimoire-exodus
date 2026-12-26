import test from 'node:test';
import assert from 'node:assert/strict';
import {NativeController}from '../src/controller.mjs';
import {ServerMap}from '../src/security.mjs';
function fixture(){const events=[];return{events,controller:new NativeController({host:{gameUrl:id=>`http://127.0.0.1:1/${id}/index.html`,releaseGame:()=>{}},serverMap:new ServerMap(),send:event=>events.push(event),windowAction:()=>({accepted:true})})};}
test('native client ownership rejects callbacks from a closed or superseded session',async()=>{
  const{controller}=fixture();controller.openGame();const old=controller.session.id;
  await controller.request('sessions.close',{sessionId:old});controller.openGame();
  assert.throws(()=>controller.dispatch(old,'gameReady','[]'));
  assert.equal(controller.session.state,'Initializing');
  controller.dispatch(controller.session.id,'gameReady','[]');assert.equal(controller.session.state,'Ready');
});
test('unsupported features never report success or start a fake bot',async()=>{
  const{controller}=fixture();controller.openGame();
  await assert.rejects(controller.request('bots.start'),{code:'NATIVE_PREVIEW_UNAVAILABLE'});
  assert.equal(controller.snapshot().activeBot.running,false);
  assert.equal(controller.session.isLoggedIn,false);
});
test('navigation preserves the owned game frame and rejects foreign session activation',async()=>{
  const{controller,events}=fixture();controller.openGame();const frame=controller.frame;
  await controller.request('navigation.home');assert.equal(controller.homeVisible,true);
  await assert.rejects(controller.request('sessions.activate',{sessionId:'foreign'}));
  await controller.request('navigation.client');assert.deepEqual(controller.frame,frame);
  assert.equal(events.filter(event=>event.event==='engine.ruffle.mount').length,1);
});
