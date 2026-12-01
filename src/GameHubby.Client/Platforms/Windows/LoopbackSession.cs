using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;

namespace GameHubby.Client;

internal static class LoopbackSession
{
    internal static async Task<IDictionary<string, string>> OpenAsync(Uri authorize, Uri callback,
        Func<Uri, Task<bool>> launch, CancellationToken ct)
    {
        using var listener = new TcpListener(IPAddress.Loopback, callback.Port);
        listener.Server.ExclusiveAddressUse = true;
        listener.Start();
        if (!await launch(authorize)) throw new InvalidOperationException("Could not open the system browser.");
        while (true)
        {
            using var socket = await listener.AcceptTcpClientAsync(ct);
            using var stream = socket.GetStream();
            var buffer = new byte[8192];
            var length = 0;
            using var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
            read.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                while (length < buffer.Length)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(length), read.Token);
                    if (count == 0) break;
                    length += count;
                    if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0) break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { continue; }
            var line = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0].Split(' ');
            if (line.Length != 3 || line[0] != "GET" || !line[1].StartsWith(callback.AbsolutePath + "?", StringComparison.Ordinal))
                continue;
            var values = HttpUtility.ParseQueryString(new Uri(callback, line[1]).Query);
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nCache-Control: no-store\r\nConnection: close\r\n\r\nReturn to GameHubby to continue."u8.ToArray(), ct);
            return values.AllKeys.OfType<string>().ToDictionary(key => key, key => values[key]!);
        }
    }
}
