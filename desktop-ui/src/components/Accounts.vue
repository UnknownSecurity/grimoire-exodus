<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ChevronLeft, ChevronRight, CirclePlus, LockKeyhole, Pencil, RefreshCw, RotateCcw, ShieldCheck, Trash2, Users, X } from "@lucide/vue";
import SpotlightCard from "./vue-bits/SpotlightCard.vue";
import SquishSwitch from "./vue-bits/SquishSwitch.vue";
import { bridge } from "../bridge";
import { useAppStore, type LegionnaireSnapshot } from "../stores/app";
interface Account { id: string; label: string; username: string; active?: boolean; characterName?: string; characterClass?: string; characterLevel?: number; portraitDataUri?: string }
interface AccountsState { accounts: Account[]; support: LegionnaireSnapshot }
const props = defineProps<{ mode: "accounts" | "legionnaire" }>();
const emit = defineEmits<{ "manage-accounts": [] }>();
const isLegionnaire = computed(() => props.mode === "legionnaire");
const store = useAppStore();
const accounts = ref<Account[]>([]);
const page = ref(0);
const paging = ref(false);
const busy = ref(false);
const loading = ref(true);
const error = ref("");
const pageRoot = ref<HTMLElement | null>(null);
const dialog = ref<HTMLDialogElement | null>(null);
const modal = ref<"add" | "edit" | "delete" | "support" | "restart" | null>(null);
const deleteTarget = ref<Account | null>(null);
const editTarget = ref<Account | null>(null);
const pendingSupport = ref<Account | null>(null);
const label = ref(""); const username = ref(""); const password = ref("");
const enabled = ref(false); const room = ref(10000); const supportType = ref("requested");
const freshJoinRetries = ref(true);
const support = computed(() => store.snapshot.legionnaire);
const slots = computed(() => support.value?.slots ?? []);
const pages = computed(() => Math.max(1, Math.ceil(accounts.value.length / 4)));
const cards = computed(() => Array.from({ length: 4 }, (_, index) => accounts.value[page.value * 4 + index]));
const masterName = computed(() => support.value?.master || accounts.value.find(account => isUsing(account))?.label || "Choose an account to use");
const valid = computed(() => username.value.trim().length > 0 && (modal.value === "edit" || password.value.length > 0));
function useBlockedReason(account: Account) {
  const session = sessionFor(account);
  if (isUsing(account)) return "This account is already in use.";
  if (support.value?.enabled && slotFor(account)?.enabled) return "Turn off Support for this account before using it.";
  const otherClient = store.snapshot.accountsRuntime?.some(item => !item.support && item !== session &&
    (item.loggedIn || store.snapshot.sessions.find(client => client.id === item.sessionId)?.botRunning));
  if (!store.snapshot.multiClientEnabled && otherClient) return "Enable multi-client mode or log out the account already in use.";
  return "";
}
const dialogTitle = computed(() => ({ add: "Add account", edit: "Edit account", delete: "Delete account", support: "Enable Support", restart: "Restart account" })[modal.value || "add"]);
function slotFor(account: Account) { return slots.value.find(slot => slot.accountId === account.id); }
function sessionFor(account: Account) { return store.snapshot.accountsRuntime?.find(session => session.accountId === account.id || !session.accountId && session.loggedIn && Boolean(session.username) && session.username.trim().toLowerCase() === account.username.trim().toLowerCase()); }
function role(account: Account) { const session = sessionFor(account); if (!isLegionnaire.value) return isUsing(account) ? "Current account" : session ? "Open client" : "Saved account"; return slotFor(account) ? "Supporter" : session?.master || session?.active ? "Master" : session ? "Open client" : "Saved account"; }
function status(account: Account) { const session = sessionFor(account); return session?.restartFailed ? "RESTART FAILED" : session?.restarting ? "RESTARTING" : (isLegionnaire.value ? slotFor(account)?.status : undefined) ?? (session ? session.loggedIn ? "ONLINE" : "LOGGING IN" : "READY"); }
function isUsing(account: Account) { const session = sessionFor(account); return Boolean(session?.loggedIn && (session.master || session.active) && !slotFor(account)); }
function inUse(account: Account) { return Boolean(account.active || sessionFor(account)); }
function apply(state: AccountsState) { accounts.value = state.accounts ?? []; if (isLegionnaire.value && state.support) store.snapshot.legionnaire = state.support; page.value = Math.min(page.value, pages.value - 1); }
async function action(method: string, params: Record<string, unknown> = {}) {
  const allowed = isLegionnaire.value ? ["getState", "configure", "support", "summon", "recall", "restart"] : ["getState", "save", "edit", "remove", "use", "restart"];
  if (!allowed.includes(method)) return false;
  busy.value = true; error.value = "";
  try { apply(await bridge.request<AccountsState>(`accounts.${method}`, params)); return true; }
  catch (cause) { error.value = cause instanceof Error ? cause.message : "The account action failed."; return false; }
  finally { busy.value = false; loading.value = false; }
}
async function configure(confirmedMultiClient = false) {
  const saved = await action("configure", { enabled: enabled.value, roomId: Number(room.value), supportType: supportType.value, freshJoinRetries: freshJoinRetries.value, confirmedMultiClient });
  if (!saved) { enabled.value = support.value?.enabled ?? false; freshJoinRetries.value = support.value?.freshJoinRetries ?? true; }
  return saved;
}
function toggleSupport(value: boolean) { pendingSupport.value = null; if (value) modal.value = "support"; else { enabled.value = false; void configure(); } }
function selectSupport(account: Account, selected: boolean) {
  if (selected && !enabled.value) { pendingSupport.value = account; modal.value = "support"; }
  else void action("support", { id: account.id, selected });
}
async function enableSupport() {
  enabled.value = true;
  if (await configure(true)) {
    if (pendingSupport.value) await action("support", { id: pendingSupport.value.id, selected: true });
    pendingSupport.value = null; modal.value = null;
  }
}
function openAdd() { editTarget.value = null; label.value = ""; username.value = ""; password.value = ""; modal.value = "add"; }
function edit(account: Account) { editTarget.value = account; label.value = account.label; username.value = account.username; password.value = ""; modal.value = "edit"; }
watch(() => `${support.value?.enabled}:${support.value?.roomId}:${support.value?.supportType}:${support.value?.freshJoinRetries}`, () => {
  if (!isLegionnaire.value || !support.value) return;
  enabled.value = support.value.enabled; room.value = support.value.roomId; supportType.value = support.value.supportType;
  freshJoinRetries.value = support.value.freshJoinRetries ?? true;
}, { immediate: true });
function closeDialog() { if (busy.value) return; modal.value = null; password.value = ""; pendingSupport.value = null; error.value = ""; }
async function save() {
  if (!valid.value) return;
  const editing = modal.value === "edit";
  if (await action(editing ? "edit" : "save", { ...(editing ? { id: editTarget.value?.id } : {}), label: label.value, username: username.value, password: password.value })) {
    if (!editing) page.value = pages.value - 1;
    modal.value = null; label.value = ""; username.value = ""; password.value = ""; lastPreviewKey = "";
  }
}
async function remove() { if (deleteTarget.value && await action("remove", { id: deleteTarget.value.id, confirmed: true })) { modal.value = null; deleteTarget.value = null; } }
async function restart() { if (editTarget.value && await action("restart", { id: editTarget.value.id, confirmed: true })) modal.value = null; }
let observer: ResizeObserver | undefined; let frame = 0; let lastPreviewKey = "";
let previewPending: Promise<void> | undefined; let previewDirty = false; let previewDisposed = false;
let previewForce = false; let previewRefresh: number | undefined;
async function changePage(next: number) {
  if (busy.value || paging.value) return;
  paging.value = true;
  await syncPreviews(true);
  page.value = next;
  await nextTick(); paging.value = false; queuePreviews();
}
function queuePreviews() { cancelAnimationFrame(frame); frame = requestAnimationFrame(() => { void syncPreviews(); }); }
async function syncPreviews(force = false, refresh?: number) {
  if (!bridge.available || previewDisposed) return;
  previewForce ||= force; if (refresh !== undefined) previewRefresh = refresh;
  if (previewPending) { previewDirty = true; await previewPending; if (previewDirty && !previewDisposed) return syncPreviews(); return; }
  previewDirty = false;
  const paused = modal.value !== null || document.hidden || paging.value;
  const pageBounds = pageRoot.value?.getBoundingClientRect();
  const viewports = paused ? [] : [...(pageRoot.value?.querySelectorAll<HTMLElement>(".account-preview") ?? [])].flatMap(element => {
    const rect = element.getBoundingClientRect();
    const x = Math.max(0, rect.left, pageBounds?.left ?? 0), y = Math.max(0, rect.top, pageBounds?.top ?? 0);
    const right = Math.min(innerWidth, rect.right, pageBounds?.right ?? innerWidth), bottom = Math.min(innerHeight - 30, rect.bottom, pageBounds?.bottom ?? innerHeight);
    if (right - x < 1 || bottom - y < 1) return [];
    return [{ index: Number(element.dataset.index), accountId: element.dataset.id, x, y, width: right - x, height: bottom - y,
      contentX: rect.x - x, contentY: rect.y - y, contentWidth: rect.width, contentHeight: rect.height, viewportWidth: innerWidth, viewportHeight: innerHeight }];
  });
  const params = { viewports, paused, ...(previewRefresh === undefined ? {} : { refresh: previewRefresh }) }; const key = JSON.stringify(params);
  const send = previewForce || key !== lastPreviewKey; previewForce = false; previewRefresh = undefined;
  if (!send) return; lastPreviewKey = key;
  previewPending = bridge.request("accounts.previews", params).then(() => undefined).catch(() => { lastPreviewKey = ""; });
  try { await previewPending; } finally { previewPending = undefined; if (previewDirty && !previewDisposed) queuePreviews(); }
}
let modalGeneration = 0;
watch(modal, async value => {
  const generation = ++modalGeneration;
  await syncPreviews(); await nextTick();
  if (generation !== modalGeneration) return;
  if (value) dialog.value?.showModal(); else queuePreviews();
}, { flush: "sync" });
watch(() => cards.value.map(account => account?.id ?? "").join(","), async () => { await nextTick(); pageRoot.value?.querySelectorAll(".account-preview").forEach(element => observer?.observe(element)); void syncPreviews(true); });
onMounted(async () => {
  observer = new ResizeObserver(queuePreviews); if (pageRoot.value) observer.observe(pageRoot.value);
  window.addEventListener("resize", queuePreviews); document.addEventListener("scroll", queuePreviews, true); document.addEventListener("visibilitychange", queuePreviews);
  await action("getState"); queuePreviews();
});
onBeforeUnmount(() => {
  previewDisposed = true;
  cancelAnimationFrame(frame); observer?.disconnect(); window.removeEventListener("resize", queuePreviews);
  document.removeEventListener("scroll", queuePreviews, true); document.removeEventListener("visibilitychange", queuePreviews);
  void bridge.request("accounts.previews", { viewports: [], dispose: true }).catch(() => undefined); password.value = "";
});
</script>

<template>
  <section ref="pageRoot" class="workbench-panel accounts-page" :aria-label="isLegionnaire ? 'Legionnaire' : 'Account Manager'">
    <header class="workbench-title"><div><h1>{{ isLegionnaire ? 'Legionnaire' : 'Account Manager' }} <small>{{ accounts.length }} saved<template v-if="isLegionnaire"> · {{ slots.filter(slot => slot.accountId).length }}/4 supporters</template></small></h1><p>{{ isLegionnaire ? 'Select up to four saved characters to support your active account.' : 'Save your characters, manage their details, and choose an account to use.' }}</p></div><button v-if="!isLegionnaire" class="primary" type="button" :disabled="busy" @click="openAdd"><CirclePlus :size="15" />Add account</button><button v-else type="button" @click="emit('manage-accounts')">Manage accounts</button></header>
    <form v-if="isLegionnaire" class="account-controls" @submit.prevent="configure()">
      <SquishSwitch :checked="enabled" label="Support enabled" aria-label="Support enabled" :width="30" :height="18" :disabled="busy" @change="toggleSupport" />
      <label>Support type<select v-model="supportType" :disabled="busy" @change="configure()"><option value="requested">When Requested</option><option value="follow">Auto Follow</option></select></label>
      <label>Yulgar room ID<span class="account-room"><input v-model="room" aria-label="Yulgar room ID" type="number" min="1" max="999999" required /><button type="button" aria-label="Randomize room ID" title="Randomize room ID" :disabled="busy" @click="room = Math.floor(Math.random() * 90000) + 10000"><RefreshCw :size="13" /></button></span></label>
      <button type="submit" :disabled="busy">Apply room</button><label class="account-travel" title="Experimental: retry through Yulgar only when travel fails, then stay with the master.">Fresh join retries<input v-model="freshJoinRetries" type="checkbox" :disabled="busy" @change="configure()" /></label><span class="account-master">Master <strong>{{ masterName }}</strong></span>
    </form>
    <p v-if="error && !modal" role="alert" class="account-error">{{ error }}</p>

    <p v-if="isLegionnaire" class="account-help">{{ supportType === 'follow' ? 'Enabled supporters follow the master’s room and cell and assist their target.' : 'Supporters wait in Yulgar until summoned. You can select supporters before logging in.' }} Available class skills are used automatically.</p>
    <div class="accounts-gallery" :aria-busy="loading">
      <SpotlightCard v-for="(account, index) in cards" :key="account?.id || `empty-${index}`" class="account-card" style="padding:0" :intensity="0.07" :border-glow="0.25" :proximity="0" :smoothing="0" :flare="false" spotlight-color="var(--accent)">
        <template v-if="account">
          <header><span>{{ role(account) }}</span><div class="account-actions"><button v-if="isLegionnaire" type="button" :disabled="busy || !enabled || !slotFor(account)?.canSummon" :aria-label="`Summon ${account.label || account.username}`" title="Summon this supporter" @click="action('summon', { id: account.id })"><Users :size="13" /></button><button v-if="!isLegionnaire" type="button" :disabled="busy" :aria-label="`Edit ${account.label || account.username}`" title="Edit saved account" @click="edit(account)"><Pencil :size="13" /></button><button v-if="isLegionnaire ? Boolean(slotFor(account)) : !sessionFor(account)?.support" type="button" :disabled="busy || (!sessionFor(account) && !(isLegionnaire && enabled && slotFor(account)?.enabled)) || sessionFor(account)?.restarting" :aria-label="`Restart ${account.label || account.username}`" title="Log out and log in again" @click="editTarget = account; modal = 'restart'"><RotateCcw :size="13" /></button><button v-if="!isLegionnaire" type="button" :disabled="busy || inUse(account)" :aria-label="`Delete ${account.label || account.username}`" :title="inUse(account) ? 'This account is in use' : 'Delete saved account'" @click="deleteTarget = account; modal = 'delete'"><Trash2 :size="14" /></button></div></header>
          <div class="account-preview" :data-index="index" :data-id="account.id" :aria-label="`Character preview for ${account.label || account.username}`"><img v-if="account.portraitDataUri" :src="account.portraitDataUri" alt="" /><ShieldCheck v-else :size="40" /><small v-if="store.snapshot.accountPreviews?.[account.id] !== 'READY'">{{ store.snapshot.accountPreviews?.[account.id] === 'UNAVAILABLE' ? 'Character preview unavailable' : 'Loading character…' }}</small><button v-if="store.snapshot.accountPreviews?.[account.id] === 'UNAVAILABLE'" type="button" @click="syncPreviews(true, index)">Retry preview</button></div>
          <div class="account-character"><strong :title="account.characterName || account.username">{{ account.label || account.characterName || account.username }}</strong><small>{{ account.characterClass || 'Class unavailable' }}<template v-if="account.characterLevel"> · Lv {{ account.characterLevel }}</template></small><span class="account-status" :data-status="status(account)" role="status">{{ status(account) }}</span></div>
          <div class="account-location" :aria-label="`Location for ${account.label || account.username}`"><span>{{ sessionFor(account)?.loggedIn ? sessionFor(account)?.server || 'Server unavailable' : 'Offline' }}</span><small>{{ sessionFor(account)?.loggedIn ? sessionFor(account)?.map || 'Map unavailable' : 'No live location' }}<template v-if="sessionFor(account)?.loggedIn && sessionFor(account)?.room"> · Room {{ sessionFor(account)?.room }}</template></small></div>
          <button v-if="!isLegionnaire" class="account-use" type="button" :disabled="busy || Boolean(useBlockedReason(account))" :title="useBlockedReason(account) || (store.snapshot.multiClientEnabled ? 'Open or switch to this account’s client tab' : 'Use this account')" @click="action('use', { id: account.id })">{{ isUsing(account) ? 'Using account' : 'Use account' }}</button>
          <footer v-if="isLegionnaire"><SquishSwitch :checked="Boolean(slotFor(account)?.enabled)" label="Support" :aria-label="`Support with ${account.label || account.username}`" :width="28" :height="16" :disabled="busy || Boolean(sessionFor(account) && !slotFor(account))" @change="selectSupport(account, $event)" /><button v-if="slotFor(account) && !slotFor(account)?.enabled" class="pause-support" type="button" :disabled="busy" :aria-label="`Unassign support for ${account.label || account.username}`" @click="action('support', { id: account.id, selected: false, remove: true })">Unassign</button></footer>
        </template>
        <div v-else-if="isLegionnaire" class="account-empty"><ShieldCheck :size="28" /><strong>{{ loading ? 'Loading accounts…' : 'No saved character' }}</strong><small>Add characters in Home → Account Manager</small></div>
        <button v-else class="account-empty" type="button" :disabled="busy" @click="openAdd"><CirclePlus :size="28" /><strong>{{ loading ? 'Loading accounts…' : 'Add account' }}</strong><small>Save a character to use</small></button>
      </SpotlightCard>
    </div>
    <footer class="accounts-footer"><span class="account-storage"><LockKeyhole :size="13" />{{ isLegionnaire ? 'Support settings save automatically.' : 'Accounts save automatically.' }}</span><nav v-if="pages > 1" aria-label="Account pages"><button type="button" aria-label="Previous accounts" :disabled="page === 0 || busy || paging" @click="changePage(page - 1)"><ChevronLeft :size="15" /></button><span>{{ page + 1 }} / {{ pages }}</span><button type="button" aria-label="Next accounts" :disabled="page + 1 === pages || busy || paging" @click="changePage(page + 1)"><ChevronRight :size="15" /></button></nav><div v-if="isLegionnaire"><button type="button" :disabled="busy || !support?.hasCharacters" @click="action('recall')">Return to Yulgar</button><button class="primary" type="button" :disabled="busy || !enabled || !support?.canSummon" @click="action('summon')"><Users :size="14" />Summon supporters</button></div></footer>
    <dialog v-if="modal" ref="dialog" class="account-dialog" :aria-label="dialogTitle" @cancel.prevent="closeDialog">
      <header><h2>{{ dialogTitle }}</h2><button type="button" aria-label="Close account dialog" :disabled="busy" @click="closeDialog"><X :size="17" /></button></header>
      <p v-if="error" class="account-error" role="alert">{{ error }}</p>
      <form v-if="!isLegionnaire && (modal === 'add' || modal === 'edit')" autocomplete="off" @submit.prevent="save"><p>{{ modal === 'edit' ? 'Correct saved details. Leave the password blank to keep it. Close the account’s client before changing its username.' : 'Save the account here, then choose Use account.' }}</p><label>Display name<input v-model="label" type="text" maxlength="60" /></label><label>AQW username<input v-model="username" type="text" maxlength="100" autocomplete="off" required /></label><label>AQW password<input v-model="password" type="password" maxlength="256" autocomplete="new-password" :required="modal === 'add'" :placeholder="modal === 'edit' ? 'Leave blank to keep password' : ''" /></label><small>Credentials are protected for your current Windows account.</small><div class="dialog-actions"><button type="button" :disabled="busy" @click="closeDialog">Cancel</button><button class="primary" type="submit" :disabled="busy || !valid">Save account</button></div></form>
      <template v-else-if="modal === 'support'"><p>Support opens background game clients for your selected accounts. Multi-client mode will also be enabled. Additional clients use more memory and processing power.</p><div class="dialog-actions"><button type="button" :disabled="busy" @click="closeDialog">Cancel</button><button class="primary" type="button" :disabled="busy" @click="enableSupport">Enable Support and multi-client</button></div></template>
      <template v-else-if="modal === 'restart'"><p>Log out {{ editTarget?.label || editTarget?.username }} and log in again using its saved credentials? Stop its bot first. The client will reconnect to the same server when available.</p><div class="dialog-actions"><button type="button" :disabled="busy" @click="closeDialog">Cancel</button><button class="primary" type="button" :disabled="busy" @click="restart">Restart account</button></div></template>
      <template v-else><p>Delete {{ deleteTarget?.label || deleteTarget?.username }} and its saved password? This cannot be undone.</p><div class="dialog-actions"><button type="button" :disabled="busy" @click="closeDialog">Cancel</button><button class="danger" type="button" :disabled="busy" @click="remove">Delete account</button></div></template>
    </dialog>
  </section>
</template>

<style scoped>
.accounts-page { display:flex; flex-direction:column; gap:10px; position:relative; }
.workbench-title { margin:0; } .workbench-title h1 { margin-top:0; } .workbench-title p { margin:4px 0 0; font-size:12px; }
.accounts-page button { display:inline-flex; align-items:center; justify-content:center; gap:5px; }
.account-controls { display:flex; flex-wrap:wrap; align-items:end; gap:10px; padding-bottom:10px; border-bottom:1px solid var(--border); }
.account-controls label { display:grid; gap:4px; color:var(--muted); font-size:10px; } .account-room { display:flex; gap:4px; } .account-room input { width:100px; }
.account-master { margin-left:auto; display:grid; gap:4px; color:var(--muted); font-size:10px; } .account-master strong { color:var(--text); }
.account-travel { display:flex; align-items:center; flex-wrap:wrap; gap:5px; font-size:11px; } .account-travel input { margin:0; accent-color:var(--accent); } .account-travel small { color:var(--muted); font-size:10px; }
.account-help { margin:0; color:var(--muted); font-size:11px; line-height:1.4; }
.accounts-gallery { display:grid; grid-template-columns:repeat(4,minmax(0,1fr)); grid-template-rows:minmax(300px,1fr); flex:1; min-height:300px; gap:10px; }
.account-card { display:grid; grid-template-rows:32px minmax(100px,1fr) 64px 38px 44px; min-width:0; overflow:hidden; padding:0; border:1px solid var(--border); border-radius:9px; background:var(--surface-2); box-shadow:none; }
.account-card header { display:flex; justify-content:space-between; align-items:center; height:32px; padding:6px 10px; color:var(--muted); text-transform:uppercase; letter-spacing:.7px; font-size:9px; } .account-card header button { border:0; padding:3px; } .account-actions { display:flex; gap:2px; }
.account-preview { flex:1; min-height:120px; margin:0; display:flex; flex-direction:column; align-items:center; justify-content:center; gap:8px; border-radius:6px; overflow:hidden; background:var(--surface-1); } .account-preview img { max-width:100%; max-height:140px; object-fit:contain; } .account-preview small { font-size:10px; color:var(--muted); text-align:center; }
.account-character { padding:9px 10px 5px; display:grid; gap:4px; min-width:0; } .account-character strong, .account-character small { overflow:hidden; text-overflow:ellipsis; white-space:nowrap; } .account-character strong { font-size:13px; } .account-character small { font-size:10px; color:var(--muted); } .account-status { font-size:9px; font-weight:700; letter-spacing:.5px; } .account-status[data-status="ONLINE"], .account-status[data-status="IDLE"] { color:#36b983; } .account-status[data-status="DEAD"], .account-status[data-status="RECOVERY FAILED"], .account-error { color:#e25e6d; }
.account-location { padding:2px 10px 5px; display:grid; gap:3px; min-width:0; font-size:10px; } .account-location span, .account-location small { overflow:hidden; text-overflow:ellipsis; white-space:nowrap; } .account-location small { color:var(--muted); font-size:9px; }
.account-use { margin:4px 9px 8px; } .account-card footer { display:flex; align-items:center; justify-content:space-between; gap:4px; padding:8px 9px; border-top:1px solid var(--border); } .account-card footer .pause-support { padding:3px; font-size:10px; border:0; }
.account-empty { display:flex; align-items:center; justify-content:center; text-align:center; flex:1; flex-direction:column; gap:10px; border:0; background:transparent; padding:10px; } .account-empty small { color:var(--muted); font-size:10px; }
.account-card > .account-empty { grid-row:1 / -1; }
.accounts-footer, .accounts-footer > div, .accounts-footer nav { display:flex; flex-wrap:wrap; align-items:center; gap:6px; } .accounts-footer { justify-content:space-between; } .account-storage { display:flex; align-items:center; gap:5px; color:var(--muted); font-size:9px; } .accounts-footer nav { font-size:10px; }
.account-dialog { margin:auto; width:min(420px,90%); max-height:90%; overflow:auto; padding:18px; border:1px solid var(--border); border-radius:10px; background:var(--surface-1); color:var(--text); } .account-dialog::backdrop { background:#0009; } .account-dialog header { display:flex; justify-content:space-between; align-items:center; } .account-dialog h2 { font-size:18px; margin:0; } .account-dialog form { display:grid; gap:12px; } .account-dialog p { font-size:12px; line-height:1.5; color:var(--muted); } .account-dialog label { display:grid; gap:5px; font-size:12px; } .account-dialog small { font-size:10px; color:var(--muted); } .dialog-actions { display:flex; justify-content:end; gap:8px; margin-top:8px; }
button:focus-visible, input:focus-visible, select:focus-visible { outline:2px solid var(--accent); outline-offset:2px; }
@media(max-width:1000px) { .accounts-page { gap:8px; } .accounts-gallery { gap:7px; } .account-controls { gap:8px; } .account-storage { display:none; } }
</style>
