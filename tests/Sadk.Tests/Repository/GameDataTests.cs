using Xunit;

namespace Sadk.Tests.Repository;

/// <summary>
/// The integration tests pass without checking anything when they find no conversion (<see cref="TestPaths"/>): a run on a
/// machine without one would end green with the usual number of passed tests. This test is the one that does not.
/// </summary>
public class GameDataTests
{
    [Fact]
    public void TheIntegrationTestsHaveAConversionToRunOver()
    {
        if (Environment.GetEnvironmentVariable(TestPaths.NoGameDataVariable) == "1") return;
        Assert.True(TestPaths.Conversion(withMaps: true) is not null,
            $"No conversion with maps under {TestPaths.Converted}: the match, save, map editor and layout tests of this run check nothing. " +
            $"Set SADK_CONVERTED (and SADK_INSTALL) to the folders, or {TestPaths.NoGameDataVariable}=1 for a run that is meant to have no game data.");
    }
}
