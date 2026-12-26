import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath}from 'node:url';
import {createLocalHost}from '../src/local-host.mjs';
import {ServerMap}from '../src/security.mjs';
import {WebSocket}from 'ws';

async function fixture(t){
  const parent=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../generated/tests');
  await fs.mkdir(parent,{recursive:true});const directory=await fs.mkdtemp(path.join(parent,'local-host-'));
  await fs.mkdir(path.join(directory,'shell'));await fs.mkdir(path.join(directory,'runtime'));
  await fs.writeFile(path.join(directory,'shell/index.html'),'<h1>Native shell</h1>');
  await fs.writeFile(path.join(directory,'runtime/game-template.html'),'<script>const session=__NATIVE_SESSION__;const base="__BASE_URL__";</script>');
  const host=await createLocalHost(directory,new ServerMap());
  t.after(async()=>{await host.close();if(!directory.startsWith(parent+path.sep))throw new Error('Unsafe test cleanup.');await fs.rm(directory,{recursive:true,force:true});});
  return host;
}
test('loopback host requires a token and cannot read arbitrary repository paths',async t=>{
  const host=await fixture(t);
  assert.equal((await fetch(host.shell)).status,200);
  for(const pathname of ['/shell/index.html',`/${host.token}/../../package.json`,`/${host.token}/shell/%2e%2e/package.json`,`/${host.token}/shell/%2fpackage.json`])
    assert.notEqual((await fetch(host.origin+pathname)).status,200);
  const shell=await fetch(host.shell);assert.match(shell.headers.get('content-security-policy'),/object-src 'none'/);
  assert.doesNotMatch(shell.headers.get('content-security-policy'),/'unsafe-eval'/);
  assert.equal(host.allowsUrl('http://127.0.0.1:2/anything'),false);
  assert.equal(host.allowsUrl('https://game.aq.com/game/anything'),false);
});
test('game documents bind their owner and revoked session tokens stop serving assets',async t=>{
  const host=await fixture(t);const first=host.gameUrl('first-owner'),second=host.gameUrl('second-owner');
  const page=await fetch(first);assert.match(page.headers.get('content-security-policy'),/'unsafe-eval'/);
  const html=await page.text();assert.match(html,/first-owner/);assert.doesNotMatch(html,/second-owner/);
  host.releaseGame('first-owner');assert.equal((await fetch(first)).status,404);assert.equal((await fetch(second)).status,200);
});
test('unmapped game sockets cannot become a general TCP proxy',async t=>{
  const host=await fixture(t);const game=host.gameUrl('owner');
  const response=await fetch(game.replace('index.html','game/../../../../etc/passwd'));
  assert.notEqual(response.status,200);
  assert.equal(host.allowsUrl('file:///etc/passwd'),false);
  let opened=false;
  await new Promise(resolve=>{
    const socket=new WebSocket(game.replace('http:','ws:').replace('index.html','socket/0'),{origin:host.origin});
    const timer=setTimeout(()=>{socket.terminate();resolve();},2000);
    socket.on('open',()=>{opened=true;socket.terminate();});
    socket.on('error',()=>{});
    socket.on('close',()=>{clearTimeout(timer);resolve();});
  });
  assert.equal(opened,false);
});
