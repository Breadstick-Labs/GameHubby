# Configure native sign-in

Use one HTTPS origin reachable from the API, the Windows browser and both phones. The examples use `hub.example.com`. The host must have a trusted TLS certificate and use port 443. The native build and the provider registrations must agree on this origin.

## Register the API with the providers

| Provider | Registration | Exact web redirect URI |
| --- | --- | --- |
| Microsoft | Web application for personal Microsoft accounts | `https://hub.example.com/callback/microsoft` |
| Google | Web application OAuth client | `https://hub.example.com/callback/google` |
| Apple | Services ID linked to the primary app ID with Sign in with Apple enabled. Register the domain and return URL. | `https://hub.example.com/callback/apple` |

Apply the GameHubby migrations before starting the authentication API. Configure the PostgreSQL connection as in the local backend setup. In Development, use `dotnet user-secrets set` with `--project src/GameHubby.Api`. Supply production settings through your deployment’s secret store. Keep keys, passwords and test credentials out of source control.

| API setting | Value |
| --- | --- |
| `Auth:Issuer` | Public HTTPS origin, e.g. `https://hub.example.com/` |
| `Auth:Microsoft:ClientId`, `Auth:Microsoft:ClientSecret` | Microsoft web registration credentials |
| `Auth:Google:ClientId`, `Auth:Google:ClientSecret` | Google web registration credentials |
| `Auth:Apple:ClientId`, `Auth:Apple:TeamId`, `Auth:Apple:KeyId`, `Auth:Apple:KeyPath` | Services ID, developer team ID, signing key ID and path to the private PEM key |
| `Auth:Signing:Path`, `Auth:Signing:Password` | Persistent RSA signing certificate with private key in PKCS#12 format |
| `Auth:Encryption:Path`, `Auth:Encryption:Password` | Separate persistent RSA encryption certificate with private key in PKCS#12 format |
| `Auth:AndroidSigningFingerprint` | Colon-delimited SHA-256 fingerprint of the installed app’s signing certificate |

Development can use the OpenIddict development certificates. Configure Kestrel HTTPS with the public origin or terminate TLS at a trusted proxy configured to forward the original scheme and host. Persist the API data-protection key ring across restarts. With the issuer unset, the local Aspire health and migration workflow can run independently of any provider registration.

## Build and associate the clients

Pass `-p:GameHubbyAuthHost=hub.example.com` to the native build alongside `-p:ClientTarget=<target>`. The default host is reserved and the Account screen explains that configuration is required. Build the mobile apps with application ID `com.breadsticklabs.gamehubby`. For iOS, enable Associated Domains in the app identifier and its signing profile.

| Client ID | Callback | Delivery |
| --- | --- | --- |
| `gamehubby-windows` | `http://127.0.0.1:49173/gamehubby/callback/` | The client binds IPv4 loopback before opening the system browser and releases the listener on completion, cancellation or timeout. |
| `gamehubby-ios` | `https://hub.example.com/native/ios` | The signed app claims the domain. iOS 17.4 and later use an HTTPS authentication session. Earlier supported versions return from Safari through a universal link. |
| `gamehubby-android` | `https://hub.example.com/native/android` | An Android authentication tab or system browser returns through the app’s HTTPS callback. |

The API serves the iOS association at `/.well-known/apple-app-site-association` using the configured team ID. It serves Android’s `/.well-known/assetlinks.json` using the configured signing fingerprint. Make both publicly reachable over HTTPS. Register the three *web* return URLs with the identity providers. GameHubby’s API registers the native public clients in PostgreSQL.

## Verify sign-in

With Docker running, execute `dotnet test tests/GameHubby.Tests --filter FullyQualifiedName~FederationTests --logger "console;verbosity=detailed"`. The test runs all nine provider and client combinations through GameHubby’s OpenIddict endpoints with signed upstream fixtures and disposable PostgreSQL. It exercises the Windows TCP listener, supplies mobile callback parameters in-process, and verifies profile continuity, refresh rotation, retry, and concurrent profile creation.

For live acceptance, install the signed builds and open Account. Complete one sign-in per provider on Windows, iOS and Android, using the same provider account across devices. Compare the profile ID in Account. Close and reopen each app to check session restoration. Cancel in the system browser, decline consent and allow an attempt to expire, then retry from Account. Record the build SHA, OS version, provider, callback outcome and whether the profile IDs matched. Keep tokens, callback query strings, provider subjects and raw profile IDs out of the evidence.
