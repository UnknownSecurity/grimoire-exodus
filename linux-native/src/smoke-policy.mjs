// Only an explicit denial of the initial metadata endpoint qualifies as an
// unavailable external dependency. Runtime, bridge and later asset faults fail.
export const gameServiceUnavailable=diagnostics=>diagnostics.versionRequests>0&&diagnostics.movieRequests===0&&diagnostics.upstreamFailures===0&&diagnostics.lastStatus===403;
