<script setup lang="ts">
import {nextTick,onBeforeUnmount,onMounted,ref}from 'vue';
import {bridge}from '../bridge';
import {useAppStore}from '../stores/app';
const emit=defineEmits<{close:[]}>();
const store=useAppStore();
interface State{running:boolean;paused:boolean;name:string;index:number;commandCount:number;error:string;unsupported:string[];commands:{index:number;type:string;supported:boolean}[];messages?:string[]}
const state=ref<State>({running:false,paused:false,name:'Untitled Bot',index:0,commandCount:0,error:'',unsupported:[],commands:[]});
const dialog=ref<HTMLDialogElement>();const source=ref(''),notice=ref(''),busy=ref(false),editing=ref(false);
let alive=true,polling=false,timer=0;
async function refresh(){if(polling||!alive)return;polling=true;try{state.value=await bridge.request<State>('bots.state');}catch(error){notice.value=error instanceof Error?error.message:'Native backend unavailable.';}finally{polling=false;}}
async function action(method:string){busy.value=true;notice.value='';try{
  const params=method==='bots.load'?{text:source.value,name:state.value.name}:{sessionId:store.snapshot.activeSessionId};
  const result=await bridge.request<{cancelled?:boolean}>(method,params);
  if(result?.cancelled)return;
  await refresh();
  if(method==='bots.import'||method==='bots.load')editing.value=false;
}catch(error){notice.value=error instanceof Error?error.message:'The bot action failed.';}finally{busy.value=false;}}
async function edit(){busy.value=true;try{const document=await bridge.request<{text:string}>('bots.document');if(document.text.length>200000)throw new Error('Use a text editor for bots larger than 200 KB, then import the file.');source.value=document.text;editing.value=true;}catch(error){notice.value=error instanceof Error?error.message:'Cannot open the bot document.';}finally{busy.value=false;}}
onMounted(async()=>{await nextTick();dialog.value?.showModal();await refresh();timer=window.setInterval(refresh,500);});
onBeforeUnmount(()=>{alive=false;window.clearInterval(timer);});
</script>
<template>
  <dialog ref="dialog" class="native-bots" aria-labelledby="native-bots-title" @cancel.prevent="emit('close')">
    <header><div><h2 id="native-bots-title">Native bot engine</h2><p>Legacy GBot files · supported commands only</p></div><button aria-label="Close bot engine" @click="emit('close')">Close</button></header>
    <nav aria-label="Bot controls"><button :disabled="busy||state.running||state.paused" @click="action('bots.import')">Import GBot</button><button :disabled="busy||state.running||state.paused" @click="edit">Edit JSON</button><button :disabled="busy" @click="action('bots.export')">Export GBot</button><span></span><button :disabled="busy||state.running||state.paused||!state.commandCount||state.unsupported.length>0||!store.snapshot.activeSessionId" @click="action('bots.start')">Start</button><button :disabled="busy||!state.running" @click="action('bots.pause')">Pause</button><button :disabled="busy||!state.paused" @click="action('bots.resume')">Resume</button><button :disabled="busy||(!state.running&&!state.paused)" @click="action('bots.stop')">Stop</button></nav>
    <p class="summary"><strong>{{state.name}}</strong><span>{{state.paused?'Paused':state.running?'Running':'Stopped'}} · {{state.commandCount}} commands · index {{state.index}}</span></p>
    <p v-if="notice||state.error" role="alert">{{notice||state.error}}</p>
    <p v-if="state.unsupported.length" class="unsupported">Execution is blocked by commands awaiting a native port: {{state.unsupported.join(', ')}}</p>
    <p class="hint">Farming workers pause and stop with this run. Import nested GBots and equipment sets into native storage before using them. Buyback requires the matching saved account and an unlocked desktop keyring.</p>
    <button :disabled="busy||state.running||state.paused" @click="action('bots.importSet')">Import equipment set</button>
    <pre v-if="state.messages?.length" class="hint" aria-label="Bot messages">{{state.messages.join('\n')}}</pre>
    <template v-if="editing"><label for="native-bot-json">GBot JSON</label><textarea id="native-bot-json" v-model="source" spellcheck="false"></textarea><button :disabled="busy" @click="action('bots.load')">Validate and load edits</button></template>
    <ol v-else class="commands"><li v-for="command in state.commands.slice(0,500)" :key="command.index" :class="{current:state.running&&state.index===command.index,unsupported:!command.supported}"><span>{{command.index}}</span><code>{{command.type}}</code><small>{{command.supported?'Available':'Not ported'}}</small></li></ol>
  </dialog>
</template>
<style scoped>
.native-bots{box-sizing:border-box;width:min(900px,calc(100vw - 36px));max-height:calc(100vh - 36px);margin:auto;padding:20px;border:1px solid var(--border,#45404e);border-radius:10px;background:var(--surface,#18181f);color:var(--text,#f1eef4);font:12px system-ui}.native-bots::backdrop{background:#0009}header,nav,.summary{display:flex;align-items:center;gap:10px}header{justify-content:space-between;margin-bottom:16px}h2{font-size:18px;margin:0}p{line-height:1.5}header p,.hint,.summary span{color:var(--muted,#a7a2b1)}header p{margin:5px 0 0}nav{flex-wrap:wrap}nav>span{flex:1}button{padding:7px 10px;border:1px solid var(--border,#45404e);border-radius:5px;background:var(--surface-2,#25232d);color:inherit;cursor:pointer}button:disabled{opacity:.45;cursor:default}button:focus-visible,textarea:focus-visible{outline:2px solid var(--accent,#a574d5);outline-offset:2px}.summary{justify-content:space-between}.unsupported,[role=alert]{color:var(--warning,#f1bd76)}.commands{max-height:42vh;overflow:auto;margin:12px 0 0;padding:0;list-style:none}.commands li{display:flex;gap:12px;padding:8px;border-bottom:1px solid var(--border,#45404e)}.commands code{flex:1;overflow-wrap:anywhere}.commands small{white-space:nowrap}.current{background:#77529735}.hint{font-size:11px}pre.hint{max-height:100px;overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere}textarea{box-sizing:border-box;display:block;width:100%;height:34vh;margin:8px 0;padding:10px;border:1px solid var(--border,#45404e);background:var(--canvas,#111117);color:inherit;font:12px monospace;resize:vertical}
</style>
