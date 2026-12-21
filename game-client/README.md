# Desktop game client

The ActionScript sources under `AS3/` and `grimoire-exodus.swf` belong to the
Windows desktop client. The checked-in SWF is loaded by the app-local ActiveX
Flash Player and must remain a Flash Player-compatible publish output.

Android source and AIR packaging now live in
[`UnknownSecurity/grimoire-mobile`](https://github.com/UnknownSecurity/grimoire-mobile).
Never copy a mobile AIR compiler output over the desktop SWF: an AIR-targeted
artifact can report a valid ActiveX ready state while executing none of the
desktop bootstrap callbacks, leaving Home at `Loading AQW 0%`.

The desktop artifact is SHA-256 pinned by `exodus.ps1`. An intentional desktop
publish must update that pin in the same change. Mobile releases are versioned
and built independently in the mobile repository.

## Building the Flash Player bootstrap

The runtime SWF is published from `AS3/grimoire/Root.as` with Apache Flex 4.16.1,
Java, and the Flash Player 32 `playerglobal.swc`. The output targets Flash Player
32 / SWF 43 at the existing black 960×550 stage and 30 FPS default. It is not an AIR
application. The compiler needs three explicit safe fallback returns in the
existing try/catch methods; these do not change their return values.

Obtain the SDK from the [official Apache archive](https://archive.apache.org/dist/flex/4.16.1/binaries/)
and the [Flash Player 32 API library](https://fpdownload.macromedia.com/get/flashplayer/updaters/32/playerglobal32_0.swc).
Keep both in ignored tooling storage. The reviewed SDK ZIP SHA-256 is
`757AA19299C8A9C8AF0901C1AE35F97FA94B7AF0B0A9ABC2BAB04FE61D756E8B`.
The build script verifies the compiler JAR and playerglobal hashes before use.
With the SDK extracted to `.tools/flex/sdk` and playerglobal at
`.tools/flex/sdk/frameworks/libs/player/32.0/playerglobal.swc`, run:

```powershell
.\game-client\Build-DesktopSwf.ps1
```

The script compiles to an ignored temporary output before replacing the target,
then prints its SHA-256. Set `DesktopSwfHash` in `exodus.ps1` to that value for an
intentional publish. `-OutputPath app/obj/bootstrap-preview.swf` builds a preview
without changing the runtime artifact. Flex embeds a build timestamp in the
ProductInfo tag, so byte hashes change on rebuild even when executable content
is unchanged; the pin always identifies the exact reviewed output.

The Ruffle page supplies `grimoireRuffle=1` as a load parameter. Both engines use
the additive `GetBridgeStatus` and `SetFrameRate` callbacks and a deferred native
`gameReady` notification after all callback registrations finish. The version-1
acknowledgement contains only readiness, host mode, byte-loading mode, the actual
stage frame-rate cap, and the public asset base. Download progress alone does not
mark built-in engine sessions ready. Legacy `SetFPS` and existing bot callback
names remain available. An acknowledged cap is not a measurement of achieved FPS.

After intentionally replacing the desktop SWF, build the Windows client and run:

```powershell
.\tests\Test-FlashLoadProgress.ps1 -Configuration Debug
.\tests\Test-RuffleLoadProgress.ps1 -Configuration Debug
.\tests\Test-RuffleEngine.ps1 -Configuration Debug
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Debug -BotDirectory .\app\Bot
```

The live loading checks require callback readiness and acknowledged 30/60 FPS
stage caps in Flash and Ruffle. The Ruffle check also verifies byte-loading mode,
the asset base and deferred host re-entry. No account login is needed.

P0.3 adds `SetPerformanceCapture` and the numeric-only `performanceStats`
notification. The probe is off by default and records bounded ENTER_FRAME
histograms and scene-condition observations without changing gameplay settings.
Both live loading checks exercise a short capture on the rebuilt SWF. See
[`docs/ruffle-benchmark-capture.md`](../docs/ruffle-benchmark-capture.md) for the
opt-in capture workflow and interpretation limits. Existing callbacks and legacy
GBot serialization remain unchanged.

P1.2 adds synchronous `GetHotState` and `ApplyHotOption` callbacks and advertises
`hotStateProtocol: 1` in bootstrap status. Reads are scalar and on demand; the
option callback allowlists animation state, world visibility and walk speed,
acknowledging the effective value and whether a field changed. Existing callbacks
remain available. See [scoped reads and scalar transitions](../docs/ruffle-hot-state.md)
for freshness, fallback, privacy and benchmark limits.

For repository-controlled ActionScript tests, `Build-DesktopSwf.ps1` also accepts
`-EntryPoint tests/fixtures/HotStateFixture.as -OutputPath app/obj/hot-state-fixture.swf`.
A custom entry point requires an explicit output path. This fixture is never
included in the application payload; `Test-HotStateBridge.ps1` builds and uses it
without changing the runtime artifact or its pin.
