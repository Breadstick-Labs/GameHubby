namespace GameHubby.Client;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddSingleton<IAuthPlatform, AuthPlatform>();
        builder.Services.AddSingleton(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { BaseAddress = new Uri($"https://{AuthPlatform.Host}/") });
        builder.Services.AddSingleton<NativeSignIn>();
        return builder.Build();
    }
}
