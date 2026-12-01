# GameHubby

GameHubby brings the games on a Windows PC into one blades-inspired dashboard. Connect Steam and Epic Games, find an installed title, and launch it through its store. On iPhone or Android, sign in to browse the library of a running PC.

![Green desktop Home blade with Orbit Rally ready to play, recent games, linked stores, and three curved section tabs.](docs/design/desktop-home.png)

## Explore the design

| Start here | What you'll find |
| --- | --- |
| [Six-screen gallery](docs/design/README.md) | Social sign-in, Home, store linking, library filters, and the mobile online and offline states. |
| [Implementation plan](docs/implementation-plan.md) | Player journeys, blade motion and input, account and device trust, C# service boundaries, deployment, and verification. |
| [User stories](https://github.com/Breadstick-Labs/GameHubby/issues) | Thirteen implementation chunks with acceptance criteria and dependencies. |
| [Milestones](https://github.com/Breadstick-Labs/GameHubby/milestones) | Enter the hub → Build and play a library → Take the library mobile. |

## Run the blade dashboard

The MAUI Blazor Hybrid client opens Account for sign-in and restores a saved session on startup. Configure the HTTPS API, providers and app links using the [native sign-in setup](docs/native-sign-in.md). The browser preview and dedicated blade acceptance build use PixelFinch’s fixture library. Choose a blade with its tab, the arrow keys while a tab has focus, or the shoulders on a standard gamepad. Use Tab or the D-pad to reach actions. Back or Escape closes details and restores focus. On phones, swipe horizontally or use the labelled bottom tabs.

With the .NET 11 SDK and the MAUI workload for your platform installed, run the Windows client from the repository root:

```shell
dotnet build src/GameHubby.Client -t:Run -f net11.0-windows10.0.19041.0 -p:ClientTarget=net11.0-windows10.0.19041.0
```

Use `net11.0-android` for Android and `net11.0-ios` on a Mac with the matching Xcode toolchain. The portable solution includes a browser host for the same Razor shell. Start it with `dotnet run --project tests/GameHubby.Dashboard.Host`.

From `tests/blades`, run `npm ci`, `npx playwright install chromium`, then `npm test`. The Playwright report includes input and focus results, screenshots at 390 CSS pixels, and measured motion samples. The Blade dashboard workflow builds all three native targets. On Windows, run `./tests/blades/windows-acceptance.ps1` from the repository root to replay the same standard gamepad probe inside the MAUI client. The dedicated BladeAcceptance build saves its screenshot and controller results under its output directory, then exits.

## Run the local backend

Install the .NET 11 SDK and the .NET 10 / ASP.NET Core 10 runtimes, and start Docker with Linux containers. From the repository root, set a development password once. Replace the placeholder with your own value and keep it for subsequent starts.

```shell
dotnet user-secrets set "Parameters:postgres-password" "<your-local-password>" --project src/GameHubby.AppHost
dotnet run --project src/GameHubby.AppHost
```

Open the dashboard URL printed by the AppHost. The `postgres` resource hosts the `gamehubby` database. The `migrations` resource applies pending EF migrations and exits with code 0. Once the schema is current, [API readiness](http://localhost:5188/health) returns HTTP 200. [Liveness](http://localhost:5188/alive) checks whether the API can serve requests. Start native clients separately.

Press Ctrl+C to stop the stack. Run the same AppHost command to restart it. The named Docker volume `gamehubby-dev-postgres` retains profiles and migration history. PostgreSQL uses the configured password when initializing the volume. Changing only the user secret afterward leaves the database password unchanged.

If readiness returns HTTP 503, inspect the API resource logs for a database connection error or pending migration names. The migrations resource logs the failure reason and exits with code 1 on a migration error. Correct the database configuration or schema, then restart the AppHost.

## Verify the stack

```shell
dotnet build GameHubby.slnx
dotnet test tests/GameHubby.Tests --no-build --logger "console;verbosity=detailed"
```

The tests start the AppHost against isolated Docker volumes, restart it to compare a profile and migration history, interrupt database access, and provoke a migration conflict. CI also starts the documented development configuration from a fresh checkout and publishes the test results.
