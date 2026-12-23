using WindowsPCOptimizer.Core.Infrastructure;

namespace WindowsPCOptimizer.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void Parse_NoArguments_DefaultsToBrowserOnLocalhost5099()
    {
        var options = LaunchOptions.Parse(Array.Empty<string>());
        Assert.Equal(LaunchMode.Browser, options.Mode);
        Assert.True(options.IsBrowser);
        Assert.Equal(5099, options.Port);
        Assert.False(options.NoOpen);
        Assert.False(options.Elevated);
    }

    [Fact]
    public void Parse_DesktopHeadlessAndPortSwitches()
    {
        var desktop = LaunchOptions.Parse(new[] { "--desktop", "--port", "6123" });
        Assert.True(desktop.IsDesktop);
        Assert.Equal(6123, desktop.Port);

        var headless = LaunchOptions.Parse(new[] { "--headless", "--port", "5100" });
        Assert.True(headless.IsHeadless);
        Assert.Equal(5100, headless.Port);

        // --desktop wins over the default, but --headless wins over everything (used by automated tests).
        var both = LaunchOptions.Parse(new[] { "--desktop", "--headless" });
        Assert.True(both.IsHeadless);
    }

    [Fact]
    public void Parse_InvalidPortFallsBackToDefault()
    {
        Assert.Equal(5099, LaunchOptions.Parse(new[] { "--port" }).Port);
        Assert.Equal(5099, LaunchOptions.Parse(new[] { "--port", "abc" }).Port);
        Assert.Equal(5099, LaunchOptions.Parse(new[] { "--port", "70000" }).Port);
        Assert.Equal(5099, LaunchOptions.Parse(new[] { "--port", "0" }).Port);
    }

    [Fact]
    public void Parse_FlagsAreCaseInsensitive()
    {
        var options = LaunchOptions.Parse(new[] { "--NO-OPEN", "--Elevated", "--PORT", "5200" });
        Assert.True(options.IsBrowser);
        Assert.True(options.NoOpen);
        Assert.True(options.Elevated);
        Assert.Equal(5200, options.Port);
    }

    [Fact]
    public void BuildElevatedArguments_KeepsBrowserModePortAndSkipsSecondTab()
    {
        var args = LaunchOptions.BuildElevatedArguments(new[] { "WindowsPCOptimizer.exe", "--port", "6123" });
        Assert.Equal("--elevated --port 6123 --no-open", args);
    }

    [Fact]
    public void BuildElevatedArguments_KeepsDesktopMode()
    {
        var args = LaunchOptions.BuildElevatedArguments(new[] { "WindowsPCOptimizer.exe", "--desktop" });
        Assert.Equal("--elevated --desktop", args);
    }

    [Fact]
    public void Defaults_MatchDocumentedConstants()
    {
        Assert.Equal(5099, LaunchOptions.DefaultPort);
        Assert.Equal(20, LaunchOptions.BrowserPortSearchRange);
    }
}
