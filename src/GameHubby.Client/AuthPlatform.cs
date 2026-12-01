using System.Reflection;

namespace GameHubby.Client;

internal sealed class AuthPlatform : IAuthPlatform
{
    internal static string Host => typeof(AuthPlatform).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "AuthHost").Value!;
    private static string StorageKey => "gamehubby.refresh." + Host;
    public Task<string?> ReadRefreshAsync() => SecureStorage.Default.GetAsync(StorageKey);
    public Task StoreRefreshAsync(string value) => SecureStorage.Default.SetAsync(StorageKey, value);
    public void ClearRefresh() => SecureStorage.Default.Remove(StorageKey);

#if WINDOWS
    public string PlatformId => "windows";
    public Task<IDictionary<string, string>> AuthenticateAsync(Uri authorize, Uri callback, CancellationToken ct) =>
        LoopbackSession.OpenAsync(authorize, callback, uri => Launcher.Default.OpenAsync(uri), ct);
#else
    public string PlatformId => OperatingSystem.IsIOS() ? "ios" : "android";
    public async Task<IDictionary<string, string>> AuthenticateAsync(Uri authorize, Uri callback, CancellationToken ct)
    {
#if IOS
        if (!OperatingSystem.IsIOSVersionAtLeast(17, 4))
            return await SceneDelegate.AuthenticateAsync(authorize, callback, ct);
#endif
        var result = await WebAuthenticator.Default.AuthenticateAsync(authorize, callback, ct);
        return result.Properties;
    }
#endif
}
