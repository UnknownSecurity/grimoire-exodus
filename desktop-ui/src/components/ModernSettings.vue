<script setup lang="ts">
import { onMounted, ref, watch } from "vue";
import { bridge } from "../bridge";
import SettingsSwitch from "./SettingsSwitch.vue";
import StatusMark, { type StatusMarkStatus } from "./vue-bits/StatusMark.vue";
const props = defineProps<{ tab: string }>();
const emit = defineEmits<{ onboarding: [] }>();
interface Preferences {
  InterfaceMode: number; SkipHomePage: boolean; HideDeviceStats: boolean; ConfirmOnClose: boolean; MinimizeToTray: boolean;
  EnableMultiClient: boolean; AllowUnlimitedClients: boolean; UsePrereleaseUpdates: boolean; GameEngine: number;
  RenderingProfile: number; RenderQuality: number; UseActiveClientFrameRate: boolean; ActiveClientFramesPerSecond: number;
  RuffleRenderer: number; RuffleQuality: number;
  ThrottleInactiveClients: boolean; InactiveClientFramesPerSecond: number;
}
interface Binding { action: number; label: string; key: number; modifiers: number; display: string; defaultKey: number }
interface Release { tag: string; version: string; prerelease: boolean; refresh?: boolean; current: boolean; canInstall: boolean }
const preferences = ref<Preferences>();
const nativeRuffleAvailable = ref(false);
const gameEngineAtStartup = ref(0);
const bindings = ref<Binding[]>([]);
const currentVersion = ref("");
const releases = ref<Release[]>([]);
const report = ref("");
const busy = ref(false);
const dirty = ref(false);
const notice = ref("");
const actionState = ref<StatusMarkStatus>("pending");
async function perform(action: () => Promise<void>, progressLabel = "Working…") {
  busy.value = true;
  actionState.value = "running";
  notice.value = progressLabel;
  try { await action(); if (notice.value === progressLabel) notice.value = ""; if (actionState.value === "running") actionState.value = "done"; }
  catch (error) { actionState.value = "failed"; notice.value = error instanceof Error ? error.message : "Settings action failed."; }
  finally { busy.value = false; }
}
async function operation<T>(method: string, params: Record<string, unknown> = {}): Promise<T> {
  const job = await bridge.request<{ operationId: string }>(method, params);
  for (let index = 0; index < 600; index++) {
    const state = await bridge.request<{ complete: boolean; result: T }>("workspace.operation", job);
    if (state.complete) return state.result;
    await new Promise(resolve => window.setTimeout(resolve, 500));
  }
  throw new Error("The operation is taking longer than expected. Check its status before trying again.");
}
async function load() {
  const state = await bridge.request<{ preferences: Preferences; bindings: Binding[]; currentVersion: string; nativeRuffleAvailable: boolean; gameEngineAtStartup: number }>("settings.load");
  gameEngineAtStartup.value = state.gameEngineAtStartup;
  nativeRuffleAvailable.value = state.nativeRuffleAvailable; preferences.value = state.preferences; bindings.value = state.bindings; currentVersion.value = state.currentVersion; dirty.value = false;
}
async function save() {
  const result = await bridge.request<{ saved?: boolean; cancelled?: boolean; message: string }>("settings.save", { preferences: preferences.value, bindings: bindings.value });
  notice.value = result.cancelled ? "Settings were not changed." : result.message;
  if (result.cancelled) actionState.value = "cancelled";
  if (result.saved) dirty.value = false;
}
async function restartSavedEngine() {
  const result = await bridge.request<{ cancelled?: boolean }>("settings.restart");
  if (result.cancelled) notice.value = "Restart cancelled.";
}
async function redoOnboarding() {
  await bridge.request("settings.onboarding.reset");
  emit("onboarding");
}
function capture(event: KeyboardEvent, binding: Binding) {
  if (event.key === "Tab") return;
  event.preventDefault(); event.stopPropagation();
  if (["Control", "Shift", "Alt", "Meta"].includes(event.key) || event.metaKey) return;
  if (["Backspace", "Delete"].includes(event.key) && !event.ctrlKey && !event.altKey && !event.shiftKey) {
    binding.key = 0; binding.modifiers = 0; binding.display = "None";
  } else {
    binding.key = event.keyCode;
    binding.modifiers = (event.ctrlKey ? 131072 : 0) | (event.shiftKey ? 65536 : 0) | (event.altKey ? 262144 : 0);
    binding.display = [event.ctrlKey ? "Ctrl" : "", event.altKey ? "Alt" : "", event.shiftKey ? "Shift" : "", event.key.length === 1 ? event.key.toUpperCase() : event.key].filter(Boolean).join("+");
  }
  dirty.value = true;
}
function focus(editing: boolean) { void bridge.request("workspace.focus", { editing }).catch(() => undefined); }
function multiClientChanged() { if (preferences.value && !preferences.value.EnableMultiClient) preferences.value.AllowUnlimitedClients = false; }
async function copyReport() { await navigator.clipboard.writeText(report.value); notice.value = "Report copied."; }
async function refreshLogs() { notice.value = "Creating a privacy-filtered support report…"; report.value = (await operation<{ report: string }>("settings.logs")).report; notice.value = "Report ready. Review it before sharing."; }
async function refreshReleases() {
  notice.value = "Loading verified official releases…";
  releases.value = (await operation<{ releases: Release[] }>("settings.releases")).releases;
  notice.value = releases.value.length ? "Choose an official release to update or downgrade." : "No verified releases are available.";
}
async function advanced(method: string) {
  const result = await bridge.request<{ cancelled?: boolean }>(method);
  notice.value = result.cancelled ? "Action cancelled." : "Action completed.";
  if (result.cancelled) actionState.value = "cancelled";
}
watch(() => props.tab, tab => {
  if (tab === "logs" && !report.value) void perform(refreshLogs);
  if (tab === "version" && !releases.value.length) void perform(refreshReleases);
});
onMounted(() => void perform(async () => { await load(); if (props.tab === "logs") await refreshLogs(); if (props.tab === "version") await refreshReleases(); }));
</script>

<template>
  <section class="workbench-panel modern-settings" aria-label="Modern settings">
    <header class="workbench-title"><div><span class="eyebrow">Application settings</span><h1>{{ { general: 'General', performance: 'Performance', keys: 'Key Bindings', advanced: 'Advanced', logs: 'Logs', version: 'Version' }[tab] }}</h1></div><span>v{{ currentVersion }}</span></header>
    <p class="studio-notice" role="status"><StatusMark v-if="busy || notice" :status="actionState" :label="notice || 'Loading preferences…'" :size="15" :font-size="11" color="var(--muted)" /><span v-else>Preferences are shared with the legacy Settings window.</span></p>
    <form v-if="preferences" @submit.prevent="perform(save, 'Saving settings…')" @change="dirty = true">
      <fieldset :disabled="busy">
        <template v-if="tab === 'general'">
          <label class="setting-row"><span><strong>Application interface</strong><small>Applies after restart. Running clients are not restarted automatically.</small></span><select v-model.number="preferences.InterfaceMode"><option :value="0">Legacy UI</option><option :value="1">Modern UI</option></select></label>
          <div class="setting-row"><span><strong>First-open setup</strong><small>{{ dirty ? 'Save or reload your pending settings before redoing setup.' : 'Review interface, experimental options, engine and rendering preferences again.' }}</small></span><button type="button" :disabled="dirty" @click="perform(redoOnboarding)">Redo onboarding</button></div>
          <label class="setting-row"><span><strong>Open AQW login on startup</strong><small>Skip Home on the next launch.</small></span><SettingsSwitch v-model="preferences.SkipHomePage" label="Open AQW login on startup" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Hide device stats</strong><small>Hide CPU, uptime, and network status.</small></span><SettingsSwitch v-model="preferences.HideDeviceStats" label="Hide device stats" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Confirm before closing</strong><small>Keep confirmation for active game and bot sessions.</small></span><SettingsSwitch v-model="preferences.ConfirmOnClose" label="Confirm before closing" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Minimize to tray</strong><small>Keep Grimoire running in the notification area.</small></span><SettingsSwitch v-model="preferences.MinimizeToTray" label="Minimize to tray" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Enable multi-client mode</strong><small>Experimental; up to six independent clients. Restart after changing launch behavior.</small></span><SettingsSwitch v-model="preferences.EnableMultiClient" label="Enable multi-client mode" @change="dirty = true; multiClientChanged()" /></label>
        </template>
        <template v-else-if="tab === 'performance'">
          <label class="setting-row"><span><strong>AQW engine</strong><small>Requires a full application restart.</small></span><select v-model.number="preferences.GameEngine"><option :value="0">Flash.ocx (recommended)</option><option v-if="nativeRuffleAvailable" :value="1">Ruffle Beta (native)</option></select></label>
          <div v-if="preferences.GameEngine !== gameEngineAtStartup" class="setting-row"><span><strong>Restart required</strong><small>Save your changes before restarting.</small></span><button type="button" :disabled="dirty || busy" @click="perform(restartSavedEngine)">Restart with saved engine</button></div>
          <label class="setting-row"><span><strong>Flash rendering profile</strong><small>GPU presentation can cause graphical artifacts on some systems.</small></span><select v-model.number="preferences.RenderingProfile"><option :value="0">Automatic</option><option :value="1">Direct</option><option :value="2">GPU (experimental)</option></select></label>
          <label class="setting-row"><span><strong>Flash render quality</strong></span><select v-model.number="preferences.RenderQuality"><option :value="0">Automatic</option><option :value="1">High</option><option :value="2">Medium</option><option :value="3">Low</option></select></label>
          <label class="setting-row"><span><strong>Ruffle renderer</strong><small>The native engine chooses a supported GPU backend.</small></span><select :value="0" disabled><option :value="0">Automatic (native GPU)</option></select></label>
          <label class="setting-row"><span><strong>Ruffle quality</strong><small>New Ruffle clients only. Automatic uses the runtime default. The game may change quality.</small></span><select v-model.number="preferences.RuffleQuality" :disabled="preferences.GameEngine !== 1"><option :value="0">Automatic</option><option :value="1">High</option><option :value="2">Medium</option><option :value="3">Low</option><option :value="4">Best</option></select></label>
          <label class="setting-row"><span><strong>Use active-client frame rate</strong></span><SettingsSwitch v-model="preferences.UseActiveClientFrameRate" label="Use active-client frame rate" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Active-client FPS</strong><small>1–240 frames per second.</small></span><input v-model.number="preferences.ActiveClientFramesPerSecond" type="number" min="1" max="240" :disabled="!preferences.UseActiveClientFrameRate" /></label>
          <label class="setting-row"><span><strong>Throttle inactive clients</strong></span><SettingsSwitch v-model="preferences.ThrottleInactiveClients" label="Throttle inactive clients" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Inactive-client FPS</strong><small>1–60 frames per second.</small></span><input v-model.number="preferences.InactiveClientFramesPerSecond" type="number" min="1" max="60" :disabled="!preferences.ThrottleInactiveClients" /></label>
        </template>
        <template v-else-if="tab === 'keys'">
          <p>Focus a shortcut field and press a key or combination. Backspace/Delete clears it. Changes apply when saved.</p>
          <label v-for="binding in bindings" :key="binding.action" class="setting-row"><span><strong>{{ binding.label }}</strong></span><input :value="binding.display" readonly :aria-label="binding.label + ' shortcut'" @focus="focus(true)" @blur="focus(false)" @keydown="capture($event, binding)" /></label>
          <button type="button" @click="bindings.forEach(item => { item.key = item.defaultKey; item.modifiers = 0; item.display = 'F' + (item.defaultKey - 111); }); dirty = true">Restore defaults</button>
        </template>
        <template v-else-if="tab === 'advanced'">
          <label class="setting-row"><span><strong>Testing / experimental updates</strong><small>Include GitHub prereleases when checking for updates.</small></span><SettingsSwitch v-model="preferences.UsePrereleaseUpdates" label="Testing / experimental updates" @change="dirty = true" /></label>
          <label class="setting-row"><span><strong>Remove the six-client safety limit</strong><small>Requires multi-client mode. Each client consumes more 32-bit process resources.</small></span><SettingsSwitch v-model="preferences.AllowUnlimitedClients" label="Remove the six-client safety limit" :disabled="!preferences.EnableMultiClient" @change="dirty = true" /></label>
          <div class="setting-row"><span><strong>Delete character information</strong><small>Remove saved accounts and encrypted passwords. Confirmation required.</small></span><button type="button" class="danger" @click="perform(() => advanced('settings.deleteCredentials'))">Delete credentials</button></div>
          <div class="setting-row"><span><strong>Full reset</strong><small>Reset app data and restart. Bot folders and saved plugin source projects are preserved.</small></span><button type="button" class="danger" @click="perform(() => advanced('settings.reset'))">Full reset</button></div>
          <div class="setting-row"><span><strong>Check for an update</strong><small>Uses the saved stable/experimental release channel.</small></span><button type="button" @click="perform(async () => { const result = await operation<{version: string}>('settings.checkUpdate'); notice = result.version ? 'Available version: ' + result.version : 'You have the latest release on your selected channel.'; })">Check now</button></div>
        </template>
        <template v-else-if="tab === 'logs'">
          <p>Device information and logs are privacy-filtered. Review the report before sharing it.</p>
          <div class="workbench-actions"><button type="button" @click="perform(refreshLogs)">Refresh report</button><button type="button" :disabled="!report" @click="perform(copyReport)">Copy report</button><button type="button" @click="perform(() => advanced('settings.openDiagnostics'))">Open diagnostics folder</button></div>
          <textarea class="support-report" :value="report" readonly aria-label="Privacy-filtered support report"></textarea>
        </template>
        <template v-else-if="tab === 'version'">
          <p>Installed version: <strong>{{ currentVersion }}</strong>. Select a verified official release to update or downgrade. Existing client-close confirmations and payload checks remain active.</p>
          <div class="workbench-actions"><button type="button" @click="perform(refreshReleases)">Refresh releases</button></div>
          <div class="version-table-wrap"><table class="version-table" aria-label="Available versions"><thead><tr><th>Version</th><th>Channel</th><th>Status</th><th>Action</th></tr></thead><tbody><tr v-for="release in releases" :key="release.tag"><th scope="row">{{ release.version }}</th><td>{{ release.prerelease ? 'Experimental' : 'Stable' }}</td><td>{{ release.refresh ? 'Refreshed prerelease' : release.current ? 'Installed' : release.canInstall ? 'Available' : 'Unavailable' }}</td><td><button type="button" :aria-label="'Use version ' + release.version" :disabled="busy || release.current || !release.canInstall" @click="perform(async () => { notice = 'Downloading and verifying the selected release…'; const result = await operation<{installed: boolean}>('settings.install', { tag: release.tag }); notice = result.installed ? 'Release prepared.' : 'Installation cancelled.'; })">{{ release.refresh ? 'Refresh prerelease' : release.current ? 'Installed' : 'Use selected version' }}</button></td></tr></tbody></table></div>
          <p v-if="!busy && !releases.length">No verified versions are available. Refresh releases to retry.</p>
        </template>
      </fieldset>
      <footer v-if="!['logs', 'version'].includes(tab)" class="settings-save"><span>{{ dirty ? 'You have unsaved changes.' : 'Settings are up to date.' }}</span><button class="primary" type="submit" :disabled="busy">Save settings</button></footer>
    </form>
  </section>
</template>

<style scoped>
.modern-settings { --settings-control-width:230px; }
.modern-settings .setting-row > :is(select, input:not([type=checkbox]), button),
.modern-settings .workbench-actions > button, .modern-settings .settings-save > button,
.modern-settings fieldset > button, .version-table button { width:var(--settings-control-width); min-width:var(--settings-control-width); max-width:var(--settings-control-width); height:34px; box-sizing:border-box; flex:0 0 var(--settings-control-width); }
.modern-settings .setting-row > span:first-child { min-width:0; flex:1; }
.modern-settings .setting-row > .settings-toggle { flex:0 0 auto; margin-left:auto; }
.modern-settings .workbench-actions { flex-wrap:wrap; }
.version-table-wrap { width:100%; overflow:auto; margin-top:14px; }
.version-table { width:100%; border-collapse:collapse; text-align:left; font-size:12px; }
.version-table :is(th,td) { padding:10px; border-bottom:1px solid var(--border); }
.version-table thead { color:var(--muted); font-size:10px; text-transform:uppercase; }
.version-table td:last-child, .version-table th:last-child { text-align:right; }
</style>
