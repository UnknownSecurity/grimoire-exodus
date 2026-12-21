# P2.1: bounded asset streaming and public-cache experiment

Ruffle's local adapter now streams upstream bodies and pinned runtime files
through a 64 KiB copy buffer. It no longer builds a whole upstream MemoryStream
and a second `ToArray` copy, or reads every runtime file into a byte array before
sending it. The existing 64 MiB upstream body ceiling remains enforced.

The public-asset cache is a separate, **default-off, in-memory experiment** enabled
with `--ruffle-public-asset-cache` at application startup. Existing processes keep
their mode. No cache directory, persistent preference, account data migration or
SWF rebuild is involved. Flash and legacy GBot serialization/command contracts
retain their existing paths.

## Streaming contract

Known-length responses keep their declared length. Unknown-length responses use
HTTP/1.1 chunked framing, with the final chunk written only after bounded,
successful EOF. Declared oversize responses receive 502 before body headers are
sent. Overflow, truncation, cancellation or I/O failure after headers closes the
incomplete response; it does not append a second HTTP error or publish a cache
entry. This follows the incomplete-message distinctions in [RFC 9112](https://www.rfc-editor.org/rfc/rfc9112.html#section-8).

Status/error bodies, safe validators, single byte ranges and content encoding
are preserved. Ranges use `HttpWebRequest.AddRange`; malformed/multiple ranges
are rejected. Redirects are not followed upstream, and only HTTPS redirects
within the official game origin/path are rewritten to the local route. Encoded
traversal, foreign origins, userinfo and nondefault ports cannot expand that
route. Pinned local runtime filenames retain their existing allowlist.

HTTP input reads have a 30-second deadline, followed by a separate 30-second
HTTP handling/transfer deadline. Host cancellation also ends these stages.
Timeouts close the owned downstream socket and abort the owned upstream request;
asynchronous WebRequest timeouts require application handling. [Microsoft's Abort documentation](https://learn.microsoft.com/en-us/dotnet/api/system.net.httpwebrequest.abort?view=netframework-4.8.1)
The HTTP deadlines do not expire an established SmartFox/WebSocket tunnel.
The existing 24 handled-connection limit includes those tunnels; admission wait
is separate from the HTTP-stage deadlines.

The byte ceiling applies to transferred entity bytes, before browser content
decoding. TLS/socket buffers, incoming request bodies, Ruffle's own SWF/image
decoding, AVM2 allocation and GPU resources are outside the copy-buffer budget.
Streaming can reduce native allocation pressure and allow earlier delivery, but
it does not prove a lower animation frame time.

## Public-cache contract

Each local host owns its entries; clients share quota accounting, never entries.
Candidates must be cookie-free GETs without a body, query string, authorization,
range, cache-control override or conditional headers. Only static SWF/PNG/JPEG/
GIF/WebP paths under the official `/game/gamefiles/` prefix qualify. Encoded paths,
APIs, POSTs and query-based version/cache-busting requests bypass the experiment.

A candidate response must be complete HTTP 200 with a matching static MIME type,
known positive length, explicit `public` plus positive `max-age`, and a usable
Date. Private/no-store/no-cache, Set-Cookie, Vary, content encoding, partial ranges
and Location headers prevent storage. Freshness accounts for Date, Age, request
delay and body-transfer time, then caps reuse at 60 seconds using a monotonic
expiry. There is no stale serving or background revalidation.

This policy is deliberately stricter than general HTTP caching. In particular,
Set-Cookie is an exclusion chosen for this experiment, rather than a universal
HTTP-cache prohibition. [RFC 9111](https://www.rfc-editor.org/rfc/rfc9111.html#section-3)
Anonymous candidate transfers use a separate cookie jar so concurrent login
cannot attach session cookies to them. Response cookie updates/deletions still
reach the owning session jar. Cookie-bearing requests bypass stored entries.
Other requests use the existing session cookie jar. The Windows HTTP cache is
bypassed, and every downstream route retains `Cache-Control: no-store`.

| Payload reservation | Bound |
| --- | --- |
| One captured public response | 512 KiB |
| Resident entries per client | 8 MiB and 64 entries, LRU eviction |
| Process-wide payloads | 32 MiB and 256 reservations, including captures and active readers |
| Freshness | Origin freshness remaining, capped at 60 seconds |

Quota refusal skips capture and continues streaming. An active reader retains
its reservation through its async write, even if the entry is evicted or its
host is disposed. Incomplete transfers never transfer ownership to the cache.
Expired entries are removed on lookup; all remaining entries are released on
host disposal. Headers/bookkeeping and uncollected garbage add heap overhead
beyond the logical payload reservations.

The cache trusts the origin's public freshness declaration and does not validate
SWF/image format or visual fidelity. A mutable URL can reuse its prior public
representation within the permitted lifetime. Distinct versioned filenames have
distinct keys; query-based versions bypass caching. Promote no default based
solely on synthetic hit counts.

## Benchmarking and diagnostics

Compare fresh test clients in the same build with the experiment off and on,
holding renderer, quality, frame cap, scene, client count and bot activity fixed.
A warm-cache trial needs an actual repeated qualifying HTTP request within its
freshness window. Game-side asset reuse, cookies, query strings or origin headers
can leave the host-cache hit count at zero. Check eligibility/hit counters before
attributing a warm-room difference to this cache.

The existing automatic capture begins after login/readiness. It can measure
post-login map/asset requests; it does not capture initial bootstrap loading.
Use an explicit local allocation/network trace for startup questions. Keep the
warmup shorter than the cache lifetime when measuring repeated asset loads, and
follow the [capture guide](ruffle-benchmark-capture.md) for repeated A/A then A/B
runs. No authenticated crowded-room performance result is claimed here.

Reports add `assetTransport: bounded-stream-v1`, `publicAssetCache` mode and fixed
limits. The comparison utility sanitizes the mode and reports cache hits, saved
payload MiB and the upstream first-body-byte p95 bucket. A Ruffle pair can vary
the cache mode as its declared controlled factor.

| Aggregate | Meaning |
| --- | --- |
| `AssetStreamBufferBytes` | Copy-buffer size samples for streamed bodies/runtime files |
| `AssetFirstByteMs` | Upstream request start to first completed downstream body write; excludes cache hits and admission wait |
| `AssetPartialResponseBytes` | Completed body writes observed before a failed transfer |
| `AssetResponseBytes` | Successful body payload bytes, including cache hits; excludes HTTP/TLS framing |
| `AssetCacheHits`, `AssetCacheMisses` | Reused entries versus candidate lookups without an entry |
| `AssetCacheBypasses` | Ineligible requests or candidate responses that fail storage policy |
| `AssetCacheSavedBytes` | Body payload bytes served from memory rather than upstream |
| `AssetCacheStores`, `AssetCacheExpired`, `AssetCacheEvictions` | Store and removal observations |
| `AssetCacheAdmissionRejected` | Process reservation refusal |
| `AssetCacheRetainedBytes` | Resident entry payload samples for the owning client |

Misses include candidates whose eventual responses cannot be cached. First-byte
timing is a body-forwarding observation, rather than header TTFB or rendered-frame
latency. Existing `AssetRequestMs`, failures, process memory/GC and cadence metrics
remain relevant. Reports add no asset URLs, query strings, cookies, identifiers
or payloads. No public-cache bytes are persisted.

## Validation scope

`Test-RuffleAssets.ps1` checks the production local adapter with synthetic
upstream fixtures, while retaining production URI validation. It verifies first
delivery before upstream EOF, framing/size ceilings, truncation, status/range/
encoding/redirect fidelity, cookie handling including a concurrent deletion,
cancellation/disposal, disabled and per-client caches, freshness exclusions,
LRU/count/byte/process quotas, active-reader retention and aggregate privacy.
The real loader smoke supports `-PublicAssetCache` and verifies the requested
mode reaches the live host. These checks do not replace authenticated gameplay,
prolonged multi-client soak or loading/frame-time measurements.

Debug and Release checks use isolated repository output because the normal Debug
output is in use. The default build refused that destination before replacing
outputs. No running application was stopped or modified, and this milestone
does not edit the unrelated shell work.

The commands below passed. For each configuration, `$configuration` is `Debug`
or `Release`, and `$output` is `app/obj/p21-build/$configuration`.

| Command | Configuration/result |
| --- | --- |
| `.\exodus.ps1 build -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-RuffleEngine.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass; includes asset fixtures and earlier engine milestones |
| `.\tests\Test-RuffleLoadProgress.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| Same loader command with `-PublicAssetCache` | Debug and Release pass |
| `.\tests\Test-FlashLoadProgress.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-RuffleSocketProxy.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-ClientSessionIsolation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug pass; Release passes on isolated retry, as described below |
| `.\tests\Test-MultiClientBotIsolation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-ModernUiProtocol.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-FlashActivation.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass |
| `.\tests\Test-HotStateBridge.ps1 -Configuration $configuration -OutputDirectory $output` | Debug and Release pass on Flash and Ruffle |
| `.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration $configuration -OutputDirectory $output -BotDirectory .\app\Bot` | Debug and Release loading/round-trip checks pass |
| `.\tests\Test-UpdateService.ps1 -Configuration Release -OutputDirectory app/obj/p21-build/Release` | Pass |
| `.\tests\Test-StartupDiagnostics.ps1 -Configuration Release -OutputDirectory app/obj/p21-build/Release` | Pass |
| `.\tests\Test-UpdaterMerge.ps1 -Configuration Release -OutputDirectory app/obj/p21-build/Release` | Pass |
| `.\tests\Test-PerformanceCaptureComparison.ps1` | Pass |
| `.\exodus.ps1 installer` | Packaging passes with existing ICE fallback |
| `git diff --check` | Pass |

The first Release session-isolation run failed the existing assertion that
stopping one packet spammer must not stall another client. Running the same test
alone passed; its assertion and timing threshold were not changed. This is a
remaining timing-sensitive validation limitation. WiX ICE validation returned
exit code 204, and the build's existing retry with ICE validation suppressed
produced the installer; ICE validation itself was unavailable.

The shipped ActionScript source and SWF were not changed by P2.1. No manual
authenticated gameplay or prolonged multi-client soak was performed.
