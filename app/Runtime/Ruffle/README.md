# Ruffle runtime

This directory is populated by `exodus.ps1` with the pinned official
`@ruffle-rs/ruffle` self-hosted web runtime. Downloaded JavaScript, WebAssembly,
and license files are build artifacts and are intentionally not committed.

The build verifies both the package archive and each allowlisted runtime file
before copying it into an application output. Ruffle is optional at runtime;
Flash.ocx remains the default and compatibility fallback.

The repository's default pin is defined in `app/Runtime/RufflePackages.json`
and embedded in the client; installed outputs do not read an editable catalog.
The separately pinned 0.8.0 candidate is available only through a process-scoped,
isolated experiment; normal builds retain 0.7.1. See
`docs/ruffle-runtime-comparison.md` from the repository root for reproduction,
results and promotion gates. Downloaded candidate/runtime files stay untracked.
