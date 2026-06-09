using System.Net;
using System.Net.Sockets;
using BtKma.Core.Audio;

namespace BtKma.Windows.Platform;

/// <summary>
/// A2DP/AVDTP transport over Bluetooth Classic L2CAP using Win32 Winsock (AF_BTH), per
/// FUNCTION-SPEC.md §3. Listens on the AVDTP PSM (0x0019), accepts incoming channels from
/// audio sources, and surfaces signaling vs. media to the core <see cref="A2dpModule"/>.
/// </summary>
/// <remarks>
/// UNVERIFIED on hardware. AVDTP uses two L2CAP channels (signaling then transport) on the
/// same PSM; here the first channel from a source is treated as signaling and the second as
/// media. SDP advertisement of the A2DP Sink record (normally via WSASetService /
/// BluetoothSetServiceState) is not yet wired — most stacks need that before a source will
/// connect. This is the part most likely to require iteration on a real Windows BT stack.
/// </remarks>
public sealed class Win32A2dpTransport : IA2dpTransport, IDisposable
{
    private const int AF_BTH = 32;
    private const int SOCK_STREAM = 1;
    private const int BTHPROTO_L2CAP = 0x0100;
    private const ushort AvdtpPsm = 0x0019;

    private Socket? _listener;
    private Thread? _acceptThread;
    private volatile bool _running;
    private int _nextHandle = 1;

    private sealed class Source
    {
        public string BdAddr = "";
        public Socket? Signaling;
        public Socket? Media;
    }

    private readonly Dictionary<int, Source> _sources = new();

    public event EventHandler<(int Handle, string BdAddr)>? AvdtpConnected;
    public event EventHandler<int>? AvdtpDisconnected;
    public event EventHandler<(int Handle, AvdtpMessage Message)>? SignalReceived;
    public event EventHandler<(int Handle, byte[] MediaPacket)>? MediaReceived;

    public void Start()
    {
        if (_running) return;
        // L2CAP seqpacket socket bound to the AVDTP PSM.
        _listener = new Socket((AddressFamily)AF_BTH, SocketType.Stream, (ProtocolType)BTHPROTO_L2CAP);
        _listener.Bind(new BthEndPoint(AvdtpPsm));
        _listener.Listen(8);

        _running = true;
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "BtKma-A2DP-Accept" };
        _acceptThread.Start();
    }

    public void Stop()
    {
        _running = false;
        try { _listener?.Close(); } catch { /* ignore */ }
        foreach (var s in _sources.Values)
        {
            try { s.Signaling?.Close(); } catch { /* ignore */ }
            try { s.Media?.Close(); } catch { /* ignore */ }
        }
        _sources.Clear();
        _listener = null;
    }

    public void RegisterSdp()
    {
        // TODO(hardware): publish the A2DP Sink (0x110B) + AVRCP (0x110E) SDP record via
        // WSASetService(RNRSERVICE_REGISTER) or BluetoothSetServiceState so sources discover us.
    }

    public void SendSignal(int handle, AvdtpMessage message)
    {
        if (_sources.TryGetValue(handle, out var s) && s.Signaling is { } sock)
        {
            try { sock.Send(message.Encode()); } catch (SocketException) { /* dropped */ }
        }
    }

    private void AcceptLoop()
    {
        while (_running && _listener is not null)
        {
            Socket conn;
            try { conn = _listener.Accept(); }
            catch { if (!_running) break; else continue; }

            string bdAddr = BthEndPoint.Format(conn.RemoteEndPoint);
            var existing = _sources.Values.FirstOrDefault(x => x.BdAddr == bdAddr);

            if (existing is null)
            {
                // First channel from this source = AVDTP signaling.
                int handle = Interlocked.Increment(ref _nextHandle);
                var src = new Source { BdAddr = bdAddr, Signaling = conn };
                _sources[handle] = src;
                AvdtpConnected?.Invoke(this, (handle, bdAddr));
                StartReceive(handle, conn, isMedia: false);
            }
            else
            {
                // Second channel = media transport.
                existing.Media = conn;
                int handle = _sources.First(kv => kv.Value == existing).Key;
                StartReceive(handle, conn, isMedia: true);
            }
        }
    }

    private void StartReceive(int handle, Socket sock, bool isMedia)
    {
        var t = new Thread(() => ReceiveLoop(handle, sock, isMedia))
        {
            IsBackground = true,
            Name = $"BtKma-A2DP-{(isMedia ? "media" : "sig")}-{handle}",
        };
        t.Start();
    }

    private void ReceiveLoop(int handle, Socket sock, bool isMedia)
    {
        var buf = new byte[2048];
        while (_running)
        {
            int n;
            try { n = sock.Receive(buf); }
            catch { break; }
            if (n <= 0) break;

            var packet = buf.AsSpan(0, n).ToArray();
            if (isMedia)
            {
                MediaReceived?.Invoke(this, (handle, packet));
            }
            else if (AvdtpMessage.TryParse(packet, out var msg))
            {
                SignalReceived?.Invoke(this, (handle, msg));
            }
        }

        if (!isMedia && _sources.Remove(handle))
            AvdtpDisconnected?.Invoke(this, handle);
    }

    public void Dispose() => Stop();

    /// <summary>SOCKADDR_BTH endpoint for L2CAP binding/addressing.</summary>
    private sealed class BthEndPoint : EndPoint
    {
        private readonly ulong _btAddr;
        private readonly uint _port;

        public BthEndPoint(uint port, ulong btAddr = 0) { _port = port; _btAddr = btAddr; }

        public override AddressFamily AddressFamily => (AddressFamily)AF_BTH;

        public override SocketAddress Serialize()
        {
            // SOCKADDR_BTH: family(2) addr(8) serviceClassId(16) port(4) = 30 bytes.
            var sa = new SocketAddress((AddressFamily)AF_BTH, 30);
            sa[0] = AF_BTH & 0xFF;
            sa[1] = (AF_BTH >> 8) & 0xFF;
            for (int i = 0; i < 8; i++) sa[2 + i] = (byte)((_btAddr >> (8 * i)) & 0xFF);
            // serviceClassId left zero (port-based binding)
            for (int i = 0; i < 4; i++) sa[26 + i] = (byte)((_port >> (8 * i)) & 0xFF);
            return sa;
        }

        public override EndPoint Create(SocketAddress sa) => this;

        /// <summary>Formats the BD_ADDR from a remote SOCKADDR_BTH endpoint.</summary>
        public static string Format(EndPoint? ep)
        {
            if (ep is null) return "00:00:00:00:00:00";
            var sa = ep.Serialize();
            if (sa.Size < 10) return "unknown";
            ulong addr = 0;
            for (int i = 0; i < 8; i++) addr |= (ulong)sa[2 + i] << (8 * i);
            return string.Join(":", Enumerable.Range(0, 6).Reverse().Select(i => ((addr >> (8 * i)) & 0xFF).ToString("X2")));
        }
    }
}
