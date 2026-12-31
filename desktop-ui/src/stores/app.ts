import { defineStore } from "pinia";

export interface ClientSnapshot {
  id: string;
  title: string;
  state: string;
  engine: string;
  isActive: boolean;
  supportControlled?: boolean;
  isLoggedIn: boolean;
  isReady?: boolean;
  loadProgress: number;
  ping: number | null;
  botRunning: boolean;
  botName: string;
  botIndex: number;
  commandCount: number;
}

export interface BotSnapshot {
  running: boolean;
  name: string;
  index: number;
  commandCount: number;
  activeAction: string | null;
  runtime: string;
}

export interface ClientOptionsSnapshot {
  infiniteRange: boolean;
  provokeCell: boolean;
  provokeMap: boolean;
  targetMagnet: boolean;
  lagKiller: boolean;
  hidePlayers: boolean;
  skipCutscenes: boolean;
  disableAnimations: boolean;
  untargetSelf: boolean;
  autoSaveState: boolean;
  fastWalk: boolean;
}

export interface ClientLocationSnapshot {
  available: boolean;
  cell: string;
  pad: string;
  cells: string[];
  pads: string[];
}

export interface UpdateSnapshot {
  available: boolean;
  version: string;
  isPrerelease: boolean;
  installing: boolean;
}

export interface LegionnaireSnapshot {
  enabled: boolean; supportType: string; roomId: number; freshJoinRetries?: boolean; master: string | null;
  canSummon: boolean; hasCharacters: boolean;
  slots: { index: number; accountId: string | null; enabled: boolean; status: string; canSummon?: boolean; previewStatus?: string }[];
}

export interface AppSnapshot {
  systemMetrics?: { cpuPercent: number; memoryBytes: number; boosting?: boolean; memoryBusy?: boolean; canReclaimMemory?: boolean };
  botManagerV2Unlocked?: boolean;
  onboardingRequired?: boolean;
  legionnaire?: LegionnaireSnapshot;
  accountsRuntime?: { sessionId: string; accountId: string | null; username: string; loggedIn: boolean; active: boolean; support: boolean; master: boolean; state: string; server?: string | null; map?: string | null; room?: string | null; restarting?: boolean; restartFailed?: boolean }[];
  accountPreviews?: Record<string, string>;
  nativeTooltips?: boolean;
  workspace?: string | null;
  version: string;
  homeVisible: boolean;
  hideDeviceStats: boolean;
  windowState: "Normal" | "Minimized" | "Maximized";
  activeSessionId: string | null;
  multiClientEnabled: boolean;
  canCreateClient: boolean;
  sessions: ClientSnapshot[];
  activeBot: BotSnapshot;
  update: UpdateSnapshot;
  location: ClientLocationSnapshot;
  options: ClientOptionsSnapshot;
}

const emptyState: AppSnapshot = {
  version: "Development",
  homeVisible: true,
  hideDeviceStats: false,
  windowState: "Normal",
  activeSessionId: null,
  multiClientEnabled: false,
  canCreateClient: false,
  sessions: [],
  activeBot: {
    running: false,
    name: "Untitled Bot",
    index: 0,
    commandCount: 0,
    activeAction: null,
    runtime: "00:00:00"
  },
  update: {
    available: false,
    version: "",
    isPrerelease: false,
    installing: false
  },
  location: {
    available: false,
    cell: "",
    pad: "",
    cells: [],
    pads: []
  },
  options: {
    infiniteRange: false,
    provokeCell: false,
    provokeMap: false,
    targetMagnet: false,
    lagKiller: false,
    hidePlayers: false,
    skipCutscenes: false,
    disableAnimations: false,
    untargetSelf: false,
    autoSaveState: false,
    fastWalk: false
  }
};

export const useAppStore = defineStore("app", {
  state: () => ({
    snapshot: emptyState,
    ready: false,
    message: "Connecting to Grimoire…",
    error: ""
  }),
  getters: {
    activeSession(state): ClientSnapshot | undefined {
      return state.snapshot.sessions.find((session) => session.id === state.snapshot.activeSessionId);
    }
  },
  actions: {
    apply(snapshot: AppSnapshot) {
      this.snapshot = snapshot;
      this.ready = true;
      this.message = "";
      this.error = "";
    },
    fail(message: string) {
      this.error = message;
    }
  }
});
