using Mitmi.Mux.Configuration;

namespace Mitmi.Mux.Tests;

public sealed class CommandLineOptionsTests
{
    [Fact]
    public void TryParse_accepts_help()
    {
        bool parsed = CommandLineOptions.TryParse(
            ["--help"],
            out CommandLineOptions? options,
            out string? error);

        Assert.True(parsed);
        Assert.True(options!.HelpRequested);
        Assert.Null(error);
    }

    [Fact]
    public void TryParse_accepts_default_config_path()
    {
        bool parsed = CommandLineOptions.TryParse(
            [],
            out CommandLineOptions? options,
            out string? error);

        Assert.True(parsed);
        Assert.False(options!.HelpRequested);
        Assert.EndsWith("mitmi-mux.json", options.ConfigPath, StringComparison.Ordinal);
        Assert.Null(error);
    }

    [Fact]
    public void TryParse_rejects_unknown_arguments_with_usage()
    {
        bool parsed = CommandLineOptions.TryParse(
            ["--unknown"],
            out CommandLineOptions? options,
            out string? error);

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
    }
}
