import { bridge } from "./bridge";

export interface NativeTooltipPayload {
  text: string; shortcut: string; fontSize: number;
  x: number; y: number; width: number; height: number; viewportWidth: number; viewportHeight: number;
}
export interface NativeTooltipRenderer {
  show(payload: NativeTooltipPayload): Promise<boolean>;
  hide(): void;
}

export function createNativeTooltipRenderer(transport: Pick<typeof bridge, "request"> = bridge): NativeTooltipRenderer {
  let requested = false;
  return {
    async show(payload) {
      requested = true;
      const result = await transport.request<{ shown: boolean }>("ui.tooltip.show", { ...payload });
      return result.shown === true;
    },
    hide() {
      if (!requested) return;
      requested = false;
      void transport.request("ui.tooltip.hide").catch(() => undefined);
    }
  };
}
