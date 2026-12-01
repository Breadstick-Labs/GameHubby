using Microsoft.AspNetCore.Components.WebView;

namespace GameHubby.Client;

public partial class MainPage : ContentPage
{
    public MainPage() => InitializeComponent();

#if ANDROID
    private Android.Webkit.WebView? browser;

    protected override bool OnBackButtonPressed()
    {
        if (browser?.CanGoBack() != true)
            return base.OnBackButtonPressed();

        browser.GoBack();
        return true;
    }
#endif

    private void WebViewInitialized(object? sender, BlazorWebViewInitializedEventArgs args)
    {
        RunAcceptanceCheck(args);
#if ANDROID
        browser = args.WebView;
#elif IOS
        args.WebView.AllowsBackForwardNavigationGestures = true;
#endif
    }

    partial void RunAcceptanceCheck(BlazorWebViewInitializedEventArgs args);
}
