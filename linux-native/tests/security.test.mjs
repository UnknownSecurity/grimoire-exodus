import test from 'node:test';
import assert from 'node:assert/strict';
import { publicAddress, trustedGameHost, resolvePublic, ServerMap } from '../src/security.mjs';

test('endpoint boundaries reject private, mapped and lookalike destinations', () => {
  for (const ip of ['127.0.0.1','10.1.2.3','169.254.1.1','100.64.0.1','192.168.1.1','198.18.0.1','::1','::ffff:8.8.8.8','fc00::1']) assert.equal(publicAddress(ip),false);
  assert.equal(publicAddress('8.8.8.8'),true);
  assert.equal(publicAddress('2606:4700::1111'),true);
  assert.equal(trustedGameHost('server.aq.com'),true);
  for(const host of ['aq.com.evil.invalid','evil-aq.com','localhost','']) assert.equal(trustedGameHost(host),false);
});
test('DNS resolution rejects a trusted name with any non-public answer', async () => {
  await assert.rejects(resolvePublic('server.aq.com',async()=>[{address:'8.8.8.8',family:4},{address:'10.0.0.1',family:4}]));
});
test('server rewriting preserves payload and rolls back invalid replacements', () => {
  const map = new ServerMap();
  const source = {login:{iAge:12},servers:[{sIP:'server.aq.com',iPort:5588,sName:'Synthetic'}]};
  const output = JSON.parse(map.rewrite(JSON.stringify(source)));
  assert.equal(output.login.iAge,12);
  assert.equal(output.servers[0].iPort,41000);
  assert.equal(output.servers[0].sIP,'127.0.0.1');
  assert.deepEqual(map.endpoint(0),{host:'server.aq.com',port:5588});
  assert.throws(()=>map.rewrite(JSON.stringify({servers:[{sIP:'127.0.0.1',iPort:22}]})));
  assert.deepEqual(map.endpoint(0),{host:'server.aq.com',port:5588});
});
test('legacy numeric string ports remain compatible',()=>{
  const map=new ServerMap();map.rewrite(JSON.stringify({servers:[{sIP:'server.aq.com',iPort:'5588'}]}));
  assert.equal(map.endpoint(0).port,5588);
});
