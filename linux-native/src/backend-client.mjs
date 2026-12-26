import {spawn}from 'node:child_process';
import {EventEmitter}from 'node:events';
import {randomUUID}from 'node:crypto';
import path from 'node:path';

export class BackendError extends Error{constructor(message,code='NATIVE_BACKEND_ERROR'){super(message);this.code=code;}}
export class BackendClient extends EventEmitter{
  #pending=new Map();#buffer='';#closed=false;#gameCalls=new Map();
  constructor(directory,data,game){
    super();this.game=game;
    const executable=path.join(directory,'Grimoire').replace(/app\.asar([/\\])/,'app.asar.unpacked$1');
    this.child=spawn(executable,[],{stdio:['pipe','pipe','ignore'],env:{...process.env,GRIMOIRE_NATIVE_DATA:data,DOTNET_CLI_TELEMETRY_OPTOUT:'1'},windowsHide:true});
    this.child.stdout.setEncoding('utf8');this.child.stdout.on('data',chunk=>this.#read(chunk));
    this.child.on('error',()=>this.#fail());this.child.on('exit',()=>this.#fail());this.child.stdin.on('error',()=>this.#fail());
  }
  #fail(){this.#closed=true;for(const call of this.#gameCalls.values())call.abort();this.#gameCalls.clear();for(const request of this.#pending.values()){clearTimeout(request.timer);request.reject(new BackendError('The native backend is unavailable.'));}this.#pending.clear();this.emit('unavailable');}
  #write(message){if(this.#closed||this.child.stdin.writableLength>12*1024*1024)throw new BackendError('The native backend is busy.');this.child.stdin.write(JSON.stringify(message)+'\n');}
  #read(chunk){
    this.#buffer+=chunk;if(this.#buffer.length>12*1024*1024){this.#fail();this.child.kill();return;}
    let newline;while((newline=this.#buffer.indexOf('\n'))>=0){const line=this.#buffer.slice(0,newline);this.#buffer=this.#buffer.slice(newline+1);let message;try{message=JSON.parse(line);}catch{this.#fail();this.child.kill();return;}
      if(message.event==='game.call'){void this.#game(message.payload);continue;}
      if(message.event==='game.cancel'){this.#gameCalls.get(message.payload?.id)?.abort();continue;}
      if(message.event==='bot.changed'){this.emit('bot',message.payload);continue;}
      const request=this.#pending.get(message.id);if(!request)continue;this.#pending.delete(message.id);clearTimeout(request.timer);
      if(message.ok)request.resolve(message.result);else request.reject(new BackendError(message.error?.message||'The native backend action failed.',message.error?.code));
    }
  }
  async #game(payload){const cancellation=new AbortController();try{if(!payload||typeof payload.id!=='string'||typeof payload.session!=='string'||typeof payload.method!=='string'||!Array.isArray(payload.args)||this.#gameCalls.size>=32)throw new Error();this.#gameCalls.set(payload.id,cancellation);const result=await this.game(payload.session,payload.method,payload.args,cancellation.signal);this.#write({replyTo:payload.id,ok:true,result});}catch{try{this.#write({replyTo:payload?.id,ok:false});}catch{}}finally{this.#gameCalls.delete(payload?.id);}}
  request(method,params={}){return new Promise((resolve,reject)=>{
    if(this.#closed||this.#pending.size>=32){reject(new BackendError('The native backend is unavailable or busy.'));return;}
    const id=randomUUID();const timer=setTimeout(()=>{this.#pending.delete(id);reject(new BackendError('The native backend action timed out.'));},20000);this.#pending.set(id,{resolve,reject,timer});
    try{this.#write({id,method,params});}catch(error){clearTimeout(timer);this.#pending.delete(id);reject(error);}
  });}
  async close(){if(this.#closed)return;try{await this.request('session.end',{});}catch{}this.child.stdin.end();await Promise.race([new Promise(resolve=>this.child.once('exit',resolve)),new Promise(resolve=>setTimeout(resolve,2500))]);if(!this.#closed)this.child.kill();}
}
