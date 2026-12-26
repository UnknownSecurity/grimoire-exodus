export class FarmEvents{
  #session=null;#generation=0;#pending=new Map();#timer;#sending=false;#closed=false;
  constructor(backend,ready=async()=>{},failure=()=>{}){this.backend=backend;this.ready=ready;this.failure=failure;}
  open(session){this.#generation++;this.#session=session;this.#closed=false;this.#pending.clear();clearTimeout(this.#timer);this.#timer=null;}
  close(){this.#generation++;this.#session=null;this.#closed=true;this.#pending.clear();clearTimeout(this.#timer);this.#timer=null;}
  accept(session,text){
    if(this.#closed||session!==this.#session||typeof text!=='string'||text.length>4*1024*1024||!text.trimStart().startsWith('{'))return;
    let packet;try{packet=JSON.parse(text);}catch{return;}const body=packet?.b?.o??packet?.o??packet;
    if(body?.cmd==='dropItem'){
      const items=body.items;if(!items||typeof items!=='object')return;
      let count=0;for(const [key,value]of Object.entries(items)){if(++count>128){this.#overflow();return;}const id=Number(value?.ItemID??key),name=value?.sName;
        if(!Number.isSafeInteger(id)||id<1||typeof name!=='string'||name.length>256)continue;
        this.#pending.set(id,{id,name,ac:value.bCoins===true||value.bCoins===1||value.bCoins==='1'});
      }
    }else if(body?.cmd==='getDrop'&&Number(body.bSuccess)===1){const id=Number(body.ItemID);if(Number.isSafeInteger(id)&&id>0)this.#pending.set(id,{id,name:'',removed:true});}
    else return;
    if(this.#pending.size>512){this.#overflow();return;}this.#schedule();
  }
  #overflow(){const session=this.#session;this.#pending.clear();this.#closed=true;clearTimeout(this.#timer);this.failure('Farming stopped because drop ingress exceeded its bounded capacity.');void this.backend.request('bots.stop',{sessionId:session}).catch(()=>{});}
  #schedule(){if(this.#timer||this.#sending||this.#pending.size===0||this.#closed)return;this.#timer=setTimeout(()=>{this.#timer=null;void this.#flush();},100);}
  async #flush(){const generation=this.#generation,session=this.#session;this.#sending=true;try{
    await this.ready();if(generation!==this.#generation||this.#closed)return;
    const drops=[...this.#pending.values()].slice(0,128);for(const drop of drops)this.#pending.delete(drop.id);
    if(drops.length)await this.backend.request('game.drops',{sessionId:session,drops});
  }catch{if(generation===this.#generation&&!this.#closed)this.#overflow();}finally{this.#sending=false;this.#schedule();}}
}
