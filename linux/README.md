# Linux AppImage

The Linux package runs the 32-bit Grimoire Exodus Windows payload through a
pinned, self-contained Wine runtime. The package includes checksum-verified
Microsoft .NET Framework 4.0 and 4.8 offline installers plus both Wine Gecko
architectures. On first launch, it silently prepares a private native-.NET
prefix, then restarts itself into the client; later launches reuse that prefix.
WebView2 does not support Linux, so the launcher forces the legacy shell while
retaining the native bot engine, bundled Flash client, GBot compatibility, and
local account storage.

Build from Linux or WSL after producing a Windows Release payload:

```bash
linux/build-appimage.sh app/bin/Release 1.8.0 dist
dist/Grimoire-Exodus-1.8.0-x86_64.AppImage --exodus-smoke-test
XDG_DATA_HOME="$(mktemp -d)" xvfb-run -a \
  dist/Grimoire-Exodus-1.8.0-x86_64.AppImage --exodus-bootstrap-test
```

Application state and the Wine prefix are stored under
`${XDG_DATA_HOME:-~/.local/share}/grimoire-exodus`; nothing is written back to
the read-only AppImage. The build verifies SHA-256 hashes for its Wine
runtime, .NET and Gecko installers, no-FUSE AppImage runtime, and AppImage
packaging tool before use. The initial .NET setup can take several minutes and
does not require a network connection.
