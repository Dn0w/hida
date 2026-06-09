using System.Net;
using System.Net.Sockets;
using BtKma.Core.Mic;

namespace BtKma.Windows.Platform;

/// <summary>
/// UDP transport for the mic RTP stream (FUNCTION-SPEC.md §4). Sends packetized RTP to each
/// paired device's endpoint; the device receives it as a network mic (e.g. via VB-Audio).
/// </summary>
public sealed class MicUdpTransport : IMicTransport, IDisposable
{
    private UdpClient? _udp;

    public void Open(int localPort)
    {
        _udp?.Dispose();
        _udp = new UdpClient(AddressFamily.InterNetwork);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, localPort));
    }

    public void Close()
    {
        _udp?.Dispose();
        _udp = null;
    }

    public void Send(UdpEndpoint endpoint, byte[] data)
    {
        if (_udp is null) return;
        try
        {
            _udp.Send(data, data.Length, endpoint.Host, endpoint.Port);
        }
        catch (SocketException)
        {
            // Drop on transient send errors; mic is best-effort realtime.
        }
    }

    public void Dispose() => Close();
}
