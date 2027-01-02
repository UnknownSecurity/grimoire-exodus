import test from 'node:test';
import assert from 'node:assert/strict';
import {gameServiceUnavailable}from '../src/smoke-policy.mjs';
import {allowsGameObjectQuery}from '../src/game-methods.mjs';

test('only an initial game metadata denial is classified as unavailable',()=>{
  const denied={versionRequests:1,movieRequests:0,upstreamFailures:0,lastStatus:403};
  assert.equal(gameServiceUnavailable(denied),true);
  for(const change of [{versionRequests:0},{movieRequests:1},{upstreamFailures:1},{lastStatus:200},{lastStatus:500}])assert.equal(gameServiceUnavailable({...denied,...change}),false);
});

test('legacy statements can read only their declared game object paths',()=>{
  for(const path of ['intLevelCap','world.myAvatar.dataLeaf.auras','world.myAvatar.target.dataLeaf.auras','world.myAvatar.target.dataLeaf.intHP'])assert.equal(allowsGameObjectQuery([path]),true);
  for(const args of [[],['Password'],['world.myAvatar'],['world.myAvatar.dataLeaf'],['intLevelCap','Password'],null])assert.equal(allowsGameObjectQuery(args),false);
});
