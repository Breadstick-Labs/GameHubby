using Android.App;
using Android.Content.PM;

namespace GameHubby.Client;

[Activity(Name = "com.breadsticklabs.gamehubby.AuthCallbackActivity", Exported = true, NoHistory = true,
    LaunchMode = LaunchMode.SingleTop)]
public class AuthCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity
{
}
