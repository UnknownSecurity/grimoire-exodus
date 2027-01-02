<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from "vue";
import { AlertTriangle, X } from "@lucide/vue";
import { bridge } from "../bridge";
import Stepper, { Step } from "./vue-bits/Stepper.vue";
import SettingsSwitch from "./SettingsSwitch.vue";

const emit = defineEmits<{ completed: [] }>();
const emblemUrl = "/Brand/grimoire-emblem.png";
const dialog = ref<HTMLDialogElement>();
const step = ref(1);
const loading = ref(true);
const loaded = ref(false);
const busy = ref(false);
const error = ref("");
const saved = ref(false);
const restartRequired = ref(false);
const nativeRuffleAvailable = ref(false);
const choices = ref({ interfaceMode: 1, enableMultiClient: false, usePrereleaseUpdates: false, gameEngine: 0, renderingProfile: 0 });
const profile = computed(() => ["Automatic", "Direct", "GPU"][choices.value.renderingProfile]);

async function load() {
  loading.value = true;
  error.value = "";
  try {
    const { preferences: p, nativeRuffleAvailable: available } = await bridge.request<{ nativeRuffleAvailable: boolean; preferences: {
      InterfaceMode: number; EnableMultiClient: boolean; UsePrereleaseUpdates: boolean; GameEngine: number; RenderingProfile: number;
    } }>("settings.onboarding.load");
    choices.value = { interfaceMode: p.InterfaceMode, enableMultiClient: p.EnableMultiClient,
      usePrereleaseUpdates: p.UsePrereleaseUpdates, gameEngine: p.GameEngine, renderingProfile: p.RenderingProfile };
    nativeRuffleAvailable.value = available;
    loaded.value = true;
  } catch (reason) { error.value = reason instanceof Error ? reason.message : "Setup could not load your settings."; }
  finally { loading.value = false; }
}

async function finish() {
  if (busy.value || saved.value) return;
  busy.value = true;
  error.value = "";
  try {
    const result = await bridge.request<{ saved: boolean; restartRequired: boolean }>("settings.onboarding.complete", choices.value);
    if (!result.saved) throw new Error("Setup was not saved. Please try again.");
    saved.value = true;
    restartRequired.value = result.restartRequired;
    if (!result.restartRequired) emit("completed");
    else { await nextTick(); dialog.value?.querySelector<HTMLHeadingElement>("h1")?.focus(); }
  } catch (reason) { error.value = reason instanceof Error ? reason.message : "Setup could not be saved. Please try again."; }
  finally { busy.value = false; }
}

async function restart() {
  busy.value = true;
  error.value = "";
  try {
    const result = await bridge.request<{ cancelled?: boolean }>("settings.onboarding.restart");
    if (result.cancelled) error.value = "Restart cancelled. Your choices are saved and will apply on your next launch.";
  } catch (reason) { error.value = reason instanceof Error ? reason.message : "Restart failed. Close and reopen Grimoire to apply your choices."; }
  finally { busy.value = false; }
}

function closeWindow() { void bridge.request("window.close").catch(reason => { error.value = String(reason.message || reason); }); }
onMounted(() => { dialog.value?.showModal(); void load(); });
</script>

<template>
  <dialog ref="dialog" class="onboarding-screen" aria-labelledby="onboarding-title" @cancel.prevent>
    <header class="onboarding-chrome">
      <span><img :src="emblemUrl" alt="" />Grimoire Exodus</span>
      <button type="button" aria-label="Close Grimoire" @click="closeWindow"><X :size="18" /></button>
    </header>
    <main class="onboarding-content">
      <div class="onboarding-intro">
        <span class="eyebrow">Make yourself at home</span>
        <h1 id="onboarding-title" tabindex="-1">{{ saved ? 'Your setup is saved' : 'Set up Grimoire Exodus' }}</h1>
        <p>{{ saved ? 'A restart is required to apply your interface or game engine.' : 'Choose how Grimoire looks and runs. You can change these choices in Settings.' }}</p>
      </div>
      <p v-if="loading" role="status">Loading your settings…</p>
      <div v-else-if="saved" class="onboarding-saved">
        <p>Restart when you’re ready. Active clients will close and running bots will stop.</p>
        <div class="onboarding-actions"><button type="button" :disabled="busy" @click="emit('completed')">Continue for now</button><button v-if="restartRequired" class="onboarding-primary" type="button" :disabled="busy" @click="restart">Restart now</button></div>
      </div>
      <Stepper v-else-if="loaded" :step="step" :width="680" :frame="false" :radius="12" accent-color="#a855f7"
        linear :disable-step-indicators="busy" :next-button-props="{ disabled: busy }" :back-button-props="{ disabled: busy }"
        :complete-button-text="busy ? 'Saving…' : 'Finish setup'" @step-change="value => { step = value; error = ''; }" @final-step-completed="finish">
        <Step title="Interface">
          <h2>Which interface feels right?</h2>
          <p>Setup always uses Modern UI. Your choice takes effect after setup.</p>
          <fieldset class="onboarding-options" :disabled="busy"><legend class="sr-only">Application interface</legend>
            <label><input v-model="choices.interfaceMode" type="radio" :value="1" name="interface" /><span><strong>Modern UI <small>Recommended</small></strong><span>A unified workspace with modern navigation and settings.</span></span></label>
            <label><input v-model="choices.interfaceMode" type="radio" :value="0" name="interface" /><span><strong>Legacy UI</strong><span>The classic desktop interface. Requires an app restart.</span></span></label>
          </fieldset>
        </Step>
        <Step title="Experimental">
          <h2>Try experimental features?</h2>
          <p>Both options are off by default. Enable only what you want to try.</p>
          <div class="onboarding-toggle"><span><strong>Multi-client mode</strong><small>Open up to six independent game clients. Uses more memory.</small></span><SettingsSwitch v-model="choices.enableMultiClient" label="Enable multi-client mode" :disabled="busy" /></div>
          <div class="onboarding-toggle"><span><strong>Experimental updates</strong><small>Include prereleases in update checks. These builds may contain regressions.</small></span><SettingsSwitch v-model="choices.usePrereleaseUpdates" label="Enable experimental updates" :disabled="busy" /></div>
        </Step>
        <Step title="Game engine">
          <h2>How should AQW run?</h2>
          <p>Your game engine takes effect after a full application restart.</p>
          <fieldset class="onboarding-options" :disabled="busy"><legend class="sr-only">Game engine</legend>
            <label><input v-model="choices.gameEngine" type="radio" :value="0" name="engine" /><span><strong>Flash.ocx <small>Recommended</small></strong><span>The established runtime for game and bot compatibility.</span></span></label>
            <label v-if="nativeRuffleAvailable"><input v-model="choices.gameEngine" type="radio" :value="1" name="engine" /><span><strong>Ruffle <small>Beta · Native</small></strong><span>An alternative runtime. Game and bot behavior may differ.</span></span></label>
          </fieldset>
          <p v-if="choices.gameEngine === 1" class="onboarding-warning" role="status"><AlertTriangle :size="18" />Ruffle Beta is under active testing. Rendering, busy-room performance, and bot behavior may differ. Switching engines requires an application restart.</p>
        </Step>
        <Step title="Rendering">
          <h2>Choose a Flash rendering profile</h2>
          <p>{{ choices.gameEngine === 1 ? 'Ruffle uses its own renderer. This preference is kept for future Flash clients.' : 'Automatic is the recommended starting point. Changes apply to new Flash clients.' }}</p>
          <label class="onboarding-select">Flash rendering profile<select v-model.number="choices.renderingProfile" :disabled="busy"><option :value="0">Automatic (recommended)</option><option :value="1">Direct (experimental)</option><option :value="2">GPU (experimental)</option></select></label>
          <p v-if="choices.renderingProfile !== 0" class="onboarding-warning"><AlertTriangle :size="18" />{{ choices.renderingProfile === 2 ? 'GPU presentation can cause corrupted graphics, lag or driver instability on some systems.' : 'Direct presentation is experimental and may behave differently across systems.' }} Choose Automatic if you encounter issues.</p>
        </Step>
        <Step title="Review">
          <h2>Ready to make it yours?</h2>
          <p>Review your choices before saving.</p>
          <dl class="onboarding-review"><div><dt>Interface</dt><dd>{{ choices.interfaceMode === 1 ? 'Modern UI' : 'Legacy UI · restart required' }}</dd></div><div><dt>Multi-client mode</dt><dd>{{ choices.enableMultiClient ? 'Enabled' : 'Off' }}</dd></div><div><dt>Experimental updates</dt><dd>{{ choices.usePrereleaseUpdates ? 'Enabled' : 'Off' }}</dd></div><div><dt>Game engine</dt><dd>{{ choices.gameEngine === 0 ? 'Flash.ocx' : 'Ruffle · not stable' }}</dd></div><div><dt>Flash rendering</dt><dd>{{ profile }}{{ choices.gameEngine === 1 ? ' · used with Flash only' : '' }}</dd></div></dl>
          <p v-if="choices.interfaceMode === 0" class="onboarding-warning">You’ll be asked to restart after saving to open Legacy UI.</p>
          <p class="onboarding-footnote">Existing clients keep their engine and rendering profile. You can redo setup from Settings.</p>
        </Step>
      </Stepper>
      <div v-if="error" class="onboarding-error" role="alert">{{ error }} <button v-if="!saved && step === 1" type="button" @click="load">Reload settings</button></div>
    </main>
  </dialog>
</template>

<style scoped>
.sr-only { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; overflow: hidden; clip: rect(0, 0, 0, 0); white-space: nowrap; border: 0; }
.onboarding-screen { position: fixed; inset: 0; width: 100%; height: 100%; max-width: none; max-height: none; margin: 0; padding: 0; border: 1px solid var(--border); background: var(--canvas); color: var(--text); overflow: auto; }
.onboarding-screen::backdrop { background: var(--canvas); }
.onboarding-chrome { position: sticky; top: 0; z-index: 5; height: 52px; display: flex; align-items: center; justify-content: space-between; padding-left: 20px; border-bottom: 1px solid var(--border); background: var(--canvas); }
.onboarding-chrome > span { display: flex; align-items: center; gap: 10px; font-size: 13px; font-weight: 600; }
.onboarding-chrome img { width: 27px; height: 27px; object-fit: contain; }
.onboarding-chrome button { display: grid; place-items: center; align-self: stretch; width: 48px; border: 0; background: transparent; color: var(--muted); }
.onboarding-chrome button:hover { background: var(--danger); color: white; }
.onboarding-content { width: min(100% - 48px, 680px); margin: 20px auto; }
.onboarding-intro { margin-bottom: 18px; }
.onboarding-intro h1 { margin: 8px 0; font-size: 28px; font-weight: 600; letter-spacing: -.6px; outline: none; }
.onboarding-content p { color: var(--muted); font-size: 13px; line-height: 1.6; }
.onboarding-content h2 { margin: 2px 0 8px; font-size: 21px; font-weight: 600; }
.onboarding-options { display: grid; gap: 10px; padding: 0; margin: 18px 0 0; border: 0; }
.onboarding-options label { display: flex; align-items: flex-start; gap: 12px; padding: 16px; border: 1px solid var(--border); border-radius: 8px; cursor: pointer; }
.onboarding-options label:has(input:checked) { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 8%, var(--surface-1)); }
.onboarding-options input { margin: 3px 0 0; accent-color: var(--accent); }
.onboarding-options label > span, .onboarding-toggle > span { display: grid; gap: 6px; }
.onboarding-options strong, .onboarding-toggle strong { font-size: 14px; font-weight: 600; }
.onboarding-options strong small { margin-left: 8px; color: var(--muted); font-size: 11px; font-weight: 400; }
.onboarding-options span > span, .onboarding-toggle small { color: var(--muted); font-size: 13px; line-height: 1.5; }
.onboarding-toggle { display: flex; align-items: center; justify-content: space-between; gap: 20px; padding: 18px 0; border-bottom: 1px solid var(--border); }
.onboarding-select { display: grid; gap: 10px; margin: 22px 0; font-size: 14px; }
.onboarding-select select { padding: 12px; border: 1px solid var(--border); border-radius: 6px; background: var(--surface-2); color: var(--text); font: inherit; }
.onboarding-content .onboarding-warning { display: flex; align-items: flex-start; gap: 9px; padding: 10px 12px; border-left: 2px solid var(--warning); background: color-mix(in srgb, var(--warning) 7%, var(--canvas)); color: var(--warning); }
.onboarding-warning svg { flex: none; margin-top: 2px; }
.onboarding-review { margin: 12px 0; font-size: 13px; }
.onboarding-review > div { display: flex; justify-content: space-between; gap: 18px; padding: 7px 0; border-bottom: 1px solid var(--border); }
.onboarding-review dt { color: var(--muted); }
.onboarding-review dd { margin: 0; text-align: right; }
.onboarding-content .onboarding-footnote { font-size: 12px; }
.onboarding-actions { display: flex; justify-content: flex-end; flex-wrap: wrap; gap: 12px; margin-top: 24px; }
.onboarding-actions button, .onboarding-error button { border: 1px solid var(--border); border-radius: 8px; background: var(--surface-2); color: var(--text); padding: 10px 16px; cursor: pointer; }
.onboarding-actions .onboarding-primary { background: var(--accent); border-color: var(--accent); color: #fff; }
.onboarding-error { margin-top: 16px; color: var(--danger); font-size: 13px; line-height: 1.6; }
.onboarding-error button { margin: 8px; }
.onboarding-content :deep(.stepper) { --stepper-ink: var(--text) !important; --stepper-muted: var(--muted) !important; }
.onboarding-content :deep(.stepper__body) { padding-top: 24px; }
@media (max-width: 540px) { .onboarding-content { width: calc(100% - 32px); margin-top: 20px; } .onboarding-intro h1 { font-size: 24px; } .onboarding-options strong small { display: block; margin: 4px 0 0; } }
</style>
