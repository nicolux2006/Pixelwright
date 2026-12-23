using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pixelwright.Core.Updates;

/// <summary>The parts of GitHub's answer that matter.</summary>
public sealed record GitHubRelease
{
    [JsonPropertyName("tag_name")] public string? Tag { get; set; }
    public bool Draft { get; set; }
    public bool Prerelease { get; set; }
    public List<GitHubAsset>? Assets { get; set; }

    /// <summary>Only "v1.2.3"; everything else, also "v1.2.3-beta", is no release for users.</summary>
    [JsonIgnore]
    public Version? Version => Draft || Prerelease || Tag is not ['v', .. var number] ? null : Versions.Parse(number);

    public Uri? UrlOf(string file) => Assets?.Find(a => a.Name == file)?.Url is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
}

public sealed record GitHubAsset
{
    public string? Name { get; set; }
    [JsonPropertyName("browser_download_url")] public string? Url { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GitHubRelease))]
public sealed partial class GitHubJson : JsonSerializerContext;

public static class Versions
{
    /// <summary>Exactly three numbers without leading zeros, or null.</summary>
    public static Version? Parse(string? text) => Version.TryParse(text, out var v) && v.Build >= 0 && v.Revision < 0 && v.ToString(3) == text ? v : null;

    public static bool IsNewer(Version candidate, Version current) => candidate > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
}

public static class Hosts
{
    /// <summary>Applies to the first address and to every redirect.</summary>
    public static bool IsAllowed(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo == ""
        && (uri.Host is "github.com" or "api.github.com" || uri.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal));
}

/// <summary>
/// SHA256SUMS of a release: the version in the first line, then hash and name of every file. The
/// programs carry no Windows signature, so an update is trusted only if this file is signed
/// (ECDSA P-256) with the key that belongs to the built-in public key.
/// </summary>
public sealed class SignedSums
{
    const string VersionPrefix = "# Pixelwright ";
    const int HashLength = 64;
    readonly Dictionary<string, string> _hashes = [];

    public Version Version { get; }

    /// <summary>Throws <see cref="InvalidDataException"/> if anything is wrong.</summary>
    public SignedSums(byte[] content, string signature, string publicKey)
    {
        if (!IsSigned(content, signature, publicKey)) throw new InvalidDataException("SHA256SUMS is not signed with the expected key");
        var lines = Encoding.UTF8.GetString(content).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Version = lines is [var first, ..] && first.StartsWith(VersionPrefix, StringComparison.Ordinal) && Versions.Parse(first[VersionPrefix.Length..]) is { } v
            ? v : throw new InvalidDataException("SHA256SUMS has no usable version");
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Split("  ", 2);
            if (parts is not [{ Length: HashLength } hash, { Length: > 0 } name] || !hash.All(char.IsAsciiHexDigit) || !_hashes.TryAdd(name, hash))
                throw new InvalidDataException("SHA256SUMS has an unreadable line");
        }
    }

    public bool Contains(string file) => _hashes.ContainsKey(file);

    public bool Matches(string file, Stream content)
        => _hashes.TryGetValue(file, out var hash) && Convert.ToHexString(SHA256.HashData(content)).Equals(hash, StringComparison.OrdinalIgnoreCase);

    static bool IsSigned(byte[] content, string signature, string publicKey)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(content, Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return false; }
    }
}

/// <summary>When an update may be installed without asking.</summary>
public static class InstallGate
{
    const int MinBatteryPercent = 20;

    /// <param name="batteryPercent">Null if unknown or without a battery.</param>
    public static bool IsOpen(bool settingsOpen, bool motion, bool onBattery, int? batteryPercent)
        => !settingsOpen && !motion && !(onBattery && batteryPercent < MinBatteryPercent);
}
