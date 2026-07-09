using System.Text.Json;
using Mitmi.Mux.Configuration;

namespace Mitmi.Mux.Tests;

public sealed class ConfigLoaderTests
{
    [Fact]
    public async Task LoadAsync_rejects_unknown_properties()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(
            path,
            """
            {
              "routes": [],
              "routez": []
            }
            """);

        try
        {
            await Assert.ThrowsAsync<JsonException>(
                () => ConfigLoader.LoadAsync(path, CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

