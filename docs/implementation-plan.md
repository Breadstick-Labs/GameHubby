# GameHubby implementation plan

A player links the launchers on a Windows PC, sees one library, and opens an installed game through its store. The iOS and Android companions show what is on a particular PC while the same GameHubby account has an active desktop session. The first release supports Steam ownership when visible, Steam installations and Epic installations. The [screen gallery](design/README.md) follows a single example collection across the three clients.

## Player journey

| Step | What the player sees | Completion and recovery |
| --- | --- | --- |
| First sign-in | A plum Account blade offers Microsoft, Google and Apple. | Successful login opens Home. Cancelling returns to the three choices. On mobile, an account with no online desktop sees the PC sign-in instruction. |
| First-run Home | A green blade features **Link a store**. | Selecting it opens Stores with Windows launchers detected on this PC. If none are detected, explain how to open/install a launcher and rescan. |
| Connect | Steam offers local discovery and an optional account link for visible ownership. Epic offers local discovery. | Consent enables one adapter on this PC. Report local scan and ownership sync states separately. Retry the failed operation without losing the other source. |
| Find and play | Home features a playable game. Library shows every entry, its store and its install state. | **Play** hands off locally. **View in Steam** opens an owned-only title in Steam. A missing install prompts a rescan. |
| Browse away from the PC | The mobile session opens the sole online PC or asks which online PC to use. | Home, Library and game details are read-only projections of that source. Mobile Stores shows connected sources and directs linking to Windows. Account manages the player's identities and sessions. |
| Leave and return | PC sign-out, revocation or loss of presence clears all game-bearing surfaces. | Dismiss details and show **Open GameHubby on your PC and sign in.** A returning selected PC reloads its current library. Explicitly switching PCs clears results first. |

## Blade interaction

The active sheet takes most of the desktop window. Exposed curved edges stay in Home, Library, Stores, Account order. As a middle blade opens, earlier blades stack to the left and later blades to the right. The four named surfaces use leaf green, cobalt, amber and plum. Silver dividers and pearl controls give the stack depth. Reserve the brightest outline for the focused control. Render a readable game title even when artwork is missing.

Use Barlow for controls and Barlow Semi Condensed for headings, with system sans fallbacks. Keep the wordmark separate from screen headings. Pair each color with a label, and each status with text. Target 4.5:1 contrast for normal text, visible keyboard focus and at least 48 logical pixels for touch controls.

- **Wide layout.** At 800 logical pixels and above, expose the side tabs, feature and store panel. At smaller widths use the bottom tab strip, one curved boundary and a vertically scrolling content pane. Let filters wrap and game titles grow under system text scaling.
- **Motion.** Move a sheet with a transform over 240 ms using ease-out. Dragging follows the finger horizontally. Releasing beyond one-third of the pane advances one blade, otherwise it settles back. A new gesture takes over from the current position. Vertical scrolling and OS back-edge gestures take priority where applicable. Reduced motion selects the destination immediately.
- **Input.** Tab and Shift+Tab move between controls. Arrow keys move between tabs when the tab strip has focus. Controller shoulders change blades, D-pad moves focus, confirm activates and back dismisses detail. Android back and the iOS back gesture follow the same detail hierarchy. Restore per-blade scroll and focus on return, unless that content has become unavailable.
- **Home selection.** Feature the most recently handed-off title that is still installed. Without a recent launch, feature the first installed game alphabetically. With owned-only entries, feature **Browse library**. With no connected store, feature **Link a store**. Hide an empty recents row.

## Architecture

```mermaid
flowchart LR
    W["Windows MAUI client + store adapters"] -->|"outbound TLS / SignalR"| A["ASP.NET Core API + OpenIddict"]
    M["iOS / Android MAUI companion"] -->|"HTTPS reads / SignalR invalidations"| A
    A -->|"EF Core + Npgsql"| P[(PostgreSQL)]
    A -->|"federated login"| I["Microsoft / Google / Apple"]
    A -->|"verified SteamID + ownership lookup"| S["Steam"]
    W -->|"scan / local launch"| L["Steam and Epic launchers"]
```

Use one C# solution. Share Razor views, read models, navigation and tokens in a Razor class library. Put Windows discovery and launcher activation behind platform-specific interfaces. The native shell hosts the system browser callback and secure credential store on each OS. The single API instance handles authentication, session checks, device registration, presence and read relay. Aspire runs the API, PostgreSQL and a one-shot migration command in development. This deployment fits a single backend instance with an in-memory live-connection registry. [Blazor Hybrid authentication](https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/security/) · [Aspire PostgreSQL integration](https://aspire.dev/integrations/databases/postgres/postgres-get-started/)

| State | Owner and lifetime |
| --- | --- |
| Account, external identity, native session, named device | PostgreSQL. Identify an external subject by provider/issuer and subject. Scope device and session records to the GameHubby account. |
| Store connection | PostgreSQL holds per-device enablement and the verified Steam account reference. Keep local discovery enabled independently of Steam ownership authorization. |
| Catalog, installs, recent handoffs | Windows builds an account- and device-scoped projection. Local state and recent history are cleared or isolated on account change. A full refresh replaces a source atomically. |
| Live route, pending read | API memory. Bind routes to account, device, native session and connection generation. Drop pending reads on expiry, revocation or restart. |
| Mobile list, detail, art | Memory scoped to the selected live session. Apply no-store responses and disable persistent image/WebView caching for game-bearing content. Hide app-switcher previews on background. |

## Account and device trust

Federate Microsoft, Google and Apple at the backend using OpenIddict server and client integration. Register separate native public clients for Windows, iOS and Android. Use authorization code with PKCE, an OS authentication session, and exact registered redirect URIs. Use a loopback callback on Windows and associated HTTPS app links on phones. Keep provider credentials and signing keys on the server. Keep rotating refresh credentials in platform secure storage. Validate issuer, audience, state and nonce where applicable. [OpenIddict web providers](https://documentation.openiddict.com/integrations/web-providers.html)

Create or retrieve the account transactionally from the verified provider identity. Link another provider only after fresh authentication in Account. Enforce a unique identity binding across accounts. A collision returns a recoverable conflict. Prevent removal of the last usable login. Revoking a device closes its live route and rejects further requests bearing its session, including otherwise unexpired access tokens. Account deletion is available in-app, revokes sessions first and removes associated records and owned local projections on next contact. [Apple account deletion guidance](https://developer.apple.com/support/offering-account-deletion-in-your-app/)

## Store discovery and library

| Adapter | Input and normalized identity | Behavior |
| --- | --- | --- |
| Steam local | Read the local library folder index and app manifests across configured roots. Key entries by Steam app ID. | Discover installed games on this machine, reconcile moved or removed installs on refresh and hand off Play to the Steam client. |
| Steam ownership | Verify SteamID through the Steam OpenID flow separately from GameHubby login. The server queries visible owned games with its configured Web API key for the authenticated link. | Merge by Steam app ID. Keep ownership and installation as independent facts. If visibility is ambiguous, report ownership unavailable and keep readable installs. Validate service access with a real test account in the adapter story. [Steam authentication](https://partner.steamgames.com/doc/features/auth) · [GetOwnedGames](https://partner.steamgames.com/doc/webapi/iplayerservice) |
| Epic local | Read installed launcher item manifests on Windows. Preserve the Epic namespace, catalog item and app identifiers required for the launcher handoff. | Expose installed entries only. Verify detection and launcher handoff against a real install and redacted fixtures before shipping. |

A store adapter reports capabilities, discovers installations and resolves a launch for its own entry. Ownership lookup is an optional capability. Never merge unrelated entries by display name. Preserve both stores when a game has two copies. Screen readers announce title, store, installation status and available action.

A successful complete scan can remove stale installs. An unreadable drive or partial scan marks the source incomplete and avoids presenting affected titles as launchable until revalidated. Validate store IDs and current install state before constructing a known launcher activation. A completed handoff updates recents once. Send display metadata and approved artwork through the authenticated relay. Local paths, shell commands and store credentials stay on their owning side.

## Live library protocol

| Interface | Contract |
| --- | --- |
| Desktop connection and heartbeat | Authenticate the user's registered device and native session. Assign a new connection generation. Heartbeat every 10 seconds renews a server-timed 30-second lease. A clean disconnect invalidates the matching generation immediately. |
| Device list | Return the caller's named PCs and live status. Auto-select the sole available PC. With multiple online PCs require selection. Remember the chosen device ID for reconnection. |
| Library page, detail and cover reads | Check mobile session, account ownership, current desktop generation and unexpired lease on every request. Relay a bounded, correlated read to the live desktop, recheck the same binding before release, and reject late responses. Limit pages to 50 entries and bound each relay wait to five seconds. |
| Invalidations | Push presence and generation changes to the owning account. Sign-out, account deletion and device revocation cancel pending reads. Closing an old socket cannot close a new generation. |

Give the phone the remaining confirmed lease duration on refresh. Start its conservative local deadline from the monotonic time the request was sent. A delayed response can only shorten the usable window. While viewing games, revalidate at most every 10 seconds and never extend visibility from an unacknowledged request. Clear on known disconnection or invalidation immediately, otherwise at the confirmed deadline. On background, cover sensitive views and clear game results. Foreground starts hidden until a fresh response arrives. An API restart requires reconnecting desktops and starts with zero live routes.

## Delivery and operations

Use short-lived issue branches from `main`, such as `feat/5-link-store`. Open a PR addressing one independently reviewable story, include `Closes #<number>`, record acceptance evidence and squash-merge. Add CI with the first runnable code. Run .NET tests, adapter fixture tests and migrations against disposable PostgreSQL on PRs. Use Windows runners for desktop activation/build checks and macOS runners with Xcode for iOS. Keep release signing credentials in protected CI environments.

Deploy the backend with Docker Compose. Terminate TLS at a reverse proxy with WebSocket upgrade enabled. Keep the API on the internal network behind the proxy and PostgreSQL on a private volume and network. Run migrations once before marking a new API release ready. Persist ASP.NET data-protection keys and OpenIddict signing/encryption keys across restarts. Supply secrets at deployment. Track request latency, failed adapter imports, relay timeouts and lease expiries using structured logs and OpenTelemetry with correlation IDs. Redact tokens, account identifiers where feasible, local paths and library contents.

Back up PostgreSQL daily and after migration preflight. Encrypt off-host copies of the database and required keys. Before release, restore both to a clean deployment, verify account continuity and reconnect a desktop. Release the API as a versioned image, Windows as MSIX, iOS as a signed archive and Android as an App Bundle. Keep the previous API image available. Verify schema compatibility before rollback; restore the pre-migration backup during a maintenance window if a downgrade requires it.

## Acceptance walkthrough

1. Start a clean Aspire environment. Sign in on Windows, cancel a provider prompt once and retry. Confirm an empty Home leads to store linking.
2. Link Steam and enable Epic. Include an owned-only Steam title, an installed title from each launcher and two same-name entries. Exercise both filters and launch each installed source through Windows. Repeat with private Steam game details, a missing manifest and an unplugged install drive.
3. Sign into a phone with the same account. Verify list, detail and cover access from the selected PC. Connect a second PC, change selection with a read in flight, and confirm the first PC's results never render. Repeat with a different account and a guessed device ID.
4. Open details on the phone. Sign out on the PC, then test abrupt process termination, PC sleep, device revocation and phone network loss separately. Verify clearing and lease bounds. Resume from background and reconnect without revealing a stale frame.
5. Exercise full navigation with keyboard, controller, touch, enlarged type, screen reader and reduced motion. Check portrait phones and resized Windows panes. Record transition duration and interaction during rapid reversal.
6. Test database migration and backup restoration, restart the backend, then run the two-device sign-in, launch and reconnect journey against the restored Compose deployment.

## Implementation backlog

Complete each issue against its acceptance checklist. The milestone ordering groups the journey; the dependency links identify which stories can run in parallel.

### Enter the hub

- [#1 · Run GameHubby locally with Aspire](https://github.com/Breadstick-Labs/GameHubby/issues/1)
- [#2 · Navigate the responsive blade dashboard](https://github.com/Breadstick-Labs/GameHubby/issues/2)
- [#3 · Sign in on Windows and mobile](https://github.com/Breadstick-Labs/GameHubby/issues/3)
- [#4 · Manage sign-in methods, sessions and account deletion](https://github.com/Breadstick-Labs/GameHubby/issues/4)

### Build and play a library

- [#5 · Discover launchers and link a store from Home](https://github.com/Breadstick-Labs/GameHubby/issues/5)
- [#6 · Import visible Steam ownership and local installations](https://github.com/Breadstick-Labs/GameHubby/issues/6)
- [#7 · Discover installed Epic Games titles](https://github.com/Breadstick-Labs/GameHubby/issues/7)
- [#8 · Browse the combined library and populated Home](https://github.com/Breadstick-Labs/GameHubby/issues/8)
- [#9 · Launch a game through its Windows store](https://github.com/Breadstick-Labs/GameHubby/issues/9)

### Take the library mobile

- [#10 · Register a PC and publish authenticated presence](https://github.com/Breadstick-Labs/GameHubby/issues/10)
- [#11 · Browse a running PC from iOS and Android](https://github.com/Breadstick-Labs/GameHubby/issues/11)
- [#12 · Hide games offline and recover on reconnect](https://github.com/Breadstick-Labs/GameHubby/issues/12)
- [#13 · Package native clients and restore a self-hosted deployment](https://github.com/Breadstick-Labs/GameHubby/issues/13)
