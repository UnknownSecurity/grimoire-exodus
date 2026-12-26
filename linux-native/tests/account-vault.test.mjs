import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import {randomBytes}from 'node:crypto';
import {AccountVault,keyringProvider}from '../src/account-vault.mjs';
async function fixture(t){const directory=await fs.mkdtemp(path.join(os.tmpdir(),'native-vault-test-'));t.after(()=>fs.rm(directory,{recursive:true,force:true}));const secrets=new Map();const provider={ready:async()=>{},encrypt:async text=>{const token=randomBytes(32);secrets.set(token.toString('hex'),text);return token;},decrypt:async token=>{const text=secrets.get(token.toString('hex'));if(!text)throw new Error();return text;}};return{directory,provider,vault:new AccountVault(directory,provider)};}
test('saved accounts persist only provider ciphertext and never return passwords in state',async t=>{
  const{directory,provider,vault}=await fixture(t);await vault.save({label:'Synthetic label',username:'synthetic-user',password:'synthetic-secret'});
  const state=await vault.list();assert.equal('password'in state[0],false);const bytes=await fs.readFile(path.join(directory,'accounts.vault'));assert.equal(bytes.includes('synthetic-secret'),false);
  const reopened=new AccountVault(directory,provider);let consumed=false;await reopened.use(state[0].id,async credentials=>{assert.equal(credentials.password,'synthetic-secret');consumed=true;});assert.equal(consumed,true);
  await reopened.edit({...state[0],label:'Updated',password:''});assert.equal((await reopened.list())[0].label,'Updated');
  if(process.platform!=='win32')assert.equal((await fs.stat(path.join(directory,'accounts.vault'))).mode&0o777,0o600);
  await reopened.remove(state[0].id);assert.deepEqual(await reopened.list(),[]);
});
test('account mutations serialize and duplicate usernames are rejected',async t=>{
  const{vault}=await fixture(t);const result=await Promise.allSettled([vault.save({label:'First',username:'synthetic',password:'one'}),vault.save({label:'Second',username:'SYNTHETIC',password:'two'})]);assert.equal(result.filter(item=>item.status==='fulfilled').length,1);assert.equal((await vault.list()).length,1);
});
test('missing keyrings fail closed and corruption never overwrites the existing vault',async t=>{
  const{directory,vault}=await fixture(t);const provider=keyringProvider({getSelectedStorageBackend:()=> 'basic_text',isEncryptionAvailable:()=>true,isAsyncEncryptionAvailable:async()=>true});
  await assert.rejects(provider.ready(),{code:'ACCOUNTS_KEYRING_UNAVAILABLE'});
  await fs.writeFile(path.join(directory,'accounts.vault'),'invalid-ciphertext');await assert.rejects(vault.save({label:'Synthetic',username:'synthetic',password:'secret'}));assert.equal(await fs.readFile(path.join(directory,'accounts.vault'),'utf8'),'invalid-ciphertext');
});
