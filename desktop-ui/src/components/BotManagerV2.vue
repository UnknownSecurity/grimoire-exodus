<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { Background, Controls, Handle, Position, VueFlow } from '@xyflow/vue';
import type { Node, Edge } from '@xyflow/vue';
import { ArrowDown, ArrowUp, Copy, FolderOpen, GitBranch, List, Plus, RefreshCw, Save, Play, Square, Trash2, X } from '@lucide/vue';
import { bridge } from '../bridge';
import { useAppStore } from '../stores/app';
import { humanize } from '../gbotPresentation';
import BotSkillsEditor from './BotSkillsEditor.vue';
import { asRecord, commandFields, commandFlow, commandName, commandValues, editableFields, flowPageSize, listSections, parseField,
  sectionItems, type CommandTemplate, type EditorState } from '../botManagerV2';
import '@xyflow/vue/style.css';
import './botManagerV2.css';

const emit = defineEmits<{ close: [] }>();
const store = useAppStore();
const dialog = ref<HTMLElement>();
const closeButton = ref<HTMLButtonElement>();
const state = ref<EditorState>();
const catalog = ref<CommandTemplate[]>([]);
const busy = ref(false);
const error = ref('');
const notice = ref('');
const section = ref('Commands');
const view = ref<'flow' | 'list'>('flow');
const selected = ref(0);
const search = ref('');
const addOpen = ref(false);
const addType = ref('');
const page = ref(0);
const draft = ref<Record<string, string>>({});
const baseline = ref('{}');
const closeConfirm = ref(false);
const nodes = ref<Node[]>([]);
const edges = ref<Edge[]>([]);
let generation = 0;
let closeDecision: Promise<boolean> | undefined;
let resolveCloseDecision: ((accepted: boolean) => void) | undefined;
let closing = false;
const sessionId = computed(() => store.snapshot.activeSessionId);
const running = computed(() => store.snapshot.activeBot.running);
const commands = computed(() => sectionItems(state.value?.configuration ?? {}, 'Commands'));
const fields = computed(() => section.value === 'Commands' ? commandFields(commands.value[selected.value])
  : section.value === 'Settings' ? editableFields(state.value?.configuration ?? {}).map(key => [key, state.value!.configuration[key]] as [string, unknown]) : []);
const changed = computed(() => JSON.stringify(draft.value) !== baseline.value);
const disabled = computed(() => busy.value || running.value || !state.value || state.value.sessionId !== sessionId.value);
const pages = computed(() => Math.max(1, Math.ceil(commands.value.length / flowPageSize)));
const filteredCatalog = computed(() => catalog.value.filter(item => `${humanize(item.name)} ${item.group}`.toLowerCase().includes(search.value.toLowerCase())));
const visibleCommands = computed(() => commands.value.slice(page.value * flowPageSize, (page.value + 1) * flowPageSize));
const listText = ref('');
const listBaseline = ref('');
const listDraft = ref<unknown[]>([]);
const advancedList = ref(false);
function syncListText() { listText.value = JSON.stringify(listDraft.value, null, 2); }
function updateSkillItems(value: unknown[]) { listDraft.value = value; syncListText(); }
function toggleAdvancedList() {
  if (!advancedList.value) { advancedList.value = true; return; }
  try {
    const value: unknown = JSON.parse(listText.value);
    if (!Array.isArray(value)) throw new Error();
    listDraft.value = value; advancedList.value = false;
  } catch { error.value = 'Enter a JSON array before returning to fields.'; }
}
function updateListEntry(index: number, key: string | null, text: string, previous: unknown) {
  try {
    const value = parseField(text, previous);
    if (key === null) listDraft.value[index] = value;
    else asRecord(listDraft.value[index])[key] = value;
    syncListText(); error.value = '';
  } catch { error.value = 'Enter a value of the same type as the original field.'; }
}
function addListEntry() {
  if (section.value === 'Quests') listDraft.value.push({ $type: 'Grimoire.Game.Data.Quest, Grimoire', QuestID: 1, ItemId: '', Text: '1' });
  else if (section.value === 'Boosts') listDraft.value.push({ $type: 'Grimoire.Game.Data.InventoryItem, Grimoire', ItemID: 0, sName: '', iQty: 1 });
  else listDraft.value.push('');
  syncListText();
}
function moveListEntry(index: number, target: number) { const [value] = listDraft.value.splice(index, 1); listDraft.value.splice(target, 0, value); syncListText(); }
const hasDraft = computed(() => changed.value || listText.value !== listBaseline.value);

function resetDraft() {
  draft.value = Object.fromEntries(fields.value.map(([key, value]) => [key, typeof value === 'string' ? value : JSON.stringify(value, null, 2)]));
  baseline.value = JSON.stringify(draft.value);
  listText.value = JSON.stringify(sectionItems(state.value?.configuration ?? {}, section.value), null, 2);
  listBaseline.value = listText.value;
  listDraft.value = JSON.parse(listText.value); advancedList.value = false;
}
function rebuildFlow() {
  const flow = commandFlow(commands.value, page.value, running.value ? store.snapshot.activeBot.index : -1);
  nodes.value = flow.nodes;
  edges.value = flow.edges;
}
function accept(result: EditorState) {
  state.value = result;
  selected.value = Math.min(selected.value, Math.max(0, commands.value.length - 1));
  page.value = Math.min(page.value, pages.value - 1);
  resetDraft(); rebuildFlow();
}
async function request(method: string, params: Record<string, unknown> = {}) {
  if (busy.value || !sessionId.value) return;
  const id = sessionId.value;
  const turn = ++generation;
  busy.value = true; error.value = ''; notice.value = '';
  try {
    const result = await bridge.request<EditorState>(method, { sessionId: id, revision: state.value?.revision, ...params });
    if (turn === generation && sessionId.value === id) accept(result);
    return turn === generation && sessionId.value === id;
  } catch (reason) {
    if (turn === generation) error.value = reason instanceof Error ? reason.message : 'The bot could not be updated.';
    return false;
  } finally { if (turn === generation) busy.value = false; }
}
async function refresh() {
  if (hasDraft.value) { error.value = 'Apply or reset your field edits before refreshing.'; return; }
  await request('bots.editor.state');
}
function selectSection(value: string) {
  if (hasDraft.value) { error.value = 'Apply or reset your field edits before switching sections.'; return; }
  section.value = value; error.value = ''; resetDraft();
}
function selectCommand(index: number) {
  if (hasDraft.value) { error.value = 'Apply or reset your field edits before selecting another command.'; return; }
  selected.value = index; resetDraft();
}
async function edit(operation: string, params: Record<string, unknown> = {}) {
  if (disabled.value) return;
  if (hasDraft.value && operation !== 'replace' && operation !== 'field') { error.value = 'Apply or reset your field edits first.'; return; }
  if (await request('bots.editor.apply', { operation, index: selected.value, ...params })) notice.value = 'Changes applied to the current bot. Save GBot to keep them on disk.';
}
async function applyCommand() {
  try {
    const command = { ...asRecord(commands.value[selected.value]) };
    for (const [key, previous] of fields.value) command[key] = parseField(draft.value[key] ?? '', previous);
    await edit('replace', { value: command });
  } catch (reason) { error.value = reason instanceof Error ? reason.message : 'Check the command fields.'; }
}
async function applySetting(key: string, previous: unknown) {
  try {
    // One field at a time keeps native requests bounded and detects competing edits.
    const pending = Object.fromEntries(Object.entries(draft.value).filter(([name, value]) => name !== key && value !== (typeof state.value!.configuration[name] === 'string' ? state.value!.configuration[name] : JSON.stringify(state.value!.configuration[name], null, 2))));
    if (await edit('field', { key, value: parseField(draft.value[key] ?? '', previous) }).then(() => !error.value)) draft.value = { ...draft.value, ...pending };
  } catch (reason) { error.value = reason instanceof Error ? reason.message : 'Check the setting value.'; }
}
async function applyList() {
  try {
    const value: unknown = JSON.parse(listText.value);
    if (!Array.isArray(value)) throw new Error('Enter a JSON array.');
    await edit('field', { key: section.value, value });
  } catch (reason) { error.value = reason instanceof Error ? reason.message : 'Check the list values.'; }
}
async function addCommand() {
  if (!addType.value) return;
  const index = commands.value.length ? selected.value + 1 : 0;
  await edit('insert', { index, type: addType.value });
  if (!error.value) { addOpen.value = false; selected.value = index; page.value = Math.floor(index / flowPageSize); resetDraft(); }
}
async function fileAction(method: string) {
  if (hasDraft.value) { error.value = 'Apply or reset your field edits first.'; return; }
  if (await request(method)) notice.value = method.endsWith('save') ? 'Save dialog closed.' : 'Load dialog closed.';
}
async function toggleBot() {
  if (!sessionId.value || busy.value) return;
  if (!running.value && hasDraft.value) { error.value = 'Apply or reset your field edits before starting the bot.'; return; }
  busy.value = true; error.value = '';
  try { await bridge.request(running.value ? 'bots.stop' : 'bots.start', { sessionId: sessionId.value }); }
  catch (reason) { error.value = reason instanceof Error ? reason.message : 'The run action failed.'; }
  finally { busy.value = false; }
}
function requestClose(): Promise<boolean> {
  if (busy.value) return Promise.resolve(false);
  if (!hasDraft.value) return Promise.resolve(true);
  if (closeDecision) return closeDecision;
  closeConfirm.value = true;
  closeDecision = new Promise(resolve => { resolveCloseDecision = resolve; });
  return closeDecision;
}
function decideClose(accepted: boolean) {
  closeConfirm.value = false;
  resolveCloseDecision?.(accepted); resolveCloseDecision = undefined; closeDecision = undefined;
}
async function close() {
  if (closing) return;
  closing = true;
  try { if (await requestClose()) emit('close'); }
  finally { closing = false; }
}
function trapKeys(event: KeyboardEvent) {
  if (!closeConfirm.value && !dialog.value?.contains(document.activeElement)) return;
  if (closeConfirm.value && event.key === 'Escape') { event.preventDefault(); event.stopImmediatePropagation(); decideClose(false); return; }
  if (event.key === 'Escape') { event.preventDefault(); event.stopImmediatePropagation(); if (addOpen.value) addOpen.value = false; else close(); }
  if (event.key !== 'Tab' || !closeConfirm.value) return;
  const scope = dialog.value?.querySelector('.bot-v2-confirm');
  const items = [...(scope?.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled), textarea:not(:disabled), select:not(:disabled), [tabindex="0"]') ?? [])].filter(item => item.getClientRects().length);
  const first = items[0], last = items[items.length - 1];
  if (event.shiftKey && (document.activeElement === first || !dialog.value?.contains(document.activeElement))) { event.preventDefault(); last?.focus(); }
  else if (!event.shiftKey && (document.activeElement === last || !dialog.value?.contains(document.activeElement))) { event.preventDefault(); first?.focus(); }
}
watch([page, () => store.snapshot.activeBot.index, running], rebuildFlow);
watch(closeConfirm, async value => { await nextTick(); if (value) dialog.value?.querySelector<HTMLButtonElement>('.bot-v2-confirm button')?.focus(); else closeButton.value?.focus(); });
watch(sessionId, async () => {
  generation++; busy.value = false; state.value = undefined; selected.value = 0; page.value = 0;
  addOpen.value = false; draft.value = {}; baseline.value = '{}'; listText.value = ''; listBaseline.value = '';
  await refresh();
});
onMounted(async () => {
  document.addEventListener('keydown', trapKeys, true);
  await nextTick(); closeButton.value?.focus();
  await refresh();
  if (!sessionId.value) return;
  const id = sessionId.value;
  try { const result = await bridge.request<CommandTemplate[]>('bots.editor.catalog', { sessionId: id }); if (sessionId.value === id) catalog.value = result; }
  catch { error.value = 'Command catalog could not load. Close and reopen the drawer to retry.'; }
});
onBeforeUnmount(() => { generation++; resolveCloseDecision?.(false); document.removeEventListener('keydown', trapKeys, true); });
defineExpose({ requestClose, toggleBot, loadBot: () => fileAction('bots.editor.load') });
</script>

<template>
  <div class="bot-v2-overlay" @mousedown.self="close">
    <section ref="dialog" class="bot-v2-drawer" role="dialog" aria-modal="false" aria-label="Bot Manager V2" :aria-busy="busy">
      <div class="bot-v2-toolbar">
        <div class="bot-v2-document"><strong>{{ state?.name ?? 'No bot selected' }}</strong><small>{{ running ? 'Running · editing locked' : state?.dirty ? 'Unsaved document' : 'Current client' }}</small></div>
        <button :disabled="disabled" @click="fileAction('bots.editor.load')"><FolderOpen :size="15" />Load</button>
        <button :disabled="disabled" @click="fileAction('bots.editor.save')"><Save :size="15" />Save GBot</button>
        <button class="bot-v2-run" :disabled="busy || !sessionId || (!running && !commands.length)" @click="toggleBot"><Square v-if="running" :size="14" /><Play v-else :size="14" />{{ running ? 'Stop' : 'Start' }}</button>
        <button class="bot-v2-icon" aria-label="Refresh bot document" :disabled="busy || !sessionId" @click="refresh"><RefreshCw :size="15" /></button>
        <button ref="closeButton" class="bot-v2-icon" aria-label="Close Bot Manager V2" :disabled="busy" @click="close"><X :size="17" /></button>
      </div>
      <nav class="bot-v2-tabs" aria-label="Bot document sections">
        <button v-for="tab in ['Commands', ...listSections, 'Settings']" :key="tab" :disabled="busy" :aria-pressed="section === tab" @click="selectSection(tab)">{{ humanize(tab) }}<small v-if="tab === 'Commands'">{{ commands.length }}</small><small v-else-if="listSections.includes(tab)">{{ sectionItems(state?.configuration ?? {}, tab).length }}</small></button>
      </nav>
      <div v-if="error" class="bot-v2-feedback error" role="alert">{{ error }}</div>
      <div v-else-if="notice" class="bot-v2-feedback" role="status">{{ notice }}</div>
      <div v-if="!sessionId" class="bot-v2-empty"><GitBranch :size="32" /><h2>Choose a client to begin</h2><p>Close this drawer and open an AQW client. Your current GBot will appear here.</p></div>
      <div v-else-if="!state" class="bot-v2-empty"><h2>{{ busy ? 'Loading bot document…' : 'Bot document unavailable' }}</h2><button v-if="!busy" @click="refresh">Try again</button></div>
      <template v-else-if="section === 'Commands'">
        <div class="bot-v2-flowbar"><div class="bot-v2-view-switch"><button :aria-pressed="view === 'flow'" @click="view = 'flow'"><GitBranch :size="14" />Flow</button><button :aria-pressed="view === 'list'" @click="view = 'list'"><List :size="14" />List</button></div><span>Command order · {{ commands.length ? page * flowPageSize + 1 : 0 }}–{{ Math.min((page + 1) * flowPageSize, commands.length) }} of {{ commands.length }}</span><button :disabled="disabled || hasDraft" @click="addOpen = !addOpen"><Plus :size="14" />Add command</button></div>
        <div v-if="addOpen" class="bot-v2-add"><input v-model="search" aria-label="Search command catalog" placeholder="Find a command…" /><select v-model="addType" aria-label="Command type"><option disabled value="">Choose a legacy command</option><option v-for="item in filteredCatalog" :key="item.type" :value="item.type">{{ humanize(item.name) }} · {{ item.group }}</option></select><button :disabled="disabled || !addType" @click="addCommand">Insert after selection</button></div>
        <div class="bot-v2-editor">
          <div class="bot-v2-canvas">
            <div v-if="!commands.length" class="bot-v2-empty"><GitBranch :size="32" /><h2>Your routine starts here</h2><p>Load an existing GBot or add your first command.</p><button :disabled="disabled" @click="addOpen = true"><Plus :size="15" />Add command</button></div>
            <VueFlow v-else-if="view === 'flow'" :key="`${state.sessionId}-${page}`" v-model:nodes="nodes" v-model:edges="edges" :nodes-connectable="false" :edges-reconnectable="false" :delete-key-code="null" :pro-options="{ hideAttribution: true }" :min-zoom="0.25" :max-zoom="1.5" :fit-view-options="{ maxZoom: 0.9, minZoom: 0.35, padding: 32 }" fit-view aria-label="GBot command sequence" @node-click="({ node }) => selectCommand(Number(node.id))">
              <Background :gap="20" color="var(--border)" />
              <Controls :show-interactive="false" :fit-view-options="{ padding: 32, maxZoom: 0.9 }" />
              <template #node-command="{ id, data }"><div class="bot-v2-node" :class="{ chosen: Number(id) === selected, running: data.running }"><Handle type="target" :position="Position.Left" /><span class="bot-v2-node-index">{{ Number(data.index) + 1 }}</span><strong>{{ data.name }}</strong><p>{{ data.summary || 'No parameters' }}</p><Handle type="source" :position="Position.Right" /></div></template>
            </VueFlow>
            <div v-else class="bot-v2-command-list" aria-label="Ordered commands"><button v-for="(command, offset) in visibleCommands" :key="page * flowPageSize + offset" :disabled="busy" :aria-pressed="selected === page * flowPageSize + offset" @click="selectCommand(page * flowPageSize + offset)"><span class="bot-v2-command-number">{{ page * flowPageSize + offset + 1 }}</span><span class="bot-v2-command-copy"><strong>{{ commandName(command) }}</strong><span class="bot-v2-command-values"><span v-for="field in commandValues(command)" :key="field.key"><b>{{ field.key }}:</b> {{ field.value }}</span><span v-if="!commandFields(command).length">No parameters</span></span></span></button></div>
            <div v-if="pages > 1" class="bot-v2-paging"><button :disabled="page === 0" @click="page--">Previous</button><span>Page {{ page + 1 }} / {{ pages }}</span><button :disabled="page >= pages - 1" @click="page++">Next</button></div>
          </div>
          <aside class="bot-v2-inspector" aria-label="Command properties">
            <template v-if="commands.length"><header><small>STEP {{ selected + 1 }}</small><h2>{{ commandName(commands[selected]) }}</h2></header>
              <div class="bot-v2-command-actions"><button aria-label="Move command up" :disabled="disabled || selected === 0 || hasDraft" @click="edit('move', { target: selected - 1 }).then(() => { if (!error) { selected--; resetDraft(); } })"><ArrowUp :size="15" /></button><button aria-label="Move command down" :disabled="disabled || selected >= commands.length - 1 || hasDraft" @click="edit('move', { target: selected + 1 }).then(() => { if (!error) { selected++; resetDraft(); } })"><ArrowDown :size="15" /></button><button aria-label="Duplicate command" :disabled="disabled || hasDraft" @click="edit('duplicate')"><Copy :size="15" /></button><button aria-label="Remove command" :disabled="disabled || hasDraft" @click="edit('remove')"><Trash2 :size="15" /></button></div>
              <div class="bot-v2-fields"><label v-for="[key, value] in fields" :key="key"><span>{{ humanize(key) }}</span><select v-if="typeof value === 'boolean'" v-model="draft[key]" :aria-label="humanize(key)" :disabled="disabled"><option value="true">Enabled</option><option value="false">Disabled</option></select><textarea v-else-if="typeof value === 'object'" v-model="draft[key]" :aria-label="humanize(key)" :disabled="disabled" rows="5" spellcheck="false" /><input v-else v-model="draft[key]" :aria-label="humanize(key)" :type="typeof value === 'number' ? 'number' : 'text'" :disabled="disabled" /></label><p v-if="!fields.length">This command has no editable parameters.</p></div>
              <div class="bot-v2-apply"><button :disabled="disabled || !changed" @click="applyCommand">Apply command</button><button :disabled="!changed || busy" @click="resetDraft">Reset</button></div>
            </template><p v-else>Select a command to edit its properties.</p>
          </aside>
        </div>
      </template>
      <div v-else-if="section === 'Settings'" class="bot-v2-settings"><label v-for="[key, value] in fields" :key="key"><span>{{ humanize(key) }}</span><select v-if="typeof value === 'boolean'" v-model="draft[key]" :aria-label="humanize(key)" :disabled="disabled"><option value="true">Enabled</option><option value="false">Disabled</option></select><textarea v-else-if="typeof value === 'object' || key === 'Description'" v-model="draft[key]" :aria-label="humanize(key)" :disabled="disabled" rows="3" /><input v-else v-model="draft[key]" :aria-label="humanize(key)" :type="typeof value === 'number' ? 'number' : 'text'" :disabled="disabled" /><button :disabled="disabled || draft[key] === (typeof value === 'string' ? value : JSON.stringify(value, null, 2))" @click="applySetting(key, value)">Apply</button></label><button :disabled="!changed || busy" @click="resetDraft">Reset field edits</button></div>
      <div v-else class="bot-v2-list-editor"><div class="bot-v2-list-heading"><h2>{{ humanize(section) }}</h2><button v-if="section !== 'Skills'" :disabled="disabled || advancedList" @click="addListEntry"><Plus :size="14" />Add entry</button><button :aria-pressed="advancedList" @click="toggleAdvancedList">{{ advancedList ? 'Show fields' : 'Advanced JSON' }}</button></div>
        <p v-if="section === 'Quests'">Add quest IDs and an optional reward item ID, in the order used by your bot.</p><p v-else-if="section === 'Boosts'">Configure the existing consumable boost entries by item ID and name.</p><p v-else-if="section !== 'Skills'">One item name per entry. Order is preserved.</p>
        <template v-if="advancedList"><label :for="`bot-v2-${section}`">{{ humanize(section) }} entries</label><textarea :id="`bot-v2-${section}`" v-model="listText" :disabled="disabled" spellcheck="false" /></template>
        <BotSkillsEditor v-else-if="section === 'Skills'" :items="listDraft" :disabled="disabled" @update:items="updateSkillItems" />
        <div v-else class="bot-v2-list-rows"><p v-if="!listDraft.length" class="bot-v2-list-empty">No entries yet. Add the first one above.</p><article v-for="(entry, index) in listDraft" :key="`${section}-${index}`" :class="{ 'string-entry': typeof entry === 'string' }"><header><strong>Entry {{ index + 1 }}</strong><button :disabled="disabled || index === 0" aria-label="Move entry up" @click="moveListEntry(index, index - 1)"><ArrowUp :size="14" /></button><button :disabled="disabled || index === listDraft.length - 1" aria-label="Move entry down" @click="moveListEntry(index, index + 1)"><ArrowDown :size="14" /></button><button :disabled="disabled" aria-label="Remove entry" @click="listDraft.splice(index, 1); syncListText()"><Trash2 :size="14" /></button></header><label v-if="typeof entry === 'string'"><span>Item name</span><input :value="entry" :disabled="disabled" @input="updateListEntry(index, null, ($event.target as HTMLInputElement).value, entry)" /></label><template v-else><label v-for="[key, value] in commandFields(entry).filter(([, value]) => value === null || typeof value !== 'object')" :key="key"><span>{{ humanize(key) }}</span><select v-if="typeof value === 'boolean'" :value="String(value)" :disabled="disabled" @change="updateListEntry(index, key, ($event.target as HTMLSelectElement).value, value)"><option value="true">Enabled</option><option value="false">Disabled</option></select><input v-else :value="value === null ? '' : String(value)" :type="typeof value === 'number' ? 'number' : 'text'" :disabled="disabled" @input="updateListEntry(index, key, ($event.target as HTMLInputElement).value, value === null ? '' : value)" /></label></template></article></div>
        <div><button :disabled="disabled || listText === listBaseline" @click="applyList">Apply {{ humanize(section).toLowerCase() }}</button><button :disabled="listText === listBaseline || busy" @click="resetDraft">Reset</button></div></div>
      <footer class="bot-v2-footer"><span>{{ running ? `Running step ${store.snapshot.activeBot.index + 1}` : 'GBot command order is preserved. Dragging only arranges the view.' }}</span><span v-if="hasDraft">Unapplied edits</span></footer>
      <div v-if="closeConfirm" class="bot-v2-confirm" role="alertdialog" aria-modal="true" aria-labelledby="bot-v2-discard"><h2 id="bot-v2-discard">Discard unapplied edits?</h2><p>Your applied bot changes remain in the current client.</p><button @click="decideClose(false)">Keep editing</button><button @click="decideClose(true)">Discard and continue</button></div>
    </section>
  </div>
</template>
