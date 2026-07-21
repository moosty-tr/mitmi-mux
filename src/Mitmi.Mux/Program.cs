using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mitmi.Mux.Configuration;
using Mitmi.Mux.Runtime;

namespace Mitmi.Mux;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!CommandLineOptions.TryParse(args, out CommandLineOptions? commandLine, out string? error))
        {
            Console.Error.WriteLine(error);
            return 2;
        }

        if (commandLine!.HelpRequested)
        {
            Console.WriteLine(CommandLineOptions.Usage);
            return 0;
        }

        MuxOptions options;
        try
        {
            options = await ConfigLoader.LoadAsync(
                commandLine.ConfigPath,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine(
                $"Unable to load configuration '{commandLine!.ConfigPath}': {exception.Message}");
            return 2;
        }

        IReadOnlyList<string> validationErrors = ConfigValidator.Validate(options);
        if (validationErrors.Count > 0)
        {
            Console.Error.WriteLine($"Configuration '{commandLine!.ConfigPath}' is invalid:");
            foreach (string validationError in validationErrors)
            {
                Console.Error.WriteLine($"- {validationError}");
            }

            return 2;
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(
            new HostApplicationBuilderSettings
            {
                Args = []
            });
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(console =>
        {
            console.SingleLine = true;
            console.TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff zzz ";
        });
        builder.Services.AddSingleton(options);
        builder.Services.AddHostedService<MuxHostedService>();
        builder.Services.Configure<HostOptions>(host =>
        {
            host.ShutdownTimeout = TimeSpan.FromSeconds(10);
        });

        try
        {
            await builder.Build().RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"mitmi-mux failed: {exception.Message}");
            return 1;
        }
    }
}

