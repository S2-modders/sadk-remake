using System.Reflection;
using Sadk.Engine.Mods;
using Xunit;

namespace Sadk.Tests.Mods;

/// <summary>
/// The engine finds Harmony's libraries beside itself, and only those (docs/remake/mods.md §7.1): an exported game's list of assemblies
/// leaves them out.
/// </summary>
public sealed class HarmonyLibrariesTests
{
    static readonly string Folder = Path.GetDirectoryName(typeof(ModSet).Assembly.Location)!;

    [Theory]
    [InlineData("0Harmony"), InlineData("MonoMod.Utils"), InlineData("MonoMod.RuntimeDetour"), InlineData("MonoMod.Core"), InlineData("Mono.Cecil")]
    public void ALibraryOfHarmonysIsFoundBesideTheEngine(string name) =>
        Assert.Equal(Path.Combine(Folder, name + ".dll"), HarmonyLibraries.Library(Folder, new AssemblyName(name)));

    [Theory]
    [InlineData("Sadk.Engine"), InlineData("System.Runtime"), InlineData("MonoMod.NoSuchLibrary"), InlineData("SomeModsLibrary")]
    public void AnythingElseIsNot(string name) => Assert.Null(HarmonyLibraries.Library(Folder, new AssemblyName(name)));
}
