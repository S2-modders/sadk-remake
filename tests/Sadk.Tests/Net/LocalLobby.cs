using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Sadk.Net.Lobby;

namespace Sadk.Tests.Net;

/// <summary>
/// The Python lobby of a sadk-resurrected checkout as a server of the test's own (<c>tools/local-lobby.py</c>): a copy in a folder of
/// the test's, on 127.0.0.1 and free ports, with accounts of the test's. <see cref="Available"/> is false without python3, the two
/// packages of the lobby's login or the checkout (<c>SADK_LOBBY</c>, else sadk-resurrected beside this repository).
/// </summary>
sealed class LocalLobby : IDisposable
{
    static readonly Lazy<bool> Found = new(() => Run("--find", out _) == 0);

    public static bool Available => Found.Value;

    static string Script
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Sadk.sln"))) dir = dir.Parent;
            return Path.Combine(dir?.FullName ?? "", "tools", "local-lobby.py");
        }
    }

    readonly string data = Directory.CreateTempSubdirectory("sadk-lobby").FullName;
    readonly Process server;
    readonly List<string> said = new();

    public int Port { get; }

    /// <param name="accounts">accounts that own a character of the same name</param>
    public LocalLobby(params string[] accounts)
    {
        Port = FreePorts();
        var start = Start($"--data \"{data}\" --ports {Port} --minutes 0 " + string.Join(' ', accounts.Select(a => $"--character {a}")));
        server = Process.Start(start)!;
        var ready = new ManualResetEventSlim();
        server.OutputDataReceived += (_, e) => Heard(e.Data);
        server.ErrorDataReceived += (_, e) => Heard(e.Data);
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        // a server that ended will not get ready
        while (!ready.Wait(100) && !server.HasExited && DateTime.UtcNow < deadline) { }
        if (!ready.IsSet)
        {
            Dispose();
            Assert.Fail($"the lobby did not start: {Log}");
        }

        void Heard(string? line)
        {
            if (line is null) return;
            lock (said) said.Add(line);
            if (line == "ready") ready.Set();
        }
    }

    /// <summary>What the server wrote, for a failure's message.</summary>
    public string Log { get { lock (said) return string.Join('\n', said.TakeLast(60)); } }

    /// <summary>
    /// The store on disk: an account's first character.
    /// </summary>
    public (uint Id, int Exp, int Gold, int Items) Stored(string account)
    {
        Assert.Equal(0, Run($"--data \"{data}\" --dump", out string json));
        using var doc = JsonDocument.Parse(json.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1]);
        var c = doc.RootElement.GetProperty(account);
        return (c.GetProperty("id").GetUInt32(), c.GetProperty("exp").GetInt32(), c.GetProperty("gold").GetInt32(), c.GetProperty("items").GetArrayLength());
    }

    /// <summary>
    /// A client logged in with an account, its characters known.
    /// </summary>
    public TinCatLobbyClient Login(string account, bool withCharacter = true)
    {
        var client = new TinCatLobbyClient();
        client.ConnectAndLogin("127.0.0.1", Port, account, "secret");
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !(client.State == LobbyClientState.LoggedIn && client.RefereeServerId != 0 && (!withCharacter || client.Characters.Count > 0)))
        {
            client.Pump();
            Thread.Sleep(5);
        }
        Assert.True(client.State == LobbyClientState.LoggedIn, $"{account} did not log in: {client.LastError}\n{Log}");
        return client;
    }

    public void Dispose()
    {
        try
        {
            // the end of its input ends it
            if (!server.HasExited) server.StandardInput.Close();
            if (!server.WaitForExit(5_000)) server.Kill();
        }
        catch (InvalidOperationException) { }
        server.Dispose();
        try { Directory.Delete(data, true); }
        catch (IOException) { }
    }

    /// <summary>
    /// Runs the script to its end: its exit code (-1 without python3) and what it wrote, its errors with <paramref name="errors"/>.
    /// <paramref name="python"/>: options of the interpreter; <paramref name="input"/>: its input stays open (a server ends with it).
    /// </summary>
    public static int Run(string arguments, out string output, string python = "", bool errors = false, bool input = false)
    {
        output = "";
        try
        {
            using var p = Process.Start(Start(arguments, python))!;
            if (!input) p.StandardInput.Close();
            var said = p.StandardError.ReadToEndAsync();
            output = p.StandardOutput.ReadToEnd();
            if (errors) output += said.Result;
            return p.WaitForExit(20_000) ? p.ExitCode : -1;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; }
    }

    static ProcessStartInfo Start(string arguments, string python = "") => new("python3", $"{python} \"{Script}\" {arguments}")
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
    };

    // seven free ports in a row: the server's listeners, TCP and the rendezvous' UDP
    static int FreePorts()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            int first = 20_000 + Random.Shared.Next(20_000);
            var held = new List<Socket>();
            try
            {
                for (int i = 0; i < 7; i++)
                    foreach (var (type, protocol) in new[] { (SocketType.Stream, ProtocolType.Tcp), (SocketType.Dgram, ProtocolType.Udp) })
                    {
                        var s = new Socket(AddressFamily.InterNetwork, type, protocol);
                        held.Add(s);
                        s.Bind(new IPEndPoint(IPAddress.Loopback, first + i));
                    }
                return first;
            }
            catch (SocketException) { }
            finally { foreach (var s in held) s.Dispose(); }
        }
        throw new InvalidOperationException("no free ports");
    }
}
