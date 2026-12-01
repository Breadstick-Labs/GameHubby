using Foundation;
using UIKit;
using System.Web;

namespace GameHubby.Client;

[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
    // Older iOS versions deliver HTTPS browser callbacks as universal links to the foreground scene.
    private static TaskCompletionSource<Uri>? pending;
    private static Uri? expected;

    internal static async Task<IDictionary<string, string>> AuthenticateAsync(Uri authorize, Uri callback, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        expected = callback;
        pending = completion;
        try
        {
            if (!await Launcher.Default.OpenAsync(authorize)) throw new InvalidOperationException("Could not open Safari.");
            var uri = await completion.Task.WaitAsync(ct);
            var query = HttpUtility.ParseQueryString(uri.Query);
            return query.AllKeys.OfType<string>().ToDictionary(key => key, key => query[key]!);
        }
        finally { pending = null; expected = null; }
    }

    public override bool ContinueUserActivity(UIScene scene, NSUserActivity userActivity)
    {
        if (Uri.TryCreate(userActivity.WebPageUrl?.AbsoluteString, UriKind.Absolute, out var uri) &&
            uri.GetLeftPart(UriPartial.Path) == expected?.AbsoluteUri)
            return pending?.TrySetResult(uri) == true;
        return base.ContinueUserActivity(scene, userActivity);
    }
}
