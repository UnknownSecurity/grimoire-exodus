<script setup lang="ts">
import {
  Activity,
  CalendarDays,
  Newspaper,
  Archive,
  ArrowRight,
  Banknote,
  BookOpen,
  Bot,
  ChevronDown,
  CirclePlus,
  CircleHelp,
  Cpu,
  Crosshair,
  Download,
  EyeOff,
  FastForward,
  FileText,
  FolderOpen,
  Footprints,
  Gauge,
  GitBranch,
  Home,
  Keyboard,
  Layers3,
  ListTree,
  MapPin,
  Maximize2,
  Minus,
  Monitor,
  MemoryStick,
  MousePointer2,
  PackageOpen,
  Palette,
  Pipette,
  Play,
  Plug,
  Radio,
  RefreshCw,
  Save,
  Settings,
  ShieldCheck,
  Users,
  SkipForward,
  SlidersHorizontal,
  Smartphone,
  Sparkles,
  Square,
  SquareTerminal,
  Stethoscope,
  MessageSquare,
  Wrench,
  Copy,
  X
} from "@lucide/vue";
import { animate } from "motion/mini";
import { computed, defineAsyncComponent, nextTick, onBeforeUnmount, onMounted, ref, watch, type Component } from "vue";
import { bridge, type BridgeEvent } from "./bridge";
import { type AppSnapshot, useAppStore } from "./stores/app";
import { resolveWorkspaceRoute } from "./workspaceNavigation";
import { createNativeTooltipRenderer } from "./nativeTooltips";
const PluginStudio = defineAsyncComponent(() => import("./components/PluginStudio.vue"));
import PluginDocumentation from "./components/PluginDocumentation.vue";
import Accounts from "./components/Accounts.vue";
import ModernSettings from "./components/ModernSettings.vue";
import Onboarding from "./components/Onboarding.vue";
const BotRepository = defineAsyncComponent(() => import("./components/BotRepository.vue"));
const BotManagerV2 = defineAsyncComponent(() => import("./components/BotManagerV2.vue"));
const PluginManager = defineAsyncComponent(() => import("./components/PluginManager.vue"));
import WarmTooltip, { WarmTooltipGroup } from "./components/vue-bits/WarmTooltip.vue";
import SwipeToast from "./components/vue-bits/SwipeToast.vue";
import HomeFeed from "./components/HomeFeed.vue";
import FooterMenu from "./components/FooterMenu.vue";
import ClientLoading from "./components/ClientLoading.vue";
import HomeEventSummary from "./components/HomeEventSummary.vue";
import HomeFaq from "./components/HomeFaq.vue";
import "./homeContent.css";
import "./workbench.css";

type ShellActionKind = "tool" | "bot-start" | "bot-stop" | "option";

interface ShellAction {
  id: string;
  label: string;
  description: string;
  icon: Component;
  kind?: ShellActionKind;
  checked?: boolean;
  requiresSession?: boolean;
  requiresLogin?: boolean;
}

interface ShellSection {
  label: string;
  description: string;
  icon: Component;
}

interface AccountSnapshot {
  id: string;
  label: string;
  username: string;
  characterName?: string;
  characterClass?: string;
  characterLevel?: number;
  portraitDataUri?: string;
  active: boolean;
}

interface HomeSnapshot {
  success: boolean;
  message?: string;
  accounts: AccountSnapshot[];
  quickBots: string[];
  quickBotsLoading: boolean;
}

interface DoctorCheck {
  id?: string;
  title: string;
  status: "pending" | "pass" | "warning" | "fail";
  message: string;
}

interface DoctorResponse {
  success: boolean;
  completed: boolean;
  requestId?: string;
  message?: string;
  summary?: { passed: number; warnings: number; failed: number };
  checks?: DoctorCheck[];
}

interface ReportResponse {
  success: boolean;
  completed: boolean;
  external: boolean;
  requestId?: string;
  issueUrl?: string;
  message?: string;
}

interface RuffleFrameSnapshot {
  name: string;
  sessionId: string;
  source: string;
}

interface PadResponse {
  cell: string;
  pads: string[];
}

const store = useAppStore();
const emblemUrl = "/Brand/grimoire-emblem.png";
const flashBadgeUrl = "/Brand/flash-logo.png";
const ruffleBadgeUrl = "/Brand/ruffle-logo.png";
const homeArtUrl = "/Home/images/ashfall-dragons.png";
const route = ref("home");
const pluginPanel = ref("plugin-studio");
const homePanel = ref("news");
const settingsPanel = ref("general");
const studioVisited = ref(false);
const settingsVisited = ref(false);
const onboardingOpen = ref(false);
const settingsRevision = ref(0);
const botManagerV2Unlocked = ref(false);
const botManagerV2Open = ref(false);
const pluginManagerOpen = ref(false);
let pluginManagerReturnHome = false;
let pluginManagerReturnFocus: HTMLElement | null = null;
let pluginManagerOpening = false, pluginManagerClosing = false;
async function openPluginManager() {
  if (pluginManagerOpen.value || pluginManagerOpening || pluginManagerClosing) return;
  pluginManagerOpening = true;
  try {
    if (!await leaveBotManagerV2()) return;
    pluginManagerReturnFocus = document.activeElement as HTMLElement;
    pluginManagerReturnHome = store.snapshot.homeVisible;
    if (await invoke("workspace.open", { workspace: "plugin-manager" })) {
      pluginManagerOpen.value = true;
      await bridge.request("workspace.focus", { editing: true }).catch(() => undefined);
    }
  } finally { pluginManagerOpening = false; }
}
async function closePluginManager(restoreWorkspace = true) {
  if (!pluginManagerOpen.value) return;
  pluginManagerClosing = true;
  try {
    pluginManagerOpen.value = false;
    await invoke("workspace.focus", { editing: false });
    if (restoreWorkspace) {
      if (isWorkbench.value) await invoke("workspace.open", { workspace: route.value });
      else await invoke(pluginManagerReturnHome || !activeSession.value ? "navigation.home" : "navigation.client");
      await nextTick(); pluginManagerReturnFocus?.focus();
    }
  } finally { pluginManagerClosing = false; }
}
const botManagerV2Editor = ref<{ requestClose: () => Promise<boolean>; toggleBot: () => Promise<void>; loadBot: () => Promise<void> }>();
let drawerExitPending = false;
let controlHoldTimer = 0;
const heldControls = new Set<string>();
let drawerReturnHome = false;
let drawerReturnFocus: HTMLElement | null = null;
function resetControlHold() {
  window.clearTimeout(controlHoldTimer); controlHoldTimer = 0; heldControls.clear();
}
function revealBotManagerV2(event: KeyboardEvent) {
  if (event.key !== "Control" || event.repeat || botManagerV2Unlocked.value) return;
  heldControls.add(event.code || "Control");
  if (controlHoldTimer || document.hidden) return;
  controlHoldTimer = window.setTimeout(() => {
    if (heldControls.size && !document.hidden && document.hasFocus()) botManagerV2Unlocked.value = true;
    controlHoldTimer = 0;
  }, 10000);
}
function releaseControlHold(event: KeyboardEvent) {
  if (event.key !== "Control") return;
  heldControls.delete(event.code || "Control");
  if (!heldControls.size) resetControlHold();
}
function resetHiddenControlHold() { if (document.hidden) resetControlHold(); }
async function openBotManagerV2() {
  await closePluginManager(false);
  if (!botManagerV2Unlocked.value || botManagerV2Open.value) return;
  drawerReturnFocus = document.activeElement as HTMLElement;
  drawerReturnHome = store.snapshot.homeVisible;
  if (await invoke("workspace.open", { workspace: "bot-manager-v2" })) {
    botManagerV2Open.value = true;
    await bridge.request("workspace.focus", { editing: true }).catch(() => undefined);
  }
}
async function closeBotManagerV2(restoreWorkspace = true) {
  botManagerV2Open.value = false;
  await invoke("workspace.focus", { editing: false });
  if (restoreWorkspace) {
    if (isWorkbench.value) await invoke("workspace.open", { workspace: route.value });
    else await invoke(drawerReturnHome || !activeSession.value ? "navigation.home" : "navigation.client");
    await nextTick(); drawerReturnFocus?.focus();
  }
}
async function leaveBotManagerV2(restoreWorkspace = true): Promise<boolean> {
  if (!botManagerV2Open.value) return true;
  if (drawerExitPending || !botManagerV2Editor.value) return false;
  drawerExitPending = true;
  try {
    if (!await botManagerV2Editor.value.requestClose()) return false;
    await closeBotManagerV2(restoreWorkspace); return true;
  } finally { drawerExitPending = false; }
}
const isWorkbench = computed(() => ["plugins", "settings", "repository", "accounts", "legionnaire"].includes(route.value));
const gameSlot = ref<HTMLElement | null>(null);
const nativeNoticesOwned = ref(false);
let nativeNoticeRequest = 0;
let lastNativeNotices = "";
const ruffleFrames = ref<RuffleFrameSnapshot[]>([]);
const gameViewportStyle = ref<Record<string, string>>({
  left: "0px",
  top: "0px",
  width: "1px",
  height: "1px"
});
const actionPending = ref(false);
const selectedCell = ref("");
const selectedPad = ref("");
const availablePadChoices = ref<string[]>([]);
const openAccordion = ref<string | null>(null);
const homeNotice = ref("");
const actionNotice = ref("");
const actionNoticeId = ref(0);
const errorNoticeId = ref(0);
watch(() => store.error, value => { if (value) errorNoticeId.value++; });
const homeState = ref<HomeSnapshot>({
  success: true,
  accounts: [],
  quickBots: [],
  quickBotsLoading: true
});
const doctorBusy = ref(false);
const doctorRequestId = ref("");
const doctorMessage = ref("Ready to check this device.");
const doctorChecks = ref<DoctorCheck[]>([]);
const reportCategory = ref("Bug");
const reportSubject = ref("");
const reportDetails = ref("");
const reportSteps = ref("");
const reportBusy = ref(false);
const reportMessage = ref("");
const reportIssueUrl = ref("");
const reportRequestId = ref("");
let resizeObserver: ResizeObserver | undefined;
let removeBridgeListener: (() => void) | undefined;
let viewportFrame = 0;
let lastViewportKey = "";
let lastLocationKey = "";
let autoLocationSessionId = "";
let autoLocationAttempts = 0;
let autoLocationTimer = 0;
let doctorPollTimer = 0;
let reportPollTimer = 0;
let scrollbarHideTimer = 0;
let doctorPollCount = 0;
let reportPollCount = 0;
let routeMotion: { stop: () => void } | undefined;

const activeSession = computed(() => store.activeSession);
const clientLoading = computed(() => Boolean(activeSession.value) && !(activeSession.value?.isReady ?? ["Ready", "Running"].includes(activeSession.value?.state ?? "")));
const showGame = computed(() => !onboardingOpen.value && !isWorkbench.value && route.value !== "home" && !store.snapshot.homeVisible && Boolean(activeSession.value));
const activeRuffleFrame = computed(() => ruffleFrames.value.find(
  (frame) => frame.sessionId === activeSession.value?.id
));
const showRuffleFrame = computed(() => showGame.value && Boolean(activeRuffleFrame.value));
const nativeTooltipRenderer = createNativeTooltipRenderer();
const tooltipRenderer = computed(() => store.snapshot.nativeTooltips && showGame.value && !showRuffleFrame.value ? nativeTooltipRenderer : undefined);
const isFlashActive = computed(() => activeSession.value?.engine === "FlashActiveX");
const isRuffleActive = computed(() => activeSession.value?.engine === "Ruffle");
const isMaximized = computed(() => store.snapshot.windowState === "Maximized");
const cellOptions = computed(() => uniqueChoices(store.snapshot.location.cells, store.snapshot.location.cell));
const padOptions = computed(() => uniqueChoices(availablePadChoices.value, selectedPad.value));
const reportFormValid = computed(() => reportSubject.value.trim().length >= 5 && reportDetails.value.trim().length >= 20);

const topRoutes = [
  { id: "home", label: "Home", icon: Home },
  { id: "bots", label: "Bots", icon: Bot },
  { id: "tools", label: "Tools", icon: Wrench },
  { id: "options", label: "Options", icon: SlidersHorizontal },
  { id: "plugins", label: "Plugins", icon: Plug }
];

const sections: Record<string, ShellSection> = {
  home: {
    label: "Home",
    description: "Open a client or jump into a common Grimoire workflow.",
    icon: Home
  },
  bots: {
    label: "Bot controls",
    description: "Load, edit, start, and stop the active client's GBot through the existing native engine.",
    icon: Bot
  },
  tools: {
    label: "Tools",
    description: "Every supported legacy utility remains available as a session-aware native window.",
    icon: Wrench
  },
  options: {
    label: "Client options",
    description: "Toggle the same per-client options used by the legacy toolbar and Bot Manager.",
    icon: SlidersHorizontal
  },
  plugins: {
    label: "Plugins",
    description: "Build, test, run and document C# plugins.",
    icon: Plug
  },
  settings: { label: "Settings", description: "Application preferences", icon: Settings },
  client: {
    label: "AQW client",
    description: "Monitor the active game and bot session.",
    icon: Monitor
  }
};

const homeActions: ShellAction[] = [
  { id: "news", label: "Release Notes", description: "Updates and your Home dashboard.", icon: Newspaper },
  { id: "accounts", label: "Account Manager", description: "Save, edit, and choose an account to use.", icon: Users },
  { id: "bot-repository", label: "Bot Repository", description: "Browse and download community bots.", icon: Archive },
  { id: "releases", label: "Releases", description: "Browse published GitHub releases.", icon: Download },
  { id: "calendar", label: "Calendar", description: "Official Artix events and boosts.", icon: CalendarDays },
  { id: "faq", label: "FAQ", description: "Guides, tutorials, technical answers, and help.", icon: CircleHelp }
];

const toolActions: ShellAction[] = [
  { id: "travel", label: "Fast Travels", description: "Open map and travel shortcuts.", icon: MapPin, requiresSession: true },
  { id: "loaders", label: "Loaders / Grabbers", description: "Open shop, quest, and item loaders.", icon: PackageOpen, requiresSession: true },
  { id: "ultra-kit", label: "Ultra Kit", description: "Inspect monsters, players, classes, and encounter status.", icon: ShieldCheck, requiresLogin: true },
  { id: "hotkeys", label: "Hotkeys", description: "Configure legacy client and bot shortcuts.", icon: Keyboard },
  { id: "cosmetics", label: "Cosmetics", description: "Open the character cosmetics utility.", icon: Palette, requiresLogin: true },
  { id: "bank", label: "Open Bank", description: "Open the active character's in-game bank.", icon: Banknote, requiresLogin: true },
  { id: "bank-items", label: "Bank Items", description: "Open the searchable native bank inventory window.", icon: ListTree, requiresLogin: true },
  { id: "bank-reload", label: "Reload Bank", description: "Refresh the active character's bank cache.", icon: FastForward, requiresLogin: true },
  { id: "eye-dropper", label: "Eye Dropper", description: "Inspect colors from the game surface.", icon: Pipette, requiresSession: true },
  { id: "logs", label: "Logs", description: "Open the bounded application log viewer.", icon: FileText },
  { id: "notepad", label: "Notepad", description: "Open the built-in notes window.", icon: FileText },
  { id: "ping-monitor", label: "Ping Monitor", description: "Show or hide the live in-client latency monitor.", icon: Activity, requiresSession: true },
  { id: "immediate-login", label: "Immediate Login", description: "Run the existing login flow for the active client.", icon: Play, requiresSession: true },
  { id: "settings", label: "Global Settings", description: "General, performance, keys, version, and logs.", icon: Settings }
];

const packetActions: ShellAction[] = [
  { id: "packet-logger", label: "Packet Logger", description: "Inspect the active client's bounded packet stream.", icon: SquareTerminal, requiresSession: true },
  { id: "packet-spammer", label: "Packet Spammer", description: "Open the existing packet sender utility.", icon: Radio, requiresSession: true },
  { id: "packet-tamperer", label: "Packet Tamperer", description: "Open packet interception and modification tools.", icon: Wrench, requiresSession: true }
];

const pluginActions: ShellAction[] = [
  { id: "plugin-studio", label: "Plugin Studio", description: "Compile, test, run and export C# plugins.", icon: SquareTerminal },
  { id: "plugin-documentation", label: "Documentation", description: "Learn the plugin SDK and lifecycle.", icon: BookOpen },
  { id: "plugin-manager", label: "Plugin Manager", description: "Load and manage installed DLL plugins.", icon: Plug }
];
const settingsActions: ShellAction[] = [
  { id: "general", label: "General", description: "Interface, startup and window behavior.", icon: Settings },
  { id: "performance", label: "Performance", description: "Renderer and client frame rates.", icon: Gauge },
  { id: "keys", label: "Key Bindings", description: "Capture application shortcuts.", icon: Keyboard },
  { id: "advanced", label: "Advanced", description: "Experimental settings, updates and reset.", icon: SlidersHorizontal },
  { id: "logs", label: "Logs", description: "Review a privacy-filtered support report.", icon: FileText },
  { id: "version", label: "Version", description: "Choose an official release.", icon: Download }
];

const botActions = computed<ShellAction[]>(() => [
  { id: "legionnaire", label: "Legionnaire", description: "Select saved characters to support your active account.", icon: Users },
  { id: "bot-manager", label: "Bot Manager", description: "Edit commands, skills, quests, drops, and bot options.", icon: ListTree },
  ...(botManagerV2Unlocked.value ? [{ id: "bot-manager-v2", label: "Bot Manager V2", description: "Edit the active bot's commands, skills, and settings.", icon: GitBranch }] : []),
  { id: "load-bot", label: "Load Bot", description: "Choose a GBot through the native file picker.", icon: FolderOpen },
  { id: "start-bot", label: "Start Bot", description: "Start the loaded GBot for the active client.", icon: Play, kind: "bot-start", requiresSession: true },
  { id: "stop-bot", label: "Stop Bot", description: "Safely stop the active client's current run.", icon: Square, kind: "bot-stop", requiresSession: true }
]);

const optionActions = computed<ShellAction[]>(() => [
  { id: "infinite-range", label: "Infinite Range", description: "Extend combat interaction range.", icon: Crosshair, kind: "option", checked: store.snapshot.options.infiniteRange, requiresSession: true },
  { id: "provoke-cell", label: "Provoke Cell", description: "Provoke monsters in the current cell.", icon: Activity, kind: "option", checked: store.snapshot.options.provokeCell, requiresSession: true },
  { id: "provoke-map", label: "Provoke Map", description: "Provoke monsters throughout the loaded map.", icon: Layers3, kind: "option", checked: store.snapshot.options.provokeMap, requiresSession: true },
  { id: "target-magnet", label: "Target Magnet", description: "Keep the active target positioned for combat.", icon: MousePointer2, kind: "option", checked: store.snapshot.options.targetMagnet, requiresSession: true },
  { id: "lag-killer", label: "Lag Killer", description: "Reduce selected visual workload.", icon: Gauge, kind: "option", checked: store.snapshot.options.lagKiller, requiresSession: true },
  { id: "hide-players", label: "Hide Players", description: "Hide other player characters on the active client.", icon: EyeOff, kind: "option", checked: store.snapshot.options.hidePlayers, requiresSession: true },
  { id: "skip-cutscenes", label: "Skip Cutscenes", description: "Skip supported client cutscenes.", icon: SkipForward, kind: "option", checked: store.snapshot.options.skipCutscenes, requiresSession: true },
  { id: "disable-animations", label: "Disable Skill Animations", description: "Suppress supported skill animations.", icon: Sparkles, kind: "option", checked: store.snapshot.options.disableAnimations, requiresSession: true },
  { id: "untarget-self", label: "Untarget Self", description: "Automatically clear self targeting.", icon: MousePointer2, kind: "option", checked: store.snapshot.options.untargetSelf, requiresSession: true },
  { id: "auto-save-state", label: "Auto-save State", description: "Persist supported bot state automatically.", icon: Save, kind: "option", checked: store.snapshot.options.autoSaveState, requiresSession: true },
  { id: "fast-walk", label: "Fast Walk Speed", description: "Use the legacy accelerated movement speed.", icon: Footprints, kind: "option", checked: store.snapshot.options.fastWalk, requiresSession: true }
]);

const sectionRoute = computed(() => ["accounts", "repository"].includes(route.value) ? "home" : route.value === "legionnaire" ? "bots" : route.value === "packets" ? "tools" : route.value);
const currentSection = computed(() => sections[sectionRoute.value] ?? sections.home);
const routeActions = computed<ShellAction[]>(() => {
  switch (route.value) {
    case "bots": return botActions.value;
    case "legionnaire": return botActions.value;
    case "accounts": return homeActions;
    case "repository": return homeActions;
    case "tools":
    case "packets": return [...toolActions, ...packetActions];
    case "options": return optionActions.value;
    case "plugins": return pluginActions;
    case "settings": return settingsActions;
    case "home": return homeActions;
    default: return [];
  }
});
async function invoke(method: string, params: Record<string, unknown> = {}) {
  actionPending.value = true;
  store.error = "";
  try {
    await bridge.request(method, params);
    return true;
  } catch (error) {
    store.fail(error instanceof Error ? error.message : "The action failed.");
    return false;
  } finally {
    actionPending.value = false;
  }
}

function showActionNotice(message: string) {
  actionNoticeId.value++;
  actionNotice.value = message;
}

async function openFaqReport() {
  homePanel.value = "news";
  openAccordion.value = "report";
  await nextTick();
  document.querySelector(".report-form")?.scrollIntoView({ block: "nearest", behavior: "smooth" });
}

function revealScrollbars() {
  document.documentElement.classList.add("is-scrolling");
  window.clearTimeout(scrollbarHideTimer);
  scrollbarHideTimer = window.setTimeout(() => {
    document.documentElement.classList.remove("is-scrolling");
  }, 700);
}

async function selectRoute(id: string) {
  await closePluginManager(false);
  if (!await leaveBotManagerV2(false)) return;
  if (id === "packets") id = "tools";
  if (id === "bots" && !activeSession.value) id = "legionnaire";
  route.value = id;
  if (["plugins", "settings", "repository", "accounts", "legionnaire"].includes(id)) await invoke("workspace.open", { workspace: id });
  else await invoke(id === "home" ? "navigation.home" : "navigation.client");
  if (id === "home") await refreshHomeState();
}

function playRouteMotion() {
  if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
  void nextTick(() => {
    const selector = route.value === "home"
      ? ".android-promo, .home-dashboard > *"
      : ".side-heading, .client-summary";
    const targets = document.querySelectorAll<HTMLElement>(selector);
    if (!targets.length) return;
    routeMotion?.stop();
    const animation = animate(
      targets,
      { opacity: [0, 1], transform: ["translateY(9px) scale(.992)", "translateY(0) scale(1)"] },
      {
        duration: 0.28,
        delay: (index) => Math.min(index * 0.035, 0.2),
        ease: "easeOut"
      }
    );
    routeMotion = animation;
    void animation.finished.then(() => {
      if (routeMotion !== animation) return;
      animation.stop();
      routeMotion = undefined;
    }).catch(() => undefined);
  });
}

async function activateSession(sessionId: string) {
  closeFooterMenu();
  await closePluginManager(false);
  if (!await leaveBotManagerV2(false)) return;
  if (route.value === "home" || route.value === "client" || isWorkbench.value) route.value = "bots";
  await invoke("sessions.activate", { sessionId });
  await nextTick();
  reportViewport();
}

let footerMenuTimer = 0;
let footerCloseTimer = 0;
const footerMenu = ref<{ kind: "client" | "create" | "metrics"; sessionId?: string; anchor: HTMLElement; focusMenu: boolean } | null>(null);
const footerMenuSession = computed(() => store.snapshot.sessions.find(session => session.id === footerMenu.value?.sessionId));
function cancelFooterMenu() {
  window.clearTimeout(footerMenuTimer);
}
function keepFooterMenu() {
  window.clearTimeout(footerCloseTimer);
}
function closeFooterMenu(restoreFocus = false) {
  cancelFooterMenu(); keepFooterMenu();
  const anchor = footerMenu.value?.anchor;
  footerMenu.value = null;
  if (restoreFocus) (anchor?.querySelector<HTMLElement>("button") ?? anchor)?.focus();
}
function leaveFooterMenu() {
  cancelFooterMenu(); keepFooterMenu();
  footerCloseTimer = window.setTimeout(() => closeFooterMenu(), 180);
}
function scrollFooterClients(event: WheelEvent) {
  const list = event.currentTarget as HTMLElement;
  if (event.ctrlKey || list.scrollWidth <= list.clientWidth) return;
  closeFooterMenu();
  event.preventDefault();
  list.scrollLeft += event.deltaX || event.deltaY;
}
function openFooterMenu(kind: "client" | "create" | "metrics", event: Event, sessionId?: string, delayed = false) {
  cancelFooterMenu(); keepFooterMenu();
  const element = event.currentTarget as HTMLElement;
  const show = () => {
    if (!element.isConnected || actionPending.value) return;
    footerMenu.value = { kind, sessionId, anchor: element, focusMenu: event instanceof KeyboardEvent };
  };
  if (delayed) footerMenuTimer = window.setTimeout(show, 220);
  else show();
}
async function runFooterAction(value: { action: string; name?: string }) {
  const sessionId = footerMenu.value?.sessionId;
  closeFooterMenu();
  await nextTick();
  await invoke("footer.action", { ...value, sessionId });
}
watch([route, botManagerV2Open, pluginManagerOpen], () => closeFooterMenu());
watch(() => store.snapshot.sessions.map(session => session.id).join(":"), () => {
  if (footerMenu.value?.kind === "client" && !footerMenuSession.value) closeFooterMenu();
});
watch(() => store.snapshot.activeSessionId, async id => {
  if (!id) return;
  await nextTick();
  const tabs = document.querySelector(".client-tabs");
  const active = tabs?.querySelector<HTMLElement>(`[data-client-id="${CSS.escape(id)}"]`);
  const last = store.snapshot.sessions[store.snapshot.sessions.length - 1]?.id === id;
  (last ? tabs?.querySelector<HTMLElement>(".add-client") ?? active : active)?.scrollIntoView({ block: "nearest", inline: "nearest" });
});

const memoryLabel = computed(() => {
  const bytes = store.snapshot.systemMetrics?.memoryBytes;
  return bytes == null ? "--" : `${Math.round(Math.max(0, bytes) / 1048576)} MB`;
});
const cpuLabel = computed(() => {
  const cpu = store.snapshot.systemMetrics?.cpuPercent;
  return cpu == null ? "--" : `${Math.max(0, Math.min(100, cpu)).toFixed(1)}%`;
});

async function openTool(tool: string) {
  if (tool === "plugin-manager") { await openPluginManager(); return; }
  await closePluginManager();
  if (tool === "settings") { await selectRoute("settings"); return; }
  if (!await leaveBotManagerV2()) return;
  await invoke("tools.open", { tool });
}

function isActionDisabled(action: ShellAction) {
  if (actionPending.value) return true;
  if (action.requiresSession && !activeSession.value) return true;
  if (action.requiresLogin && !activeSession.value?.isLoggedIn) return true;
  if (action.kind === "bot-start" && store.snapshot.activeBot.running) return true;
  if (action.kind === "bot-stop" && !store.snapshot.activeBot.running) return true;
  return false;
}

async function runShellAction(action: ShellAction) {
  if (action.id === "plugin-manager") { await openPluginManager(); return; }
  await closePluginManager();
  if (action.id === "bot-manager-v2") {
    if (botManagerV2Open.value) await leaveBotManagerV2();
    else await openBotManagerV2();
    return;
  }
  if (botManagerV2Open.value && (action.kind === "bot-start" || action.kind === "bot-stop")) {
    if (!isActionDisabled(action)) await botManagerV2Editor.value?.toggleBot();
    return;
  }
  if (botManagerV2Open.value && action.id === "load-bot") { await botManagerV2Editor.value?.loadBot(); return; }
  if (!await leaveBotManagerV2()) return;
  if (action.id === "accounts") { await selectRoute("accounts"); return; }
  if (action.id === "legionnaire") { await selectRoute("legionnaire"); return; }
  if (action.id === "bot-repository") { await selectRoute("repository"); return; }
  if (sectionRoute.value === "home") {
    if (route.value !== "home") await selectRoute("home");
    homePanel.value = action.id;
    return;
  }
  if (isActionDisabled(action)) return;
  if (route.value === "legionnaire" && action.id === "bot-manager" && activeSession.value) await selectRoute("bots");
  if (route.value === "plugins" && action.id !== "plugin-manager") { pluginPanel.value = action.id; return; }
  if (route.value === "settings") { settingsPanel.value = action.id; return; }
  const session = activeSession.value;
  if (action.kind === "bot-start" && session) {
    const succeeded = await invoke("bots.start", { sessionId: session.id });
    if (succeeded) showActionNotice("Bot started");
    return;
  }
  if (action.kind === "bot-stop" && session) {
    const succeeded = await invoke("bots.stop", { sessionId: session.id });
    if (succeeded) showActionNotice("Bot stopped");
    return;
  }
  if (action.kind === "option" && session) {
    const willEnable = !Boolean(action.checked);
    const succeeded = await invoke("options.toggle", { sessionId: session.id, option: action.id });
    if (succeeded) showActionNotice(`${action.label} ${willEnable ? "enabled" : "disabled"}`);
    return;
  }
  await openTool(action.id);
}

async function toggleBot() {
  if (botManagerV2Open.value) { await botManagerV2Editor.value?.toggleBot(); return; }
  const session = activeSession.value;
  if (!session) return;
  const stopping = store.snapshot.activeBot.running;
  const succeeded = await invoke(stopping ? "bots.stop" : "bots.start", {
    sessionId: session.id
  });
  if (succeeded) showActionNotice(stopping ? "Bot stopped" : "Bot started");
}

function uniqueChoices(values: string[], current: string) {
  const seen = new Set<string>();
  return [current, ...values].filter((value) => {
    const normalized = String(value || "").trim();
    if (!normalized || seen.has(normalized.toLowerCase())) return false;
    seen.add(normalized.toLowerCase());
    return true;
  });
}

function syncLocation(snapshot: AppSnapshot) {
  const location = snapshot.location;
  const key = JSON.stringify([location.cell, location.pad, location.cells, location.pads]);
  if (key !== lastLocationKey) {
    lastLocationKey = key;
    selectedCell.value = location.cell || "";
    selectedPad.value = location.pad || "";
    availablePadChoices.value = Array.isArray(location.pads) ? location.pads : [];
  }

  const session = snapshot.sessions.find((candidate) => candidate.id === snapshot.activeSessionId);
  if (!location.available || !session) {
    window.clearTimeout(autoLocationTimer);
    autoLocationTimer = 0;
    autoLocationSessionId = "";
    autoLocationAttempts = 0;
    return;
  }
  if (autoLocationSessionId !== session.id) {
    window.clearTimeout(autoLocationTimer);
    autoLocationTimer = 0;
    autoLocationSessionId = session.id;
    autoLocationAttempts = 0;
  }
  if (location.cell && location.pad && location.cells.length && location.pads.length) {
    window.clearTimeout(autoLocationTimer);
    autoLocationTimer = 0;
    return;
  }
  scheduleAutoLocationRefresh(session.id);
}

function scheduleAutoLocationRefresh(sessionId: string) {
  if (autoLocationTimer || autoLocationAttempts >= 8) return;
  const delay = autoLocationAttempts === 0 ? 0 : 750;
  autoLocationTimer = window.setTimeout(async () => {
    autoLocationTimer = 0;
    if (autoLocationSessionId !== sessionId) return;
    autoLocationAttempts++;
    await refreshLocation();
    const location = store.snapshot.location;
    if (autoLocationSessionId === sessionId
        && location.available
        && (!location.cell || !location.pad || !location.cells.length || !location.pads.length)) {
      scheduleAutoLocationRefresh(sessionId);
    }
  }, delay);
}

async function refreshLocation() {
  const session = activeSession.value;
  if (!session) return;
  await invoke("location.refresh", { sessionId: session.id });
}

async function refreshPadsForCell() {
  const session = activeSession.value;
  const cell = selectedCell.value.trim();
  if (!session || !cell) return;

  actionPending.value = true;
  store.error = "";
  try {
    const response = await bridge.request<PadResponse>("location.pads", {
      sessionId: session.id,
      cell
    });
    if (response.cell.toLowerCase() !== selectedCell.value.trim().toLowerCase()) return;
    availablePadChoices.value = Array.isArray(response.pads) ? response.pads : [];
    const currentPad = store.snapshot.location.cell.toLowerCase() === cell.toLowerCase()
      ? store.snapshot.location.pad
      : "";
    selectedPad.value = availablePadChoices.value.find(
      (pad) => pad.toLowerCase() === currentPad.toLowerCase()
    ) || availablePadChoices.value[0] || "";
  } catch (error) {
    availablePadChoices.value = [];
    selectedPad.value = "";
    store.fail(error instanceof Error ? error.message : "The pads for that cell could not be read.");
  } finally {
    actionPending.value = false;
  }
}

async function moveLocation() {
  const session = activeSession.value;
  if (!session || !selectedCell.value || !selectedPad.value) return;
  await invoke("location.move", {
    sessionId: session.id,
    cell: selectedCell.value,
    pad: selectedPad.value
  });
}

async function installAvailableUpdate() {
  if (!await leaveBotManagerV2()) return;
  const succeeded = await invoke("updates.install");
  if (succeeded) showActionNotice(`Downloading Grimoire Exodus ${store.snapshot.update.version}`);
}

async function requestHome<T>(method: string, params: Record<string, unknown> = {}) {
  store.error = "";
  try {
    return await bridge.request<T>(method, params);
  } catch (error) {
    store.fail(error instanceof Error ? error.message : "Grimoire Home could not complete that action.");
    return undefined;
  }
}

function applyHomeState(state: HomeSnapshot | undefined) {
  if (!state) return;
  homeState.value = {
    success: state.success,
    message: state.message,
    accounts: Array.isArray(state.accounts) ? state.accounts : [],
    quickBots: Array.isArray(state.quickBots) ? state.quickBots : [],
    quickBotsLoading: Boolean(state.quickBotsLoading)
  };
  if (state.message) homeNotice.value = state.message;
}

async function refreshHomeState() {
  applyHomeState(await requestHome<HomeSnapshot>("home.getState"));
}

async function openBotFolder() {
  applyHomeState(await requestHome<HomeSnapshot>("home.botFolder"));
}

function toggleAccordion(id: string) {
  openAccordion.value = openAccordion.value === id ? null : id;
}

async function runDoctor() {
  openAccordion.value = "doctor";
  doctorBusy.value = true;
  doctorPollCount = 0;
  doctorMessage.value = "Running automated compatibility checks…";
  doctorChecks.value = [];
  handleDoctorResponse(await requestHome<DoctorResponse>("home.doctor.begin"));
}

function handleDoctorResponse(state: DoctorResponse | undefined) {
  if (!state) {
    doctorBusy.value = false;
    return;
  }
  doctorChecks.value = state.checks || [];
  doctorMessage.value = state.message || doctorMessage.value;
  doctorRequestId.value = state.requestId || doctorRequestId.value;
  if (!state.success || state.completed) {
    doctorBusy.value = false;
    if (state.summary) {
      doctorMessage.value = `${state.summary.passed} passed · ${state.summary.warnings} warnings · ${state.summary.failed} issues. ${state.message || "Checkup complete."}`;
    }
    return;
  }
  window.clearTimeout(doctorPollTimer);
  doctorPollTimer = window.setTimeout(pollDoctor, 500);
}

async function pollDoctor() {
  if (!doctorRequestId.value) return;
  doctorPollCount++;
  if (doctorPollCount > 60) {
    doctorBusy.value = false;
    doctorMessage.value = "The compatibility check timed out. Try again.";
    return;
  }
  handleDoctorResponse(await requestHome<DoctorResponse>("home.doctor.status", {
    requestId: doctorRequestId.value
  }));
}

async function copyDoctorResults() {
  if (!doctorRequestId.value) return;
  const result = await requestHome<{ success: boolean; message?: string }>("home.doctor.copy", {
    requestId: doctorRequestId.value
  });
  if (result?.message) homeNotice.value = result.message;
}

async function submitReport() {
  if (!reportFormValid.value || reportBusy.value) return;
  reportBusy.value = true;
  reportPollCount = 0;
  reportRequestId.value = "";
  reportMessage.value = "Sending the report securely…";
  reportIssueUrl.value = "";
  handleReportResponse(await requestHome<ReportResponse>("home.report.begin", {
    category: reportCategory.value,
    subject: reportSubject.value.trim(),
    version: store.snapshot.version,
    details: reportDetails.value.trim(),
    steps: reportSteps.value.trim(),
    startedAt: Date.now()
  }));
}

function handleReportResponse(state: ReportResponse | undefined) {
  if (!state) {
    reportBusy.value = false;
    return;
  }
  reportMessage.value = state.message || reportMessage.value;
  reportRequestId.value = state.requestId || reportRequestId.value;
  if (!state.success || state.completed || state.external) {
    reportBusy.value = false;
    reportIssueUrl.value = state.issueUrl || "";
    if (state.success && state.completed) {
      reportSubject.value = "";
      reportDetails.value = "";
      reportSteps.value = "";
    }
    return;
  }
  window.clearTimeout(reportPollTimer);
  reportPollTimer = window.setTimeout(async () => {
    reportPollCount++;
    if (reportPollCount > 60 || !reportRequestId.value) {
      reportBusy.value = false;
      reportMessage.value = "The report status timed out. Try again.";
      return;
    }
    handleReportResponse(await requestHome<ReportResponse>("home.report.status", {
      requestId: reportRequestId.value
    }));
  }, 500);
}

async function openHomeLink(address: string) {
  const result = await requestHome<{ success: boolean; message?: string }>("home.link.open", { address });
  if (result?.message) homeNotice.value = result.message;
}

function handleBridgeEvent(event: BridgeEvent) {
  if (event.protocol !== "1.0") return;
  if (event.event === "ui.notification.closed") { closeNativeNotice((event.payload as {id:string}).id); return; }
  if (event.event === "engine.ruffle.mount") {
    const frame = event.payload as Partial<RuffleFrameSnapshot>;
    if (!isTrustedRuffleFrame(frame)) return;
    ruffleFrames.value = [
      ...ruffleFrames.value.filter((candidate) => candidate.name !== frame.name),
      frame as RuffleFrameSnapshot
    ];
    return;
  }
  if (event.event === "engine.ruffle.unmount") {
    const frame = event.payload as Partial<RuffleFrameSnapshot>;
    if (typeof frame.name === "string") {
      ruffleFrames.value = ruffleFrames.value.filter((candidate) => candidate.name !== frame.name);
    }
    return;
  }
  if (event.event !== "app.stateChanged") return;
  const snapshot = event.payload as AppSnapshot;
  store.apply(snapshot);
  syncLocation(snapshot);
  route.value = resolveWorkspaceRoute(store.snapshot, route.value);
}

function isTrustedRuffleFrame(frame: Partial<RuffleFrameSnapshot>) {
  if (typeof frame.name !== "string"
      || !/^grimoire-ruffle-[a-z0-9_-]+$/i.test(frame.name)
      || typeof frame.sessionId !== "string"
      || typeof frame.source !== "string") return false;
  try {
    const source = new URL(frame.source);
    return source.protocol === "http:"
      && source.hostname === "127.0.0.1"
      && /^\/[A-Za-z0-9_-]{16,128}\/index\.html$/i.test(source.pathname)
      && !source.search
      && !source.hash;
  } catch {
    return false;
  }
}

function beginWindowDrag(event: MouseEvent) {
  if (event.button !== 0) return;
  const target = event.target as HTMLElement | null;
  if (target?.closest("button, a, input, select, textarea")) return;
  void bridge.request("window.beginDrag").catch(() => undefined);
}

function runWindowAction(method: "window.minimize" | "window.toggleMaximize" | "window.close") {
  void bridge.request(method).catch((error) => {
    store.fail(error instanceof Error ? error.message : "The window action failed.");
  });
}

const nativeNoticeMode = computed(() => Boolean(store.snapshot.nativeTooltips && showGame.value && isFlashActive.value));
const nativeNotices = computed(() => [
  ...(store.error ? [{id:`error-${errorNoticeId.value}`,title:"Action failed",description:store.error.slice(0,1024),error:true,duration:0}] : []),
  ...(actionNotice.value ? [{id:`action-${actionNoticeId.value}`,title:actionNotice.value.slice(0,256),description:"",error:false,duration:4000}] : [])
]);
function closeNativeNotice(id:string) {
  if(id===`error-${errorNoticeId.value}`) store.error="";
  if(id===`action-${actionNoticeId.value}`) actionNotice.value="";
}
async function syncNativeNotices() {
  if(!bridge.available || (!nativeNoticeMode.value && !lastNativeNotices) || (!gameSlot.value && !lastNativeNotices)) return;
  const rect=gameSlot.value?.getBoundingClientRect() ?? {right:window.innerWidth,top:0,width:window.innerWidth};
  const width=Math.min(368,Math.max(1,rect.width-16));
  const params={notices:nativeNoticeMode.value?nativeNotices.value:[],x:Math.max(0,rect.right-width-8),y:Math.max(0,rect.top+8),width,height:Math.min(320,Math.max(1,window.innerHeight-rect.top-16)),viewportWidth:window.innerWidth,viewportHeight:window.innerHeight};
  const key=JSON.stringify(params);if(key===lastNativeNotices)return;lastNativeNotices=key;
  const request=++nativeNoticeRequest;
  try { const result=await bridge.request<{shown:boolean}>("ui.notifications.sync",params);if(request===nativeNoticeRequest){nativeNoticesOwned.value=nativeNoticeMode.value&&result.shown===true;if(!nativeNoticeMode.value)lastNativeNotices="";} }
  catch { if(request===nativeNoticeRequest){nativeNoticesOwned.value=false;lastNativeNotices="";} }
}
watch([nativeNoticeMode,nativeNotices],()=>{if(!nativeNoticeMode.value)nativeNoticesOwned.value=false;void nextTick(syncNativeNotices);});

function reportViewport() {
  if (!gameSlot.value || !bridge.available) return;
  window.cancelAnimationFrame(viewportFrame);
  viewportFrame = window.requestAnimationFrame(() => {
    const rect = gameSlot.value!.getBoundingClientRect();
    const top = rect.top;
    const height = Math.max(1, rect.height);
    gameViewportStyle.value = {
      left: `${Math.round(rect.left)}px`,
      top: `${Math.round(top)}px`,
      width: `${Math.max(1, Math.round(rect.width))}px`,
      height: `${Math.round(height)}px`
    };
    const values = [rect.left, top, rect.width, height, window.innerWidth, window.innerHeight]
      .map((value) => Math.round(value));
    void syncNativeNotices();
    const viewportKey = values.join(":");
    if (viewportKey === lastViewportKey) return;
    lastViewportKey = viewportKey;
    void bridge.request("ui.setGameViewport", {
      x: rect.left,
      y: top,
      width: rect.width,
      height,
      viewportWidth: window.innerWidth,
      viewportHeight: window.innerHeight
    }).catch(() => { lastViewportKey = ""; });
  });
}

function refreshViewportAfterWindowChange() {
  lastViewportKey = "";
  reportViewport();
}

watch(showGame, () => {
  lastViewportKey = "";
  nextTick(reportViewport);
});
watch(route, playRouteMotion);
watch(route, value => {
  if (value === "plugins") studioVisited.value = true;
  if (value === "settings") settingsVisited.value = true;
  void bridge.request("workspace.focus", { editing: false }).catch(() => undefined);
});
watch(() => store.snapshot.workspace, value => {
  if (value === "plugin-manager" && !pluginManagerOpen.value) { void openPluginManager(); return; }
  if (value === "plugins" || value === "settings" || value === "repository" || value === "accounts" || value === "legionnaire") route.value = value;
});
watch(() => store.snapshot.botManagerV2Unlocked, value => { if (value) botManagerV2Unlocked.value = true; });
watch(() => store.snapshot.onboardingRequired, required => {
  if (required) { onboardingOpen.value = true; route.value = "home"; }
});

async function completeOnboarding() {
  // Keep the dialog open until it explicitly completes, including the Legacy restart prompt.
  store.snapshot.onboardingRequired = false;
  settingsRevision.value++;
  onboardingOpen.value = false;
  route.value = "home";
  try { store.apply(await bridge.request<AppSnapshot>("app.getBootstrap")); }
  catch (error) { store.fail(error instanceof Error ? error.message : "The workspace could not refresh."); }
}
watch(gameSlot, (current, previous) => {
  if (previous) resizeObserver?.unobserve(previous);
  if (current) {
    resizeObserver?.observe(current);
    nextTick(reportViewport);
  }
});

function dismissNativeNotice(event:KeyboardEvent){if(event.key==="Escape"&&nativeNoticesOwned.value){const notice=nativeNotices.value[nativeNotices.value.length-1];if(notice)closeNativeNotice(notice.id);}}
onMounted(async () => {
  window.addEventListener("keydown", revealBotManagerV2, true);
  window.addEventListener("keyup", releaseControlHold, true);
  window.addEventListener("blur", resetControlHold);
  document.addEventListener("visibilitychange", resetHiddenControlHold);
  window.addEventListener("keydown",dismissNativeNotice);
  document.addEventListener("scroll", revealScrollbars, true);
  window.addEventListener("resize", refreshViewportAfterWindowChange);
  if (!bridge.available) {
    store.fail("This shell must run inside Grimoire Exodus.");
    return;
  }
  removeBridgeListener = bridge.onEvent(handleBridgeEvent);
  resizeObserver = new ResizeObserver(reportViewport);
  if (gameSlot.value) resizeObserver.observe(gameSlot.value);
  try {
    const snapshot = await bridge.request<AppSnapshot>("app.getBootstrap");
    store.apply(snapshot);
    syncLocation(snapshot);
    await bridge.request("ui.ready");
    if (snapshot.nativeTooltips === true) await bridge.request("ui.footerOverlay", { visible: false });
    await refreshHomeState();
    if (!store.snapshot.homeVisible) route.value = "bots";
    await nextTick();
    reportViewport();
    playRouteMotion();
  } catch (error) {
    store.fail(error instanceof Error ? error.message : "The modern UI could not start.");
  }
});

onBeforeUnmount(() => {
  closeFooterMenu();
  resetControlHold();
  window.removeEventListener("keydown", revealBotManagerV2, true);
  window.removeEventListener("keyup", releaseControlHold, true);
  window.removeEventListener("blur", resetControlHold);
  document.removeEventListener("visibilitychange", resetHiddenControlHold);
  window.removeEventListener("keydown",dismissNativeNotice);
  resizeObserver?.disconnect();
  removeBridgeListener?.();
  window.cancelAnimationFrame(viewportFrame);
  window.clearTimeout(doctorPollTimer);
  window.clearTimeout(reportPollTimer);
  window.clearTimeout(autoLocationTimer);
  window.clearTimeout(scrollbarHideTimer);
  document.removeEventListener("scroll", revealScrollbars, true);
  window.removeEventListener("resize", refreshViewportAfterWindowChange);
  document.documentElement.classList.remove("is-scrolling");
  routeMotion?.stop();
});
</script>

<template>
  <WarmTooltipGroup :native-renderer="tooltipRenderer">
  <div class="app-shell">
    <header class="topbar" @mousedown="beginWindowDrag">
      <button class="brand" type="button" title="Grimoire Exodus home" @click="selectRoute('home')">
        <img :src="emblemUrl" alt="" />
        <span class="brand-copy"><strong>Grimoire Exodus</strong><small>AQW Bot Manager</small></span>
      </button>
      <nav class="top-routes" aria-label="Main navigation">
        <WarmTooltip
          v-for="item in topRoutes"
          :key="item.id"
          :content="item.label"
          side="bottom"
          v-slot="{ describedby }"
        ><button
          type="button"
          :class="{ active: sectionRoute === item.id }"
          :aria-label="item.label"
          :aria-current="sectionRoute === item.id ? 'page' : undefined"
          :aria-describedby="describedby"
          @click="selectRoute(item.id)"
        >
          <component :is="item.icon" :size="18" />
          <span>{{ item.label }}</span>
        </button></WarmTooltip>
      </nav>
      <WarmTooltip content="Settings" side="bottom" v-slot="{ describedby }"><button class="icon-button" type="button" :aria-describedby="describedby" aria-label="Open settings" @click="openTool('settings')">
        <Settings :size="19" />
      </button></WarmTooltip>
      <button
        v-if="store.snapshot.update.available"
        class="icon-button update-button"
        type="button"
        :disabled="store.snapshot.update.installing || actionPending"
        :title="store.snapshot.update.installing ? `Downloading Grimoire Exodus ${store.snapshot.update.version}` : `Update to Grimoire Exodus ${store.snapshot.update.version}${store.snapshot.update.isPrerelease ? ' prerelease' : ''}`"
        :aria-label="`Update to Grimoire Exodus ${store.snapshot.update.version}`"
        @click="installAvailableUpdate"
      >
        <RefreshCw v-if="store.snapshot.update.installing" class="spinning" :size="18" />
        <Download v-else :size="18" />
      </button>
      <span class="window-drag-space" aria-hidden="true"></span>
      <span v-if="isRuffleActive" class="engine-badge" title="AQW is running with the experimental Ruffle engine">
        <img :src="ruffleBadgeUrl" alt="Ruffle engine" />
      </span>
      <span v-else-if="isFlashActive" class="engine-badge flash" title="AQW is running with the bundled Flash.ocx engine">
        <img :src="flashBadgeUrl" alt="Flash.ocx engine" />
      </span>
      <div class="window-controls" aria-label="Window controls">
        <button type="button" title="Minimize" aria-label="Minimize" @mousedown.stop @click="runWindowAction('window.minimize')">
          <Minus :size="17" />
        </button>
        <button
          type="button"
          :title="isMaximized ? 'Restore' : 'Maximize'"
          :aria-label="isMaximized ? 'Restore' : 'Maximize'"
          @mousedown.stop
          @click="runWindowAction('window.toggleMaximize')"
        >
          <Copy v-if="isMaximized" :size="14" />
          <Maximize2 v-else :size="15" />
        </button>
        <button class="window-close" type="button" title="Close" aria-label="Close" @mousedown.stop @click="runWindowAction('window.close')">
          <X :size="17" />
        </button>
      </div>
    </header>

    <div
      class="ruffle-frame-stack"
      :class="{ visible: showRuffleFrame }"
      :inert="!showRuffleFrame"
      :aria-hidden="!showRuffleFrame"
      :style="gameViewportStyle"
      aria-label="Ruffle AQW client"
    >
      <iframe
        v-for="frame in ruffleFrames"
        :key="frame.name"
        :name="frame.name"
        :src="frame.source"
        :class="{ active: activeSession?.id === frame.sessionId }"
        :inert="!showRuffleFrame || activeSession?.id !== frame.sessionId"
        :tabindex="showRuffleFrame && activeSession?.id === frame.sessionId ? 0 : -1"
        :aria-hidden="!showRuffleFrame || activeSession?.id !== frame.sessionId"
        title="AQW Ruffle client"
      ></iframe>
    </div>

    <aside class="sidebar">
      <div class="side-heading">
        <component :is="currentSection.icon" :size="16" />
        <span>{{ currentSection.label }}</span>
      </div>
      <TransitionGroup name="side-action" tag="nav" class="side-tools" :aria-label="`${currentSection.label} actions`">
        <WarmTooltip
          v-for="item in routeActions"
          :key="item.id"
          :content="item.label"
          side="right"
          v-slot="{ describedby }"
        ><button
          type="button"
          :class="{ 'active-toggle': (item.id === 'bot-manager-v2' && botManagerV2Open) || (item.id === 'plugin-manager' && pluginManagerOpen) || (item.kind === 'option' && item.checked) || (route === 'home' && item.id === homePanel) || (route === 'accounts' && item.id === 'accounts') || (route === 'legionnaire' && item.id === 'legionnaire') || (route === 'plugins' && item.id === pluginPanel) || (route === 'settings' && item.id === settingsPanel) || (route === 'repository' && item.id === 'bot-repository') }"
          :aria-current="(route === 'repository' && item.id === 'bot-repository') || (route === 'accounts' && item.id === 'accounts') || (route === 'legionnaire' && item.id === 'legionnaire') ? 'page' : undefined"
          :disabled="isActionDisabled(item)"
          :aria-label="item.label"
          :aria-description="item.description"
          :aria-describedby="describedby"
          :aria-pressed="item.kind === 'option' ? Boolean(item.checked) : undefined"
          @click="runShellAction(item)"
        >
          <component :is="item.icon" :size="19" />
          <span class="nav-label">{{ item.label }}</span>
          <small v-if="item.id === 'plugin-studio'" class="sidebar-beta">BETA</small>
          <span v-if="item.kind === 'option'" class="option-dot" :class="{ on: item.checked }"></span>
        </button></WarmTooltip>
      </TransitionGroup>

      <section class="client-summary">
        <div class="summary-heading"><span class="status-dot" :class="{ online: activeSession?.isLoggedIn }"></span>AQW Client</div>
        <dl>
          <div><dt>Engine</dt><dd>{{ activeSession?.engine ?? "Waiting" }}</dd></div>
          <div><dt>Status</dt><dd>{{ activeSession?.state ?? "No client" }}</dd></div>
        </dl>
        <button class="accent-button" type="button" :disabled="!activeSession || actionPending" @click="toggleBot">
          <Square v-if="store.snapshot.activeBot.running" :size="16" fill="currentColor" />
          <Play v-else :size="16" fill="currentColor" />
          {{ store.snapshot.activeBot.running ? "Stop Bot" : "Start Bot" }}
        </button>
      </section>
    </aside>

    <Transition name="bot-v2-drawer"><BotManagerV2 v-if="botManagerV2Open" ref="botManagerV2Editor" @close="closeBotManagerV2" /></Transition>
    <Transition name="plugin-manager"><PluginManager v-if="pluginManagerOpen" @close="closePluginManager" /></Transition>
    <main class="workspace" :inert="botManagerV2Open || pluginManagerOpen" :class="{ 'single-client': !store.snapshot.multiClientEnabled, 'has-workbench': isWorkbench, 'loading-client': showGame && clientLoading, 'accounts-with-clients': route === 'legionnaire' && store.snapshot.multiClientEnabled }">
      <div v-if="!nativeNoticesOwned" class="chrome-toasts">
        <SwipeToast v-if="store.error" :key="`error-${errorNoticeId}`" title="Action failed" :description="store.error" role="alert" :duration="0" inline close-button background="var(--surface-2)" color="var(--text)" fuse-color="#e25e6d" @close="store.error = ''"><template #icon><X :size="18" /></template></SwipeToast>
        <SwipeToast v-if="actionNotice" :key="`action-${actionNoticeId}`" :title="actionNotice" :duration="4000" inline close-button background="var(--surface-2)" color="var(--text)" fuse-color="var(--accent)" @close="actionNotice = ''"><template #icon><ShieldCheck :size="18" /></template></SwipeToast>
        <SwipeToast v-if="route === 'home' && homeNotice" :key="`home-${homeNotice}`" :title="homeNotice" :duration="0" inline close-button background="var(--surface-2)" color="var(--text)" fuse-color="var(--accent)" @close="homeNotice = ''"><template #icon><ShieldCheck :size="18" /></template></SwipeToast>
      </div>
      <section v-if="store.snapshot.homeVisible && route === 'home'" class="home-workspace" data-motion-surface :style="{ '--home-art': `url(${homeArtUrl})` }">
        <template v-if="homePanel === 'news'">
        <button class="android-promo" type="button" @click="openHomeLink('https://github.com/UnknownSecurity/grimoire-mobile/releases/latest')">
          <span class="android-promo-icon"><Smartphone :size="24" /></span>
          <span class="android-promo-copy">
            <small>Grimoire on Android</small>
            <strong>Take your bot manager with you.</strong>
            <span>Download the latest Grimoire Exodus mobile build from the official GitHub release.</span>
          </span>
          <span class="android-promo-action">View Android release <ArrowRight :size="15" /></span>
        </button>


        <div class="home-dashboard">
          <HomeFeed kind="releases" :current-version="store.snapshot.version" />
          <section class="home-accordions" aria-label="Grimoire Home tools">
            <HomeEventSummary @calendar="homePanel = 'calendar'" />
            <article class="home-accordion" :class="{ open: openAccordion === 'bots' }">
              <header>
                <button type="button" @click="toggleAccordion('bots')"><ListTree :size="17" /><span><strong>Bot Manager</strong><small>View GBots available to Quick Load.</small></span><ChevronDown :size="16" /></button>
                <button class="accordion-action" type="button" title="Open Bot folder" aria-label="Open Bot folder" @click="openBotFolder"><FolderOpen :size="16" /></button>
              </header>
              <Transition name="accordion">
                <div v-if="openAccordion === 'bots'" class="accordion-body bot-browser">
                  <p v-if="homeState.quickBotsLoading" class="empty-state">Refreshing available GBots…</p>
                  <p v-else-if="!homeState.quickBots.length" class="empty-state">No GBots are available yet.</p>
                  <button v-for="botName in homeState.quickBots" :key="botName" type="button" @click="openTool('quick-load')"><Bot :size="14" />{{ botName }}</button>
                </div>
              </Transition>
            </article>

            <article class="home-accordion" :class="{ open: openAccordion === 'doctor' }">
              <header>
                <button type="button" @click="toggleAccordion('doctor')"><Stethoscope :size="17" /><span><strong>Grimoire Doctor</strong><small>Check this device for compatibility issues.</small></span><ChevronDown :size="16" /></button>
                <button class="accordion-action" type="button" :disabled="doctorBusy" title="Run diagnostic" aria-label="Run diagnostic" @click="runDoctor"><RefreshCw :size="16" :class="{ spinning: doctorBusy }" /></button>
              </header>
              <Transition name="accordion">
                <div v-if="openAccordion === 'doctor'" class="accordion-body doctor-body">
                  <p>{{ doctorMessage }}</p>
                  <TransitionGroup v-if="doctorChecks.length" name="list-item" tag="ul" class="doctor-list">
                    <li v-for="check in doctorChecks" :key="check.id || check.title" :class="check.status"><span>{{ check.status === 'pass' ? '✓' : check.status === 'warning' ? '!' : check.status === 'fail' ? '×' : '…' }}</span><div><strong>{{ check.title }}</strong><small>{{ check.message }}</small></div></li>
                  </TransitionGroup>
                  <button v-if="doctorRequestId && !doctorBusy" class="compact-button" type="button" @click="copyDoctorResults">Copy privacy-safe results</button>
                </div>
              </Transition>
            </article>

            <article class="home-accordion" :class="{ open: openAccordion === 'roadmap' }">
              <header>
                <button type="button" @click="toggleAccordion('roadmap')"><BookOpen :size="17" /><span><strong>Development Roadmap</strong><small>Current work and what is coming next.</small></span><ChevronDown :size="16" /></button>
              </header>
              <Transition name="accordion">
                <div v-if="openAccordion === 'roadmap'" class="accordion-body">
                  <ul class="roadmap-list">
                    <li><span>✓</span>Current AQW client compatibility<strong>Done</strong></li>
                    <li><span>✓</span>Unified account management and support<strong>Done</strong></li>
                    <li><span>✓</span>Experimental multi-client workspace<strong>Done</strong></li>
                    <li><span>✓</span>Bundled native Flash runtime and verified updates<strong>Done</strong></li>
                    <li><span>✓</span>Self-contained Linux AppImage release package<strong>Done</strong></li>
                    <li><span>✓</span>Startup diagnostics, tray controls, and crash recovery<strong>Done</strong></li>
                    <li><span>✓</span>Flash.ocx / Ruffle engine switcher<strong>Experimental</strong></li>
                    <li><span>•</span>Remote companion control<strong>Planned</strong></li>
                    <li><span>✓</span>Community-maintained bot repository<strong>Done</strong></li>
                  </ul>
                </div>
              </Transition>
            </article>

            <article class="home-accordion" :class="{ open: openAccordion === 'report' }">
              <header>
                <button type="button" @click="toggleAccordion('report')"><MessageSquare :size="17" /><span><strong>Contact / Report Issue</strong><small>Send public-safe feedback from Grimoire.</small></span><ChevronDown :size="16" /></button>
              </header>
              <Transition name="accordion">
                <form v-if="openAccordion === 'report'" class="accordion-body report-form" autocomplete="off" @submit.prevent="submitReport">
                  <p class="contact-note">You can also contact me on Reddit at <button type="button" @click="openHomeLink('https://www.reddit.com/user/Helpful_Cow466/')">u/Helpful_Cow466</button>.</p>
                  <div class="report-grid">
                    <label>Report type<select v-model="reportCategory"><option value="Bug">Bug report</option><option value="Feature">Feature request</option><option value="Support">General support</option></select></label>
                    <label>Grimoire version<input :value="store.snapshot.version" type="text" readonly /></label>
                  </div>
                  <label>Subject<input v-model="reportSubject" type="text" minlength="5" maxlength="100" placeholder="A short summary" required /><small>{{ reportSubject.trim().length }}/100 · minimum 5</small></label>
                  <label>What happened or what should change?<textarea v-model="reportDetails" minlength="20" maxlength="4000" rows="4" placeholder="Describe the issue, expected behavior, or feature idea." required></textarea><small>{{ reportDetails.trim().length }}/4000 · minimum 20</small></label>
                  <label>Steps or additional context <em>(optional)</em><textarea v-model="reportSteps" maxlength="2000" rows="3"></textarea></label>
                  <p class="privacy-note"><strong>Keep reports public-safe.</strong> Remove passwords, account data, tokens, private rooms, logs, and personal information. To attach a GBot, <button type="button" @click="openHomeLink('https://unknownsecurity.github.io/grimoire-exodus/#contact')">use the online form</button>. Report security issues <button type="button" @click="openHomeLink('https://github.com/UnknownSecurity/grimoire-exodus/security/advisories/new')">privately</button>.</p>
                  <p v-if="reportMessage" class="report-message">{{ reportMessage }}</p>
                  <div class="form-actions">
                    <button v-if="reportIssueUrl" class="ghost-button" type="button" @click="openHomeLink(reportIssueUrl)">View issue <ArrowRight :size="14" /></button>
                    <button class="compact-button primary" type="submit" :disabled="!reportFormValid || reportBusy">{{ reportBusy ? 'Sending…' : 'Send report' }}</button>
                  </div>
                </form>
              </Transition>
            </article>
          </section>
        </div>

        </template>
        <HomeFaq v-else-if="homePanel === 'faq'" @link="openHomeLink" @report="openFaqReport" />
        <HomeFeed v-else :kind="homePanel === 'releases' ? 'releases' : 'calendar'" />
      </section>

      <div v-show="isWorkbench" class="workbench-host">
        <Accounts v-if="route === 'accounts' || route === 'legionnaire'" :key="route" :mode="route === 'legionnaire' ? 'legionnaire' : 'accounts'" @manage-accounts="selectRoute('accounts')" />
        <BotRepository v-if="route === 'repository'" />
        <PluginStudio v-if="studioVisited" v-show="route === 'plugins' && pluginPanel === 'plugin-studio'" />
        <PluginDocumentation v-if="route === 'plugins' && pluginPanel === 'plugin-documentation'" />
        <ModernSettings v-if="settingsVisited" :key="settingsRevision" v-show="route === 'settings'" :tab="settingsPanel" @onboarding="onboardingOpen = true" />
      </div>

      <template v-if="!(store.snapshot.homeVisible && route === 'home') && !isWorkbench">
        <section ref="gameSlot" class="game-slot" aria-label="Native AQW game viewport">
          <ClientLoading v-if="clientLoading" :title="activeSession?.title ?? 'AQW Client'"
            :state="activeSession?.state ?? 'Created'" :progress="activeSession?.loadProgress ?? 0" />
        </section>
      </template>

    </main>

    <footer class="statusbar">
      <div v-if="nativeNoticeMode && !nativeNoticesOwned && nativeNotices.length" class="notification-fallback" role="status" :title="nativeNotices[0]?.description"><span>{{ nativeNotices[0]?.title }}</span><button type="button" aria-label="Dismiss notification" @click="closeNativeNotice(nativeNotices[0]!.id)"><X :size="12"/></button></div>
      <span><span class="status-dot online"></span>v{{ store.snapshot.version }}</span>
      <button v-if="!store.snapshot.hideDeviceStats" class="footer-metrics" type="button" aria-label="Process performance actions"
        title="Grimoire and associated WebView2 metrics. Hover or click for performance actions."
        @mouseenter="openFooterMenu('metrics', $event, undefined, true)" @mouseleave="leaveFooterMenu"
        @click="openFooterMenu('metrics', $event)" @contextmenu.prevent="openFooterMenu('metrics', $event)">
        <span><Activity :size="12" />PING <strong>{{ activeSession?.ping == null ? '--' : `${activeSession.ping} ms` }}</strong></span>
        <span><MemoryStick :size="12" /><strong>{{ memoryLabel }}</strong></span>
        <span><Cpu :size="12" /><strong>{{ cpuLabel }}</strong></span>
      </button>
      <span v-if="!store.snapshot.hideDeviceStats" class="footer-divider" aria-hidden="true"></span>
      <div class="status-quick-actions">
        <button
          v-if="showGame"
          class="bank-quick"
          type="button"
          title="Open bank"
          aria-label="Open bank"
          :disabled="!activeSession?.isLoggedIn || actionPending"
          @click="openTool('bank')"
        >
          <Banknote :size="16" />
        </button>
        <button v-if="route !== 'accounts' && store.snapshot.legionnaire?.enabled && store.snapshot.legionnaire?.canSummon" class="bank-quick" type="button" title="Summon Legionnaire" aria-label="Summon Legionnaire" :disabled="actionPending || !store.snapshot.legionnaire?.enabled || !store.snapshot.legionnaire?.canSummon" @click="invoke('accounts.summon')"><Users :size="16" /></button>
      </div>
      <div v-if="store.snapshot.multiClientEnabled" class="footer-clients" :inert="botManagerV2Open || pluginManagerOpen">
        <span class="footer-divider" aria-hidden="true"></span>
        <TransitionGroup class="client-tabs" name="client-tab" tag="section" aria-label="AQW clients" @wheel="scrollFooterClients">
          <div v-for="session in store.snapshot.sessions" :key="session.id" class="client-tab-wrap"
            @mouseenter="openFooterMenu('client', $event, session.id, true)" @mouseleave="leaveFooterMenu"
            @contextmenu.prevent="openFooterMenu('client', $event, session.id)"
            @keydown.up.prevent="openFooterMenu('client', $event, session.id)"
            @keydown.shift.f10.prevent="openFooterMenu('client', $event, session.id)">
            <button class="client-tab" :data-client-id="session.id" :class="{ active: session.isActive && !store.snapshot.homeVisible }" type="button"
              :aria-disabled="session.supportControlled || undefined"
              :title="session.supportControlled ? 'Support controls this client. Hover or right-click to pause Support.' : `${session.title} · Hover or right-click for actions`"
              @click="session.supportControlled ? openFooterMenu('client', $event, session.id) : activateSession(session.id)">
              <Monitor :size="12" /><span class="client-tab-title">{{ session.title }}</span>
              <small v-if="session.supportControlled" class="support-client-badge" aria-hidden="true">Support</small>
              <span class="mini-dot" :class="{ running: session.botRunning }"></span>
            </button>
          </div>
        <button v-if="store.snapshot.canCreateClient" key="add-client" class="add-client" type="button" aria-label="New client" title="New client · Hover or right-click for options"
          :disabled="actionPending" @mouseenter="openFooterMenu('create', $event, undefined, true)" @mouseleave="leaveFooterMenu"
          @click="closeFooterMenu(); invoke('sessions.create')" @contextmenu.prevent="openFooterMenu('create', $event)"
          @keydown.up.prevent="openFooterMenu('create', $event)"><CirclePlus :size="15" /></button>
        </TransitionGroup>
      </div>
      <div class="status-actions">
        <div v-if="store.snapshot.location.available" class="location-controls">
          <label title="Current cell"><span>Cell</span><select v-model="selectedCell" @focus="refreshLocation" @change="refreshPadsForCell"><option value="" disabled>Select cell</option><option v-for="cell in cellOptions" :key="cell" :value="cell">{{ cell }}</option></select></label>
          <label title="Current pad"><span>Pad</span><select v-model="selectedPad" @focus="refreshLocation"><option value="" disabled>Select pad</option><option v-for="pad in padOptions" :key="pad" :value="pad">{{ pad }}</option></select></label>
          <button class="icon-status-button" type="button" title="Read current cell and pad" aria-label="Read current cell and pad" :disabled="actionPending" @click="refreshLocation"><RefreshCw :size="14" /></button>
          <button class="icon-status-button" type="button" title="Move to selected cell and pad" aria-label="Move to selected cell and pad" :disabled="!selectedCell || !selectedPad || actionPending" @click="moveLocation"><MapPin :size="14" /></button>
        </div>
        <button type="button" @click="openTool('quick-load')"><ListTree :size="15" />Quick Load <ChevronDown :size="14" /></button>
      </div>
    </footer>
  </div>
  <FooterMenu v-if="footerMenu" :kind="footerMenu.kind" :anchor="footerMenu.anchor" :session="footerMenuSession"
    :focus-menu="footerMenu.focusMenu"
    :can-create="store.snapshot.canCreateClient" :can-close="store.snapshot.sessions.length > 1"
    :native-overlay="store.snapshot.nativeTooltips === true" :performance="store.snapshot.systemMetrics"
    @enter="keepFooterMenu" @leave="leaveFooterMenu" @close="closeFooterMenu" @action="runFooterAction"
    @error="store.fail('The footer menu could not be displayed. Try again.')" />
  <Onboarding v-if="onboardingOpen" @completed="completeOnboarding" />
  </WarmTooltipGroup>
</template>
