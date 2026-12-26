const {contextBridge,ipcRenderer}=require('electron');
const listeners=new Set();
ipcRenderer.on('grimoire:response',(_event,message)=>{for(const listener of listeners)listener({data:message});});
contextBridge.exposeInMainWorld('grimoireNative',{
  shell:{
    postMessage(message){if(message&&typeof message==='object'){if(JSON.stringify(message).length>256*1024)throw new Error('Host message too large.');ipcRenderer.send('grimoire:request',message);}},
    addEventListener(type,listener){if(type==='message'&&typeof listener==='function'){if(listeners.size>=16)throw new Error('Too many host listeners.');listeners.add(listener);}}
  },
  game:{admit(id){if(typeof id!=='string'||id.length>64)return false;return ipcRenderer.sendSync('grimoire:admit',id);},dispatch(sessionId,name,args){if(typeof sessionId!=='string'||sessionId.length>100||typeof name!=='string'||name.length>128||typeof args!=='string'||args.length>4*1024*1024)throw new Error('Invalid game callback.');return ipcRenderer.sendSync('grimoire:game',sessionId,name,args);}}
});
