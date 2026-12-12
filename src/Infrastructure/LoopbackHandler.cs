using System.Net;
using System.Net.Sockets;

namespace LocalRag.Infrastructure;

/// <summary>
/// HTTP connections that can only reach this Mac. It also forces plain IPv4: .NET's default dual-mode sockets use
/// IPv4-mapped addresses, which the macOS sandbox profile does not recognize as local.
/// </summary>
public static class LoopbackHandler
{
    public static SocketsHttpHandler Create() => new() { UseProxy = false, AllowAutoRedirect = false, EnableMultipleHttp2Connections = true, ConnectCallback = ConnectAsync };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        if (!IPAddress.TryParse(context.DnsEndPoint.Host, out var address) || address.AddressFamily != AddressFamily.InterNetwork || !IPAddress.IsLoopback(address))
            throw new InvalidOperationException("Only 127.0.0.1 is allowed.");
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }
}
