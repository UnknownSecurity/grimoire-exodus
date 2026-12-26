import test from 'node:test';
import assert from 'node:assert/strict';
import {Buyback}from '../src/buyback.mjs';
const tokens='<input id="__VIEWSTATE" name="__VIEWSTATE" value="view+state"><input id="__VIEWSTATEGENERATOR" value="generator"><input id="__EVENTVALIDATION" value="validation">';
function fixture(fetcher){return new Buyback({vault:{list:async()=>[{id:'saved',username:'synthetic'}],use:async(_id,consume)=>consume({username:'synthetic',password:'synthetic-secret&encoded'})},account:()=> 'saved',username:async()=> 'synthetic',fetcher});}
test('buyback keeps credentials local, matches exact item cells, and submits only free confirmations',async()=>{
  const requests=[];const buyback=fixture(async(url,options)=>{requests.push({url,options});const fields=new URLSearchParams(options.body);let html=tokens;
    if(fields.get('__EVENTARGUMENT')==='Page$1')html+='<tr><td>Synthetic Sword Replica</td><td><input onclick="BuyNow$1"></td></tr><tr><td>Synthetic Sword</td><td><input onclick="BuyNow$2"></td></tr>';
    if(fields.get('__EVENTARGUMENT')==='BuyNow$2')html+='<input name="btnConfirmYes" value="YES, GET NOW FOR FREE">';
    return new Response(html,{status:200,headers:{'set-cookie':'test=session; Secure; HttpOnly; Path=/'}});
  });
  const job=await buyback.start('session','Synthetic Sword',2);let result;do{result=await buyback.step('session',job.id);}while(!result.complete);
  assert.equal(result.found,true);assert.equal(new URLSearchParams(requests[0].options.body).get('pps'),'synthetic-secret&encoded');
  assert.ok(requests.every(request=>new URL(request.url).origin==='https://account.aq.com'));
  const selection=requests.find(request=>new URLSearchParams(request.options.body).get('__EVENTARGUMENT')==='BuyNow$2');assert.ok(selection);
  assert.equal(JSON.stringify(result).includes('synthetic-secret'),false);assert.equal(new URLSearchParams(requests.at(-1).options.body).get('btnConfirmYes'),'YES, GET NOW FOR FREE');
});
test('buyback rejects external redirects before sending another request',async()=>{
  let requests=0;const buyback=fixture(async()=>{requests++;return new Response('',{status:307,headers:{location:'https://untrusted.invalid/'}});});const job=await buyback.start('session','Synthetic',1);await assert.rejects(buyback.step('session',job.id));assert.equal(requests,1);
});
test('buyback cancellation and account changes revoke unfinished jobs',async()=>{
  let requests=0;const buyback=fixture(async()=>{requests++;return new Response(tokens);});const job=await buyback.start('session','Synthetic',1);const abort=new AbortController();abort.abort();await assert.rejects(buyback.step('session',job.id,abort.signal));assert.equal(requests,0);
  const next=await buyback.start('session','Synthetic',1);buyback.username=async()=> 'another-synthetic';await assert.rejects(buyback.step('session',next.id));assert.equal(requests,0);
});
test('buyback rejects a paid or ambiguous confirmation',async()=>{
  const buyback=fixture(async(_url,options)=>{const params=new URLSearchParams(options.body);return new Response(tokens+(params.get('__EVENTARGUMENT')==='Page$1'?'<tr><td>Synthetic</td><td>BuyNow$1</td></tr>':params.get('__EVENTARGUMENT')==='BuyNow$1'?'<input name="btnConfirmYes" value="PAY NOW">':''));});const job=await buyback.start('session','Synthetic',1);
  await buyback.step('session',job.id);await buyback.step('session',job.id);await buyback.step('session',job.id);await assert.rejects(buyback.step('session',job.id));
});
