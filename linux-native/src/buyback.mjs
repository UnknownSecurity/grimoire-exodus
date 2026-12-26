import {randomUUID}from 'node:crypto';
import {SessionCookies}from './session-cookies.mjs';

const origin='https://account.aq.com';
function entity(text){return text.replace(/&(?:amp|quot|apos|lt|gt|#39|#\d+|#x[\da-f]+);/gi,value=>{const named={'&amp;':'&','&quot;':'"','&apos;':"'",'&lt;':'<','&gt;':'>','&#39;':"'"};if(named[value.toLowerCase()])return named[value.toLowerCase()];const number=value.toLowerCase().startsWith('&#x')?parseInt(value.slice(3,-1),16):parseInt(value.slice(2,-1),10);return Number.isSafeInteger(number)&&number>=0&&number<=0x10ffff?String.fromCodePoint(number):'';});}
function attributes(tag){const result={};for(const match of tag.matchAll(/(?:^|\s)([\w:-]{1,64})\s*=\s*(?:"([^"]*)"|'([^']*)')/g))result[match[1].toLowerCase()]=entity(match[2]??match[3]);return result;}
function* tags(html,name){const pattern=new RegExp('<'+name+'\\b','gi');let match,count=0;while((match=pattern.exec(html))){const end=html.indexOf('>',pattern.lastIndex);if(end<0)break;if(++count>20000)throw new Error('Account markup exceeds its limit.');yield html.slice(match.index,end+1);pattern.lastIndex=end+1;}}
function plain(html){const parts=[];let cursor=0;while(cursor<html.length){const start=html.indexOf('<',cursor);if(start<0){parts.push(html.slice(cursor));break;}parts.push(html.slice(cursor,start));const end=html.indexOf('>',start+1);if(end<0)break;cursor=end+1;}return entity(parts.join('')).replace(/\s+/g,' ').trim();}
function fields(html){const result={};for(const tag of tags(html,'input')){const input=attributes(tag);const name=input.name||input.id;if(['__VIEWSTATE','__VIEWSTATEGENERATOR','__EVENTVALIDATION','__VIEWSTATEENCRYPTED'].includes(name))result[name]=input.value||'';}if(!result.__VIEWSTATE||!result.__EVENTVALIDATION)throw new Error('The account buyback form is unavailable.');return result;}
function* rows(html){const stack=[];const pattern=/<\/?tr\b/gi;let match,count=0;while((match=pattern.exec(html))){const end=html.indexOf('>',pattern.lastIndex);if(end<0)break;pattern.lastIndex=end+1;if(html[match.index+1]==='/'){const row=stack.pop();if(row&&!row.nested){if(++count>10000)throw new Error('Too many buyback rows.');yield html.slice(row.start,end+1);}}else{if(stack.length>=32)throw new Error('Buyback markup is too deeply nested.');if(stack.length)stack.at(-1).nested=true;stack.push({start:match.index,nested:false});}}}
function findItem(html,name){
  for(const row of rows(html)){
    const names=[],lower=row.toLowerCase();const pattern=/<td\b/gi;let cell;while((cell=pattern.exec(row))){const start=row.indexOf('>',pattern.lastIndex),end=lower.indexOf('</td>',start+1);if(start<0||end<0)break;names.push(plain(row.slice(start+1,end)));pattern.lastIndex=end+5;}
    if(!names.some(item=>item.toLowerCase()===name.toLowerCase()))continue;
    const event=/BuyNow\$\d{1,4}/i.exec(entity(row));if(event)return event[0];
  }return null;
}
async function limitedText(response){let size=0;const parts=[];if(!response.body)return'';const reader=response.body.getReader();try{while(true){const next=await reader.read();if(next.done)break;size+=next.value.length;if(size>2*1024*1024)throw new Error('Account response exceeded its limit.');parts.push(Buffer.from(next.value));}return Buffer.concat(parts).toString('utf8');}finally{await reader.cancel().catch(()=>{});reader.releaseLock();}}

// Jobs contain an isolated cookie jar and form state, never a password. Each
// backend step admits one bounded HTTP transaction, allowing pause/stop between
// account-site actions. Only exact free-buyback confirmations are submitted.
export class Buyback{
  #jobs=new Map();
  constructor({vault,account,username,fetcher=fetch}){Object.assign(this,{vault,account,username,fetcher});}
  async #owner(session,signal){signal?.throwIfAborted();const account=this.account(session);if(!account)throw new Error('Use a saved account before account-site buyback.');const username=await this.username(session,signal);const saved=(await this.vault.list()).find(item=>item.id===account);signal?.throwIfAborted();if(!saved||typeof username!=='string'||saved.username.toLowerCase()!==username.toLowerCase())throw new Error('The saved account does not match this client.');return account;}
  async ready(session,signal){await this.#owner(session,signal);return true;}
  async start(session,name,cap,signal){
    const account=await this.#owner(session,signal);if(typeof name!=='string'||!name.trim()||name.length>256||!Number.isInteger(cap)||cap<0||cap>100)throw new Error('Invalid buyback item or page limit.');
    this.#prune();if(this.#jobs.size>=4)throw new Error('Too many account jobs.');const id=randomUUID();this.#jobs.set(id,{session,account,name:name.trim(),cap,page:1,stage:'login',jar:new SessionCookies(),html:'',expires:Date.now()+300000});return {id};
  }
  #prune(){for(const[id,job]of this.#jobs)if(job.expires<Date.now())this.#jobs.delete(id);}
  cancel(session,id){if(this.#jobs.get(id)?.session===session)this.#jobs.delete(id);}
  clear(){this.#jobs.clear();}
  async #request(job,url,form,signal){
    for(let hop=0;hop<5;hop++){
      signal?.throwIfAborted();const target=new URL(url,origin);if(target.origin!==origin||target.username||target.password)throw new Error('Account redirect left the trusted origin.');
      const headers={'Accept':'text/html','User-Agent':'Grimoire-Exodus-Native-Preview'};const cookie=await job.jar.header(target.href);if(cookie)headers.Cookie=cookie;
      const body=form?new URLSearchParams(form).toString():undefined;if(form)headers['Content-Type']='application/x-www-form-urlencoded';
      const response=await this.fetcher(target.href,{method:form?'POST':'GET',headers,body,redirect:'manual',signal:AbortSignal.any([signal??new AbortController().signal,AbortSignal.timeout(12000)])});
      await job.jar.accept(target.href,response.headers.getSetCookie());
      if(response.status>=300&&response.status<400){const location=response.headers.get('location');await response.body?.cancel();if(!location)throw new Error('Missing account redirect.');url=new URL(location,target).href;if([301,302,303].includes(response.status))form=undefined;continue;}
      if(!response.ok){await response.body?.cancel();throw new Error('The account request failed.');}return limitedText(response);
    }throw new Error('Too many account redirects.');
  }
  async step(session,id,signal){
    this.#prune();const job=this.#jobs.get(id);if(!job||job.session!==session)throw new Error('The buyback job has expired.');
    try{
      if(await this.#owner(session,signal)!==job.account)throw new Error('The captured account changed.');
      if(job.cap===0){this.#jobs.delete(id);return {complete:true,found:false};}
      if(job.stage==='login'){
        await this.vault.use(job.account,async credentials=>{signal?.throwIfAborted();job.html=await this.#request(job,'/',{uuu:credentials.username,pps:credentials.password,submit:''},signal);});job.stage='open';
      }else if(job.stage==='open'){job.html=await this.#request(job,'/inventory.aspx?tab=buyback',null,signal);fields(job.html);job.stage='page';}
      else if(job.stage==='page'){
        job.html=await this.#request(job,'/inventory.aspx?tab=buyback',{...fields(job.html),__EVENTTARGET:'GridBuyBack',__EVENTARGUMENT:'Page$'+job.page},signal);
        job.event=findItem(job.html,job.name);if(job.event)job.stage='select';else if(job.page++>=job.cap){this.#jobs.delete(id);return {complete:true,found:false};}
      }else if(job.stage==='select'){
        job.html=await this.#request(job,'/inventory.aspx?tab=buyback',{...fields(job.html),__EVENTTARGET:'GridBuyBack',__EVENTARGUMENT:job.event},signal);
        const confirm=[...tags(job.html,'input')].map(attributes).find(input=>input.name==='btnConfirmYes');
        if(!confirm||confirm.value?.replace(/\s+/g,' ').trim().toUpperCase()!=='YES, GET NOW FOR FREE')throw new Error('A free-buyback confirmation was not found.');
        job.confirm=confirm.value;job.stage='confirm';
      }else if(job.stage==='confirm'){
        await this.#request(job,'/inventory.aspx?tab=buyback',{...fields(job.html),btnConfirmYes:job.confirm},signal);this.#jobs.delete(id);return {complete:true,found:true};
      }else throw new Error('Invalid buyback stage.');
      signal?.throwIfAborted();return {complete:false};
    }catch{this.#jobs.delete(id);throw new Error('The account buyback action failed or was cancelled.');}
  }
}
