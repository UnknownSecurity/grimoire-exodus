# Native toast reliability and Home cleanup

## Root cause and correction

The native smoke test assumed that `Form.Activate()` would grant its synthetic
owner foreground activation. Windows denied that activation in unattended runs.
The toast document initialized successfully, but the presenter correctly hid
its popup because the owner was inactive. The old generic timeout obscured this:
stage diagnostics reproduced a failure specifically at popup visibility, with
the owner inactive and both owner and host visible.

The presenter now accepts an internal activity predicate. Its normal constructor
retains the existing `Form.ActiveForm == owner` policy. The native test controls
activity deterministically, verifies inactive/active and host visibility changes,
and separately checks the normal constructor against actual owner activation.
Owner activation and deactivation use the same visibility calculation. No public
preference, SDK interface or user-facing activation override was added.

The test still creates real WinForms and WebView2 windows and checks rendered
content, Win32 clipping, transparent card corners and stack gaps, dismissal,
expiry, nonactivation, retained focused control, and unchanged native game bounds.
It no longer asks Windows to focus its owner. Fixed rendering sleeps were replaced
with observable layout/animation completion; waits use monotonic elapsed time and
report the failing stage. The native check is now part of the tagged-build Windows
compatibility suite rather than an optional extra.

## Home and documentation

- Removed the Release Notes hero carousel, its component, styles and animation
  target. The mobile release shortcut and Release Notes/tools content remain.
- Renamed the Home navigation entry, page heading, accessible region and relevant
  empty-state instructions to **Account Manager**. Route IDs and account storage
  contracts are unchanged.
- Updated README with the public 1.10.0 preview, SDK 1.2, official plugin loading,
  MCP setup links, the Home changes and correct notification overlay behavior.
  Hidden feature details and activation instructions are excluded.

## Verification

All checks below passed:

- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/home-toast-debug`.
- `Test-ModernToast.ps1 -Configuration Debug -OutputDirectory .tools/home-toast-debug`:
  **10 consecutive repetitions**, plus focused development checks.
- In `desktop-ui`: `npm run build`, `npm test` (**32 passed**) and
  `GRIMOIRE_UI_USE_BUILD=1 npx playwright test` (**98 passed**).
- Browser screenshots visually reviewed at 960×620 under dark/light OS preferences
  for the Home layout and Account Manager. Tests also cover 1130×620 and ensure no
  carousel markup or horizontal overflow remains.
- `exodus.ps1 installer`: rebuilt the local MSI and portable ZIP with current
  frontend assets and README. Existing WiX ICE fallback was required.
- All **28 compatibility scripts** listed in the tagged-build Windows workflow,
  including native-toast rendering, passed against `installer/obj/build` with
  Release configuration where supported. Legacy GBot validation uses only
  `app/Bot`, and is reported as pass/fail without corpus details.
- `Test-BundledPlugins.ps1 -OutputDirectory .tools/home-toast-debug` and
  `Test-OfficialMcpClient.ps1 -Configuration Debug -OutputDirectory .tools/home-toast-debug -PluginPath installer/obj/stage/OfficialPlugins/Grimoire.Official.Mcp.dll`:
  both bundled DLL self-tests and the actual MCP client end-to-end checks passed.
- `Test-ReleasePackages.ps1`: MSI/ZIP byte parity, SDK identity, plugins, guides,
  Community Bot provenance and metadata passed. Packaged README matches source.
- Prerelease manifest and versioned checksums regenerated and verified. README
  local links and public documentation scope checked. `git diff --check` passed;
  Graphify updated after source/documentation changes.

No running Grimoire process was modified or stopped. No commits, pushes, tags,
release-description edits or asset uploads were performed for this task. Actual
installation/upgrade and live-account gameplay were not exercised. Existing
compiler warnings and the frontend bundle-size advisory remain.
