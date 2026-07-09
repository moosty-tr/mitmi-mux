namespace Mitmi.Mux.Configuration;

internal sealed record CommandLineOptions(string ConfigPath)
{
    public static bool TryParse(string[] args, out CommandLineOptions? options, out string? error)
    {
        options = null;
        error = null;

        if (args.Length == 0)
        {
            options = new CommandLineOptions(Path.GetFullPath("mitmi-mux.json"));
            return true;
        }

        if (args.Length == 2 && string.Equals(args[0], "--config", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(args[1]))
            {
                error = "The --config path must not be empty.";
                return false;
            }

            options = new CommandLineOptions(Path.GetFullPath(args[1]));
            return true;
        }

        error = "Usage: mitmi-mux [--config <path>]";
        return false;
    }
}

