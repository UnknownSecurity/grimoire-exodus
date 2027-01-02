![Grimoire Exodus](docs/assets/grimoire-github-banner.png)

# Grimoire Exodus

Grimoire Exodus is a maintained AQW automation client based on Grimlite Rev. It is developed and maintained by **dsenin**.

The **1.10.1 stable release** provides the normal in-app upgrade path for existing 1.10.0 users. It carries [Plugin SDK 1.2](docs/sdk-1.2.md), official Control Center and [MCP plugins](docs/official-mcp.md), and a Vue Plugin Manager drawer. It also includes notification overlays that preserve the game viewport, client options restored after relogin/reload, a packet-spammer reliability fix, and Bot Repository support for GBots up to **4 MiB**. Home → Release Notes opens without a hero banner, and **Account Manager** manages saved characters.

> **Ruffle remains Beta in the 1.10.1 release.** Windows gameplay now uses the native engine. Beta development focuses on smoother busy-room performance, lower memory use and reliable multi-client sessions. Short controlled tests show lower memory use and faster game communication. Crowded-room freezes, an intermittent multi-client crash, and substantial memory growth during extended gameplay remain under investigation.

**Bot Manager has been tested and is stable in the workflows checked so far.** Legacy GBot loading, command compatibility, and saved-file round trips pass the current checks; longer farming runs continue to receive testing.

The [current stable release](https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/v1.10.1) carries the native Windows Ruffle Beta engine. Existing v1.10.0 users can update through the app without a manual reinstall or experimental updates. The updated updater also detects verified same-version stable refreshes for future builds. The release page links the exact source for each published build. The [previous stable release](https://github.com/UnknownSecurity/grimoire-exodus/releases/tag/v1.10.0) remains available. Linux remains beta.

Build 1.10.1 Windows packages with `exodus.ps1 installer`. The MSI and matching portable ZIP include both official plugin DLLs and offline setup guides in `OfficialPlugins`. Open **Plugins → Plugin Manager**, choose a client, and select **Load** beside **Official MCP** or **Control Center**. Use **Browse DLL** for other trusted plugins. The Legacy UI retains its native plugin manager. Read the [installation guide](docs/official-plugins/README.md) and [MCP setup guide](docs/official-mcp.md); MCP starts only when you choose **Start server**, and game control requires explicit permission in its window.

Existing SDK interfaces, legacy DLL plugins, and `.gbot` files remain supported. See the [1.10.1 release notes](docs/releases/v1.10.1.md) and [1.10.0 release notes](docs/releases/v1.10.0.md) for version details.

> [!WARNING]
> Only download Grimoire Exodus from the [official GitHub Releases page](https://github.com/UnknownSecurity/grimoire-exodus/releases). Third-party mirrors, repacks, and unofficial installers are not maintained or verified by this project and may contain malware, credential stealers, cryptocurrency miners, or other unwanted modifications.

## Compatibility rework

The current build supports AQW's R0048 / Game4000r2.swf client. It restores SmartFox packet capture and current game-version loading, and fixes the packet sniffer, bot-engine cancellation, bot and set loading, travel hotkeys, drop rejection, map-state detection, configuration parsing, plugin startup, current cell and pad discovery, and several stability issues.

The checked-in `game-client/grimoire-exodus.swf` bridge is copied into the application output automatically.

## Build from source

The Modern UI includes **Plugins → Plugin Studio (Beta)** for C# plugin development,
with live Roslyn diagnostics, plugin lint guidance, simulated self-tests, client-bound execution, DLL/SDK
export, and in-app documentation.
SDK 1.2 includes maps, combat, items, bank operations, client options and native
plugin UI. Cached game snapshots, cancellable waits and observation, plugin text
storage, and the Bot Run Monitor sample remain available. Official plugins are
loaded from Plugin Manager rather than the editor project menu.
See [plugin development](docs/plugin-development.md) for the standalone SDK and
legacy plugin compatibility. The topbar Settings cog now opens modern sidebar
pages; the Legacy UI retains its native Settings window.

On first open, setup runs in the Modern UI using a Vue Bits Stepper. Choose the
Modern or Legacy interface, opt into multi-client mode and experimental updates,
select Flash or Ruffle Beta, and pick a Flash rendering profile. Choices are
saved when setup finishes; selecting Legacy requires a restart. Modern Settings
→ General → **Redo onboarding** reopens setup. Legacy Settings → Advanced →
**Reset onboarding** opens it on the next launch. Resetting onboarding preserves
saved preferences and account data. `--legacy-ui` remains a recovery override
when the modern shell is unavailable.

Requirements:

- Windows
- Visual Studio 2022 Build Tools with the .NET desktop build tools workload
- An internet connection for the first build, Visual C++ Windows build tools, and Rust 1.96.0 (`rustup toolchain install 1.96.0 --profile minimal`) for the pinned native engine and dependencies

Use the dedicated Exodus developer CLI from PowerShell:

```powershell
.\exodus.ps1 help
.\exodus.ps1 build -Configuration Debug
.\exodus.ps1 build -Configuration Release
.\exodus.ps1 build -Configuration All
.\exodus.ps1 dev
.\exodus.ps1 runtime
.\exodus.ps1 installer
.\exodus.ps1 version -Part patch
.\exodus.ps1 plugin -Name MyPlugin
.\exodus.ps1 man
```

Builds are written to `app\bin\<Configuration>\Grimoire Exodus.exe`. Default outputs are built in a clean staging directory and published only after the complete payload succeeds, preventing an older executable from being mixed with newer libraries after a downgrade. If that output is in use, the CLI leaves it unchanged and asks you to close that instance or use `-OutputDirectory` for an isolated build. The CLI verifies and copies the matching app-local Flash runtime. Windows activates it without changing system Flash registration. The native Ruffle Beta runtime is included for supported Windows systems; the previous web runtime remains available for development comparisons. The CLI preserves the legacy internal `Grimoire` assembly identity required by existing dependencies, while leaving only the branded executable in the final output. `dev` performs a verbose Debug build and launches it directly. `plugin` creates a standalone starter workspace under `plugin-workspaces` unless `-OutputDirectory` is supplied.

`installer` builds Release in an isolated staging directory and creates `dist\Grimoire-Exodus-Setup-<version>.msi` with WiX Toolset 3.14.1, plus `dist\Grimoire-Exodus-Portable-<version>.zip` from the same payload. Both include the optional official plugins and their offline guides. Setup offers an optional desktop shortcut and a **Launch Grimoire Exodus** checkbox on its final page. Writable settings, hotkeys, sets, plugins, the encrypted account vault, and its bounded character visuals live under `%LOCALAPPDATA%\Grimoire Exodus`, while user-managed GBots live under `Documents\Grimoire\Bot`, so an installation under Program Files runs without administrator rights. Both WiX and the Flash archive are downloaded into the ignored `.tools` cache and verified with pinned SHA-256 hashes. Tagged GitHub releases publish both packages after validation.

## Linux packages

Official releases contain four application packages: a Windows portable `.zip`,
a Windows `.msi`, a native Debian/Ubuntu `.deb`, and a native Arch `.pkg.tar.zst`.
The established `SHA256SUMS.txt` checksum attachment is published alongside
the packages. Only prereleases also publish a `Grimoire-Exodus-Build-<version>.json`
manifest for same-version refresh detection. Assets display their versioned
filenames. Wine packages and AppImages are no longer published.

The beta [native Linux client](linux-native/README.md) runs the Vue shell and
Ruffle game client with native Electron and a self-contained .NET 10 backend.
It includes GBot command handlers, background farming workers, desktop-keyring
accounts and portable SDK plugins. An unlocked desktop keyring is required for
saved accounts. Authenticated gameplay still needs live qualification;
Legionnaire and multi-client support remain pending. All Linux downloads are beta.
See the [native validation record](docs/validation/linux-native-preview.md).

```bash
# Debian / Ubuntu
sudo apt install ./grimoire-exodus_1.10.1-1_amd64.deb
# Arch
sudo pacman -U ./grimoire-exodus-1.10.1-1-x86_64.pkg.tar.zst
```

Native build commands are documented in [linux-native/README.md](linux-native/README.md).
The old compatibility tooling under `linux/` is retained for historical builds
and is excluded from the release workflow.

The compact **Quick Load** toolbar button opens a searchable, scrollable selector that combines official GBots bundled in the release `Bot` directory with user-managed GBots in `Documents\Grimoire\Bot` and sorts them by name. Existing bots from the previous `%LOCALAPPDATA%\Grimoire Exodus\Bots` or portable `Bots` locations are copied into the Documents folder on first use without overwriting files already there.

Startup logs and crash reports are stored under `%LOCALAPPDATA%\Grimoire Exodus`. After an unclean exit, Grimoire can offer to reload the last bot for review, but it never starts that bot automatically. Recovery data is kept separately and does not modify the `.gbot` format, preserving compatibility with older bot files.

When a newer official GitHub release is available, Grimoire shows a download icon in the toolbar with the new version in its tooltip. Selecting it downloads the appropriate portable package or installer in the background, verifies GitHub's SHA-256 digest, then asks before closing and restarting to apply the update. User bots, settings, recovery data, and the legacy `.gbot` format remain untouched.

**Settings → Version** lists verified packages from the official GitHub release feed and allows a deliberate upgrade or downgrade. Every selected release uses the same trusted-host, SHA-256, payload, running-bot confirmation, updater rollback, and automatic-restart safeguards as normal updates. Testing releases appear only when the experimental update channel is enabled.

**Home → Account Manager**, directly below Release Notes, manages saved characters. Add or edit credentials, then choose **Use account** to open or activate a character. Every saved account has a Flash character-page preview, live status and location; browse larger libraries four cards at a time. This page has no support controls. **Bot Repository** also lives under Home.

**Bots → Legionnaire** uses those same saved characters for background support. It has no account creation, credential editing, deletion or Use account actions. Select **Support** on up to four other accounts, choose **Auto Follow** or **When Requested**, and configure the Yulgar room. Supporters can be selected before login and start after the master logs in. They follow the master's exact monster instance and use skills 1–4, switching or stopping when the master does. **Summon supporters** is available on Legionnaire; **Summon Legionnaire** appears beside the bank shortcut when eligible, outside Account Manager. **Return to Yulgar** ends requested support. Saved credentials, assignments and support settings persist across restarts without migration or re-entry. Remove Support and close the client before deleting its saved account from Home → Account Manager. **Tools** contains Packet Logger, Packet Spammer and Packet Tamperer alongside the other utilities.

Action feedback uses the Vue Bits SwipeToast component with swipe/close/Escape dismissal, a countdown that pauses on hover or focus, and reduced-motion behavior. Errors remain until dismissed. Notifications use a nonactivating native overlay above the game without resizing its viewport. Rounded corners and gaps between stacked notices remain transparent; overlays hide while their owner is inactive.

Experimental multi-client mode is off by default under **Settings → General**. While it is off, every Grimoire launch opens an independent desktop window. While it is on, later launches send an add-client request to the first Grimoire window instead of opening another shell. Restart Grimoire once after changing this mode so the selected startup behavior is active.

In the Windows Modern UI, client tabs sit beside the bank shortcut in the footer. Click a tab to switch clients; hover or right-click for open, rename, close, and Legionnaire support actions. These Vue menus dismiss when you leave the tab and menu area; Escape also closes them. Scroll the tab list when it fills the footer. The **+** control follows the last open client and appears when another client is allowed; the six-client limit and advanced override remain in Settings. Support-controlled tabs offer a pause action before manual control.

The Windows Modern UI footer shows Ping and aggregate memory/CPU usage for Grimoire and its associated WebView2 processes. Hover or click these metrics to reapply supporter rendering policies, request memory reclamation, or request Above Normal CPU priority for 30 seconds. The boost includes browser processes discovered during that interval and restores their original priorities afterward. Process discovery uses Grimoire's WebView2 environments; unrelated browser applications are excluded. Memory reclamation requests native Ruffle cleanup, .NET collection in Grimoire, and eligible process working-set trimming; Chromium manages its own JavaScript heap. Trimming is best effort, has a 30-second cooldown, and can briefly stutter while pages return to RAM. A lower working set does not establish that retained memory was released. These controls do not guarantee faster game performance. Hide the metrics with the existing device-statistics setting.

Modern UI client loading uses Vue Bits AeroShards and StatusMark with the runtime's actual percentage. At 100%, it waits for game-bridge readiness before revealing the game. The shard background falls back to CSS when WebGPU is unavailable and respects reduced motion; Legacy UI retains its native placeholder.

Home → Release Notes includes a compact current/next Calendar event card above Bot Manager. Home → FAQ, below Calendar, opens with a centered search and hidden answers. Type a topic to see matching questions, then click one or use the arrow keys and Enter to open its answer. Choose **View all questions** at the top to browse collapsible questions and filter the full catalogue with search; **Back to search** restores the default view. The FAQ covers current application behavior, guides, GBot and Legionnaire tutorials, accounts, performance, plugins, and updates. Reddit, GitHub issues, and the existing report form remain available below the search.

## Mobile client

Android development now lives in the independent
[`UnknownSecurity/grimoire-mobile`](https://github.com/UnknownSecurity/grimoire-mobile)
repository. It has its own version history, build pipeline, documentation, and
releases, so mobile changes no longer affect the Windows desktop package. This
repository retains only the language-neutral legacy GBot fixtures used by the
desktop compatibility suite.

## Game engines

The native integration described here is unreleased; existing published packages retain their previous runtime until a new release is published.

Flash remains the compatibility default. On 64-bit Windows, the unified distribution automatically launches its x64 application and offers **Flash** and **native Ruffle** in Settings → Performance. A 32-bit process exposes Flash only. Engine changes are saved for the next full application restart; every session in one process uses the same selected engine.

Ruffle Beta moves Windows gameplay from the earlier WebView2-based engine to native execution. Development focuses on smoother busy scenes, lower memory use, responsive controls, and reliable session startup and shutdown while keeping legacy bots usable. Early testing is promising; crowded-room and multi-client stability still need longer live testing. Modern UI continues to require WebView2 for its interface; native gameplay is also available with Legacy UI.

See the [development and validation record](docs/native-ruffle-runtime.md) for measured results and current limitations.

The runtime is pinned to Clean Flash build 34.0.0.376 and is third-party legacy software. Do not use it to open untrusted SWFs.

The evaluated alternatives, compatibility constraints, and verification strategy are documented in [docs/embedded-flash-runtime.md](docs/embedded-flash-runtime.md).

## Third-party software

### App-local Flash Player runtime

Grimoire Exodus release packages include an app-local, patched Flash Player ActiveX runtime obtained from the [Clean Flash builds project](https://github.com/darktohka/clean-flash-builds):

- Runtime release: Flash Player 34.0.0.376 (`v1.54`)
- Patch tooling: [FlashPatch](https://github.com/darktohka/FlashPatch)

Flash Player is third-party software and is not covered by Grimoire Exodus's CC0 dedication. Adobe ended general Flash Player support in 2020. The bundled runtime is included solely for compatibility with the legacy AQW client and should not be used to open untrusted SWF content.

### WiX Toolset

The installer build uses [WiX Toolset 3.14.1](https://github.com/wixtoolset/wix3). WiX is downloaded only as a build tool, is not installed with Grimoire Exodus, and is licensed under the Microsoft Reciprocal License (MS-RL).

### Ruffle and WebView2

Windows gameplay uses **Exodus Native Ruffle**. The native-enabled distribution includes GPL-3.0 engine code and Ruffle components with their original MIT/Apache-2.0 notices. Source provenance, build instructions, the exact local patch, and license texts ship beside the native DLL; see the [native source and license notices](native-runtime/NOTICE.md). The former 0.7.1 web runtime is retained for diagnostic comparisons. The host uses the [Microsoft Edge WebView2 SDK](https://developer.microsoft.com/microsoft-edge/webview2/) 1.0.4314.35; its license and notice are included in release packages. The WebView2 Runtime itself is supplied and serviced by Microsoft.

### Wine AppImage

The Linux package embeds a flattened, checksum-pinned [pkgforge-dev Wine AppImage](https://github.com/pkgforge-dev/wine-AppImage) runtime, currently based on Wine 11.23, plus the official Microsoft .NET Framework redistributables and Wine Gecko packages required by the client. These third-party components retain their upstream licenses and terms.

## Community

- Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.
- Participation is governed by the [Code of Conduct](CODE_OF_CONDUCT.md).
- Report vulnerabilities privately by following [SECURITY.md](SECURITY.md).

## Development roadmap

| Status | Feature |
| --- | --- |
| ✅ Completed | Compatibility fixes for the current AQW UI and SWF client |
| ✅ Completed | Home Account Manager and Bots Legionnaire with up to four supporters |
| ✅ Completed | Conventional commit linting with Commitlint and Husky |
| ✅ Completed | Tag-triggered GitHub Actions release builds |
| ✅ Completed | A self-contained x86_64 Linux AppImage with a pinned Wine runtime and isolated local data |
| ✅ Completed | A native Windows installer with desktop-shortcut and launch-after-setup options |
| ✅ Completed | A bundled native Flash runtime that removes the separate Clean Flash requirement |
| ✅ Completed | Opt-in experimental multi-client mode for up to six independent AQW clients, with per-client bots, state, toolbar effects, safe switching, and an advanced unlimited override |
| ✅ Completed | Opt-in Direct/GPU Flash presentation requests, render-quality controls, active-client FPS, and bot-safe inactive-client throttling |
| ✅ Completed | Verified in-app updates from official GitHub releases |
| ✅ Completed | Verified official-version selector for deliberate upgrades and downgrades |
| ✅ Completed | Startup diagnostics, conservative orphan-state cleanup, tray controls, and crash recovery |
| 🧪 Beta | Native Windows Ruffle development, with Flash compatibility, smoother gameplay, and multi-client stability under active testing |
| ↗ Separate project | Android client development and releases in [`grimoire-mobile`](https://github.com/UnknownSecurity/grimoire-mobile) |
| ✅ Completed | Community-maintained Bot Repository with Neon accounts, searchable approved bots, private submissions, versions and moderator review |

## Credits

- Current development, maintenance, and compatibility rework: **dsenin**
- Original Grimlite Rev maintainer: [GentleGanku](https://github.com/GentleGanku/GrimliteRev)
- Previous Grimlite developers: [wisp](https://github.com/wispie) and [cat](https://github.com/0zl)
- Previous Grimoire developers: [Biney](https://www.mpgh.net/forum/member.php?u=4062680) and [EmperorArts](https://www.mpgh.net/forum/member.php?u=2374072)
- Related projects and contributors: [Grimlite contributors](https://github.com/0zl/meow/graphs/contributors), [RBot](https://github.com/rodit/RBot), and [vtrsz/GrimliteRev](https://github.com/vtrsz/GrimliteRev)
