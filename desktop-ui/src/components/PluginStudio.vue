<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { CheckCheck, FileCode2, FolderOpen, Hammer, MoreHorizontal, Play, Save, Square, TestTube2, Download, Package } from "@lucide/vue";
import WarmTooltip, { WarmTooltipGroup } from "./vue-bits/WarmTooltip.vue";
import SettingsSwitch from "./SettingsSwitch.vue";
import StatusMark, { type StatusMarkStatus } from "./vue-bits/StatusMark.vue";
import { contentOperation } from "../homeContent";
import * as monaco from "monaco-editor/esm/vs/editor/editor.api";
import "monaco-editor/esm/vs/basic-languages/csharp/csharp.contribution";
import EditorWorker from "monaco-editor/esm/vs/editor/editor.worker?worker";
import { bridge } from "../bridge";
import { useAppStore } from "../stores/app";

interface Diagnostic { Id: string; Severity: string; Message: string; Line: number; Column: number; EndLine: number; EndColumn: number }
interface BuildStatus { complete: boolean; success: boolean; error?: string; diagnostics: Diagnostic[] }
interface RunStatus { state: string; output: string[]; runId?: string }
const store = useAppStore();
const container = ref<HTMLDivElement>();
const name = ref("MyPlugin");
const target = ref("");
const notice = ref("Loading your C# workspace…");
const busy = ref(false);
const dirty = ref(false);
const liveCheck = ref(true), checking = ref(false), lintNotice = ref(""), outputExpanded = ref(false), moreOpen = ref(false);
const diagnostics = ref<Diagnostic[]>([]);
const status = ref<RunStatus>({ state: "Idle", output: [] });
const runMarks: Record<string, StatusMarkStatus> = { Running: "running", Stopping: "running", Completed: "done", Failed: "failed", Stopped: "cancelled" };
const runMark = computed(() => runMarks[status.value.state] ?? "pending");
let editor: monaco.editor.IStandaloneCodeEditor | undefined;
let completion: monaco.IDisposable | undefined;
let timer = 0;
let alive = true;
let polling = false;
let initialSource = "";
let checkTimer = 0, checkGeneration = 0;

function showDiagnostics(items: Diagnostic[]) {
  diagnostics.value = items;
  const model = editor?.getModel();
  if (model) monaco.editor.setModelMarkers(model, "csharp", items.map(item => ({
    severity: item.Severity === "Error" ? monaco.MarkerSeverity.Error : item.Severity === "Warning" ? monaco.MarkerSeverity.Warning : monaco.MarkerSeverity.Info,
    message: `${item.Id}: ${item.Message}`, startLineNumber: item.Line, startColumn: item.Column,
    endLineNumber: item.EndLine, endColumn: Math.max(item.Column + 1, item.EndColumn)
  })));
}
async function check() {
  const generation = ++checkGeneration, source = editor?.getValue() ?? "", project = name.value;
  if (!source.trim()) { showDiagnostics([]); lintNotice.value = "Enter C# source to check."; return; }
  checking.value = true;
  try {
    const result = await contentOperation<{ diagnostics: Diagnostic[] }>("plugins.check", { name: project, source });
    if (!alive || generation !== checkGeneration || source !== editor?.getValue() || project !== name.value) return;
    showDiagnostics(result.diagnostics);
    lintNotice.value = result.diagnostics.length ? `${result.diagnostics.length} diagnostic${result.diagnostics.length === 1 ? '' : 's'}` : "No issues found";
  } catch (error) { if (alive && generation === checkGeneration) lintNotice.value = error instanceof Error ? error.message : "Code check failed."; }
  finally { if (generation === checkGeneration) checking.value = false; }
}
function scheduleCheck() {
  window.clearTimeout(checkTimer); ++checkGeneration; checking.value = false;
  showDiagnostics([]); lintNotice.value = liveCheck.value ? "Waiting to check…" : "Live check off";
  if (liveCheck.value) { checkTimer = window.setTimeout(() => void check(), 700); }
}
watch([name, liveCheck], scheduleCheck);

(globalThis as typeof globalThis & { MonacoEnvironment: object }).MonacoEnvironment = { getWorker: () => new EditorWorker() };

async function handle(action: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  try { await action(); } catch (error) { notice.value = error instanceof Error ? error.message : "The plugin action failed."; }
  finally { busy.value = false; }
}
async function compile(): Promise<string | undefined> {
  window.clearTimeout(checkTimer); ++checkGeneration; checking.value = false;
  notice.value = "Compiling C#…";
  const source = editor?.getValue() ?? "", project = name.value;
  const job = await bridge.request<{ buildId: string }>("plugins.compile", { name: project, source });
  for (let attempt = 0; alive && attempt < 180; attempt++) {
    const result = await bridge.request<BuildStatus>("plugins.buildStatus", job);
    if (result.complete) {
      if (source !== editor?.getValue() || project !== name.value) {
        notice.value = "Source changed during compilation. Compile again before testing, running or exporting.";
        return undefined;
      }
      showDiagnostics(result.diagnostics);
      if (!result.success) outputExpanded.value = true;
      notice.value = result.error || (result.success ? "Build succeeded. Ready to test, run or export." : "Build failed. Select a diagnostic to jump to its source.");
      return result.success ? job.buildId : undefined;
    }
    await new Promise(resolve => window.setTimeout(resolve, 250));
  }
  throw new Error("Compilation is still in progress. Try again shortly.");
}
async function run(test: boolean) {
  outputExpanded.value = true;
  if (!test && !(target.value || store.snapshot.activeSessionId)) throw new Error("Select an AQW client for Run.");
  const buildId = await compile();
  if (!buildId) return;
  await bridge.request(test ? "plugins.test" : "plugins.run", { buildId, sessionId: target.value || store.snapshot.activeSessionId });
  notice.value = test ? "Running your self-test with the simulated bot…" : "Running on the captured client. Stop requests cooperative cancellation.";
  await poll();
}
async function poll() {
  if (!alive || polling) return;
  polling = true;
  try { status.value = await bridge.request<RunStatus>("plugins.status"); } catch { /* Disconnection is reported by the next explicit action. */ }
  finally { polling = false; }
}
async function save() {
  await bridge.request("plugins.save", { name: name.value, source: editor?.getValue() ?? "" });
  initialSource = editor?.getValue() ?? ""; dirty.value = false; notice.value = "Draft saved on this device.";
}
async function importSource() {
  if (dirty.value) { await save(); }
  const imported = await bridge.request<{ cancelled?: boolean; source: string; name: string }>("plugins.import");
  if (!imported.cancelled) { name.value = imported.name; editor?.setValue(imported.source); notice.value = "Source imported. Save a draft to keep it."; }
}
async function openDraft() {
  if (dirty.value) throw new Error("Save this draft before opening another project. Then enter its project name and choose Open draft.");
  const project = await bridge.request<{ source: string }>("plugins.project", { name: name.value });
  initialSource = project.source; editor?.setValue(project.source); dirty.value = false;
  notice.value = "Draft opened. A new name starts from the SDK template.";
}
async function openExample(example: string) {
  if (dirty.value) throw new Error("Save this draft before opening an example.");
  const project = await bridge.request<{ name: string; source: string }>("plugins.project", { example });
  name.value = project.name; initialSource = project.source; editor?.setValue(project.source); dirty.value = false;
  notice.value = "Bot Run Monitor example opened. Test checks the simulator; Run observes the selected client. Save a draft to keep edits.";
}
async function exportDll() {
  const buildId = await compile();
  if (!buildId) return;
  const result = await bridge.request<{ cancelled?: boolean }>("plugins.export", { buildId });
  notice.value = result.cancelled ? "Export cancelled." : "DLL exported. Install through Plugin Manager; keep Grimoire.PluginSdk.dll available to external projects.";
}
function jump(item: Diagnostic) { editor?.revealLineInCenter(item.Line); editor?.setPosition({ lineNumber: item.Line, column: item.Column }); editor?.focus(); }
function focus(editing: boolean) { void bridge.request("workspace.focus", { editing }).catch(() => undefined); }

onMounted(async () => {
  try {
    const project = await bridge.request<{ source: string; name: string }>("plugins.project", { name: name.value });
    if (!alive || !container.value) return;
    initialSource = project.source;
    editor = monaco.editor.create(container.value, {
      value: project.source, language: "csharp", theme: "vs-dark", automaticLayout: true,
      minimap: { enabled: false }, fontSize: 13, tabSize: 4, scrollBeyondLastLine: false,
      fixedOverflowWidgets: true, accessibilitySupport: "on", ariaLabel: "C# plugin source editor",
      padding: { top: 12 }, wordWrap: "on"
    });
    editor.onDidChangeModelContent(() => { dirty.value = editor?.getValue() !== initialSource; scheduleCheck(); });
    editor.onDidFocusEditorText(() => focus(true)); editor.onDidBlurEditorText(() => focus(false));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => void handle(save));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => void handle(async () => { await compile(); }));
    editor.addCommand(monaco.KeyCode.F5, () => void handle(() => run(false)));
    editor.addCommand(monaco.KeyMod.Shift | monaco.KeyCode.F5, () => void handle(async () => { await bridge.request("plugins.stop"); await poll(); }));
    completion = monaco.languages.registerCompletionItemProvider("csharp", {
      triggerCharacters: ["."],
      provideCompletionItems(model, position) {
        const word = model.getWordUntilPosition(position);
        const prefix = model.getLineContent(position.lineNumber).slice(0, word.startColumn - 1);
        const items = prefix.endsWith("Context.Bot.")
          ? ["GetSnapshotAsync", "StartAsync", "StopAsync", "PauseAsync", "ResumeAsync", "LoadAsync"]
          : prefix.endsWith("Context.GetServices().Game.") ? ["GetSnapshotAsync"]
          : prefix.endsWith("Context.GetServices().Storage.") ? ["ReadTextAsync", "WriteTextAsync", "DeleteAsync"]
          : prefix.endsWith("Context.GetServices().") ? ["Game", "Storage", "LifetimeToken"]
          : prefix.endsWith("Context.GetAutomation().Maps.") ? ["GetLocationAsync", "JoinAsync", "JumpAsync", "WalkAsync"]
          : prefix.endsWith("Context.GetAutomation().Combat.") ? ["GetStateAsync", "KillAsync", "UseSkillAsync", "CancelTargetAsync", "RestAsync"]
          : prefix.endsWith("Context.GetAutomation().Items.") ? ["GetInventoryAsync", "GetTemporaryAsync", "EquipAsync", "PickupAsync", "GetMapItemAsync"]
          : prefix.endsWith("Context.GetAutomation().Bank.") ? ["LoadAsync", "ShowAsync", "GetItemsAsync", "DepositAsync", "WithdrawAsync", "SwapAsync"]
          : prefix.endsWith("Context.GetAutomation().Options.") ? ["GetAsync", "SetAsync", "GetWalkSpeedAsync", "SetWalkSpeedAsync"]
          : prefix.endsWith("Context.GetAutomation().Ui.") ? ["ShowAsync"]
          : prefix.endsWith("Context.GetAutomation().") ? ["Maps", "Combat", "Items", "Bank", "Options", "Ui"]
          : prefix.endsWith("Context.") ? ["Bot", "Log", "DelayAsync", "SessionId", "IsTestMode", "ApiVersion", "DataDirectory", "GetServices", "GetAutomation", "WaitForBotAsync", "WaitForGameAsync", "ObserveBotAsync"]
          : ["Context", "CancellationToken", "Task", "PluginBase", "PluginEntry", "RunAsync", "TestAsync", "GameSnapshot", "BotSnapshot", "IPluginServices", "PluginStorageLimits"];
        return { suggestions: items.map(label => ({ label, insertText: label,
          kind: monaco.languages.CompletionItemKind.Method, detail: "Grimoire Plugin SDK 1.2",
          range: new monaco.Range(position.lineNumber, word.startColumn, position.lineNumber, word.endColumn) })) };
      }
    });
    notice.value = "C# 7.3 · SDK completions · Ctrl+Enter compile · F5 run · Shift+F5 stop · Ctrl+S save";
    scheduleCheck();
    await poll(); timer = window.setInterval(() => void poll(), 750);
  } catch (error) { notice.value = error instanceof Error ? error.message : "Could not initialize the editor."; }
});
onBeforeUnmount(() => { alive = false; ++checkGeneration; window.clearTimeout(checkTimer); window.clearInterval(timer); completion?.dispose(); const model = editor?.getModel(); editor?.dispose(); model?.dispose(); focus(false); });
</script>

<template>
  <section class="workbench-panel plugin-studio" :class="{ 'output-expanded': outputExpanded }" aria-label="Plugin Studio">
    <header class="studio-heading"><h1>Plugin Studio <small>SDK 1.2</small></h1><label><SettingsSwitch v-model="liveCheck" label="Live C# checking" />Live check</label><span class="lint-status" role="status">{{ checking ? 'Checking…' : lintNotice }}</span></header>
    <div class="studio-toolbar">
      <input v-model="name" aria-label="Plugin project name" placeholder="Project name" maxlength="64" pattern="[A-Za-z][A-Za-z0-9_]*" :disabled="busy" />
      <select v-model="target" aria-label="Plugin run target"><option value="">Active client</option><option v-for="session in store.snapshot.sessions" :key="session.id" :value="session.id">{{ session.title }}</option></select>
      <WarmTooltipGroup>
        <WarmTooltip content="Compile" shortcut="Ctrl+Enter" side="bottom" v-slot="{ describedby }"><button aria-label="Compile" :aria-describedby="describedby" :disabled="busy" @click="handle(async () => { await compile(); })"><Hammer :size="16" /></button></WarmTooltip>
        <WarmTooltip content="Test with simulated bot" side="bottom" v-slot="{ describedby }"><button aria-label="Test" :aria-describedby="describedby" :disabled="busy || ['Running', 'Stopping'].includes(status.state)" @click="handle(() => run(true))"><TestTube2 :size="16" /></button></WarmTooltip>
        <WarmTooltip content="Run on selected client" shortcut="F5" side="bottom" v-slot="{ describedby }"><button class="primary" aria-label="Run" :aria-describedby="describedby" :disabled="busy || ['Running', 'Stopping'].includes(status.state)" @click="handle(() => run(false))"><Play :size="16" /></button></WarmTooltip>
        <WarmTooltip content="Request cancellation" shortcut="Shift+F5" side="bottom" v-slot="{ describedby }"><button aria-label="Stop" :aria-describedby="describedby" :disabled="status.state !== 'Running'" @click="handle(async () => { await bridge.request('plugins.stop'); await poll(); })"><Square :size="16" /></button></WarmTooltip>
        <WarmTooltip :content="dirty ? 'Save draft (unsaved changes)' : 'Save draft'" shortcut="Ctrl+S" side="bottom" v-slot="{ describedby }"><button aria-label="Save draft" :aria-describedby="describedby" :class="{ 'draft-dirty': dirty }" :disabled="busy" @click="handle(save)"><Save :size="16" /></button></WarmTooltip>
        <WarmTooltip content="Check code without running" side="bottom" v-slot="{ describedby }"><button aria-label="Check code" :aria-describedby="describedby" :disabled="busy || checking" @click="check"><CheckCheck :size="16" /></button></WarmTooltip>
        <WarmTooltip content="Project files and exports" side="bottom" v-slot="{ describedby }"><button aria-label="Project files and exports" :aria-describedby="describedby" :aria-expanded="moreOpen" @click="moreOpen = !moreOpen"><MoreHorizontal :size="16" /></button></WarmTooltip>
      </WarmTooltipGroup>
      <div v-if="moreOpen" class="studio-more" @keydown.esc="moreOpen = false">
        <button :disabled="busy" @click="handle(() => openExample('BotRunMonitor')); moreOpen = false"><FileCode2 :size="15" />Bot Run Monitor example</button>
        <button :disabled="busy" @click="handle(openDraft); moreOpen = false"><FolderOpen :size="15" />Open draft</button>
        <button :disabled="busy" @click="handle(importSource); moreOpen = false"><FileCode2 :size="15" />Import .cs</button>
        <button :disabled="busy" @click="handle(exportDll); moreOpen = false"><Download :size="15" />Export DLL</button>
        <button :disabled="busy" @click="handle(async () => { const result = await bridge.request<{cancelled?: boolean}>('plugins.exportSdk'); notice = result.cancelled ? 'SDK export cancelled.' : 'SDK library exported.'; }); moreOpen = false"><Package :size="15" />Export SDK</button>
      </div>
    </div>
    <p class="studio-notice" role="status">{{ notice }}</p>
    <div ref="container" class="code-editor"></div>
    <section class="studio-output" aria-label="Compiler diagnostics and plugin output">
      <header><button :aria-expanded="outputExpanded" @click="outputExpanded = !outputExpanded">{{ outputExpanded ? '▾' : '▸' }} Problems ({{ diagnostics.length }}) · Output · <StatusMark :status="runMark" :label="status.state" :size="13" :font-size="11" color="var(--muted)" /></button><span>Test: simulated · Run: trusted C#</span></header>
      <template v-if="outputExpanded">
      <button v-for="(item, index) in diagnostics" :key="index" class="diagnostic" @click="jump(item)">{{ item.Severity }} {{ item.Id }} ({{ item.Line }},{{ item.Column }}): {{ item.Message }}</button>
      <pre aria-live="polite">{{ status.output.join('\n') || 'Plugin output will appear here.' }}</pre>
      </template>
    </section>
  </section>
</template>
