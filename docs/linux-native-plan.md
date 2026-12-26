# Linux host without Wine

The native Linux preview is isolated in `linux-native/`. Windows remains the
existing .NET Framework application, with its current projects, runtime pins,
ActiveX bridge, Vue build output, updater and release workflow. The native host
must not modify those outputs or import a Windows account vault.

## First milestone

- Run Electron on Linux, with sandboxing and context isolation enabled.
- Rebuild the existing Vue shell into a separate generated directory.
- Reuse the pinned Ruffle web runtime and checked-in ActionScript bridge.
- Provide bounded, allowlisted host messages and synchronous game callbacks.
- Restrict game HTTP and TCP forwarding to the existing trusted-host boundary.
- Prove actual game startup; a window or synthetic bootstrap is insufficient.
- Package separately for Debian and Arch, with distinct application data.

This milestone does not establish full Windows feature parity. Unimplemented
operations must return structured errors instead of fake successes.

The initial implementation reaches AQW's login screen with the real game-ready
notification at 100% loading and a successful synchronous `GetBridgeStatus`
callback. Local Debian and Arch packages build under a separate package identity.
Authenticated gameplay and execution on an Arch installation remain unverified.
The existing Windows Debug build and legacy GBot compatibility checks pass.

## Portable backend

The native host now launches a self-contained .NET 10 backend. The original
`BotJson` allowlist, configuration defaults, `IBotCommand`/`IBotEngine` contracts,
and Plugin SDK sources are reused without editing the Windows project. Generated
native data contracts retain checked-in legacy type names and extension fields;
they do not execute the Windows command bodies. The native executor registry is
explicit and checks unsupported commands/options before starting a run.

The runner has explicit handlers for every checked-in legacy command type,
including conditional flow, combat and safe skills, inventory/shop/bank actions,
equipment sets, nested bots, packets and account-site buyback. Historical no-op
commands retain that behavior. Background workers maintain rest, boosts, quests,
drops, relogin, AFK handling and configured game options. Runs own cancellation,
configuration revisions and serialized game effects. Stopping a run awaits its
workers before another run can replace it. Renderer admission checks prevent
cancelled queued actions from executing later; session lifetimes also constrain
SDK services. Packet ingress retains bounded drop metadata rather than raw bodies.

Nested bots and equipment sets use explicitly imported native storage. Buyback
keeps credentials in the keyring host, captures the matching saved account, and
submits only free confirmations. It is tested against synthetic HTTP fixtures.
All authenticated gameplay, recovery against real disconnects, and the current
account-site layout still require live qualification. Handler coverage and
simulated execution are not evidence of full Windows parity.

Plugin Studio and explicit portable-DLL management use the linked SDK 1.1 API.
Compilation, diagnostics, simulated Test, captured-client Run, cooperative Stop,
private plugin storage and source drafts are available. Windows UI plugins are
rejected rather than loaded through Wine. Full-trust plugin code is not sandboxed.

The synchronous ActionScript callback contract is a migration gate. Do not silently
replace it with asynchronous IPC. Linux credentials use Electron safeStorage with
a supported desktop keyring and no plaintext fallback. The Windows DPAPI vault
cannot be copied into this preview.

## Qualification

Validate native processes and dependencies, Vue rendering, real Ruffle startup,
game networking, per-session isolation and legacy bot behavior separately. Native
Linux packaging must not contain Wine, Winetricks, Flash.ocx, WebView2, or a Windows
native executable or COM payload. Cross-platform managed .NET assemblies are
expected in the self-contained backend. Windows smoke tests remain required for shared
source changes. Native assets are published as Linux beta downloads alongside the
Wine beta packages; the containing Windows release can be stable independently.
