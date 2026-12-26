import {app,safeStorage}from 'electron';
import fs from 'node:fs/promises';
import path from 'node:path';
import {AccountVault,keyringProvider}from '../src/account-vault.mjs';
const directory=process.env.GRIMOIRE_KEYRING_TEST_DATA;
if(!directory||!path.isAbsolute(directory))throw new Error('Provide a disposable fixture directory.');
app.setName('Grimoire Native Keyring Smoke');app.setPath('userData',path.join(directory,'profile'));
void app.whenReady().then(async()=>{
  try{
    const provider=keyringProvider(safeStorage);
    if(process.argv.includes('--expect-unavailable')){let rejected=false;try{await provider.ready();}catch{rejected=true;}if(!rejected)throw new Error();console.log('PASS: real Electron plaintext fallback rejected.');app.exit(0);return;}
    const vault=new AccountVault(directory,provider);await vault.save({label:'Synthetic fixture',username:'synthetic-user',password:'synthetic-keyring-secret'});
    const state=await vault.list();if(JSON.stringify(state).includes('synthetic-keyring-secret'))throw new Error();
    const ciphertext=await fs.readFile(path.join(directory,'accounts.vault'));if(ciphertext.includes('synthetic-keyring-secret')||ciphertext.includes('synthetic-user'))throw new Error();
    let decrypted=false;await new AccountVault(directory,provider).use(state[0].id,async credentials=>{decrypted=credentials.password==='synthetic-keyring-secret';});if(!decrypted)throw new Error();
    await vault.remove(state[0].id);console.log('PASS: real desktop-keyring encryption, vault reopening, secret-free state, and account removal.');app.exit(0);
  }catch{console.error('FAIL: native keyring fixture.');app.exit(1);}
});
