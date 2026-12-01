extern alias api;

using api::GameHubby.Api;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Web;
using GameHubby.Client;
using GameHubby.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using Xunit;
using Xunit.Abstractions;

namespace GameHubby.Tests;

public sealed class FederationTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly Uri Api = new("https://hub.example/");
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18.3-alpine").Build();
    private readonly string appleKey = Path.GetTempFileName();
    private readonly ProviderFixture provider = new();
    private readonly CodeClock clock = new();
    private sealed class CodeClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }
    private WebApplication app = null!;
    private HttpClient apiClient = null!;

    public async Task InitializeAsync()
    {
        await postgres.StartAsync();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await File.WriteAllTextAsync(appleKey, key.ExportPkcs8PrivateKeyPem());
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Issuer"] = Api.AbsoluteUri,
            ["Auth:Microsoft:ClientId"] = "test-client", ["Auth:Microsoft:ClientSecret"] = "test-secret",
            ["Auth:Google:ClientId"] = "test-client", ["Auth:Google:ClientSecret"] = "test-secret",
            ["Auth:Apple:ClientId"] = "test-client", ["Auth:Apple:TeamId"] = "test-team",
            ["Auth:Apple:KeyId"] = "test-key", ["Auth:Apple:KeyPath"] = appleKey
        });
        builder.Services.AddDbContext<GameHubbyContext>(o => o.UseNpgsql(postgres.GetConnectionString()));
        builder.AddFederation(Api);
        builder.Services.Configure<OpenIddict.Server.OpenIddictServerOptions>(o => o.TimeProvider = clock);
        builder.Services.PostConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(
            b => b.AdditionalHandlers.Insert(0, new FixtureHandler(provider))));
        app = builder.Build();
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameHubbyContext>().Database.MigrateAsync();
        await app.RegisterNativeClientsAsync(Api);
        app.UseAuthentication();
        app.MapSignIn();
        await app.StartAsync();
        apiClient = app.GetTestClient();
        apiClient.BaseAddress = Api;
    }

    [Fact]
    public async Task Provider_and_platform_matrix_preserves_profiles_rotates_refresh_and_recovers()
    {
        var profiles = new HashSet<Guid>();
        foreach (var name in new[] { "Microsoft", "Google", "Apple" })
        {
            Guid? expected = null;
            foreach (var os in new[] { "windows", "ios", "android" })
            {
                var device = new Device(this, os);
                var client = new NativeSignIn(apiClient, device);
                var first = await client.SignInAsync(name, CancellationToken.None);
                Assert.Equal(expected ?? first.Id, first.Id);
                expected = first.Id;
                var refresh = device.Refresh;
                Assert.False(string.IsNullOrEmpty(refresh));
                var restored = await client.RestoreAsync(CancellationToken.None);
                Assert.Equal(first, restored);
                Assert.NotEqual(refresh, device.Refresh);
                output.WriteLine($"{name} / {os}: code exchanged, same profile restored, refresh rotated.");
            }
            Assert.True(profiles.Add(expected!.Value));
        }
        foreach (var outcome in new[] { "refused", "cancelled", "stale-state", "expired-code" })
        {
            var device = new Device(this, "android") { Outcome = outcome };
            var client = new NativeSignIn(apiClient, device);
            Task Attempt() => client.SignInAsync("Google", CancellationToken.None);
            if (outcome == "cancelled")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(Attempt);
            else if (outcome == "expired-code")
                Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<HttpRequestException>(Attempt)).StatusCode);
            else
                await Assert.ThrowsAsync<InvalidOperationException>(Attempt);
            clock.Offset = TimeSpan.Zero;
            Assert.Null(device.Refresh);
            device.Outcome = "success";
            Assert.Contains((await client.SignInAsync("Google", CancellationToken.None)).Id, profiles);
            output.WriteLine($"{outcome}: no saved credential, retry succeeded.");
        }
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameHubbyContext>();
        Assert.Equal(3, await db.Profiles.CountAsync());
        Assert.Equal(3, await db.ExternalIdentities.CountAsync());

        async Task<Guid> FirstSignIn()
        {
            using var deviceScope = app.Services.CreateScope();
            var deviceDb = deviceScope.ServiceProvider.GetRequiredService<GameHubbyContext>();
            return (await deviceDb.FindOrCreateProfileAsync("Google", "https://accounts.google.com", "new-subject", default)).Id;
        }
        Assert.Single((await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => FirstSignIn()))).Distinct());
        Assert.Equal(4, await db.Profiles.CountAsync());
    }

    private sealed class Device(FederationTests test, string platform) : IAuthPlatform
    {
        public string PlatformId => platform;
        public string? Refresh { get; private set; }
        public string Outcome { get; set; } = "success";
        public Task<string?> ReadRefreshAsync() => Task.FromResult(Refresh);
        public Task StoreRefreshAsync(string value) { Refresh = value; return Task.CompletedTask; }
        public void ClearRefresh() => Refresh = null;

        public async Task<IDictionary<string, string>> AuthenticateAsync(Uri authorize, Uri callback, CancellationToken ct)
        {
            if (Outcome == "cancelled") throw new OperationCanceledException();
            var jar = new CookieContainer();
            async Task<Uri> Navigate(Uri target, HttpContent? form = null)
            {
                using var request = new HttpRequestMessage(form is null ? HttpMethod.Get : HttpMethod.Post, target) { Content = form };
                request.Headers.TryAddWithoutValidation("Cookie", jar.GetCookieHeader(target));
                using var response = await test.apiClient.SendAsync(request, ct);
                if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
                    foreach (var cookie in cookies) jar.SetCookies(target, cookie);
                Assert.True(response.StatusCode == HttpStatusCode.Redirect,
                    $"{target.AbsolutePath} returned {(int)response.StatusCode}.");
                return new Uri(target, response.Headers.Location!);
            }

            var upstream = await Navigate(authorize);
            var query = HttpUtility.ParseQueryString(upstream.Query);
            var providerCallback = new Uri(query["redirect_uri"]!);
            test.provider.Nonce = query["nonce"]!;
            var fields = new Dictionary<string, string> { ["state"] = query["state"]! };
            if (Outcome == "refused") fields["error"] = "access_denied";
            else fields["code"] = "fixture-provider-code";
            using var body = new FormUrlEncodedContent(fields);
            var next = query["response_mode"] == "form_post" ? await Navigate(providerCallback, body) :
                await Navigate(new Uri(providerCallback + "?" + await body.ReadAsStringAsync(ct)));
            var native = next.AbsolutePath == "/connect/authorize" ? await Navigate(next) : next;
            Assert.Equal(callback.AbsoluteUri, native.GetLeftPart(UriPartial.Path));
            if (platform == "windows")
            {
                using var loopback = new HttpClient();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                Task<HttpResponseMessage>? browser = null;
                var reply = await LoopbackSession.OpenAsync(authorize, callback, _ =>
                {
                    browser = loopback.GetAsync(native, timeout.Token);
                    return Task.FromResult(true);
                }, timeout.Token);
                using var page = await browser!;
                page.EnsureSuccessStatusCode();
                return reply;
            }
            var parameters = HttpUtility.ParseQueryString(native.Query);
            var result = parameters.AllKeys.OfType<string>().ToDictionary(k => k, k => parameters[k]!);
            if (Outcome == "stale-state") result["state"] = "previous-attempt";
            if (Outcome == "expired-code") test.clock.Offset = TimeSpan.FromHours(1);
            return result;
        }
    }

    private sealed class ProviderFixture : IDisposable
    {
        public readonly RSA Key = RSA.Create(2048);
        public string Nonce = "";
        public void Dispose() => Key.Dispose();
    }

    // Only the upstream provider HTTP responses are fixtures. GameHubby's two OAuth legs use OpenIddict.
    private sealed class FixtureHandler(ProviderFixture fixture) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var origin = uri.GetLeftPart(UriPartial.Authority);
            var issuer = uri.Host == "login.microsoftonline.com" ? origin + "/9188040d-6c67-4c5b-b112-36a304b66dad/v2.0" : origin;
            var key = new RsaSecurityKey(fixture.Key) { KeyId = "test-rsa" };
            object response;
            if (uri.AbsolutePath.Contains("openid-configuration"))
                response = new { issuer, jwks_uri = origin + "/keys", authorization_endpoint = origin + "/authorize",
                    token_endpoint = origin + "/token", response_types_supported = new[] { "code" },
                    scopes_supported = new[] { "openid" }, grant_types_supported = new[] { "authorization_code" },
                    token_endpoint_auth_methods_supported = new[] { "client_secret_post" },
                    id_token_signing_alg_values_supported = new[] { "RS256" } };
            else if (uri.AbsolutePath == "/keys")
            {
                var pub = fixture.Key.ExportParameters(false);
                response = new { keys = new[] { new { kid = key.KeyId, kty = "RSA", use = "sig", alg = "RS256",
                    n = Base64UrlEncoder.Encode(pub.Modulus), e = Base64UrlEncoder.Encode(pub.Exponent) } } };
            }
            else if (uri.AbsolutePath == "/token")
            {
                var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = issuer, Audience = "test-client", SigningCredentials = new(key, SecurityAlgorithms.RsaSha256),
                    Claims = new Dictionary<string, object> { ["sub"] = "same-subject", ["nonce"] = fixture.Nonce,
                        ["tid"] = "9188040d-6c67-4c5b-b112-36a304b66dad" }
                });
                response = new { access_token = "test-upstream-access", token_type = "Bearer", id_token = token };
            }
            else throw new InvalidOperationException("Unexpected provider endpoint: " + uri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) });
        }
    }

    public async Task DisposeAsync()
    {
        apiClient?.Dispose();
        if (app is not null) await app.DisposeAsync();
        provider.Dispose();
        File.Delete(appleKey);
        await postgres.DisposeAsync();
    }
}
