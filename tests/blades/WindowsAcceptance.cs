using System.Text.Json;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Web.WebView2.Core;

namespace GameHubby.Client;

// Compiled only into the dedicated Windows acceptance configuration.
public partial class MainPage
{
    partial void RunAcceptanceCheck(BlazorWebViewInitializedEventArgs args)
    {
        _ = CaptureAcceptanceAsync(args);
    }

    private static async Task CaptureAcceptanceAsync(BlazorWebViewInitializedEventArgs args)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "blade-evidence");
        Directory.CreateDirectory(directory);
        try
        {
            var storageKey = $"gamehubby.acceptance.{Guid.NewGuid():N}";
            try
            {
                var credential = Guid.NewGuid().ToString();
                await SecureStorage.Default.SetAsync(storageKey, credential);
                if (await SecureStorage.Default.GetAsync(storageKey) != credential)
                    throw new InvalidOperationException("Secure storage round trip failed.");
            }
            finally { SecureStorage.Default.Remove(storageKey); }
            await args.WebView.EnsureCoreWebView2Async();
            var browser = args.WebView.CoreWebView2;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            while (await browser.ExecuteScriptAsync("Boolean(document.querySelector('[data-acceptance-preview]'))") != "true")
                await Task.Delay(100, deadline.Token);
            var choices = await browser.ExecuteScriptAsync("Array.from(document.querySelectorAll('.sign-in .filters button'), b => b.textContent.trim())");
            var providers = JsonSerializer.Deserialize<string[]>(choices);
            if (providers is null || !providers.SequenceEqual(new[] { "Continue with Microsoft", "Continue with Google", "Continue with Apple" }))
                throw new InvalidOperationException("Expected all three providers on Account.");
            await using (var image = File.Create(Path.Combine(directory, "account.png")))
                await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image.AsRandomAccessStream());
            await browser.ExecuteScriptAsync("document.querySelector('[data-acceptance-preview]').click()");
            while (await browser.ExecuteScriptAsync("Boolean(document.querySelector('[data-ready]'))") != "true")
                await Task.Delay(100, deadline.Token);

            using var reader = new StreamReader(typeof(MainPage).Assembly.GetManifestResourceStream("GameHubby.ControllerProbe")!);
            var probe = await reader.ReadToEndAsync(deadline.Token);
            await browser.ExecuteScriptAsync($"({probe}).then(proof => window.bladeEvidence = {{ proof }}, error => window.bladeEvidence = {{ error: String(error) }})");
            string json;
            while ((json = await browser.ExecuteScriptAsync("window.bladeEvidence")) == "null")
                await Task.Delay(100, deadline.Token);
            using var result = JsonDocument.Parse(json);
            if (result.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException(error.GetString());
            var proof = result.RootElement.GetProperty("proof");
            if (proof.GetProperty("actions").GetArrayLength() != 12)
                throw new InvalidOperationException("Expected all 12 fixture actions.");

            await using (var image = File.Create(Path.Combine(directory, "home.png")))
                await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image.AsRandomAccessStream());
            await File.WriteAllTextAsync(Path.Combine(directory, "controller.json"), JsonSerializer.Serialize(new {
                commit = Environment.GetEnvironmentVariable("GITHUB_SHA"), runtime = "MAUI Windows / WebView2", secureStorageRoundTrip = true, providers, proof
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "failure.txt"), ex.ToString());
        }
        finally
        {
            Application.Current?.Quit();
        }
    }
}
