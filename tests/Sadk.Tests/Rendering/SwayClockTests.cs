using System.Globalization;
using System.Text.RegularExpressions;
using Sadk.Presentation.Rendering;
using Xunit;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The shaders' clocks wrap where nothing jumps (docs/remake/renderer.md, the globals' table): what sways by a sine of the time reads
/// <c>sadk_sway_time</c>, whose wrap closes the sines.
/// </summary>
public sealed class SwayClockTests
{
    /// <summary>
    /// The rates of the original's sways in radians a second: trees and flags on soldiers, the willow's branches, flags, lilies, ducks, swamp,
    /// lava, the ground under water, ice floes.
    /// </summary>
    [Theory]
    [InlineData(1), InlineData(2.6), InlineData(4), InlineData(2), InlineData(0.2), InlineData(1.5), InlineData(2.25), InlineData(1.3), InlineData(1.2)]
    public void ASwayClosesAtTheWrap(double rate)
    {
        double turns = rate * PresentationClock.SwayWrap / Math.Tau;
        Assert.InRange(Math.Abs(turns - Math.Round(turns)), 0, 0.001);
        Assert.Equal(0f, PresentationClock.SwaySeconds(PresentationClock.SwayWrap));
        Assert.Equal(7f, PresentationClock.SwaySeconds(3 * PresentationClock.SwayWrap + 7));
    }

    /// <summary>
    /// No shader of the base game takes a sine of the hourly clock at a rate that does not close there. A rate given with a turn or a half
    /// turn (<c>PI</c>, <c>6.28…</c>) is counted in turns an hour.
    /// </summary>
    [Fact]
    public void NoShaderSwaysByTheHourlyClock()
    {
        var folder = Path.Combine(TestPaths.Repository, "src/Base/core.game/assets/shaders");
        var sine = new Regex(@"(sin|cos)\((?<arg>[^;]*\bsadk_time\b[^;]*);");
        var turn = new Regex(@"sadk_time \* (PI \* (?<half>[0-9.]+)|6\.28\d* \* (?<full>[0-9.]+))");
        var jumping = new List<string>();
        int seen = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.gdshader*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            foreach (Match m in sine.Matches(File.ReadAllText(file)))
            {
                seen++;
                var t = turn.Match(m.Value);
                double turns = t.Groups["half"].Success ? 1800 * double.Parse(t.Groups["half"].Value, CultureInfo.InvariantCulture)
                    : t.Groups["full"].Success ? 3600 * double.Parse(t.Groups["full"].Value, CultureInfo.InvariantCulture) : 0.5;
                if (Math.Abs(turns - Math.Round(turns)) > 0.001) jumping.Add($"{Path.GetFileName(file)}: {m.Value}");
            }
        Assert.True(seen >= 2, "the buoys and the border posts bob by the hourly clock");
        Assert.True(jumping.Count == 0, string.Join('\n', jumping));
    }
}
