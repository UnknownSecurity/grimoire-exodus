# Bot Repository authentication

The modern shell's Bot Repository page now signs in and registers against the
deployed Neon backend. Login uses email/password; registration additionally uses
a public username and password confirmation. The in-game-name privacy note remains.
The placeholder availability label, disabled fields, and unavailable-state footer
have been removed. Repository browsing/publication is documented in
[bot-repository.md](bot-repository.md).

Authentication uses four allowlisted native actions: `repository.auth.state`,
`repository.auth.login`, `repository.auth.register`, and `repository.auth.logout`.
They use the existing bounded background-operation mechanism and do not block the
WinForms UI. Responses contain success/state, display name, role, message and code.

`RepositoryAuthenticationService` calls fixed HTTPS endpoints using a separate
native CookieContainer with redirects disabled. The provider's JWT header/token
endpoint is used to verify the session against backend `/v1/me`; the opaque session
token is not mistaken for a JWT. No cookie or bearer token is returned to the shell,
Flash, or Ruffle. Provider error bodies are not exposed. Input sizes, response sizes,
JSON depth, request duration, and concurrent auth operations are bounded.

Repository sessions are held in native memory for the application lifetime and
survive leaving/reopening the Repository page. They are not saved to disk; reopening
GrimEx requires signing in again. Password form values clear after submission and
when the page closes. Local cookies clear on sign-out even when remote sign-out
cannot be confirmed. A previously issued server JWT may remain valid until expiry.

## Checks run

- `npm run build` in `desktop-ui`: passed Vue/TypeScript checks and rebuilt packaged assets.
- `npm test` in `desktop-ui`: all 18 tests passed.
- `exodus.ps1 build -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed using a separate output directory; no running Grimoire client was changed.
- `tests/Test-RepositoryAuthentication.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed native signed-out state and invalid-input checks.
- `tests/Test-ModernUiProtocol.ps1 -Configuration Debug -OutputDirectory .tools/repository-auth-build`:
  passed protocol, native adapter, and viewport checks, including the repository
  action allowlist and rejection of arbitrary repository actions.
- `desktop-ui/tests/ui/repository.spec.ts`: three browser tests passed using a
  synthetic native host, at 960x620 with dark and light system preferences.
  Covered enabled forms, privacy text, mismatched passwords, in-flight disabling,
  secret field clearing, account state across navigation, sign-out, errors and retry.
- `RepositoryAuthenticationSmoke.exe --live` received generated synthetic
  credentials on stdin and exercised the actual compiled .NET service against Neon:

```text
PASS: native signed-out state and input validation
PASS: native registration and backend-verified contributor session
PASS: native sign-out and invalid password denial
PASS: native login, session restoration, sign-out, and secret-free UI response contract
PASS: native live fixture cleaned up
```

The synthetic identity and its application rows were deleted after testing. No
game account, private bot corpus, or stored user credential was used. Screenshots
were visually inspected at the default size. The full native client was not launched;
the browser tests simulate the host and the live console probe verifies native HTTP
authentication independently. Delivered verification emails were not tested because
the existing Neon configuration does not require verification; pending verification
is shown as a structured message if enabled later. No backend admin credential or
new web-origin/CSP permission is required for this native bridge integration.
