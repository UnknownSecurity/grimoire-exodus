<script setup lang="ts">
import { Archive, Upload, Search, Download, RefreshCw, X, ArrowLeft, ShieldCheck, ChevronLeft, ChevronRight, Swords, Sprout, ScrollText, Flag, Gem, Wrench, Bot, Eye, ListTree, FlaskConical, Send, Pencil, LogOut, Rocket, ThumbsUp, UserRound, Trash2 } from '@lucide/vue';
import { computed, onMounted, onBeforeUnmount, ref } from 'vue';
import { motion, useReducedMotion } from 'motion-v';
import { repositoryRequest, type RepositoryItem, type RepositoryPage, type ContributorProfile, type UpvoteResult } from '../repositoryClient';
import type { RepositoryAccountState } from '../repositoryAccount';
import ThoughtLine from './vue-bits/ThoughtLine.vue';
import StatusMark from './vue-bits/StatusMark.vue';
import BotSubmissionPreview from './BotSubmissionPreview.vue';
import BotContributorProfile from './BotContributorProfile.vue';
import BotRepositoryReports from './BotRepositoryReports.vue';
const props=defineProps<{account:RepositoryAccountState;signingOut:boolean;accountNotice:string}>();
const emit=defineEmits<{logout:[];sessionExpired:[]}>();
type View='catalog'|'mine'|'reviews';
const view=ref<View>('catalog'),cursors=ref<(string|null)[]>([null]),nextCursor=ref<string|null>(null);
const query=ref(''),category=ref(''),stateFilter=ref(''),sort=ref('newest'),pageSize=ref(24);
const items=ref<RepositoryItem[]>([]),loading=ref(false),notice=ref(''),failed=ref(false);
const categories=['farming','quests','combat','reputation','resources','utility','other'];
const states=['draft','pending','published','approved','rejected','withdrawn'];
const moderator=computed(()=>['moderator','administrator'].includes(props.account.role));
const selfPublisher=computed(()=>props.account.role==='administrator'&&props.account.canSelfPublish===true);
const reportBusy=ref(false),reportsOpen=ref(false),reportTarget=ref<RepositoryItem|null>(null);
const busy=computed(()=>loading.value||props.signingOut||reportBusy.value),reduce=useReducedMotion();
const life=new AbortController();
const editor=ref(false),editingId=ref(''),botId=ref(''),title=ref(''),description=ref(''),formCategory=ref('farming'),rights=ref(false),fileName=ref(''),fileCommands=ref(0);
const selected=ref<RepositoryItem|null>(null),preview=ref(''),previewHash=ref(''),reviewNote=ref('');
const contributor=ref<ContributorProfile|null>(null);
const validation=ref<{working:boolean;failed:boolean;label:string;done:string;steps:string[]}|null>(null);
const formValid=computed(()=>title.value.trim().length>=3&&description.value.trim().length>=10&&(editingId.value||fileName.value&&rights.value));
const label=(value:string)=>value.charAt(0).toUpperCase()+value.slice(1);
const categoryIcon=(value:string)=>({farming:Sprout,quests:ScrollText,combat:Swords,reputation:Flag,resources:Gem,utility:Wrench}[value]??Bot);
const heading=computed(()=>view.value==='catalog'?'Discover community bots':view.value==='mine'?'Your submissions':'Moderator review queue');
const subtitle=computed(()=>view.value==='catalog'?'Find a bot for your next adventure. Browse approved community releases by category.':view.value==='mine'?'Drafts and withdrawn submissions are automatically deleted after seven days.':'Inspect the command sequence and leave clear feedback before approving a release.');
function deletionDate(value:string){const date=new Date(value);return Number.isNaN(date.getTime())?'after seven days':new Intl.DateTimeFormat(undefined,{dateStyle:'medium',timeStyle:'short'}).format(date);}
function status(item:RepositoryItem){return item.published||view.value==='catalog'?'Published':item.status==='pending'?'Pending review':item.status==='approved'?'Older release':label(item.status);}
async function request<T>(action:string,parameters:Record<string,unknown>={}){
  const result=await repositoryRequest<T>(action,parameters,life.signal);
  if(life.signal.aborted)throw new Error('Request cancelled.');
  if(!result.success){if(result.code==='SIGNED_OUT')emit('sessionExpired');throw new Error(result.message??'Repository request failed.');}
  return result;
}
async function perform(work:()=>Promise<void>){
  if(busy.value)return;
  loading.value=true;notice.value='';failed.value=false;
  try{await work();}catch(error){if(!life.signal.aborted){failed.value=true;notice.value=error instanceof Error?error.message:'Repository request failed.';if(validation.value?.working){validation.value.working=false;validation.value.failed=true;validation.value.done='GBot checks did not complete';}}}
  finally{if(!life.signal.aborted)loading.value=false;}
}
async function fetchItems(){
  const result=await request<RepositoryPage>(view.value==='catalog'?'catalog':view.value==='mine'?'mine':'review.queue',{cursor:cursors.value[cursors.value.length-1]??undefined,query:query.value.trim(),category:category.value,status:view.value==='mine'?stateFilter.value:'',sort:sort.value,limit:pageSize.value});
  items.value=result.data?.bots??result.data?.submissions??[];nextCursor.value=result.data?.nextCursor??null;
}
function navigate(next:View){if(busy.value)return;reportsOpen.value=false;reportTarget.value=null;view.value=next;cursors.value=[null];editor.value=false;selected.value=null;contributor.value=null;validation.value=null;stateFilter.value='';sort.value=next==='reviews'?'oldest':'newest';void perform(fetchItems);}
function search(){if(busy.value)return;cursors.value=[null];void perform(fetchItems);}
function resetFilters(){query.value='';category.value='';stateFilter.value='';sort.value=view.value==='reviews'?'oldest':'newest';search();}
function edit(item?:RepositoryItem,revision=false){
  if(busy.value)return;
  reportsOpen.value=false;reportTarget.value=null;selected.value=null;contributor.value=null;editingId.value=item&&!revision?item.id:'';botId.value=revision?item!.bot_id:'';
  title.value=item?.title??'';description.value=item?.description??'';formCategory.value=item?.category??'farming';
  rights.value=false;fileName.value='';fileCommands.value=0;editor.value=true;notice.value='';failed.value=false;validation.value=null;
}
function beginChecks(step:string){validation.value={working:true,failed:false,label:'Checking GBot…',done:'GBot checks passed',steps:[step]};}
function finishChecks(done:string){if(validation.value){validation.value.working=false;validation.value.done=done;}}
function chooseFile(){void perform(async()=>{
  const previous=fileName.value;fileName.value='';beginChecks('Read the file, validate supported commands and test serialization');
  const result=await request('file.choose');
  if(result.cancelled){fileName.value=previous;validation.value=null;return;}
  fileName.value=result.name??'';fileCommands.value=result.commands??0;
  validation.value!.steps=['File read successfully','Supported commands loaded safely','Serialization round trip passed'];finishChecks('GBot checks passed');
});}
function save(){if(!formValid.value)return;void perform(async()=>{
  if(!editingId.value)beginChecks('Validate the selected GBot and save a private draft');
  await request(editingId.value?'submission.edit':'submission.create',{id:editingId.value||undefined,botId:botId.value||undefined,title:title.value.trim(),description:description.value.trim(),category:formCategory.value,rightsConfirmed:rights.value});
  finishChecks('Private draft saved');editor.value=false;view.value='mine';cursors.value=[null];stateFilter.value='';await fetchItems();notice.value='Draft saved. Submit it for moderator review when ready.';
});}
function submit(item:RepositoryItem,publish=false){void perform(async()=>{
  beginChecks('Load the saved GBot and test serialization');
  const result=await request<{valid:boolean;commands:number;checks:string[]}>('submission.validate',{id:item.id});
  if(result.data?.valid!==true)throw new Error('The GBot did not pass validation.');
  validation.value!.steps=[...(result.data.checks??[]),publish?'Publish the validated release':'Send the validated version to the review queue'];
  validation.value!.label=publish?'Publishing GBot…':'Submitting GBot…';
  await request(publish?'submission.publish':'submission.submit',{id:item.id});
  finishChecks(publish?'GBot validated and published':'GBot validated and submitted');await fetchItems();notice.value=publish?'Published. Your bot is now available in Discover.':'Submitted for review. It stays private until approved.';
});}
function withdraw(item:RepositoryItem){
  if(!window.confirm(item.published?'Withdraw this published version? It will be unlisted and its Contribution Points removed. The withdrawn file will be deleted after seven days.':'Withdraw this submission? It will no longer be reviewed or published, and will be deleted after seven days.'))return;
  void perform(async()=>{await request('submission.withdraw',{id:item.id});await fetchItems();notice.value='Submission withdrawn. It will be automatically deleted after seven days.';});
}
function deleteSubmission(item:RepositoryItem){
  if(!window.confirm('Permanently delete this '+item.status+' submission (version '+item.version+') and its uploaded file? This cannot be undone. Other versions will be kept.'))return;
  void perform(async()=>{
    const result=await request<{deleted:boolean;storagePending:boolean}>('submission.delete',{id:item.id});
    await fetchItems();
    notice.value=result.data?.storagePending?'Submission deleted. File cleanup is queued and will retry automatically.':'Submission and uploaded file deleted.';
  });
}
function inspect(item:RepositoryItem){void perform(async()=>{
  const result=await request<{content:string;sha256:string}>('submission.preview',{id:item.id});
  selected.value=item;preview.value=result.data?.content??'';previewHash.value=result.data?.sha256??'';reviewNote.value='';validation.value=null;
});}
function review(decision:'approve'|'reject'){if(!selected.value||reviewNote.value.trim().length<3)return;void perform(async()=>{
  await request('review.decide',{id:selected.value!.id,decision,note:reviewNote.value.trim(),sha256:previewHash.value});
  selected.value=null;await fetchItems();notice.value=decision==='approve'?'Approved and published.':'Rejected. The author can see your review note.';
});}
function download(item:RepositoryItem){void perform(async()=>{const result=await request('bot.download',{id:item.bot_id,title:item.title});if(result.saved)notice.value='Saved to your local Bot folder. Open Quick Load and review it before running.';});}
function showProfile(id?:string){void perform(async()=>{
  const result=await request<ContributorProfile>('contributor.profile',{id});
  if(!result.data)throw new Error('Contributor profile is unavailable.');
  reportsOpen.value=false;reportTarget.value=null;contributor.value=result.data;editor.value=false;selected.value=null;validation.value=null;
});}
function vote(item:RepositoryItem){
  if(item.own||view.value!=='catalog')return;
  void perform(async()=>{
    const result=await request<UpvoteResult>(item.upvoted?'bot.unvote':'bot.upvote',{id:item.bot_id});
    if(!result.data)throw new Error('The upvote could not be updated.');
    const updated=result.data;
    items.value=items.value.map(row=>({...row,
      ...(row.bot_id===item.bot_id?{vote_count:updated.voteCount,upvoted:updated.upvoted}:{}),
      ...(row.contributor_id===updated.contributorId?{contributor_points:updated.contributorPoints}:{})}));
    notice.value=updated.upvoted?'Upvote added. Click Upvoted to remove it.':'Upvote removed.';
  });
}
function reportBot(item:RepositoryItem){if(busy.value)return;reportTarget.value=item;reportsOpen.value=false;notice.value='';validation.value=null;}
function openReports(){if(busy.value)return;reportsOpen.value=true;reportTarget.value=null;contributor.value=null;selected.value=null;editor.value=false;notice.value='';validation.value=null;}
function reportSubmitted(message:string){reportTarget.value=null;notice.value=message;failed.value=false;}
function paginate(change:number){
  if(busy.value||change<0&&cursors.value.length===1||change>0&&!nextCursor.value)return;
  void perform(async()=>{const previous=[...cursors.value];if(change>0)cursors.value.push(nextCursor.value);else cursors.value.pop();try{await fetchItems();}catch(error){cursors.value=previous;throw error;}});
}
onMounted(()=>{void perform(fetchItems);});
onBeforeUnmount(()=>{life.abort();preview.value='';});
</script>

<template>
  <section class="repository-workspace" aria-label="Bot Repository" :aria-busy="busy">
    <header class="repository-bar"><div><Archive :size="21"/><h1>Bot Repository</h1></div><div class="repository-account"><button class="repo-profile-link" :disabled="busy" aria-label="Your contributor profile" @click="showProfile()"><UserRound :size="13"/>{{ account.displayName }}</button><small>{{ label(account.role) }}</small><button type="button" :disabled="busy" @click="emit('logout')"><LogOut :size="13"/>{{ signingOut?'Signing out…':'Sign out' }}</button></div></header>
    <div class="repository-nav"><nav aria-label="Repository views"><button :aria-current="!reportsOpen&&view==='catalog'?'page':undefined" :disabled="busy" @click="navigate('catalog')"><Search :size="14"/>Discover</button><button :aria-current="!reportsOpen&&view==='mine'?'page':undefined" :disabled="busy" @click="navigate('mine')"><ListTree :size="14"/>My submissions</button><button v-if="moderator" :aria-current="!reportsOpen&&view==='reviews'?'page':undefined" :disabled="busy" @click="navigate('reviews')"><ShieldCheck :size="14"/>Review queue</button><button v-if="moderator" :aria-current="reportsOpen?'page':undefined" :disabled="busy" @click="openReports"><Flag :size="14"/>Reports</button></nav><button class="repo-primary" :disabled="busy" @click="edit()"><Upload :size="14"/>Upload GBot</button></div>
    <p v-if="notice||accountNotice" class="repo-notice" :class="{error:failed}" :role="failed?'alert':'status'">{{ notice||accountNotice }}</p>
    <div v-if="validation" class="repository-checks"><ThoughtLine :working="validation.working" :failed="validation.failed" :label="validation.label" :done-label="validation.done" :steps="validation.steps" :font-size="11" :show-timer="true"/></div>
    <div class="repository-body">
      <BotRepositoryReports v-if="reportTarget||reportsOpen" :key="reportTarget?.id??'reports'" :target="reportTarget" :disabled="signingOut" @busy="reportBusy=$event" @close="reportTarget=null;reportsOpen=false" @submitted="reportSubmitted" @session-expired="emit('sessionExpired')"/>
      <BotContributorProfile v-else-if="contributor" :profile="contributor" :busy="busy" @back="contributor=null"/>
      <motion.form v-else-if="editor" key="editor" :initial="reduce?false:{opacity:0,y:5}" :animate="{opacity:1,y:0}" :transition="{duration:reduce?0:.16}" class="repository-editor" aria-label="GBot submission" @submit.prevent="save">
        <header><div><h2>{{ editingId?'Edit draft':botId?'Upload a new version':'Upload a GBot' }}</h2><p>Private until approved. Drafts auto-delete seven days after creation.</p></div><button type="button" :disabled="busy" @click="editor=false"><X :size="14"/>Cancel</button></header>
        <fieldset :disabled="busy"><div class="repo-fields">
          <label class="wide">Title<input v-model="title" required minlength="3" maxlength="120" placeholder="Give your bot a clear name"/></label>
          <label class="wide">Description<textarea v-model="description" required minlength="10" maxlength="2000" rows="3" placeholder="What does it do? Include requirements and setup instructions."/></label>
          <label>Category<select v-model="formCategory"><option v-for="value in categories" :key="value" :value="value">{{ label(value) }}</option></select></label>
          <div v-if="!editingId" class="repo-file"><button type="button" @click="chooseFile"><Upload :size="14"/>Choose .gbot file</button><span v-if="fileName" class="repo-chosen"><StatusMark status="done" :size="16"/>{{ fileName }}<small>{{ fileCommands }} commands</small></span><span v-else>Self-contained GBot · up to 512 KiB</span></div>
          <label v-if="!editingId" class="wide repo-rights"><input v-model="rights" type="checkbox" required/>I created this bot or have permission to share it with the community. It contains no credentials or private account information.</label>
        </div><div class="editor-footer"><p><FlaskConical :size="14"/>Checks cover loading and serialization. The bot is never executed.</p><button class="repo-primary" type="submit" :disabled="!formValid||busy">{{ busy?'Checking and saving…':'Save draft' }}</button></div></fieldset>
      </motion.form>
      <motion.section v-else-if="selected" key="preview" :initial="reduce?false:{opacity:0,y:5}" :animate="{opacity:1,y:0}" :transition="{duration:reduce?0:.16}" class="repository-preview" aria-label="GBot preview">
        <header><div class="preview-identity"><span class="bot-thumbnail" :data-category="selected.category"><component :is="categoryIcon(selected.category)" :size="26"/></span><div><h2>{{ selected.title }}</h2><p>Version {{ selected.version }} · {{ label(selected.category) }} · By {{ selected.author_name }}</p></div></div><button :disabled="busy" @click="selected=null"><ArrowLeft :size="14"/>Back</button></header>
        <p class="preview-description">{{ selected.description }}</p>
        <p v-for="warning in selected.warnings" :key="warning" class="repo-warning">{{ warning }}</p>
        <BotSubmissionPreview :content="preview"/>
        <section v-if="view==='reviews'" class="review-decision"><h3>Review decision</h3><p v-if="selected.own" class="repo-warning">{{ selfPublisher?'You can publish your own bot directly from My submissions.':'Another moderator must review your own submission.' }}</p><label>Review note<textarea v-model="reviewNote" rows="3" minlength="3" maxlength="1000" placeholder="Explain your approval or the changes required."/></label><div class="review-actions"><button class="repo-primary" :disabled="busy||selected.own||reviewNote.trim().length<3" @click="review('approve')"><ShieldCheck :size="14"/>Approve and publish</button><button :disabled="busy||selected.own||reviewNote.trim().length<3" @click="review('reject')">Reject submission</button></div></section>
      </motion.section>
      <template v-else>
        <div class="repo-list-heading"><div><h2>{{ heading }}</h2><p>{{ subtitle }}</p></div><button type="button" :disabled="busy" @click="perform(fetchItems)"><RefreshCw :size="14"/>Refresh</button></div>
        <form class="repository-search" role="search" @submit.prevent="search">
          <div class="repo-query"><Search :size="15" aria-hidden="true"/><label class="sr-only" for="repository-search">Search bots</label><input id="repository-search" v-model="query" maxlength="100" placeholder="Search bots, descriptions or authors" :disabled="busy"/></div><button :disabled="busy" type="submit">Search</button>
          <div class="repo-filters"><label>Category<select v-model="category" aria-label="Filter by category" :disabled="busy" @change="search"><option value="">All categories</option><option v-for="value in categories" :key="value" :value="value">{{ label(value) }}</option></select></label><label v-if="view==='mine'">Status<select v-model="stateFilter" aria-label="Filter by status" :disabled="busy" @change="search"><option value="">All statuses</option><option v-for="value in states" :key="value" :value="value">{{ value==='pending'?'Pending review':label(value) }}</option></select></label><label>Sort<select v-model="sort" aria-label="Sort bots" :disabled="busy" @change="search"><option value="newest">Newest first</option><option value="oldest">Oldest first</option></select></label><label>Per page<select v-model.number="pageSize" aria-label="Bots per page" :disabled="busy" @change="search"><option :value="12">12 bots</option><option :value="24">24 bots</option><option :value="48">48 bots</option></select></label><button v-if="query||category||stateFilter" type="button" :disabled="busy" @click="resetFilters"><X :size="12"/>Clear</button></div>
        </form>
        <p v-if="loading&&!items.length" class="repo-empty" role="status"><RefreshCw :size="22"/>Loading repository…</p>
        <div v-else-if="!items.length" class="repo-empty"><span class="empty-art"><Bot :size="38"/></span><h3>{{ view==='catalog'?'No published bots found':view==='mine'?'No matching submissions':'The review queue is clear' }}</h3><p>{{ query||category||stateFilter?'Try another search or clear your filters.':view==='catalog'?'Be part of the first wave. Upload a bot and submit it for moderator review.':view==='mine'?'Upload a GBot to create your first private draft.':'New submissions will appear here when authors send them for review.' }}</p><button v-if="view!=='reviews'" :disabled="busy" @click="edit()"><Upload :size="14"/>Upload your first GBot</button></div>
        <div v-else class="repo-list"><motion.article v-for="item in items" :key="item.id" :initial="reduce?false:{opacity:0,y:4}" :animate="{opacity:1,y:0}" :transition="{duration:reduce?0:.16}" class="repo-item"><span class="bot-thumbnail" :data-category="item.category" aria-hidden="true"><component :is="categoryIcon(item.category)" :size="27"/></span><div class="repo-item-main"><div class="repo-item-title"><h3>{{ item.title }}</h3><span class="repo-badge" :class="item.status">{{ status(item) }}</span></div><p>{{ item.description }}</p><div class="repo-meta"><span>{{ label(item.category) }}</span><span v-if="item.expires_at" class="repo-expiry">Auto-deletes {{ deletionDate(item.expires_at) }}</span><span>v{{ item.version }}</span><span><ListTree :size="11"/>{{ item.command_count }} commands</span><span v-if="view!=='catalog'" class="vote-total"><ThumbsUp :size="11"/>{{ item.vote_count??0 }} upvotes</span><button v-if="item.contributor_id" class="repo-author-link" :disabled="busy" :aria-label="'View contributor profile for '+item.author_name" @click="showProfile(item.contributor_id)">{{ item.author_name }} · {{ item.contributor_points??0 }} points</button><span v-else-if="view!=='mine'">By {{ item.author_name }}</span></div><p v-if="item.review_note&&view==='mine'" class="repo-review-note">Review: {{ item.review_note }}</p><div class="repo-item-actions"><button v-if="view==='catalog'" class="repo-upvote" :class="{voted:item.upvoted}" :aria-pressed="Boolean(item.upvoted)" :aria-label="(item.upvoted?'Remove upvote from ':'Upvote ')+item.title" :title="item.own?'You cannot upvote your own bot.':item.upvoted?'Remove your upvote':'Upvote this bot'" :disabled="busy||item.own" @click="vote(item)"><ThumbsUp :size="14"/>{{ item.upvoted?'Upvoted':'Upvote' }}<strong>{{ item.vote_count??0 }}</strong></button><button v-if="view==='catalog'" :disabled="busy" @click="download(item)"><Download :size="14"/>Download</button><button v-if="view==='catalog'" :disabled="busy" :aria-label="'Report '+item.title" @click="reportBot(item)"><Flag :size="14"/>Report</button><template v-else><button :disabled="busy" @click="inspect(item)"><Eye :size="14"/>{{ view==='reviews'?'Inspect & review':'Preview' }}</button><template v-if="view==='mine'"><button v-if="item.status==='draft'" :disabled="busy" @click="edit(item)"><Pencil :size="13"/>Edit</button><button v-if="item.status==='draft'&&!selfPublisher" class="repo-primary" :disabled="busy" @click="submit(item)"><Send :size="13"/>Submit for review</button><button v-if="selfPublisher&&['draft','pending'].includes(item.status)" class="repo-primary" :disabled="busy" @click="submit(item,true)"><Rocket :size="13"/>Publish bot</button><button v-if="!['draft','pending'].includes(item.status)" :disabled="busy" @click="edit(item,true)"><Upload :size="13"/>New version</button><button v-if="item.status!=='withdrawn'" class="repo-withdraw" :disabled="busy" @click="withdraw(item)">Withdraw</button><button v-if="['draft','withdrawn'].includes(item.status)" class="repo-delete" :disabled="busy" @click="deleteSubmission(item)"><Trash2 :size="13"/>Delete</button></template></template></div></div></motion.article></div>
      </template>
    </div>
    <footer v-if="!editor&&!selected&&!contributor&&!reportTarget&&!reportsOpen" class="repo-pagination" aria-label="Repository pagination"><span>Page {{ cursors.length }}<small> · {{ items.length }} shown · {{ pageSize }} per page</small></span><div><button :disabled="busy||cursors.length===1" @click="paginate(-1)"><ChevronLeft :size="14"/>Previous page</button><button :disabled="busy||!nextCursor" @click="paginate(1)">Next page<ChevronRight :size="14"/></button></div></footer>
  </section>
</template>

<style scoped>
.repository-workspace{height:100%;display:flex;flex-direction:column;min-height:0;border:1px solid var(--border);border-radius:10px;background:var(--surface-1);color:var(--text);overflow:hidden;font-size:12px}.repository-bar,.repository-bar>div,.repository-account,.repository-nav,.repository-nav nav,.repo-list-heading,.repo-item-title,.repository-editor header,.repository-preview header,.review-actions,.repo-pagination,.repo-pagination>div,.preview-identity,.editor-footer,.repo-chosen{display:flex;align-items:center;gap:10px}.repository-bar{justify-content:space-between;padding:15px 18px;border-bottom:1px solid var(--border)}.repository-bar svg{color:#c7b4df}h1,h2,h3,p{margin:0}h1{font-size:17px;letter-spacing:-.3px}h2{font-size:16px;letter-spacing:-.2px}h3{font-size:13px}.repository-account small{color:var(--muted);font-size:10px}.repository-account>span{max-width:130px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.repository-nav{justify-content:space-between;padding:10px 18px;border-bottom:1px solid var(--border)}button{display:inline-flex;align-items:center;justify-content:center;gap:6px;padding:7px 10px;border:1px solid #45404e;border-radius:6px;background:#222129;color:var(--text);font:inherit;font-size:11px;cursor:pointer;white-space:nowrap;transition:background .15s,border-color .15s}button:hover:not(:disabled){background:#302a39;border-color:#79618f}button:focus-visible{outline:2px solid var(--accent);outline-offset:2px}button:disabled{opacity:.45;cursor:not-allowed}button[aria-current=page]{background:#34273f;border-color:#9770bd;color:#ead4ff}.repo-primary{background:#715096;border-color:#9270b8;color:white}.repo-primary:hover:not(:disabled){background:#815ba9}.repository-body{padding:18px;min-height:0;overflow:auto;flex:1;scrollbar-gutter:stable}input,select,textarea{min-width:0;width:100%;padding:8px 10px;border:1px solid #45404e;border-radius:5px;background:#19191e;color:var(--text);font:inherit}input:focus-visible,select:focus-visible,textarea:focus-visible{outline:2px solid var(--accent);outline-offset:1px}textarea{resize:vertical}.repository-search{display:grid;grid-template-columns:minmax(100px,1fr) auto;gap:9px;margin:17px 0}.repo-query{display:flex;align-items:center;gap:8px;background:#19191e;border:1px solid #45404e;border-radius:6px;padding-left:10px;color:var(--muted)}.repo-query input{border:0;background:none}.repo-query:focus-within{outline:2px solid var(--accent)}.repo-query input:focus-visible{outline:none}.repo-filters{grid-column:1/-1;display:flex;align-items:flex-end;gap:9px}.repo-filters label{min-width:100px}.repo-filters select{padding:6px 8px;font-size:11px}.repo-filters label:first-child{min-width:140px}.repo-list-heading{justify-content:space-between;align-items:flex-start}.repo-list-heading p,.repository-editor header p{font-size:11px;line-height:1.6;color:var(--muted);margin-top:5px;max-width:520px}.repo-empty{display:flex;flex-direction:column;align-items:center;justify-content:center;gap:12px;min-height:190px;text-align:center;color:var(--muted)}.repo-empty h3{color:var(--text);font-size:15px}.repo-empty p{max-width:360px;line-height:1.65}.empty-art{display:grid;place-items:center;width:72px;height:72px;background:#251f30;border:1px solid #493657;border-radius:17px;color:#b18ad3}.repo-list{display:grid;gap:10px}.repo-item{display:grid;grid-template-columns:52px minmax(0,1fr);gap:14px;padding:14px;border:1px solid var(--border);border-radius:8px;background:var(--surface-2)}.bot-thumbnail{flex-shrink:0;display:grid;place-items:center;width:52px;height:56px;border-radius:9px;background:#2a2434;color:#bc9fdf;border:1px solid #493c59}.bot-thumbnail[data-category=farming]{color:#a1c5a1;background:#202d28;border-color:#354c3e}.bot-thumbnail[data-category=combat]{color:#d7a1aa;background:#31252a;border-color:#513742}.bot-thumbnail[data-category=resources]{color:#a4bdde;background:#212a37;border-color:#36465c}.bot-thumbnail[data-category=quests]{color:#dbc298;background:#302a20;border-color:#514734}.repo-item-title{justify-content:space-between;align-items:flex-start}.repo-item h3{overflow-wrap:anywhere;font-size:14px}.repo-item-main>p{color:#beb8c8;line-height:1.6;margin-top:7px;white-space:pre-wrap;overflow-wrap:anywhere;max-height:72px;overflow:auto;font-size:11px}.repo-meta{display:flex;flex-wrap:wrap;gap:6px 13px;margin-top:9px;color:var(--muted);font-size:10px}.repo-meta span{display:inline-flex;align-items:center;gap:4px}.repo-badge{flex-shrink:0;font-size:10px;padding:3px 7px;border:1px solid #4a4453;border-radius:4px;color:#c3bdcd}.repo-badge.approved{color:#93ddba;border-color:#35654d}.repo-badge.pending{color:#e2cb91;border-color:#6c5c37}.repo-badge.rejected{color:#efacb6;border-color:#794950}.repo-item-actions{display:flex;justify-content:flex-end;flex-wrap:wrap;gap:7px;margin-top:11px}.repo-delete{color:#efacb6;border-color:#794950;background:transparent}.repo-withdraw{color:var(--muted);border-color:transparent;background:transparent}.repo-notice{padding:9px 18px;background:#24202c;color:#dfc7f7;font-size:11px;line-height:1.5;overflow-wrap:anywhere}.repo-notice.error{color:#ffb2be}.repository-checks{padding:10px 18px;border-bottom:1px solid var(--border);background:#16151c}.repository-editor,.repository-preview{max-width:900px;margin:0 auto}.repository-editor header,.repository-preview header{justify-content:space-between;margin-bottom:12px}.repository-preview header p{color:var(--muted);font-size:10px;margin-top:5px;line-height:1.5}.repository-editor fieldset{border:0;padding:0;margin:16px 0 0}.repo-fields{display:grid;grid-template-columns:150px minmax(0,1fr);gap:12px 14px}.repo-fields .wide{grid-column:1/-1}label{display:grid;gap:6px;color:#c7c0d0;font-size:10px}.repo-file{display:flex;align-items:flex-end;gap:10px;flex-wrap:wrap}.repo-file>span{font-size:10px;color:var(--muted);line-height:1.6;overflow-wrap:anywhere}.repo-chosen{gap:5px!important;max-width:100%;flex-wrap:wrap}.repo-chosen small{color:var(--muted);font-size:10px}.repo-rights{display:flex;align-items:flex-start;line-height:1.6}.repo-rights input{width:auto;margin-top:3px}.editor-footer{justify-content:space-between;border-top:1px solid var(--border);padding-top:13px;margin-top:16px;gap:16px}.editor-footer p{display:flex;align-items:center;gap:7px;font-size:10px;color:var(--muted);line-height:1.6}.preview-description{line-height:1.7;font-size:11px;color:var(--muted);white-space:pre-wrap;overflow-wrap:anywhere}.review-decision{margin-top:20px;border-top:1px solid var(--border);padding-top:16px}.review-decision h3{margin-bottom:12px}.review-actions{margin-top:12px}.repo-warning{padding:10px;margin:10px 0;color:#e2cb91;background:#312b20;font-size:11px;line-height:1.5}.repo-pagination{justify-content:space-between;padding:10px 18px;border-top:1px solid var(--border);color:var(--muted);font-size:11px;background:var(--surface-1)}.repo-pagination small{font-size:10px}.sr-only{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0,0,0,0)}@media(max-width:1050px){.repository-bar,.repository-nav{padding:11px 12px}.repository-account{gap:6px}.repository-account small{display:none}.repository-body{padding:14px 12px}.repository-nav nav{gap:5px}.repository-nav button{padding:7px 8px}.repo-list-heading p{max-width:500px}.repo-pagination{padding:9px 12px}.repo-filters{flex-wrap:wrap}.repo-filters label{min-width:90px}.repo-fields{grid-template-columns:140px minmax(0,1fr)}}@media(prefers-reduced-motion:reduce){.repository-workspace *{transition:none!important;animation:none!important}}
.repo-author-link{border:0;background:none!important;color:#c7b1e2;font-size:10px;padding:0;white-space:normal;text-align:left;justify-content:flex-start}.repo-author-link:hover:not(:disabled){text-decoration:underline}.repo-upvote.voted{border-color:#9b77c2;background:#352640;color:#ead4ff}.repo-upvote strong{border-left:1px solid #5b4a6c;padding-left:7px;font-size:11px;font-variant-numeric:tabular-nums}.repository-account .repo-profile-link{max-width:160px;overflow:hidden;text-overflow:ellipsis;background:transparent;border-color:transparent;color:var(--muted)}
</style>
