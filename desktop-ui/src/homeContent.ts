import { bridge } from "./bridge";

export async function contentOperation<T>(method: string, params: Record<string, unknown> = {}): Promise<T> {
  const job = await bridge.request<{ operationId: string }>(method, params);
  for (let index = 0; index < 600; index++) {
    const state = await bridge.request<{ complete: boolean; result: T }>("workspace.operation", job);
    if (state.complete) return state.result;
    await new Promise(resolve => window.setTimeout(resolve, 400));
  }
  throw new Error("The public feed is taking longer than expected. Try again later.");
}

export { dayKey, localDay, occursOn, type CalendarEvent } from "./calendarDates";
