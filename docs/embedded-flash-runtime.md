# Desktop game-engine architecture

The desktop supports app-local Flash ActiveX and a native x64 Ruffle DLL.
Both implement the existing synchronous, session-bound `IFlashBridge` contract
and the unchanged production ActionScript bootstrap. Legacy GBot command names,
ordering, serialized defaults, and the internal `Grimoire` assembly identity
remain unchanged.

The unified distribution selects the appropriate application architecture.
The x86 application offers Flash only. The x64 application offers Flash and
a verified native Ruffle DLL. Flash uses its matching app-local, independently
pinned OCX and registration-free COM manifest. Changing engines requires a full
application restart. Native initialization failures are reported without
silently selecting another engine.

See [native architecture, lifecycle, networking, packaging, source provenance,
and validation](native-ruffle-runtime.md).

The earlier WebView2 game bridge and pinned 0.7.1 web package remain available
to explicit diagnostic tests. The application factory no longer selects that
game host. Modern UI has a separate WebView2 host; native gameplay also runs in
WinForms without a browser runtime. Historical discussion remains in the
[earlier engine plan](desktop-ruffle-engine-plan.md).

Flash remains legacy third-party software for the trusted bundled AQW bridge.
Do not use it as a general-purpose player for untrusted SWFs.
