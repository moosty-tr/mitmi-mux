using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mitmi.Mux.Configuration;

internal static class ConfigLoader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<MuxOptions> LoadAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        MuxOptions? options = await JsonSerializer.DeserializeAsync<MuxOptions>(
            stream,
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);

        return options ?? throw new InvalidDataException("The configuration file is empty.");
    }
}

