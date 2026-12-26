import path from 'node:path';
import {randomUUID}from 'node:crypto';
import {readPrivate,writePrivate}from './private-files.mjs';

export class AccountError extends Error{constructor(message,code='ACCOUNTS_UNAVAILABLE'){super(message);this.code=code;}}
export function keyringProvider(safeStorage){
  async function ready(){
    const selected=safeStorage.getSelectedStorageBackend();
    if(!['gnome_libsecret','kwallet','kwallet5','kwallet6'].includes(selected)||!safeStorage.isEncryptionAvailable()||!await safeStorage.isAsyncEncryptionAvailable())
      throw new AccountError('Unlock a supported Linux desktop keyring to save or use accounts. Plaintext fallback is disabled.','ACCOUNTS_KEYRING_UNAVAILABLE');
  }
  return {ready,encrypt:async text=>{await ready();return safeStorage.encryptStringAsync(text);},decrypt:async bytes=>{await ready();return (await safeStorage.decryptStringAsync(bytes)).result;}};
}
export class AccountVault{
  #tail=Promise.resolve();
  constructor(directory,provider){this.file=path.join(directory,'accounts.vault');this.provider=provider;}
  #serial(action){const result=this.#tail.then(action);this.#tail=result.catch(()=>{});return result;}
  async #load(){
    let bytes;try{bytes=await readPrivate(this.file,1024*1024);}catch(error){if(error.code==='ENOENT')return[];throw new AccountError('The account vault cannot be read. It has not been replaced.');}
    try{
      const data=JSON.parse(await this.provider.decrypt(bytes));
      if(data.version!==1||!Array.isArray(data.accounts)||data.accounts.length>100)throw new Error();
      const ids=new Set(),users=new Set();
      for(const account of data.accounts){this.#validate(account);if(!/^[\da-f-]{36}$/i.test(account.id)||ids.has(account.id)||users.has(account.username.toLowerCase()))throw new Error();ids.add(account.id);users.add(account.username.toLowerCase());}
      return data.accounts;
    }catch(error){if(error instanceof AccountError)throw error;throw new AccountError('The account vault could not be unlocked. Existing data has been preserved.');}
  }
  #validate(account){
    if(typeof account.username!=='string'||!account.username.trim()||account.username.length>64||typeof account.password!=='string'||!account.password||account.password.length>256||typeof account.label!=='string'||account.label.length>80)
      throw new AccountError('Enter an account name and password within the field limits.','ACCOUNTS_INVALID_INPUT');
  }
  #public(accounts){return accounts.map(({id,label,username})=>({id,label,username}));}
  async #save(accounts){await this.provider.ready();const encrypted=await this.provider.encrypt(JSON.stringify({version:1,accounts}));await writePrivate(this.file,encrypted);}
  list(){return this.#serial(async()=>this.#public(await this.#load()));}
  save(input){return this.#serial(async()=>{
    const accounts=await this.#load(),account={id:randomUUID(),label:String(input.label??'').trim(),username:String(input.username??'').trim(),password:input.password};
    this.#validate(account);if(accounts.length>=100)throw new AccountError('The native account vault is full.');
    if(accounts.some(item=>item.username.toLowerCase()===account.username.toLowerCase()))throw new AccountError('This account is already saved.','ACCOUNTS_DUPLICATE_USERNAME');
    accounts.push(account);await this.#save(accounts);return this.#public(accounts);
  });}
  edit(input){return this.#serial(async()=>{
    const accounts=await this.#load(),index=accounts.findIndex(item=>item.id===input.id);if(index<0)throw new AccountError('This saved account no longer exists.');
    const account={...accounts[index],label:String(input.label??'').trim(),username:String(input.username??'').trim(),password:input.password||accounts[index].password};this.#validate(account);
    if(accounts.some(item=>item.id!==account.id&&item.username.toLowerCase()===account.username.toLowerCase()))throw new AccountError('This account is already saved.','ACCOUNTS_DUPLICATE_USERNAME');
    accounts[index]=account;await this.#save(accounts);return this.#public(accounts);
  });}
  remove(id){return this.#serial(async()=>{const accounts=await this.#load();if(!accounts.some(item=>item.id===id))throw new AccountError('This saved account no longer exists.');const next=accounts.filter(item=>item.id!==id);await this.#save(next);return this.#public(next);});}
  use(id,consume){return this.#serial(async()=>{const account=(await this.#load()).find(item=>item.id===id);if(!account)throw new AccountError('This saved account no longer exists.');await consume({username:account.username,password:account.password});});}
}
