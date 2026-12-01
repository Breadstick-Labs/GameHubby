using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GameHubby.Data;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace GameHubby.Api;

internal static class FederatedSignIn
{
    internal const string CompletionCookie = "provider-completion";
    internal const string WindowsCallback = "http://127.0.0.1:49173/gamehubby/callback/";

    internal static void AddFederation(this WebApplicationBuilder builder, Uri issuer)
    {
        if (issuer.Scheme != "https" || !issuer.IsDefaultPort || issuer.UserInfo != "" ||
            issuer.AbsolutePath != "/" || issuer.Query != "" || issuer.Fragment != "")
            throw new InvalidOperationException("Auth:Issuer must be an HTTPS origin.");

        // Framework request/redirect diagnostics can include the entire authorization callback URL.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Http.Result", LogLevel.Warning);
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        var config = builder.Configuration.GetRequiredSection("Auth");
        builder.Services.AddAuthentication().AddCookie(CompletionCookie, cookie =>
        {
            cookie.Cookie.Name = "__Host-GameHubby-Completion";
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(3);
            cookie.SlidingExpiration = false;
        });
        var oidc = builder.Services.AddOpenIddict();
        oidc.AddCore(o => o.UseEntityFrameworkCore().UseDbContext<GameHubbyContext>());

        var signing = Certificate(config.GetSection("Signing"));
        var encryption = Certificate(config.GetSection("Encryption"));
        if (!builder.Environment.IsDevelopment() && (signing is null || encryption is null))
            throw new InvalidOperationException("Configure persistent Auth:Signing and Auth:Encryption certificates.");

        oidc.AddServer(o =>
        {
            o.SetIssuer(issuer).SetAuthorizationEndpointUris("connect/authorize").SetTokenEndpointUris("connect/token");
            o.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().RequireProofKeyForCodeExchange();
            o.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2)).SetAccessTokenLifetime(TimeSpan.FromMinutes(10));
            if (signing is null) o.AddDevelopmentSigningCertificate(); else o.AddSigningCertificate(signing);
            if (encryption is null) o.AddDevelopmentEncryptionCertificate(); else o.AddEncryptionCertificate(encryption);
            o.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
        });
        oidc.AddValidation(o => { o.UseLocalServer(); o.AddAudiences("gamehubby"); o.UseAspNetCore(); });
        oidc.AddClient(o =>
        {
            o.AllowAuthorizationCodeFlow();
            if (signing is null) o.AddDevelopmentSigningCertificate(); else o.AddSigningCertificate(signing);
            if (encryption is null) o.AddDevelopmentEncryptionCertificate(); else o.AddEncryptionCertificate(encryption);
            o.UseAspNetCore().EnableRedirectionEndpointPassthrough().EnableErrorPassthrough();
            o.UseSystemNetHttp();
            var web = o.UseWebProviders();
            if (config["Microsoft:ClientId"] is { } microsoft)
                web.AddMicrosoft(p => p.SetClientId(microsoft).SetClientSecret(config["Microsoft:ClientSecret"]!)
                    .SetTenant("consumers").SetRedirectUri(new Uri(issuer, "callback/microsoft")).AddScopes("openid"));
            if (config["Google:ClientId"] is { } google)
                web.AddGoogle(p => p.SetClientId(google).SetClientSecret(config["Google:ClientSecret"]!)
                    .SetRedirectUri(new Uri(issuer, "callback/google")).AddScopes("openid"));
            if (config["Apple:ClientId"] is { } apple)
            {
                var key = ECDsa.Create();
                key.ImportFromPem(File.ReadAllText(config["Apple:KeyPath"]!));
                web.AddApple(p => p.SetClientId(apple).SetTeamId(config["Apple:TeamId"]!)
                    .SetSigningKey(new ECDsaSecurityKey(key) { KeyId = config["Apple:KeyId"] })
                    .SetRedirectUri(new Uri(issuer, "callback/apple")).AddScopes("openid"));
            }
        });
    }

    private static X509Certificate2? Certificate(IConfigurationSection config) =>
        config["Path"] is { } path ? X509CertificateLoader.LoadPkcs12FromFile(path, config["Password"]) : null;

    internal static void MapFederation(this WebApplication app, Uri issuer)
    {
        // Aspire can start the API while the migration process is still running. Leave health
        // probes available and retry registration on the next protocol request if PostgreSQL fails.
        var gate = new SemaphoreSlim(1);
        app.Lifetime.ApplicationStopped.Register(gate.Dispose);
        bool registered = false;
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/connect") && !Volatile.Read(ref registered))
            {
                await gate.WaitAsync(context.RequestAborted);
                try
                {
                    if (!registered)
                    {
                        await RegisterNativeClientsAsync(app, issuer);
                        Volatile.Write(ref registered, true);
                    }
                }
                finally { gate.Release(); }
            }
            await next(context);
        });
        app.UseAuthentication();
        app.MapSignIn();
    }

    private static async Task RegisterNativeClientsAsync(WebApplication app, Uri issuer)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        foreach (var platform in new[] { "windows", "ios", "android" })
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = "gamehubby-" + platform, ClientType = ClientTypes.Public,
                RedirectUris = { platform == "windows" ? new Uri(WindowsCallback) : new Uri(issuer, "native/" + platform) },
                Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code }
            };
            var existing = await manager.FindByClientIdAsync(descriptor.ClientId);
            if (existing is null) await manager.CreateAsync(descriptor);
            else await manager.UpdateAsync(existing, descriptor);
        }
    }
}
