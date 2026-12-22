using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Pixelwright.Core.Settings;

static class AtomicJson
{
    const int Attempts = 10, RetryMs = 25;

    public static void Write<T>(string path, T value, JsonTypeInfo<T> type)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, type);
            stream.Flush(flushToDisk: true);
        }
        for (var attempt = 1; ; attempt++)
        {
            try { File.Move(temp, path, overwrite: true); return; }
            // Another program, for example a virus scanner, is reading the old file.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Attempts) { Thread.Sleep(RetryMs); }
        }
    }

    /// <summary>Null if missing or unreadable; unreadable files are kept next to the original.</summary>
    public static T? Read<T>(string path, JsonTypeInfo<T> type) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            if (JsonSerializer.Deserialize(File.ReadAllBytes(path), type) is { } value) return value;
        }
        catch (JsonException) { }
        File.Copy(path, path + ".broken", overwrite: true);
        return null;
    }
}

public sealed class SettingsStore(string path)
{
    public AppSettings Load()
    {
        var firstStart = !File.Exists(path);
        // A damaged file must not leave the display unprotected behind an unfinished setup.
        return (AtomicJson.Read(path, CoreJson.Default.AppSettings) ?? new() { SetupDone = !firstStart }).Normalize();
    }

    public void Save(AppSettings settings) => AtomicJson.Write(path, settings, CoreJson.Default.AppSettings);
}

public sealed class StatisticsStore(string path)
{
    public Statistics Load() => (AtomicJson.Read(path, CoreJson.Default.Statistics) ?? new()).Normalize();
    public void Save(Statistics statistics) => AtomicJson.Write(path, statistics, CoreJson.Default.Statistics);
}
