<script setup lang="ts">
// Adapted from Vue Bits ThoughtLine for GrimEx's CSS tokens and Lucide icons.
// See app/Resources/ThirdParty/VueBits.LICENSE.txt.
import { Check, ChevronDown, Sparkles, X } from '@lucide/vue';
import { animate, useReducedMotion } from 'motion-v';
import { computed, onBeforeUnmount, ref, watch } from 'vue';
const props=withDefaults(defineProps<{
  working?:boolean; label?:string; doneLabel?:string; steps?:string[];
  collapsible?:boolean; collapseOnSettle?:boolean; showTimer?:boolean;
  fontSize?:number; shimmer?:boolean; failed?:boolean;
}>(),{working:true,label:'Thinking…',doneLabel:'Done',steps:()=>[],collapsible:true,collapseOnSettle:true,showTimer:true,fontSize:12,shimmer:true,failed:false});
const emit=defineEmits<{settle:[seconds:number]}>();
const reduce=useReducedMotion(),glyph=ref<HTMLElement|null>(null),open=ref(true),seconds=ref(0);
const elapsed=computed(()=>seconds.value<60?`${seconds.value.toFixed(1)}s`:`${Math.floor(seconds.value/60)}m ${(seconds.value%60).toFixed(0)}s`);
let clock:ReturnType<typeof setInterval>|undefined;
function stopClock(){if(clock!==undefined){clearInterval(clock);clock=undefined;}}
watch(()=>props.working,working=>{
  stopClock();
  if(working){open.value=true;seconds.value=0;const started=performance.now();clock=setInterval(()=>{seconds.value=(performance.now()-started)/1000;},100);}
  else{if(props.collapseOnSettle&&!props.failed)open.value=false;emit('settle',seconds.value);}
},{immediate:true});
watch(()=>props.failed,failed=>{if(failed)open.value=true;});
watch([glyph,()=>props.working,reduce],(_value,_old,onCleanup)=>{
  if(!glyph.value||!props.working||reduce.value)return;
  const playback=animate(glyph.value,{opacity:[.45,1,.45]},{duration:1.6,repeat:Infinity,ease:'easeInOut'});
  onCleanup(()=>playback.stop());
},{flush:'post'});
onBeforeUnmount(stopClock);
</script>
<template>
  <div class="thought-line" :class="{working,failed}" :style="{fontSize:`${fontSize}px`}">
    <component :is="collapsible&&steps.length?'button':'div'" class="thought-head" :type="collapsible&&steps.length?'button':undefined" :aria-expanded="collapsible&&steps.length?open:undefined" @click="collapsible&&(open=!open)">
      <span ref="glyph" class="thought-glyph" aria-hidden="true"><Sparkles v-if="working" :size="15"/><X v-else-if="failed" :size="15"/><Check v-else :size="15"/></span>
      <span class="thought-label" :class="{shimmer:working&&shimmer&&!reduce}">{{ working?label:doneLabel }}</span>
      <span v-if="showTimer" class="thought-timer" aria-hidden="true">{{ elapsed }}</span>
      <ChevronDown v-if="collapsible&&steps.length" :size="13" class="thought-chevron" :class="{open}" aria-hidden="true"/>
    </component>
    <span class="thought-announcement" role="status">{{ working?label:doneLabel }}</span>
    <div v-if="steps.length" class="thought-trace" :class="{open}" :aria-hidden="!open"><ol><li v-for="(step,index) in steps" :key="`${index}-${step}`" :class="{current:working&&index===steps.length-1,failed:failed&&index===steps.length-1}"><X v-if="failed&&index===steps.length-1" :size="12" aria-hidden="true"/><i v-else-if="working&&index===steps.length-1" aria-hidden="true"/><Check v-else :size="12" aria-hidden="true"/><span>{{ step }}</span></li></ol></div>
  </div>
</template>
<style scoped>
.thought-line{color:var(--muted);line-height:1.5}.thought-head{display:flex;align-items:center;gap:7px;border:0;background:none;color:inherit;padding:0;font:inherit;text-align:left;max-width:100%}button.thought-head{cursor:pointer}.thought-head:focus-visible{outline:2px solid var(--accent);outline-offset:4px}.thought-glyph{display:flex;color:#c4a8ed}.thought-label{font-weight:500}.thought-label.shimmer{background:linear-gradient(100deg,#a6abb480 30%,#eee3ff 50%,#a6abb480 70%);background-size:250% 100%;background-clip:text;-webkit-text-fill-color:transparent;animation:thought-shimmer 1.8s linear infinite}.thought-timer{font-size:.85em;opacity:.65;font-variant-numeric:tabular-nums}.thought-chevron{opacity:.55;transition:transform .2s}.thought-chevron.open{transform:rotate(180deg)}.thought-trace{display:grid;grid-template-rows:0fr;transition:grid-template-rows .25s ease}.thought-trace.open{grid-template-rows:1fr}.thought-trace ol{overflow:hidden;min-height:0;list-style:none;padding:0 0 0 22px;margin:0}.thought-trace li{display:flex;align-items:center;gap:7px;font-size:.92em;padding-top:6px;opacity:.7}.thought-trace .current{opacity:1}.thought-trace i{width:5px;height:5px;border-radius:50%;background:currentColor;margin:0 3px;animation:thought-pulse 1.6s ease-in-out infinite}.thought-line.failed,.thought-trace .failed{color:#ffb2be}.thought-announcement{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}@keyframes thought-shimmer{from{background-position:125% 0}to{background-position:-125% 0}}@keyframes thought-pulse{50%{opacity:.4}}@media(prefers-reduced-motion:reduce){.thought-line *{animation:none!important;transition:none!important}}
</style>
