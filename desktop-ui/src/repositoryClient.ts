import { bridge } from './bridge';
export interface RepositoryItem {
  id: string; bot_id: string; version: number; title: string; description: string;
  category: string; license: string; author_name: string; status: string; review_note: string;
  sha256: string; command_count: number; warnings: string[]; published?: boolean; own?: boolean;
  vote_count?: number; upvoted?: boolean; contributor_id?: string; contributor_points?: number;
  expires_at?:string|null;
}
export interface ContributorProfile {
  id:string;displayName:string;points:number;own:boolean;publishedBots:number;upvotesReceived:number;
  publicationPoints:number;upvotePoints:number;
}
export interface UpvoteResult {voteCount:number;upvoted:boolean;contributorId:string;contributorPoints:number}
export interface RepositoryReport {
  id:string;bot_id:string|null;submission_id:string|null;title:string;author_name:string;version:number;
  reporter_name:string;reason:'broken'|'unsafe'|'other';details:string;status:'open'|'resolved'|'dismissed';
  resolution_note:string;resolver_name:string|null;resolved_at:string|null;created_at:string;content_available:boolean;
}
export interface ReportPage {reports:RepositoryReport[];hasMore:boolean;nextCursor:string|null}
export interface RepositoryPage { bots?: RepositoryItem[]; submissions?: RepositoryItem[]; page: number; hasMore: boolean; nextCursor?: string|null; pageSize?: number }
interface Response<T> { success: boolean; data?: T; message?: string; code?: string; cancelled?: boolean; saved?: boolean; name?: string; commands?: number }
export async function repositoryRequest<T>(action: string, parameters: Record<string, unknown> = {}, signal?: AbortSignal): Promise<Response<T>> {
  const started = await bridge.request<Response<T> & {operationId?: string}>(`repository.${action}`,parameters);
  if (!started.operationId) return started;
  const deadline=Date.now()+60000;
  while(!signal?.aborted && Date.now()<deadline) {
    const result=await bridge.request<{complete:boolean;result?:Response<T>}>('workspace.operation',{operationId:started.operationId});
    if(result.complete&&result.result) return result.result;
    await new Promise(resolve=>window.setTimeout(resolve,150));
  }
  throw new Error(signal?.aborted?'Request cancelled.':'The repository did not respond in time. Please retry.');
}
