using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Sadk.Net.TinCat;

namespace Sadk.Net.Transport;

/// <summary>
/// Kinds of events reported by <see cref="TinCatPeer"/> (<c>ITinCatCallback</c> vtable S 007d58ac,
/// <c>docs/sim/lan-and-transport.md</c> §2.6, §3.7).
/// </summary>
public enum TinCatEventKind : byte
{
    /// <summary>Server: a client completed <c>LOGMEON</c>. Client: <c>LOGONACCEPTED</c> arrived and <see cref="TinCatPeer.LocalId"/> is set (<c>cb_LoggedIn</c> S 0041eb10).</summary>
    LoggedIn,

    /// <summary>Server: a client sent <c>LOGMEOFF</c> (<c>cb_LoggedOut</c> S 0041b990).</summary>
    LoggedOut,

    /// <summary>Server: a client timed out in the dead-connection check (<c>cb_ConnectionLost</c> S 0041bb20).</summary>
    ConnectionLost,

    /// <summary>A logged-on connection closed or was disconnected (<c>cb_ConnectionClosed</c> S 0041bcc0).</summary>
    ConnectionClosed,

    /// <summary>Client: connection ended before <c>LOGONACCEPTED</c> arrived (<c>ConnectionNotEstablished</c> T 10008dc0).</summary>
    ConnectionNotEstablished,

    /// <summary>An application <c>CUSTOMDATA</c> message arrived (<c>cb_Received_Data</c> S 0041d720).</summary>
    DataReceived,
}

/// <summary>
/// One event dequeued from <see cref="TinCatPeer.TryReceive"/>.
/// </summary>
public readonly record struct TinCatEvent(
    TinCatEventKind Kind,
    uint From,
    uint To = TinCatConstants.NoId,
    ushort ModuleId = 0,
    ushort MessageType = 0,
    byte[]? Body = null,
    string? Reason = null);

/// <summary>
/// Configuration for <see cref="TinCatPeer"/>. Defaults are the compiled-in <c>tincat3.dll</c> preset 0 values
/// (T 1005e210 / T 1005e420, <c>docs/sim/lan-and-transport.md</c> §6.2).
/// </summary>
public sealed record TinCatPeerOptions
{
    /// <summary>Logon username sent in <c>LOGMEON</c> (<c>KRNL_SendLogonRequest</c> T 1005e150).</summary>
    public string LogonName { get; init; } = TinCatConstants.DefaultLogonName;

    /// <summary>Logon password sent in <c>LOGMEON</c> (<c>KRNL_SendLogonRequest</c> T 1005e158).</summary>
    public string LogonPassword { get; init; } = TinCatConstants.DefaultLogonPassword;

    /// <summary>Maximum concurrent logged-on clients in server mode (<c>usrMax</c>, preset 0: 5000).</summary>
    public int MaxUsers { get; init; } = TinCatConstants.DefaultMaxUsers;

    /// <summary>Maximum inbound TCP payload size in bytes of a logged-on peer (hardening cap; original is unbounded).</summary>
    public int MaxPayloadSize { get; init; } = TinCatConstants.DefaultMaxPayloadSize;

    /// <summary>Most connections a server holds before their <c>LOGMEON</c> (hardening; further ones are closed at once).</summary>
    public int MaxPendingLogons { get; init; } = TinCatConstants.DefaultMaxPendingLogons;

    /// <summary>Milliseconds a send may block before the connection is closed (hardening; 0: no limit).</summary>
    public int SendTimeoutMs { get; init; } = TinCatConstants.DefaultSendTimeoutMs;

    /// <summary>Client keep-alive period in ms (<c>srvSendAlive</c>: 180,000 ms; 0 disables).</summary>
    public int KeepAliveMs { get; init; } = TinCatConstants.DefaultKeepAliveMs;

    /// <summary>Server dead-connection silence limit in ms (<c>srvCheckDeadCon</c>: 400,000 ms; 0 disables).</summary>
    public int DeadConnectionMs { get; init; } = TinCatConstants.DefaultDeadConnectionMs;

    /// <summary>Server dead-connection timer interval in ms (<c>srvCheckDeadCallTime</c>: 60,000 ms).</summary>
    public int DeadCheckPeriodMs { get; init; } = TinCatConstants.DefaultDeadCheckPeriodMs;

    /// <summary>Server grace period for a new TCP socket to send <c>LOGMEON</c> (<c>usrLogonCheck</c>: 10,000 ms; 0 disables).</summary>
    public int LogonTimeoutMs { get; init; } = TinCatConstants.DefaultLogonTimeoutMs;

    /// <summary>
    /// Whether to enable <c>TCP_NODELAY</c> on sockets. In the original (<c>docs/sim/lan-and-transport.md</c> §3.4),
    /// <c>TCP_NODELAY</c> takes effect on client sockets only and not on host-accepted sockets; enabling it on both
    /// lowers lockstep latency without changing wire compatibility.
    /// </summary>
    public bool NoDelay { get; init; } = true;
}

/// <summary>
/// TinCat 3 TCP star transport (<c>TinCat_CTRL</c> / <c>NETDRV</c> / <c>NETKRNL</c>, T 100012f0..T 1000ae20;
/// <c>docs/sim/lan-and-transport.md</c> §3.4–§3.9).
/// <para>
/// Implements the exact wire protocol of <c>tincat3.dll</c>: 28-byte <c>0xDABAFBEF</c> frames with TinCat CRC-32,
/// <c>LOGMEON</c>/<c>LOGONACCEPTED</c> handshake with lowest-free user id allocation from 1, <c>CUSTOMDATA</c> module
/// routing to the server, <c>STAYINGALIVE</c> keep-alives, the built-in module 99 (<c>0x5A89</c>) ping echo and
/// dead-connection sweeps. The lobby's and the referee's clients use it; its server side is the tests' lobby and referee.
/// </para>
/// </summary>
public sealed class TinCatPeer : IDisposable
{
    readonly TinCatPeerOptions options;
    readonly ConcurrentQueue<TinCatEvent> inbox = new();
    readonly object sync = new();
    readonly Dictionary<uint, PeerConnection> clients = new();
    readonly List<PeerConnection> pendingLogon = new();
    readonly Stopwatch watch = Stopwatch.StartNew();
    readonly ManualResetEventSlim logonSignal = new(false);
    Timer? maintenanceTimer;

    TcpListener? listener;
    PeerConnection? serverConnection;
    volatile uint localId = TinCatConstants.NoId;
    volatile bool disposed;
    sealed class PeerConnection(TcpClient tcp)
    {
        public readonly TcpClient Tcp = tcp;
        public readonly NetworkStream Stream = tcp.GetStream();
        public readonly object WriteLock = new();
        public uint Id = TinCatConstants.NoId;
        public bool LoggedOn;
        public long ConnectedAtMs;
        public long LastReceivedAtMs;
        public volatile bool Closed;
    }

    TinCatPeer(TcpListener listener, TinCatPeerOptions options)
    {
        this.options = options;
        IsServer = true;
        localId = TinCatConstants.ServerId;
        this.listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        logonSignal.Set();

        new Thread(AcceptLoop) { IsBackground = true, Name = "tincat-accept" }.Start();
        if (options.DeadConnectionMs > 0 || options.LogonTimeoutMs > 0)
        {
            int period = Math.Max(250, Math.Min(
                options.DeadCheckPeriodMs > 0 ? options.DeadCheckPeriodMs : 5000,
                options.LogonTimeoutMs > 0 ? Math.Max(250, options.LogonTimeoutMs / 2) : 5000));
            maintenanceTimer = new Timer(_ => Guarded(ServerMaintenance), null, period, period);
        }
    }

    TinCatPeer(TcpClient tcp, TinCatPeerOptions options)
        : this(options, tcp.Client.RemoteEndPoint is IPEndPoint ep ? ep.Port : 0)
    {
        AttachServerConnection(tcp);
    }

    // a client whose connection to the server comes later (ConnectInBackground)
    TinCatPeer(TinCatPeerOptions options, int port)
    {
        this.options = options;
        IsServer = false;
        localId = TinCatConstants.NoId;
        Port = port;
    }

    /// <summary>
    /// The client's connection to the server stands: <c>LOGMEON</c> goes out, its reader and the keep-alive start. Nothing
    /// when the peer was disposed meanwhile.
    /// </summary>
    void AttachServerConnection(TcpClient tcp)
    {
        tcp.NoDelay = options.NoDelay;
        tcp.SendTimeout = options.SendTimeoutMs;
        var conn = new PeerConnection(tcp)
        {
            Id = TinCatConstants.ServerId,
            ConnectedAtMs = watch.ElapsedMilliseconds,
            LastReceivedAtMs = watch.ElapsedMilliseconds,
        };
        lock (sync)
        {
            if (disposed)
            {
                tcp.Dispose();
                return;
            }
            serverConnection = conn;
        }

        // KRNL_SendLogonRequest T 10004660
        var handshake = TinCatHandshake.ClientRequest(options.LogonName, options.LogonPassword).ToBytes();
        WriteFrame(conn, TinCatConstants.NoId, TinCatConstants.ServerId, TinCatFrameType.LogMeOn, handshake);

        new Thread(() => ReadLoop(conn)) { IsBackground = true, Name = "tincat-client-read" }.Start();
        if (options.KeepAliveMs > 0)
            maintenanceTimer = new Timer(_ => Guarded(SendKeepAlive), null, options.KeepAliveMs, options.KeepAliveMs);
    }

    /// <summary>
    /// Connects to a TinCat server without blocking the caller: the peer comes back at once and connects on a thread of its
    /// own (the TCP connection, retried until <paramref name="timeout"/>, then <c>LOGMEON</c>). The outcome arrives through
    /// <see cref="TryReceive"/>: <see cref="TinCatEventKind.LoggedIn"/> once <c>LOGONACCEPTED</c> arrived, or
    /// <see cref="TinCatEventKind.ConnectionNotEstablished"/> with the reason. Until then nothing can be sent.
    /// </summary>
    public static TinCatPeer ConnectInBackground(string host, int port, TimeSpan timeout, TinCatPeerOptions? options = null)
    {
        var peer = new TinCatPeer(options ?? new TinCatPeerOptions(), port);
        new Thread(() =>
        {
            try
            {
                peer.AttachServerConnection(OpenTcp(host, port, timeout));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (peer.disposed) return;
                peer.inbox.Enqueue(new TinCatEvent(TinCatEventKind.ConnectionNotEstablished, TinCatConstants.ServerId, Reason: e.Message));
                try { peer.logonSignal.Set(); } catch (ObjectDisposedException) { }
            }
        }) { IsBackground = true, Name = "tincat-connect" }.Start();
        return peer;
    }

    /// <summary>
    /// Opens a TinCat server (match host) listening on <paramref name="address"/>:<paramref name="port"/>
    /// (port 0 chooses an ephemeral port; read <see cref="Port"/>).
    /// </summary>
    public static TinCatPeer Listen(IPAddress address, int port, TinCatPeerOptions? options = null)
    {
        var opts = options ?? new TinCatPeerOptions();
        var tcpListener = new TcpListener(address, port);
        tcpListener.Start(backlog: 5);
        return new TinCatPeer(tcpListener, opts);
    }

    /// <summary>
    /// Connects to a TinCat server at <paramref name="host"/>:<paramref name="port"/> and sends <c>LOGMEON</c>.
    /// When <paramref name="waitForLogon"/> is true, blocks until <c>LOGONACCEPTED</c> arrives or
    /// <paramref name="timeout"/> elapses (matching <c>TinCat_CTRL::ConnectToIP</c> T 10009670).
    /// </summary>
    public static TinCatPeer Connect(
        string host,
        int port,
        TimeSpan timeout,
        TinCatPeerOptions? options = null,
        bool waitForLogon = false)
    {
        var opts = options ?? new TinCatPeerOptions();
        var deadline = DateTime.UtcNow + timeout;
        var peer = new TinCatPeer(OpenTcp(host, port, timeout), opts);
        if (waitForLogon)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero || !peer.WaitForLogon(remaining))
            {
                peer.Dispose();
                throw new TimeoutException($"Timed out waiting for TinCat LOGONACCEPTED from {host}:{port}.");
            }
        }
        return peer;
    }

    /// <summary>
    /// The TCP connection to a server, retried every 100 ms until <paramref name="timeout"/> (a host that does not listen
    /// yet); a timeout or the last failure is thrown.
    /// </summary>
    static TcpClient OpenTcp(string host, int port, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        TcpClient? tcp = null;
        while (true)
        {
            tcp = new TcpClient();
            try
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) remaining = TimeSpan.FromMilliseconds(100);
                var task = tcp.ConnectAsync(host, port);
                if (!task.Wait(remaining))
                {
                    tcp.Dispose();
                    throw new TimeoutException($"Timed out connecting to {host}:{port}.");
                }
                break;
            }
            catch (AggregateException ae) when (ae.InnerException is SocketException && DateTime.UtcNow < deadline)
            {
                tcp.Dispose();
                Thread.Sleep(100);
            }
            catch (SocketException) when (DateTime.UtcNow < deadline)
            {
                tcp.Dispose();
                Thread.Sleep(100);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }
        return tcp;
    }

    /// <summary>True for a TinCat server (mode 1 / host); false for a client (mode 2).</summary>
    public bool IsServer { get; }

    /// <summary>Server: listening TCP port. Client: remote server port.</summary>
    public int Port { get; }

    /// <summary>
    /// Local net id: <see cref="TinCatConstants.ServerId"/> on server, assigned id on a logged-on client,
    /// <see cref="TinCatConstants.NoId"/> before logon or after disconnect.
    /// </summary>
    public uint LocalId => localId;

    /// <summary>Whether this client has completed logon (always true on an active server).</summary>
    public bool IsConnected => !disposed && (IsServer || localId != TinCatConstants.NoId);

    /// <summary>
    /// Blocks until the client receives <c>LOGONACCEPTED</c>, the connection fails, or <paramref name="timeout"/> elapses.
    /// </summary>
    public bool WaitForLogon(TimeSpan timeout)
    {
        logonSignal.Wait(timeout);
        return IsConnected;
    }

    /// <summary>
    /// Dequeues the next pending transport event (<c>TinCat_CTRL::Process</c> T 10008420).
    /// </summary>
    public bool TryReceive(out TinCatEvent ev) => inbox.TryDequeue(out ev);

    /// <summary>
    /// Sends an application <c>CUSTOMDATA</c> message (<c>Send_Data</c> T 10009c90, <c>Send_DataToServer</c> T 10007b10).
    /// </summary>
    /// <param name="destination">Target net id, <see cref="TinCatConstants.ServerId"/>, a client's id on the server, or <see cref="TinCatConstants.LocalId"/>.</param>
    /// <param name="moduleId">Application module id (e.g. <see cref="TinCatConstants.ModuleMatch"/> or <see cref="TinCatConstants.ModuleCommLayer"/>).</param>
    /// <param name="messageType">Module message type (e.g. 1000..1003 or NETMSG id).</param>
    /// <param name="body">Message body (must be non-empty, matching <c>Send_Data</c> T 10009c90).</param>
    /// <returns>True if queued/delivered; false if empty, disconnected, or unknown target.</returns>
    public bool SendData(uint destination, ushort moduleId, ushort messageType, ReadOnlySpan<byte> body)
    {
        if (disposed || body.IsEmpty || destination == 0) return false;

        uint sender = IsServer ? TinCatConstants.ServerId : localId;
        if (destination == TinCatConstants.LocalId)
        {
            // T 10003b20 / T 10003cc0: local loopback skips the socket
            DeliverLocalCustomData(sender, destination, moduleId, messageType, body.ToArray());
            return true;
        }

        if (!IsServer && sender == TinCatConstants.NoId) return false;

        var payload = TinCatModulePayload.Wrap(moduleId, messageType, body);
        return SendRawFrame(sender, destination, TinCatFrameType.CustomData, payload);
    }

    /// <summary>
    /// Sends a raw kernel frame (<c>KRNL_SendMessage</c> T 10003cc0).
    /// </summary>
    public bool SendRawFrame(uint from, uint to, TinCatFrameType type, ReadOnlySpan<byte> payload)
    {
        if (disposed) return false;
        if (!IsServer)
        {
            var conn = serverConnection;
            if (conn is null || conn.Closed) return false;
            return WriteFrame(conn, from, to, type, payload);
        }

        PeerConnection? target;
        lock (sync) clients.TryGetValue(to, out target);
        if (target is null) return false;
        return WriteFrame(target, from, to, type, payload);
    }

    // ---- Background loops ----

    void AcceptLoop()
    {
        while (!disposed)
        {
            TcpClient tcp;
            try
            {
                var l = listener;
                if (l is null) return;
                tcp = l.AcceptTcpClient();
            }
            catch (SocketException) when (!disposed)
            {
                // one failed accept (a connection reset before it was taken) does not end the listening
                continue;
            }
            catch
            {
                // the listener was stopped (Dispose)
                return;
            }

            try
            {
                tcp.NoDelay = options.NoDelay;
                tcp.SendTimeout = options.SendTimeoutMs;
                lock (sync)
                {
                    // NETDRV_CheckAcceptConnections / KRNL_InitUser: reject at once when user limit is reached; the remake
                    // also bounds the connections that have not logged on yet
                    if (disposed || clients.Count + pendingLogon.Count >= options.MaxUsers
                        || pendingLogon.Count >= options.MaxPendingLogons)
                    {
                        try { tcp.Close(); } catch { }
                        continue;
                    }
                }

                var conn = new PeerConnection(tcp)
                {
                    ConnectedAtMs = watch.ElapsedMilliseconds,
                    LastReceivedAtMs = watch.ElapsedMilliseconds,
                };
                lock (sync) pendingLogon.Add(conn);
                new Thread(() => ReadLoop(conn)) { IsBackground = true, Name = "tincat-server-read" }.Start();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException or IOException)
            {
                // the connection went before it was set up
                try { tcp.Close(); } catch { }
            }
        }
    }

    void ReadLoop(PeerConnection conn)
    {
        try
        {
            while (!disposed && !conn.Closed)
            {
                // before its LOGMEON a connection may send the handshake's size at most (the server's hardening)
                int cap = IsServer && !conn.LoggedOn ? TinCatConstants.HandshakePayloadSize : options.MaxPayloadSize;
                var frame = TinCatFrame.ReadFromStream(conn.Stream, cap);
                if (frame is null) break;
                conn.LastReceivedAtMs = watch.ElapsedMilliseconds;
                HandleFrame(conn, frame.Value);
            }
            CloseConnection(conn, TinCatEventKind.ConnectionClosed, "connection closed");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // whatever a peer's bytes make the reader or a handler throw ends that connection, not the process
            CloseConnection(conn, TinCatEventKind.ConnectionClosed, ex.Message);
        }
    }

    /// <summary>
    /// A timer's work: an exception on a timer thread would end the process, so it is swallowed (the next period tries
    /// again).
    /// </summary>
    static void Guarded(Action work)
    {
        try { work(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    void HandleFrame(PeerConnection conn, TinCatFrame frame)
    {
        switch (frame.Header.Type)
        {
            case TinCatFrameType.LogMeOn:
                if (IsServer) HandleLogMeOn(conn, frame.Payload);
                break;

            case TinCatFrameType.LogonAccepted:
                if (!IsServer) HandleLogonAccepted(conn, frame.Payload);
                break;

            case TinCatFrameType.LogMeOff:
                if (IsServer && conn.LoggedOn)
                {
                    // KRNL_LogClientOff T 10005bd0
                    WriteFrame(conn, TinCatConstants.ServerId, conn.Id, TinCatFrameType.LogoffAccepted, ReadOnlySpan<byte>.Empty);
                    CloseConnection(conn, TinCatEventKind.LoggedOut, "logged out");
                }
                break;

            case TinCatFrameType.LogoffAccepted:
                if (!IsServer)
                    CloseConnection(conn, TinCatEventKind.ConnectionClosed, "logoff accepted");
                break;

            case TinCatFrameType.StayingAlive:
            case TinCatFrameType.TimeSync:
            case TinCatFrameType.File:
            case TinCatFrameType.GroupData:
                // LastReceivedAtMs already refreshed in ReadLoop; no application delivery.
                break;

            case TinCatFrameType.CustomData:
                if (!IsServer || conn.LoggedOn)
                    HandleCustomData(conn, frame);
                break;
        }
    }

    void HandleLogMeOn(PeerConnection conn, byte[] payload)
    {
        if (conn.LoggedOn) return;
        TinCatHandshake req;
        try { req = TinCatHandshake.Parse(payload); }
        catch (InvalidDataException) { CloseConnection(conn, TinCatEventKind.ConnectionClosed, "malformed LOGMEON"); return; }

        uint assignedId;
        lock (sync)
        {
            if (disposed || clients.Count >= options.MaxUsers)
            {
                pendingLogon.Remove(conn);
                CloseConnection(conn, TinCatEventKind.ConnectionClosed, "session full");
                return;
            }
            assignedId = AllocateUserIdLocked();
            if (assignedId == 0)
            {
                pendingLogon.Remove(conn);
                CloseConnection(conn, TinCatEventKind.ConnectionClosed, "no free user id");
                return;
            }
            pendingLogon.Remove(conn);
            conn.Id = assignedId;
            conn.LoggedOn = true;
            clients[assignedId] = conn;
        }

        // KRNL_LogClientOn T 10005a60: reply LOGONACCEPTED, then fire cb_LoggedIn locally
        var reply = TinCatHandshake.ServerAccept(assignedId, req.Name, req.Flags).ToBytes();
        WriteFrame(conn, TinCatConstants.ServerId, assignedId, TinCatFrameType.LogonAccepted, reply);
        inbox.Enqueue(new TinCatEvent(TinCatEventKind.LoggedIn, assignedId, TinCatConstants.ServerId));
    }

    void HandleLogonAccepted(PeerConnection conn, byte[] payload)
    {
        if (conn.LoggedOn) return;
        TinCatHandshake reply;
        try { reply = TinCatHandshake.Parse(payload); }
        catch (InvalidDataException) { CloseConnection(conn, TinCatEventKind.ConnectionNotEstablished, "malformed LOGONACCEPTED"); return; }

        conn.LoggedOn = true;
        localId = reply.UserId;
        logonSignal.Set();
        inbox.Enqueue(new TinCatEvent(TinCatEventKind.LoggedIn, reply.UserId, TinCatConstants.ServerId));
    }

    void HandleCustomData(PeerConnection conn, TinCatFrame frame)
    {
        // the server takes its sender from the connection, not from the frame (hardening, lan-and-transport.md §9 item 5),
        // and passes nothing on between its clients, as KRNL_RouteCustomData T 10005140 does
        uint from = IsServer ? conn.Id : frame.Header.From;
        uint to = frame.Header.To;
        if (IsServer && to != TinCatConstants.ServerId && to != TinCatConstants.LocalId) return;
        if (TinCatModulePayload.TryUnwrap(frame.Payload, out ushort moduleId, out ushort msgType, out var body))
            DeliverLocalCustomData(from, to, moduleId, msgType, body.ToArray());
    }

    void DeliverLocalCustomData(uint from, uint to, ushort moduleId, ushort msgType, byte[] body)
    {
        // TinCat_CTRL::Received_Data T 1000aa80: handle module 99 ping inside the transport
        if (moduleId == TinCatConstants.ModulePing && msgType == TinCatConstants.PingMessageType)
        {
            HandlePing(from, body);
            return;
        }
        inbox.Enqueue(new TinCatEvent(TinCatEventKind.DataReceived, from, to, moduleId, msgType, body));
    }

    void HandlePing(uint from, ReadOnlySpan<byte> body)
    {
        if (!TinCatPing.TryParse(body, out var ping) || ping.Phase != 0) return;
        // Request -> rewrite phase=1, peerId=ownId, echo tick back to requester (T 10009070)
        uint ownId = IsServer ? TinCatConstants.ServerId : localId;
        if (!IsServer && ownId == TinCatConstants.NoId) return;
        SendRawFrame(ownId, from, TinCatFrameType.CustomData, TinCatPing.Answer(ownId, ping.Tick).ToModulePayload());
    }

    void SendKeepAlive()
    {
        if (disposed || IsServer) return;
        uint id = localId;
        var conn = serverConnection;
        if (id == TinCatConstants.NoId || conn is null || conn.Closed) return;
        // KRNL_SendAliveMessage T 100041b0: type 0xB, 2 bytes
        WriteFrame(conn, id, TinCatConstants.ServerId, TinCatFrameType.StayingAlive, new byte[2]);
    }

    void ServerMaintenance()
    {
        if (disposed || !IsServer) return;
        long nowMs = watch.ElapsedMilliseconds;

        List<PeerConnection>? expiredPending = null;
        List<PeerConnection>? deadClients = null;

        lock (sync)
        {
            if (options.LogonTimeoutMs > 0)
            {
                foreach (var p in pendingLogon)
                {
                    if (nowMs - p.ConnectedAtMs > options.LogonTimeoutMs)
                        (expiredPending ??= new()).Add(p);
                }
            }
            if (options.DeadConnectionMs > 0)
            {
                foreach (var c in clients.Values)
                {
                    if (nowMs - c.LastReceivedAtMs > options.DeadConnectionMs)
                        (deadClients ??= new()).Add(c);
                }
            }
        }

        if (expiredPending is not null)
        {
            foreach (var p in expiredPending)
                CloseConnection(p, TinCatEventKind.ConnectionClosed, "logon timeout");
        }
        if (deadClients is not null)
        {
            foreach (var c in deadClients)
            {
                // KRNL_ConnectionLost T 10004f00: fire ConnectionLost, then remove (ConnectionClosed)
                if (!c.Closed)
                    inbox.Enqueue(new TinCatEvent(TinCatEventKind.ConnectionLost, c.Id, TinCatConstants.ServerId, Reason: "dead connection timeout"));
                CloseConnection(c, TinCatEventKind.ConnectionClosed, "dead connection timeout");
            }
        }
    }

    uint AllocateUserIdLocked()
    {
        // SlotTable_Alloc T 10035880: lowest free id from 1
        for (uint id = 1; id <= (uint)options.MaxUsers + 16; id++)
        {
            if (id >= 0xEFFFFF00u) break;
            if (!clients.ContainsKey(id)) return id;
        }
        return 0;
    }

    bool WriteFrame(PeerConnection conn, uint from, uint to, TinCatFrameType type, ReadOnlySpan<byte> payload)
    {
        if (conn.Closed || disposed) return false;
        try
        {
            lock (conn.WriteLock)
            {
                if (conn.Closed) return false;
                TinCatFrame.WriteToStream(conn.Stream, from, to, type, payload);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
        {
            CloseConnection(conn, TinCatEventKind.ConnectionClosed, ex.Message);
            return false;
        }
    }

    void CloseConnection(PeerConnection conn, TinCatEventKind kind, string reason)
    {
        bool wasLoggedOn;
        uint id;
        lock (sync)
        {
            if (conn.Closed) return;
            conn.Closed = true;
            wasLoggedOn = conn.LoggedOn;
            id = conn.Id;
            if (IsServer)
            {
                pendingLogon.Remove(conn);
                if (wasLoggedOn) clients.Remove(id);
            }
            else
            {
                id = localId != TinCatConstants.NoId ? localId : TinCatConstants.ServerId;
                localId = TinCatConstants.NoId;
            }
        }

        try { conn.Tcp.Client.Shutdown(SocketShutdown.Both); } catch { }
        try { conn.Tcp.Close(); } catch { }
        if (!IsServer) logonSignal.Set();

        if (disposed) return;

        // KRNL_RemoveUser T 10005d30:
        // - server: unauthenticated connection removed without event; logged-on fires event
        // - client: unauthenticated fires ConnectionNotEstablished; logged-on fires ConnectionClosed
        if (IsServer)
        {
            if (wasLoggedOn)
                inbox.Enqueue(new TinCatEvent(kind, id, TinCatConstants.ServerId, Reason: reason));
        }
        else
        {
            var clientKind = wasLoggedOn ? kind : TinCatEventKind.ConnectionNotEstablished;
            inbox.Enqueue(new TinCatEvent(clientKind, id, TinCatConstants.ServerId, Reason: reason));
        }
    }

    /// <summary>
    /// Shuts down the listener, timers and all connections (<c>TinCatNetwork::ShutDown</c> S 0041cc20).
    /// </summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        maintenanceTimer?.Dispose();
        try { listener?.Stop(); } catch { }
        listener = null;

        PeerConnection[] all;
        lock (sync)
        {
            all = clients.Values.Concat(pendingLogon).ToArray();
            clients.Clear();
            pendingLogon.Clear();
            // read under the lock: a background connect attaches under it and sees the disposal
            if (serverConnection is { } sc) all = all.Append(sc).ToArray();
        }

        foreach (var c in all)
        {
            c.Closed = true;
            try { c.Tcp.Client.Shutdown(SocketShutdown.Both); } catch { }
            try { c.Tcp.Close(); } catch { }
        }
        localId = TinCatConstants.NoId;
        logonSignal.Set();
        logonSignal.Dispose();
    }
}
