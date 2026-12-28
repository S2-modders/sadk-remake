using Core.MainMenu;
using Xunit;

namespace Sadk.Tests.MainMenu;

/// <summary>
/// The version the main menu names a release by (<see cref="MainMenuRules.ReleaseVersion"/>; docs/development.md "Patches").
/// </summary>
public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.4.1-06e26c93", "0.4.1")]
    [InlineData("v0.4.1-patch1-28dbe5e7", "0.4.1 Patch 1")]
    [InlineData("v0.4.1-patch12-28dbe5e7", "0.4.1 Patch 12")]
    [InlineData("v0.4.1-patch-28dbe5e7", "0.4.1")]
    [InlineData("nightly", "0.4.1")]
    public void APatchIsNamedByItsTag(string tag, string expected) =>
        Assert.Equal(expected, MainMenuRules.ReleaseVersion("0.4.1", tag));
}
