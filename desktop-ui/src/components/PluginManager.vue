<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';
import { FolderOpen, Plug, RefreshCw, X } from '@lucide/vue';
import { bridge } from '../bridge';
import { useAppStore } from '../stores/app';
interface Plugin { id: string; name: string; description: string; author: string; official: boolean; available: boolean; loaded: boolean; state: string; sessionId: string | null }
interface Catalog { plugins: Plugin[]; cancelled?: boolean }
const emit = defineEmits<{ close: [] }>();
const store = useAppStore();
const plugins = ref<Plugin[]>([]), loading = ref(true), busy = ref(false), error = ref(''), notice = ref('');
const target = ref(store.snapshot.activeSessionId ?? '');
const dialog = ref<HTMLElement>(), closeButton = ref<HTMLButtonElement>();
const official = computed(() => plugins.value.filter(plugin => plugin.official));
const custom = computed(() => plugins.value.filter(plugin => !plugin.official));
const hasTarget = computed(() => store.snapshot.sessions.some(session => session.id === target.value));
let alive = true, polling = false, timer = 0, generation = 0;
function accept(state: Catalog) { if (alive && !state.cancelled) plugins.value = state.plugins; }
function clientTitle(id: string | null) { return store.snapshot.sessions.find(session => session.id === id)?.title ?? 'Client closed'; }
async function refresh(quiet = false) {
  if (polling || busy.value) return;
  const requestGeneration = generation;
  polling = true;
  try { const state = await bridge.request<Catalog>('plugins.manager.state'); if (requestGeneration === generation) { accept(state); if (!quiet) error.value = ''; } }
  catch (failure) { if (alive && !quiet && requestGeneration === generation) error.value = failure instanceof Error ? failure.message : 'Plugins could not load.'; }
  finally { polling = false; if (alive) loading.value = false; }
}
async function action(method: string, plugin?: Plugin) {
  if (busy.value) return;
  generation++;
  busy.value = true; error.value = ''; notice.value = '';
  try {
    const state = await bridge.request<Catalog>(method, plugin ? { pluginId: plugin.id, sessionId: hasTarget.value ? target.value : undefined } : {});
    accept(state);
    if (!state.cancelled) notice.value = method.endsWith('browse') ? 'DLL added. Select Load when ready.'
      : method.endsWith('load') && !method.endsWith('unload') ? `${plugin?.name} loaded.`
      : 'Unload requested. If stopping, choose Unload again after the run finishes.';
  } catch (failure) { if (alive) error.value = failure instanceof Error ? failure.message : 'The plugin action failed.'; }
  finally { if (alive) busy.value = false; }
}
function keydown(event: KeyboardEvent) {
  if (event.key === 'Escape') { event.preventDefault(); event.stopImmediatePropagation(); if (!busy.value) emit('close'); }
  if (event.key !== 'Tab') return;
  const controls = [...(dialog.value?.querySelectorAll<HTMLElement>('button:not(:disabled), select:not(:disabled), [tabindex="0"]') ?? [])].filter(control => control.getClientRects().length);
  const first = controls[0], last = controls[controls.length - 1];
  if (event.shiftKey && (document.activeElement === first || !dialog.value?.contains(document.activeElement))) { event.preventDefault(); last?.focus(); }
  else if (!event.shiftKey && (document.activeElement === last || !dialog.value?.contains(document.activeElement))) { event.preventDefault(); first?.focus(); }
}
onMounted(async () => {
  document.addEventListener('keydown', keydown, true);
  await nextTick(); closeButton.value?.focus(); await refresh();
  if (alive) timer = window.setInterval(() => { if (!document.hidden) void refresh(true); }, 1200);
});
onBeforeUnmount(() => { alive = false; window.clearInterval(timer); document.removeEventListener('keydown', keydown, true); });
</script>

<template>
  <div class="plugin-manager-overlay" @mousedown.self="!busy && emit('close')">
    <section ref="dialog" class="plugin-manager-drawer" role="dialog" aria-modal="true" aria-label="Plugin Manager" :aria-busy="busy || loading">
      <header class="plugin-manager-heading"><Plug :size="18" /><div><h1>Plugin Manager</h1><p>Official plugins and your loaded DLLs</p></div><button ref="closeButton" class="plugin-manager-icon" type="button" aria-label="Close Plugin Manager" :disabled="busy" @click="emit('close')"><X :size="16" /></button></header>
      <div class="plugin-manager-toolbar">
        <label>Client<select v-model="target" aria-label="Plugin client" :disabled="busy"><option value="">Select a client</option><option v-for="session in store.snapshot.sessions" :key="session.id" :value="session.id">{{ session.title }}</option></select></label>
        <button type="button" :disabled="busy || loading" @click="action('plugins.manager.browse')"><FolderOpen :size="14" />Browse DLL</button>
        <button class="plugin-manager-icon" type="button" aria-label="Refresh plugins" :disabled="busy || loading" @click="refresh()"><RefreshCw :size="14" /></button>
      </div>
      <p v-if="error" class="plugin-manager-feedback error" role="alert">{{ error }} <button type="button" :disabled="busy" @click="refresh()">Retry</button></p>
      <p v-else-if="notice" class="plugin-manager-feedback" role="status">{{ notice }}</p>
      <div class="plugin-manager-content">
        <p v-if="loading" class="plugin-manager-empty" role="status">Loading plugins…</p>
        <template v-else>
          <section aria-label="Official plugins"><h2>Official plugins</h2>
            <p v-if="!official.length" class="plugin-manager-empty">No official plugins are available in this build.</p>
            <article v-for="plugin in official" :key="plugin.id" class="plugin-manager-row">
              <div class="plugin-manager-copy"><h3>{{ plugin.name }}<span :class="{ running: plugin.loaded }">{{ plugin.state }}</span></h3><p>{{ plugin.description }}</p>
                <small v-if="plugin.loaded && plugin.sessionId">Bound to {{ clientTitle(plugin.sessionId) }}</small>
                <small v-else-if="!plugin.available">Bundled DLL missing. Use a complete Grimoire package.</small>
                <small v-else-if="!hasTarget">Choose a client to load this plugin.</small>
                <small v-else-if="plugin.state === 'Failed'">Plugin failed. Unload it before trying again.</small>
                <small v-else-if="plugin.id === 'official-mcp'">Load, then choose Start server in its window.</small>
              </div>
              <button type="button" :aria-label="`${plugin.loaded ? 'Unload' : 'Load'} ${plugin.name}`" :disabled="busy || (!plugin.loaded && (!plugin.available || !hasTarget)) || plugin.state === 'Stopping'" @click="action(plugin.loaded ? 'plugins.manager.unload' : 'plugins.manager.load', plugin)">{{ plugin.loaded ? 'Unload' : 'Load' }}</button>
            </article>
          </section>
          <section aria-label="Your DLLs"><h2>Your DLLs</h2><p v-if="!custom.length" class="plugin-manager-empty">No custom DLLs selected. Browse to add a trusted plugin.</p>
            <article v-for="plugin in custom" :key="plugin.id" class="plugin-manager-row">
              <div class="plugin-manager-copy"><h3>{{ plugin.name }}<span :class="{ running: plugin.loaded }">{{ plugin.state }}</span></h3><p v-if="plugin.description">{{ plugin.description }}</p><small>{{ plugin.author || 'Select a client for SDK plugins.' }}</small></div>
              <button type="button" :aria-label="`${plugin.loaded ? 'Unload' : 'Load'} ${plugin.name}`" :disabled="busy || (!plugin.loaded && !plugin.available) || plugin.state === 'Stopping'" @click="action(plugin.loaded ? 'plugins.manager.unload' : 'plugins.manager.load', plugin)">{{ plugin.loaded ? 'Unload' : 'Load' }}</button>
            </article>
          </section>
        </template>
      </div>
      <footer>Plugins run with Grimoire's permissions. Load DLLs you trust. Closing this drawer leaves loaded plugins running.</footer>
    </section>
  </div>
</template>

<style scoped>
.plugin-manager-overlay { position: fixed; z-index: 90; inset: 52px 0 32px 196px; display: flex; background: #02040829; }
.plugin-manager-drawer { display: flex; flex-direction: column; width: min(720px, calc(100% - 48px)); min-width: 0; height: 100%; overflow: hidden; color: var(--text); border: 1px solid #45435088; border-left: 2px solid var(--accent); border-radius: 0 10px 10px 0; background: var(--surface-1); box-shadow: 16px 0 48px #0008; font-size: 12px; }
.plugin-manager-drawer button { display: inline-flex; justify-content: center; align-items: center; flex-shrink: 0; gap: 5px; min-height: 30px; padding: 4px 10px; color: var(--text); border: 1px solid var(--border); border-radius: 4px; background: var(--surface-2); font: inherit; cursor: pointer; }
.plugin-manager-drawer button:hover { background: var(--surface-3); }
.plugin-manager-drawer button:focus-visible, .plugin-manager-drawer select:focus-visible { outline: 2px solid var(--accent-strong); outline-offset: 2px; }
.plugin-manager-drawer button:disabled { opacity: .45; cursor: not-allowed; }
.plugin-manager-drawer .plugin-manager-icon { width: 30px; padding: 4px; }
.plugin-manager-heading { display: flex; align-items: center; gap: 10px; padding: 12px 16px; border-bottom: 1px solid var(--border); }
.plugin-manager-heading > svg { color: var(--accent-strong); }
.plugin-manager-heading > div { flex: 1; min-width: 0; }
.plugin-manager-heading h1 { margin: 0; font-size: 14px; }
.plugin-manager-heading p { margin: 3px 0 0; color: var(--muted); font-size: 11px; }
.plugin-manager-toolbar { display: flex; align-items: end; gap: 8px; padding: 10px 16px; border-bottom: 1px solid var(--border); }
.plugin-manager-toolbar label { display: grid; gap: 5px; flex: 1; min-width: 0; color: var(--muted); font-size: 10px; }
.plugin-manager-toolbar select { width: 100%; height: 30px; padding: 4px 7px; color: var(--text); border: 1px solid var(--border); border-radius: 4px; background: var(--surface-2); font: inherit; }
.plugin-manager-content { flex: 1; min-height: 0; overflow-y: auto; padding: 14px 16px; }
.plugin-manager-content section + section { margin-top: 24px; }
.plugin-manager-content h2 { margin: 0 0 5px; color: var(--muted); font-size: 11px; font-weight: 500; }
.plugin-manager-row { display: flex; align-items: center; gap: 14px; padding: 14px 0; border-bottom: 1px solid var(--border); }
.plugin-manager-copy { flex: 1; min-width: 0; }
.plugin-manager-copy h3 { display: flex; flex-wrap: wrap; align-items: center; gap: 9px; margin: 0; font-size: 13px; }
.plugin-manager-copy h3 span { color: var(--muted); font-size: 10px; font-weight: 400; }
.plugin-manager-copy h3 span.running { color: var(--success); }
.plugin-manager-copy p { margin: 7px 0 0; line-height: 1.55; color: var(--muted); }
.plugin-manager-copy small { display: block; margin-top: 6px; color: var(--muted); font-size: 10px; }
.plugin-manager-empty { margin: 0; padding: 12px 0; color: var(--muted); line-height: 1.6; }
.plugin-manager-feedback { margin: 0; padding: 8px 16px; color: var(--success); border-bottom: 1px solid var(--border); font-size: 11px; }
.plugin-manager-feedback.error { color: var(--danger); }
.plugin-manager-drawer footer { padding: 9px 16px; color: var(--muted); border-top: 1px solid var(--border); font-size: 10px; line-height: 1.5; }
@media (max-width:1099px) { .plugin-manager-overlay { left: 56px; } }
.plugin-manager-enter-active, .plugin-manager-leave-active { transition: opacity .18s ease; }
.plugin-manager-enter-active .plugin-manager-drawer, .plugin-manager-leave-active .plugin-manager-drawer { transition: transform .22s ease; }
.plugin-manager-enter-from, .plugin-manager-leave-to { opacity: 0; }
.plugin-manager-enter-from .plugin-manager-drawer, .plugin-manager-leave-to .plugin-manager-drawer { transform: translateX(-100%); }
@media (prefers-reduced-motion:reduce) { .plugin-manager-drawer { backdrop-filter: none; } .plugin-manager-enter-active, .plugin-manager-leave-active, .plugin-manager-enter-active .plugin-manager-drawer, .plugin-manager-leave-active .plugin-manager-drawer { transition: none; } }
</style>
