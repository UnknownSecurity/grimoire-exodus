import { bridge } from "./bridge";

export interface RepositoryAccountState {
  success: boolean;
  authenticated: boolean;
  displayName: string;
  role: string;
  canSelfPublish?: boolean;
  message: string;
  code: string;
  remembered?: boolean;
  rememberedEmail?: string;
}

export async function repositoryAccount(
  action: "state" | "login" | "register" | "logout" | "forget",
  input: { email?: string; username?: string; password?: string; remember?: boolean; useRemembered?: boolean } = {},
  signal?: AbortSignal
): Promise<RepositoryAccountState> {
  const operation = await bridge.request<{ operationId: string }>(`repository.auth.${action}`, input);
  const deadline = Date.now() + 25000;
  while (!signal?.aborted && Date.now() < deadline) {
    const response = await bridge.request<{ complete: boolean; result?: RepositoryAccountState }>("workspace.operation", { operationId: operation.operationId });
    if (response.complete && response.result) return response.result;
    await new Promise(resolve => window.setTimeout(resolve, 150));
  }
  throw new Error(signal?.aborted ? "Request cancelled." : "The repository did not respond in time. Please try again.");
}
