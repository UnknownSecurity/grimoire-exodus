export const protocolVersion = "1.0";

export interface BridgeError {
  code: string;
  message: string;
  retryable: boolean;
}

export interface BridgeEvent<T = unknown> {
  protocol: string;
  event: string;
  sequence: number;
  payload: T;
}

interface BridgeResponse<T> {
  protocol: string;
  id: string;
  ok: boolean;
  result?: T;
  error?: BridgeError;
}

interface WebViewChannel {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (event: MessageEvent) => void): void;
}

declare global {
  interface Window {
    chrome?: { webview?: WebViewChannel };
  }
}

type PendingRequest = {
  resolve: (value: unknown) => void;
  reject: (reason: Error) => void;
  timer: number;
  characters: number;
};

export class BridgeRequestError extends Error {
  readonly code: string;
  readonly retryable: boolean;
  constructor(message: string, code: string, retryable: boolean) {
    super(message);
    this.name = "BridgeRequestError";
    this.code = code;
    this.retryable = retryable;
  }
}

class DesktopBridge {
  private static readonly maximumPending = 64;
  private static readonly maximumCharacters = 2 * 1024 * 1024;
  private static readonly maximumMessageCharacters = 256 * 1024;
  private counter = 0;
  private pendingCharacters = 0;
  private closed = false;
  private readonly pending = new Map<string, PendingRequest>();
  private readonly eventListeners = new Set<(event: BridgeEvent) => void>();

  constructor() {
    window.chrome?.webview?.addEventListener("message", (event) => this.receive(event.data));
    window.addEventListener("pagehide", () => {
      this.closed = true;
      for (const id of this.pending.keys()) {
        this.take(id)?.reject(new BridgeRequestError("The UI page was closed.", "UI_UNAVAILABLE", false));
      }
    });
  }

  get available(): boolean {
    return !this.closed && Boolean(window.chrome?.webview);
  }

  onEvent(listener: (event: BridgeEvent) => void): () => void {
    this.eventListeners.add(listener);
    return () => this.eventListeners.delete(listener);
  }

  request<T>(method: string, params: Record<string, unknown> = {}): Promise<T> {
    if (!this.available) {
      return Promise.reject(new Error("The desktop bridge is not available."));
    }
    if (this.pending.size >= DesktopBridge.maximumPending)
      return Promise.reject(new BridgeRequestError("Grimoire is busy. Try again shortly.", "UI_BUSY", true));

    const id = `ui-${Date.now()}-${++this.counter}`;
    let serialized: string;
    try { serialized = JSON.stringify({ protocol: protocolVersion, id, method, params }); }
    catch { return Promise.reject(new BridgeRequestError("The UI request could not be encoded.", "INVALID_REQUEST", false)); }
    if (serialized.length > DesktopBridge.maximumMessageCharacters)
      return Promise.reject(new BridgeRequestError("The UI request is too large.", "REQUEST_TOO_LARGE", false));
    if (serialized.length > DesktopBridge.maximumCharacters - this.pendingCharacters)
      return Promise.reject(new BridgeRequestError("Grimoire is busy. Try again shortly.", "UI_BUSY", true));
    return new Promise<T>((resolve, reject) => {
      // Native pickers/confirmations are modal and may remain open while the user
      // chooses a file or reads a warning. Their response arrives on dismiss.
      const interactive = ["footer.action", "accounts.support", "accounts.use", "legionnaire.remove", "plugins.import", "plugins.export", "plugins.exportSdk", "plugins.manager.browse", "settings.save",
        "settings.install", "settings.deleteCredentials", "settings.reset", "settings.onboarding.restart", "settings.restart", "repository.file.choose", "repository.bot.download", "bots.editor.load", "bots.editor.save"].includes(method);
      const timer = interactive ? 0 : window.setTimeout(() => {
        this.take(id)?.reject(new BridgeRequestError("Grimoire did not answer the UI request in time.", "REQUEST_TIMEOUT", false));
      }, 10000);
      this.pending.set(id, {
        resolve: resolve as (value: unknown) => void,
        reject,
        timer,
        characters: serialized.length
      });
      this.pendingCharacters += serialized.length;
      try { window.chrome!.webview!.postMessage(JSON.parse(serialized)); }
      catch { this.take(id)?.reject(new BridgeRequestError("The UI request could not be sent.", "TRANSPORT_FAILED", false)); }
    });
  }

  private take(id: string): PendingRequest | undefined {
    const request = this.pending.get(id);
    if (!request) return undefined;
    this.pending.delete(id);
    this.pendingCharacters -= request.characters;
    window.clearTimeout(request.timer);
    return request;
  }

  private receive(message: unknown): void {
    if (!message || typeof message !== "object") return;
    const value = message as Partial<BridgeResponse<unknown> & BridgeEvent>;
    if (typeof value.event === "string") {
      this.eventListeners.forEach((listener) => listener(value as BridgeEvent));
      return;
    }
    if (typeof value.id !== "string") return;
    const pending = this.take(value.id);
    if (!pending) return;
    if (value.ok) {
      pending.resolve(value.result);
      return;
    }
    pending.reject(new BridgeRequestError(value.error?.message ?? "The Grimoire action failed.", value.error?.code ?? "ACTION_FAILED", value.error?.retryable === true));
  }
}

export const bridge = new DesktopBridge();
