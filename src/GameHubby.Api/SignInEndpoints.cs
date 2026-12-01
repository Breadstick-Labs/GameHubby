using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GameHubby.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using OpenIddict.Abstractions;
using OpenIddict.Client.AspNetCore;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace GameHubby.Api;

internal static class SignInEndpoints
{
    private const string Client = OpenIddictClientAspNetCoreDefaults.AuthenticationScheme;
    private const string Server = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string Attempt = "__Host-GameHubby-Attempt";

    public static void MapSignIn(this WebApplication app)
    {
        const string appId = "com.breadsticklabs.gamehubby";
        if (app.Configuration["Auth:AndroidSigningFingerprint"] is { Length: > 0 } fingerprint)
            app.MapGet("/.well-known/assetlinks.json", () => new[] { new {
                relation = new[] { "delegate_permission/common.handle_all_urls" },
                target = new { @namespace = "android_app", package_name = appId, sha256_cert_fingerprints = new[] { fingerprint } }
            } });
        if (app.Configuration["Auth:Apple:TeamId"] is { Length: > 0 } team)
        {
            var identifier = $"{team}.{appId}";
            app.MapGet("/.well-known/apple-app-site-association", () => new {
                applinks = new { apps = Array.Empty<string>(), details = new[] { new { appID = identifier, paths = new[] { "/native/ios" } } } },
                webcredentials = new { apps = new[] { identifier } }
            });
        }
        app.MapGet("/connect/authorize", Authorize);
        app.MapMethods("/callback/{provider}", ["GET", "POST"], Callback);
        app.MapGet("/account/me", async (HttpContext context, GameHubbyContext db) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var ticket = await context.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (!ticket.Succeeded || !Guid.TryParse(ticket.Principal?.GetClaim(Claims.Subject), out var id))
                return Results.Unauthorized();
            var profile = await db.Profiles.FindAsync([id], context.RequestAborted);
            return profile is null ? Results.Unauthorized() : Results.Ok(new { profile.Id, profile.DisplayName });
        });
    }

    private static async Task<IResult> Authorize(HttpContext context, IConfiguration config, IDataProtectionProvider protection)
    {
        var request = context.GetOpenIddictServerRequest()!;
        var provider = (string?)request["provider"];
        if (provider is not ("Google" or "Microsoft" or "Apple") || config[$"Auth:{provider}:ClientId"] is null ||
            request.CodeChallengeMethod != "S256" || string.IsNullOrWhiteSpace(request.State))
            return Results.Forbid(authenticationSchemes: [Server]);

        // Match the exact redirect, including the loopback port, before saving any return address.
        var expected = request.ClientId switch
        {
            "gamehubby-windows" => FederatedSignIn.WindowsCallback,
            "gamehubby-ios" => new Uri(new Uri(config["Auth:Issuer"]!), "native/ios").AbsoluteUri,
            "gamehubby-android" => new Uri(new Uri(config["Auth:Issuer"]!), "native/android").AbsoluteUri,
            _ => null
        };
        if (expected is null || request.RedirectUri != expected) return Results.BadRequest();

        var query = context.Request.QueryString.Value!;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)));
        var completion = await context.AuthenticateAsync(FederatedSignIn.CompletionCookie);
        if (completion.Succeeded && completion.Properties?.Items["attempt"] == fingerprint)
        {
            await context.SignOutAsync(FederatedSignIn.CompletionCookie);
            var identity = new ClaimsIdentity(Server);
            identity.SetClaim(Claims.Subject, completion.Principal!.GetClaim(Claims.Subject));
            var principal = new ClaimsPrincipal(identity);
            principal.SetScopes(request.GetScopes());
            principal.SetResources("gamehubby");
            return Results.SignIn(principal, authenticationScheme: Server);
        }

        // Also retain a protected error return address when the provider declines or its state expires.
        var failure = QueryHelpers.AddQueryString(expected, new Dictionary<string, string?>
            { ["state"] = request.State, ["error"] = Errors.AccessDenied });
        var protector = protection.CreateProtector(Attempt).ToTimeLimitedDataProtector();
        context.Response.Cookies.Append(Attempt, protector.Protect(failure, TimeSpan.FromMinutes(10)),
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None, Path = "/" });
        var properties = new AuthenticationProperties();
        properties.Items["attempt"] = fingerprint;
        properties.Items[OpenIddictClientAspNetCoreConstants.Properties.ProviderName] = provider;
        properties.RedirectUri = "/connect/authorize" + query;
        return Results.Challenge(properties, [Client]);
    }

    private static async Task<IResult> Callback(HttpContext context, GameHubbyContext db, IDataProtectionProvider protection)
    {
        context.Response.Headers.CacheControl = "no-store";
        var ticket = await context.AuthenticateAsync(Client);
        var token = ticket.Properties?.GetTokenValue(OpenIddictClientAspNetCoreConstants.Tokens.BackchannelIdentityToken);
        var provider = ticket.Principal?.GetClaim(Claims.Private.ProviderName);
        var original = ticket.Properties?.RedirectUri;
        var attempt = context.Request.Cookies[Attempt];
        context.Response.Cookies.Delete(Attempt, new CookieOptions { Secure = true, Path = "/" });
        if (!ticket.Succeeded || token is null || provider is null || original is null ||
            ticket.Properties!.Items["attempt"] is not { } fingerprint)
        {
            if (attempt is not null)
            {
                try { return Results.Redirect(protection.CreateProtector(Attempt).ToTimeLimitedDataProtector().Unprotect(attempt)); }
                catch (CryptographicException) { }
            }
            return Results.Text("Sign-in expired. Return to GameHubby and try again.", statusCode: 400);
        }

        // OpenIddict has validated this ID token for the selected registration, including its nonce.
        var idToken = new JsonWebToken(token);
        if (string.IsNullOrWhiteSpace(idToken.Issuer) || string.IsNullOrWhiteSpace(idToken.Subject))
            return Results.BadRequest();
        var profile = await db.FindOrCreateProfileAsync(provider, idToken.Issuer, idToken.Subject, context.RequestAborted);
        var identity = new ClaimsIdentity(FederatedSignIn.CompletionCookie);
        identity.SetClaim(Claims.Subject, profile.Id.ToString());
        await context.SignInAsync(FederatedSignIn.CompletionCookie, new ClaimsPrincipal(identity),
            new AuthenticationProperties(new Dictionary<string, string?> { ["attempt"] = fingerprint }));
        return Results.LocalRedirect(original);
    }
}
