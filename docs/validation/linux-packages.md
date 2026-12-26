# Linux package validation

## Embedded browser repair, 2026-12-26

A real WSL launch exposed a white Home panel that runtime version, .NET bootstrap,
Flash activation, and window-construction checks had missed. An isolated WinForms
WebBrowser could not load even plain HTML: its document stayed uninitialized and
navigation reported `REGDB_E_CLASSNOTREG`. The 32-bit HTML MIME class registration
was absent after native .NET setup.

Installing the bundled x86/x64 Gecko MSI files and registering both MSHTML views
restored plain HTML and packaged Home rendering. The restarted installed client
displayed Home correctly. A synthetic host also verified a JavaScript-to-native
Home action without logging in or accessing account data.

The launcher now performs this browser repair after .NET setup, including for
existing prefixes. It checks both HTML MIME registrations, marks success only
after installation/registration complete, and prevents launch on repair failure.
The shell regression test covers concurrent setup, cached readiness, failed MSI
installation, failed registration, retry, and missing registration after caching.

`tests/LinuxBrowserSmoke.cs` exercises real WinForms browser rendering of plain
HTML and packaged Home plus a synthetic JavaScript/native action. Debian and Arch
CI now run that probe after the existing Flash and GBot probes. The probe passed
under WSL with the installed package; GPU access warnings caused software
rendering fallback. Live game login, real account actions, and full interactive
Linux parity remain unverified.

The Linux client remains a Wine compatibility build. Debian and Arch packages
improve installation and avoid extracting an AppImage on every no-FUSE launch;
they do not make WinForms, .NET Framework, or the ActiveX bridge native to Linux.

## Build and regression checks

Passed:

```powershell
.\exodus.ps1 build -Configuration Debug -OutputDirectory .tools/linux-validation/Debug
.\exodus.ps1 build -Configuration Release -OutputDirectory .tools/linux-validation/Release
.\exodus.ps1 installer
.\exodus.ps1 linux -OutputDirectory dist/linux
.\tests\Test-LegacyGbotCompatibility.ps1 -Configuration Release -BotDirectory .\app\Bot -OutputDirectory .tools/linux-validation/Release
.\tests\Test-UpdateService.ps1 -Configuration Release -OutputDirectory .tools/linux-validation/Release
.\tests\Test-StartupDiagnostics.ps1 -Configuration Release -OutputDirectory .tools/linux-validation/Release
.\tests\Test-UpdaterMerge.ps1 -Configuration Release -OutputDirectory .tools/linux-validation/Release
.\tests\Test-FlashActivation.ps1 -Configuration Release -OutputDirectory .tools/linux-validation/Release
git diff --check
```

Debug used an isolated output because the default output was in use. Installer
linking completed using the existing fallback that suppresses ICE validation;
WiX ICE validation itself was unavailable (exit 204).

Passed in WSL:

```bash
shellcheck linux/*.sh linux/AppRun linux/tests/*.sh
bash linux/tests/test-launcher.sh
desktop-file-validate linux/grimoire-exodus.desktop
```

The launcher fixture tests symlink resolution with spaces, argument preservation,
missing display rejection, setup failure, concurrent first launches, prefix reuse,
the Linux-package environment flag, and rejection of stale or old x86 .NET
release registry values. The update-service smoke test verifies
that Linux packages cannot prepare or launch Windows updates.

All three artifacts built and passed SHA-256 verification. `dpkg-deb --info`
accepted the Debian package, and `pacman -Qip` / `pacman -Qlp` accepted the Arch
package with a disposable local database. The Debian package installed on Ubuntu
WSL; the installed desktop entry validated, the launcher matched the source,
the client matched the isolated Release payload, application files were read-only
to the desktop user, and the installed runtime smoke check passed.

## Runtime coverage

A clean, uninterrupted first launch of the final Debian package completed the
offline .NET setup and verified the x86 .NET 4.8 release. A second launch reused
the prefix. The final AppImage also reused that verified clean prefix.

On the clean prefix, the existing x86 C# WinForms/ActiveX activation probe and
legacy GBot compatibility probe both passed under bundled Wine. The latter
loaded only repository-controlled bots and synthetic shared fixtures, including
current-format round trips. A partial setup had demonstrated that a Winetricks
marker could exist without x86 .NET 4.8; the launcher now validates the actual
release registry value and caches readiness only after verification.

The Debian package uninstalled successfully while preserving the disposable
application state and prefix. Test installation and disposable data were removed
after validation; downloadable packages remain under `dist/linux`.

The exact Windows probe compilation block in the release workflow passed
locally. Workflow YAML and job dependencies validated. Container jobs now run
the real Flash and GBot probes after bootstrap, rather than relying only on
runtime version output or an installation marker.

## Arch runtime validation

Passed in a temporary Arch bootstrap chroot under WSL, using a private mount
namespace and headless X server, without a VM or additional registered distro:

- Native pacman installation of the final `.pkg.tar.zst`.
- Packaged Wine runtime smoke check.
- Clean offline .NET setup with verified x86 .NET 4.8 release.
- Prepared-prefix reuse.
- Existing x86 WinForms/app-local Flash activation probe.
- Existing legacy GBot loading and current-format round-trip probe against the
  installed repository Community Bot payload.
- Pacman uninstall with application state and prefix preserved.

An isolated C# harness also constructed the real main window at 960×620, observed
it visible with a responsive UI message loop, and exited the owned test process.
This check used the legacy shell with networking disabled. It did not launch,
modify, or close the user's running Windows client. It verifies window startup,
not live game readiness or interactive workflow parity.

The Arch bootstrap was the official `2026.12.01` x86_64 archive, verified against
its official SHA-256 checksum before extraction. Temporary roots and test data
were removed afterward. Both distro jobs remain in tagged CI to repeat runtime
checks on future releases.

## Limits

No live account, private bot corpus, or running Windows client was used.
Interactive game login, game rendering, account-vault behavior, and live bot
execution have not been validated on Linux. The Arch chroot tests use the WSL
host kernel, not a separately booted Arch desktop. GPU acceleration, light-theme layout, tray behavior, and full UI
navigation have not been manually validated on Linux. Tagged CI also tests
Debian 12 and Arch containers; those remote jobs have not been executed in this
local session.
