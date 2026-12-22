# Workspace refinements

Latest refinement: place the Android promotion directly after the hero; allow any
saved account to become master when no non-support client is logged in; supersede
unfinished login attempts without touching online clients or running bots. Preview
scrolling uses one in-flight update, coalesces to current geometry, avoids vault
reads for existing controls, retains movies off-screen and clips their original
content. Restore checkbox alignment and move settings switches to the right edge.
Add cancellable readiness, storage and observation examples to the documentation,
with section/sidebar transitions and reduced-motion behavior. Refresh all v1.9.0
release packages together from tagged CI after validation.

- Show every client tab. Support-enabled clients have disabled tabs and native
  activation/close guards. Pausing an individual supporter preserves its session
  and makes it controllable; paused clients receive no coordinator game actions.
  Resuming retains an outstanding summon and moves selection back to the master
  before locking the supporter. Keep
  the four support assignments and saved settings; provide Unassign for freeing a
  paused assignment without closing its client.
- Put hero actions and carousel controls in one row, add reduced-motion-aware
  transitions, rename News to Release Notes, and place release content beside the
  existing accordions at the supported desktop sizes.
- Add opt-in repository Remember me using Windows current-user protection under
  AppPaths. Restore email and saved-password availability; never send a stored
  password to the page or browser storage. Sign-in can consume the stored password
  natively. Unchecking forgets the saved login. Cookies and tokens stay transient.
- Download verified repository bots directly into AppPaths.BotsDirectory using a
  contained, sanitized filename and atomic create-new placement. Preserve existing
  files and the safe serializer/digest checks. Refresh Quick Load without a picker.
- Standardize Settings control dimensions and present verified releases in a
  table with an action per row; preserve native install/close confirmations.
- Organize existing SDK documentation into Introduction, Concepts, SDK, Samples,
  Testing, Compatibility and Trust sections with a collapsible inner navigation.
- Rename the footer action to Summon Legionnaire. Only render it while Support is
  enabled and an eligible supporter and master are online.

Validate synthetic support pause/resume and native activation guards, encrypted
repository login round trips and forgetting, automatic download containment and
collision preservation, Settings versions and sizing, documentation navigation,
Home layouts at 960×620, reduced motion and footer visibility. Build in a fresh
isolated directory, preserve concurrent edits and the running app, review the
diff and update Graphify. Do not use real credentials or external user bot data.

The Accounts workbench keeps its client strip visible in multi-client mode. Its
cards reserve enough space for all controls at 960×620; the redundant disabled
Using account button is omitted. Support tabs carry a visible Support badge.
The hero uses a compact text layout and animated slide/dot transitions, respecting
reduced motion. Browser password autosave and general autofill are explicitly
disabled so repository persistence is controlled by Remember me alone.

Validation completed:

- Frontend build and all 27 unit checks passed. All 56 Accounts, Home and repository
  UI checks passed; the final Accounts run passed all 11 checks. Focused captures
  verified enabled supporter tabs and unclipped controls at 960×620, both system
  theme preferences, the Home columns, and reduced-motion-aware hero transitions.
- Debug and Release builds passed. `Test-Legionnaire` verifies paused clients stay
  logged in, receive no coordinator actions, cannot bypass native activation locks,
  and resume the outstanding summon on the same session.
- `Test-RepositoryAuthentication` verifies protected login round trips, secret-free
  metadata, forgetting, contained automatic downloads and preservation on collisions.
- `Test-ModernUiProtocol`, `Test-ClientSessionIsolation` and repository-controlled
  `Test-LegacyGbotCompatibility` passed. The Release update, startup recovery,
  portable merge and app-local Flash activation checks also passed.
- The installer built through the canonical CLI. Windows ICE validation returned
  exit code 204; the CLI completed its existing fallback link with ICE suppressed.
  The MSI was not installed. No real credentials, provider sign-ins, user bots or
  running client actions were used for testing.

The testable Debug build is in `.tools/workspace-refinements-build`. The running
application was not restarted or modified.
