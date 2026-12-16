using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pressio.Models.Sync;

namespace Pressio.Services;

/// <summary>Serializa/desserializa o snapshot de sincronia (`pressio-sync.json`).</summary>
public sealed class SyncStore
{
    public string Serialize(SyncSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, SyncJsonContext.Default.SyncSnapshot);

    public SyncSnapshot Deserialize(string json) =>
        JsonSerializer.Deserialize(json, SyncJsonContext.Default.SyncSnapshot) ?? new SyncSnapshot();

    public void WriteToFile(string path, SyncSnapshot snapshot)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, Serialize(snapshot));
    }

    public SyncSnapshot? ReadFromFile(string path) =>
        File.Exists(path) ? Deserialize(File.ReadAllText(path)) : null;
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(SyncSnapshot))]
internal partial class SyncJsonContext : JsonSerializerContext;
