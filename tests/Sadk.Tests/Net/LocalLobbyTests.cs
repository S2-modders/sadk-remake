namespace Sadk.Tests.Net;

/// <summary>
/// <c>tools/local-lobby.py</c> itself, over a made-up checkout: what <see cref="LocalLobby.Available"/> asks it, and when it says it is
/// ready.
/// </summary>
public sealed class LocalLobbyTests : IDisposable
{
    readonly string checkout = Directory.CreateTempSubdirectory("sadk-lobby-checkout").FullName;

    // a lobby package of these modules
    void Package(params (string Module, string Text)[] modules)
    {
        var package = Directory.CreateDirectory(Path.Combine(checkout, "sadk_lobby")).FullName;
        foreach (var (module, text) in modules) File.WriteAllText(Path.Combine(package, module + ".py"), text);
    }

    public void Dispose() => Directory.Delete(checkout, true);

    /// <summary>
    /// A checkout alone is not enough: without the packages of the lobby's login its server ends at its start, so the tests over it would
    /// fail instead of being skipped. The rendezvous, which has no login, runs without them.
    /// </summary>
    [Fact]
    public void ALobbyWithoutThePackagesOfItsLoginIsNotFound()
    {
        Package(("server", ""));
        // -S: a python without any installed package
        int code = LocalLobby.Run($"--find --lobby \"{checkout}\"", out string said, python: "-S", errors: true);
        if (code == -1) return;
        Assert.Equal(3, code);
        Assert.Contains("cryptography and twofish", said);
        Assert.DoesNotContain(checkout, said);
        Assert.Equal(0, LocalLobby.Run($"--find --rendezvous 7=127.0.0.1 --lobby \"{checkout}\"", out said, python: "-S"));
        Assert.Equal(checkout, said.Trim());
    }

    [Fact]
    public void AServerThatEndsAtItsStartIsNotReady()
    {
        if (!LocalLobby.Available) return;
        Package(("__init__", ""), ("config", "LOBBY_PORT = 0"), ("log", "def set_log_path(path): pass"), ("store", "def all_players(): return []"),
            ("economy", ""), ("rewards", ""), ("server", "import sys\ndef main(argv):\n    print('no start')\n    sys.exit(2)"));
        Assert.Equal(2, LocalLobby.Run($"--data \"{Path.Combine(checkout, "data")}\" --lobby \"{checkout}\"", out string said, errors: true, input: true));
        Assert.Equal("no start", said.Trim());
    }
}
