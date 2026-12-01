using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GameHubby.Client;

public sealed record PlayerProfile(Guid Id, string DisplayName);

public interface IAuthPlatform
{
    string PlatformId { get; }
    Task<IDictionary<string, string>> AuthenticateAsync(Uri authorize, Uri callback, CancellationToken ct);
    Task<string?> ReadRefreshAsync();
    Task StoreRefreshAsync(string value);
    void ClearRefresh();
}

public sealed class NativeSignIn(HttpClient api, IAuthPlatform platform)
{
    private string ClientId => "gamehubby-" + platform.PlatformId;
    private Uri Callback => platform.PlatformId == "windows" ? new("http://127.0.0.1:49173/gamehubby/callback/") :
        new(api.BaseAddress!, "native/" + platform.PlatformId);

    public async Task<PlayerProfile> SignInAsync(string provider, CancellationToken ct)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        using var query = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId, ["redirect_uri"] = Callback.AbsoluteUri, ["response_type"] = "code",
            ["scope"] = "offline_access", ["provider"] = provider, ["state"] = state,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256"
        });
        var authorize = new Uri(api.BaseAddress!, "connect/authorize?" + await query.ReadAsStringAsync(ct));
        var reply = await platform.AuthenticateAsync(authorize, Callback, ct);
        ct.ThrowIfCancellationRequested();
        if (!reply.TryGetValue("state", out var returned) || returned != state || reply.ContainsKey("error") ||
            !reply.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Sign-in did not complete.");

        return await ExchangeAsync(new() { ["grant_type"] = "authorization_code", ["code"] = code,
            ["code_verifier"] = verifier, ["redirect_uri"] = Callback.AbsoluteUri }, false, ct);
    }

    public async Task<PlayerProfile?> RestoreAsync(CancellationToken ct)
    {
        var refresh = await platform.ReadRefreshAsync();
        return string.IsNullOrEmpty(refresh) ? null :
            await ExchangeAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, true, ct);
    }

    private async Task<PlayerProfile> ExchangeAsync(Dictionary<string, string> parameters, bool restoring, CancellationToken ct)
    {
        parameters["client_id"] = ClientId;
        using var form = new FormUrlEncodedContent(parameters);
        using var result = await api.PostAsync("connect/token", form, ct);
        using var tokens = JsonDocument.Parse(await result.Content.ReadAsStringAsync(ct));
        if (restoring && tokens.RootElement.TryGetProperty("error", out var error) && error.GetString() == "invalid_grant")
            platform.ClearRefresh();
        result.EnsureSuccessStatusCode();
        var refresh = tokens.RootElement.GetProperty("refresh_token").GetString();
        var access = tokens.RootElement.GetProperty("access_token").GetString();
        if (string.IsNullOrWhiteSpace(refresh) || string.IsNullOrWhiteSpace(access))
            throw new InvalidDataException("Incomplete token response.");

        // A refresh exchange rotates the stored credential even if the following profile read is interrupted.
        if (restoring) await platform.StoreRefreshAsync(refresh);
        using var request = new HttpRequestMessage(HttpMethod.Get, "account/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await api.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var profile = new PlayerProfile(json.RootElement.GetProperty("id").GetGuid(),
            json.RootElement.GetProperty("displayName").GetString() ?? "Player");
        ct.ThrowIfCancellationRequested();
        if (!restoring) await platform.StoreRefreshAsync(refresh);
        return profile;
    }

    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
