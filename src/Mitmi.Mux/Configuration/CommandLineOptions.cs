namespace Mitmi.Mux.Configuration;

internal sealed record CommandLineOptions(string ConfigPath, bool HelpRequested)
{
    public const string Usage = """
        Usage:
          mitmi-mux [--config <path>]
          mitmi-mux --help

        Options:
          --config <path>  Configuration file. Default: mitmi-mux.json in the current directory.
          --help           Show this help text.
        """;

    public static bool TryParse(string[] args, out CommandLineOptions? options, out string? error)
    {
        options = null;
        error = null;

        if (args.Length == 0)
        {
            options = new CommandLineOptions(Path.GetFullPath("mitmi-mux.json"), HelpRequested: false);
            return true;
        }

        if (args.Length == 1
            && (string.Equals(args[0], "--help", StringComparison.Ordinal)
                || string.Equals(args[0], "-h", StringComparison.Ordinal)))
        {
            options = new CommandLineOptions(Path.GetFullPath("mitmi-mux.json"), HelpRequested: true);
            return true;
        }

        if (args.Length == 2 && string.Equals(args[0], "--config", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(args[1]))
            {
                error = "The --config path must not be empty.";
                return false;
            }

            options = new CommandLineOptions(Path.GetFullPath(args[1]), HelpRequested: false);
            return true;
        }

        error = CommandLineOptions.Usage;
        return false;
    }
}

