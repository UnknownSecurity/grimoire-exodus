<script setup lang="ts">
import { onMounted,onBeforeUnmount,ref,computed } from 'vue';
import { Flag,ArrowLeft,RefreshCw,Eye,Check,ChevronLeft,ChevronRight } from '@lucide/vue';
import { repositoryRequest,type RepositoryItem,type RepositoryReport,type ReportPage } from '../repositoryClient';
import BotSubmissionPreview from './BotSubmissionPreview.vue';
const props=defineProps<{target:RepositoryItem|null;disabled:boolean}>();
const emit=defineEmits<{close:[];submitted:[message:string];busy:[value:boolean];sessionExpired:[]}>();
const loading=ref(false),busy=computed(()=>loading.value||props.disabled),notice=ref(''),failed=ref(false);
const reason=ref('broken'),details=ref(''),status=ref('open'),reasonFilter=ref(''),query=ref('');
const reports=ref<RepositoryReport[]>([]),selected=ref<RepositoryReport|null>(null),note=ref(''),preview=ref('');
const cursors=ref<(string|null)[]>([null]),nextCursor=ref<string|null>(null),life=new AbortController();
const labels={broken:'Broken or outdated',unsafe:'Unsafe behavior',other:'Other issue'};
const date=(value:string)=>new Date(value).toLocaleString();
async function request<T>(action:string,params:Record<string,unknown>={}){
  const result=await repositoryRequest<T>(action,params,life.signal);
  if(!result.success){if(result.code==='SIGNED_OUT')emit('sessionExpired');throw new Error(result.message??'Report request failed.');}
  return result.data;
}
async function perform(work:()=>Promise<void>){
  if(busy.value)return;loading.value=true;emit('busy',true);notice.value='';failed.value=false;
  try{await work();}catch(error){if(!life.signal.aborted){failed.value=true;notice.value=error instanceof Error?error.message:'Report request failed.';}}
  finally{loading.value=false;emit('busy',false);}
}
async function fetchReports(){
  const data=await request<ReportPage>('report.queue',{status:status.value,reason:reasonFilter.value,query:query.value.trim(),cursor:cursors.value[cursors.value.length-1]??undefined,limit:24});
  reports.value=data?.reports??[];nextCursor.value=data?.nextCursor??null;
}
function search(){cursors.value=[null];void perform(fetchReports);}
function submit(){if(!props.target||details.value.trim().length<10)return;void perform(async()=>{
  await request('bot.report',{id:props.target!.bot_id,submissionId:props.target!.id,reason:reason.value,details:details.value.trim()});
  emit('submitted','Report sent to the moderators. Thank you for describing the issue.');
});}
function inspect(report:RepositoryReport){selected.value=report;note.value='';preview.value='';notice.value='';}
function inspectFile(){if(!selected.value?.submission_id)return;void perform(async()=>{
  const data=await request<{content:string}>('submission.preview',{id:selected.value!.submission_id});preview.value=data?.content??'';
});}
function resolve(outcome:'resolved'|'dismissed'){if(!selected.value||note.value.trim().length<3)return;void perform(async()=>{
  await request('report.resolve',{id:selected.value!.id,status:outcome,note:note.value.trim()});
  selected.value=null;preview.value='';await fetchReports();notice.value=outcome==='resolved'?'Report resolved.':'Report dismissed.';
});}
function paginate(direction:number){void perform(async()=>{
  const previous=[...cursors.value];if(direction>0&&nextCursor.value)cursors.value.push(nextCursor.value);else if(direction<0&&cursors.value.length>1)cursors.value.pop();else return;
  try{await fetchReports();}catch(error){cursors.value=previous;throw error;}
});}
onMounted(()=>{if(!props.target)void perform(fetchReports);});
onBeforeUnmount(()=>{life.abort();preview.value='';emit('busy',false);});
</script>

<template>
  <section class="report-workflow" :aria-label="target?'Report a bot':'Bot reports'" :aria-busy="busy">
    <header><div><h2><Flag :size="17"/>{{ target?'Report a bot':'Bot reports' }}</h2><p>{{ target?'Describe a problem with this published version.':'Review community reports, inspect the reported version and record an outcome.' }}</p></div><button :disabled="busy" @click="emit('close')"><ArrowLeft :size="14"/>Back</button></header>
    <p v-if="notice" class="feedback" :class="{error:failed}" :role="failed?'alert':'status'">{{ notice }}</p>
    <form v-if="target" aria-label="Submit bot report" @submit.prevent="submit">
      <div class="identity"><strong>{{ target.title }}</strong><span>Version {{ target.version }} · By {{ target.author_name }}</span></div>
      <fieldset :disabled="busy"><label>Report reason<select v-model="reason" aria-label="Report reason"><option v-for="(label,value) in labels" :key="value" :value="value">{{ label }}</option></select></label>
        <label>Report details<textarea v-model="details" rows="5" required minlength="10" maxlength="2000" placeholder="What happened? Include steps to reproduce or describe the unsafe behavior."/></label>
        <p class="hint">Include useful details, and leave out passwords and private account information. A report does not automatically remove the bot.</p>
        <div class="actions"><button type="button" :disabled="busy" @click="emit('close')">Cancel</button><button class="primary" :disabled="busy||details.trim().length<10" type="submit"><Flag :size="14"/>{{ busy?'Sending report…':'Send report' }}</button></div>
      </fieldset>
    </form>
    <section v-else-if="selected" aria-label="Report review">
      <div class="identity"><strong>{{ selected.title }}</strong><span>Reported version {{ selected.version }} · By {{ selected.author_name }}</span></div>
      <div class="metadata"><span>{{ labels[selected.reason] }}</span><span>{{ selected.status }}</span><span>Reported by {{ selected.reporter_name }} · {{ date(selected.created_at) }}</span></div>
      <p class="details">{{ selected.details }}</p>
      <button v-if="selected.content_available" :disabled="busy" @click="inspectFile"><Eye :size="14"/>Inspect reported GBot</button><p v-else class="hint">The reported file is no longer available. The report details are retained.</p>
      <BotSubmissionPreview v-if="preview" :content="preview"/>
      <form v-if="selected.status==='open'" class="resolution" @submit.prevent="resolve('resolved')"><label>Resolution note<textarea v-model="note" rows="3" required minlength="3" maxlength="1000" placeholder="Record your findings and any action taken." :disabled="busy"/></label><p class="hint">Resolving a report records the outcome. It does not withdraw or delete the bot.</p><div class="actions"><button :disabled="busy" type="button" @click="selected=null;preview=''">Back to reports</button><button :disabled="busy||note.trim().length<3" type="button" @click="resolve('dismissed')">Dismiss report</button><button class="primary" :disabled="busy||note.trim().length<3" type="submit"><Check :size="14"/>Resolve report</button></div></form>
      <div v-else class="resolution"><h3>Resolution</h3><p class="details">{{ selected.resolution_note }}</p><p class="hint">{{ selected.resolver_name??'Moderator' }} · {{ selected.resolved_at?date(selected.resolved_at):'' }}</p><button :disabled="busy" @click="selected=null;preview=''">Back to reports</button></div>
    </section>
    <template v-else>
      <form class="filters" role="search" @submit.prevent="search"><label class="search">Search reports<input v-model="query" maxlength="100" placeholder="Bot title, author or report details" :disabled="busy"/></label><button type="submit" :disabled="busy">Search</button><label>Status<select v-model="status" aria-label="Report status" :disabled="busy" @change="search"><option value="open">Open</option><option value="resolved">Resolved</option><option value="dismissed">Dismissed</option><option value="">All statuses</option></select></label><label>Reason<select v-model="reasonFilter" aria-label="Filter reports by reason" :disabled="busy" @change="search"><option value="">All reasons</option><option v-for="(label,value) in labels" :key="value" :value="value">{{ label }}</option></select></label><button type="button" :disabled="busy" @click="perform(fetchReports)"><RefreshCw :size="14"/>Refresh reports</button></form>
      <p v-if="loading&&!reports.length" class="empty" role="status">Loading reports…</p><p v-else-if="!reports.length" class="empty">No reports match these filters.</p>
      <article v-for="report in reports" :key="report.id" class="report-card"><div><h3>{{ report.title }} <small>v{{ report.version }}</small></h3><span class="status">{{ report.status }}</span></div><p class="metadata">{{ labels[report.reason] }} · By {{ report.author_name }} · {{ date(report.created_at) }}</p><p class="summary">{{ report.details }}</p><div class="actions"><button :disabled="busy" @click="inspect(report)"><Eye :size="14"/>{{ report.status==='open'?'Review report':'View report' }}</button></div></article>
      <footer aria-label="Report pagination"><span>Page {{ cursors.length }} · {{ reports.length }} shown</span><div><button :disabled="busy||cursors.length===1" @click="paginate(-1)"><ChevronLeft :size="14"/>Previous reports</button><button :disabled="busy||!nextCursor" @click="paginate(1)">Next reports<ChevronRight :size="14"/></button></div></footer>
    </template>
  </section>
</template>

<style scoped>
.report-workflow{max-width:900px;margin:0 auto;font-size:12px}header,header h2,.actions,footer,footer>div,.report-card>div{display:flex;align-items:center;gap:9px}header,.report-card>div,footer{justify-content:space-between}header{align-items:flex-start;margin-bottom:17px}h2{font-size:16px;margin:0}h3{font-size:13px;margin:0}header p,.hint,.metadata{font-size:11px;color:var(--muted);line-height:1.6}header p{margin:6px 0 0}button{display:inline-flex;align-items:center;justify-content:center;gap:6px;padding:7px 10px;border:1px solid #45404e;border-radius:6px;background:#222129;color:var(--text);font:inherit;font-size:11px;cursor:pointer;white-space:nowrap}button:hover:not(:disabled){background:#302a39;border-color:#79618f}button:focus-visible,input:focus-visible,select:focus-visible,textarea:focus-visible{outline:2px solid var(--accent);outline-offset:2px}button:disabled{opacity:.45;cursor:not-allowed}.primary{background:#715096;border-color:#9270b8;color:white}label{display:grid;gap:6px;font-size:11px;color:var(--text)}input,select,textarea{box-sizing:border-box;width:100%;min-width:0;padding:8px 10px;border:1px solid #45404e;border-radius:5px;background:#19191e;color:var(--text);font:inherit}textarea{resize:vertical}fieldset{margin:0;padding:0;border:0;display:grid;gap:14px}.identity{display:grid;gap:6px;padding:13px;margin-bottom:15px;border:1px solid var(--border);background:var(--surface-2);border-radius:7px}.identity span{font-size:11px;color:var(--muted)}.actions{justify-content:flex-end;flex-wrap:wrap;margin-top:12px}.details{white-space:pre-wrap;overflow-wrap:anywhere;line-height:1.7}.metadata{display:flex;flex-wrap:wrap;gap:6px 14px}.resolution{border-top:1px solid var(--border);margin-top:20px;padding-top:16px}.feedback{padding:10px;border:1px solid var(--border);border-radius:6px;color:#dfc7f7}.feedback.error{color:#ffb2be}.filters{display:flex;align-items:flex-end;flex-wrap:wrap;gap:10px;margin-bottom:16px}.filters .search{flex:1;min-width:200px}.report-card{padding:14px;margin:10px 0;border:1px solid var(--border);background:var(--surface-2);border-radius:8px}.report-card h3{overflow-wrap:anywhere}.report-card small,.status{font-size:10px;color:var(--muted)}.status{text-transform:capitalize}.summary{font-size:11px;line-height:1.65;white-space:pre-wrap;overflow-wrap:anywhere;display:-webkit-box;-webkit-line-clamp:3;-webkit-box-orient:vertical;overflow:hidden}.empty{padding:40px 10px;text-align:center;color:var(--muted)}footer{flex-wrap:wrap;margin-top:15px;padding-top:12px;border-top:1px solid var(--border);font-size:11px;color:var(--muted)}
</style>
