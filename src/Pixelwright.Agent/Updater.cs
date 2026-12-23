using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Pixelwright.Core;
using Pixelwright.Core.Updates;

namespace Pixelwright.Agent;

/// <summary>
/// Updates from GitHub releases, in short-lived processes: --update-check downloads, so the agent never
/// loads network code, and --update-apply replaces the program and goes back if the new version does
/// not start. See docs/decisions.md for copies installed for all users.
/// </summary>
static partial class Updater
{
    public enum Result { UpToDate = 0, Ready = 10, Failed = 12 }

    // The private key is not part of the repository, see docs/releasing.md.
    const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZfqNhYBIHBLxYykIuBRg9O/q6HWYYRCcWQGNREqYAI6EIRtIDCmISvmtAyOOeJMTP6zu5+yC0A6wNXza1NR2WQ==";
    const string LatestRelease = "https://api.github.com/repos/nicolux2006/Pixelwright/releases/latest";
    const string Sums = "SHA256SUMS", Signature = "SHA256SUMS.sig", Exe = "Pixelwright.exe", SettingsFolder = "Settings";
    const int MaxRedirects = 5;
    const long MaxTextBytes = 1024 * 1024;

    static string Folder => Path.Combine(Log.Folder, "update");
    /// <summary>Version that did not start; stays when the update folder is deleted.</summary>
    static string FailedPath => Path.Combine(Log.Folder, "update-failed.txt");

    public static Version Current => typeof(Updater).Assembly.GetName().Version!;
    /// <summary>Otherwise it is a portable copy, which is updated from the ZIP.</summary>
    static bool IsInstalled(string folder) => File.Exists(Path.Combine(folder, "unins000.exe"));

    /// <summary>Installed for all users: every update needs an administrator, so it never happens by itself.</summary>
    public static bool ForAllUsers { get; } = IsForAllUsers(AppContext.BaseDirectory);
    static bool IsForAllUsers(string folder)
    {
        if (!IsInstalled(folder)) return false;
        using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string path && Path.TrimEndingDirectorySeparator(path).Equals(Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
    }

    static string PackageFor(string folder)
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return IsInstalled(folder) ? $"Pixelwright-Setup-{arch}.exe" : $"Pixelwright-Portable-{arch}.zip";
    }

    // --- check and download (second process)

    public static int Check()
    {
        try { return (int)CheckAsync().GetAwaiter().GetResult(); }
        catch (Exception e)
        {
            Log.Write($"update check failed: {e.GetType().Name} {e.Message}");
            return (int)Result.Failed;
        }
    }

    static async Task<Result> CheckAsync()
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Pixelwright");

        GitHubRelease release;
        using (var response = await GetAsync(http, new Uri(Source)))
        {
            // Nothing published yet.
            if (response.StatusCode == HttpStatusCode.NotFound) return Result.UpToDate;
            release = JsonSerializer.Deserialize(await ReadTextAsync(response), GitHubJson.Default.GitHubRelease) ?? throw new InvalidDataException("empty answer");
        }
        if (release.Version is not { } version || !Versions.IsNewer(version, Current)) { Clean(); return Result.UpToDate; }

        var package = PackageFor(AppContext.BaseDirectory);
        var sums = await LoadAsync(Sums);
        var signature = await LoadAsync(Signature);
        var signed = new SignedSums(sums, Encoding.ASCII.GetString(signature), Key);
        // The signed version counts: an old release under a new tag must not be installed.
        if (signed.Version != version) throw new InvalidDataException($"release {version} contains {signed.Version}");
        if (!signed.Contains(package)) throw new InvalidDataException($"release has no {package}");

        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, package);
        if (!Matches(signed, package, path))
        {
            var part = path + ".part";
            using (var response = await GetAsync(http, UrlOf(package)))
            {
                response.EnsureSuccessStatusCode();
                await using var target = File.Create(part);
                await response.Content.CopyToAsync(target);
            }
            bool matches;
            using (var content = File.OpenRead(part)) matches = signed.Matches(package, content);
            if (!matches) { File.Delete(part); throw new InvalidDataException("the download does not match the signed hash"); }
            File.Move(part, path, overwrite: true);
        }
        await File.WriteAllBytesAsync(Path.Combine(Folder, Sums), sums);
        await File.WriteAllBytesAsync(Path.Combine(Folder, Signature), signature);
        return Result.Ready;

        Uri UrlOf(string file) => release.UrlOf(file) ?? throw new InvalidDataException($"release has no {file}");
        async Task<byte[]> LoadAsync(string file)
        {
            using var response = await GetAsync(http, UrlOf(file));
            response.EnsureSuccessStatusCode();
            return await ReadTextAsync(response);
        }
    }

    static async Task<byte[]> ReadTextAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxTextBytes);
        return await response.Content.ReadAsByteArrayAsync();
    }

    /// <summary>Follows redirects by hand, because every address has to belong to GitHub.</summary>
    static async Task<HttpResponseMessage> GetAsync(HttpClient http, Uri uri)
    {
        for (var i = 0; i <= MaxRedirects; i++)
        {
            if (!IsAllowed(uri)) throw new InvalidDataException($"address not allowed: {uri.GetLeftPart(UriPartial.Authority)}");
            var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } next) return response;
            response.Dispose();
            uri = new Uri(uri, next);
        }
        throw new InvalidDataException("too many redirects");
    }

    // The ids are the ones in build/Pixelwright.iss.
    const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
#if UPDATE_TEST
    // Only in builds made with -p:UpdateTest=true; build/Build-Release.ps1 checks that no release contains this.
    const string TestSource = "PIXELWRIGHT_UPDATE_TEST_SOURCE";
    const string UninstallKey = Uninstall + "{D4C1F7B2-0E6A-4F0D-8B7C-3A9E52C61F48}_is1";
    public static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(3);
    static string Source => Environment.GetEnvironmentVariable(TestSource) ?? LatestRelease;
    static string Key => typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateTestKey")?.Value ?? PublicKey;
    static bool IsAllowed(Uri uri) => Hosts.IsAllowed(uri) || uri.IsLoopback;
#else
    const string UninstallKey = Uninstall + "{B1D2A0C4-7E55-4C1B-9A63-5D0F2E8C7A19}_is1";
    public static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    static string Source => LatestRelease;
    static string Key => PublicKey;
    static bool IsAllowed(Uri uri) => Hosts.IsAllowed(uri);
#endif

    // --- state for the agent

    static bool Matches(SignedSums sums, string package, string path)
    {
        if (!File.Exists(path)) return false;
        using var content = File.OpenRead(path);
        return sums.Matches(package, content);
    }

    static SignedSums ReadSums(string folder) => new(File.ReadAllBytes(Path.Combine(folder, Sums)), File.ReadAllText(Path.Combine(folder, Signature)), Key);

    /// <summary>Version of a downloaded update that is newer than this program. Deletes what is left of an old one.</summary>
    public static Version? Pending()
    {
        try
        {
            if (!File.Exists(Path.Combine(Folder, Sums))) return null;
            var version = ReadSums(Folder).Version;
            if (Versions.IsNewer(version, Current)) return version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Write($"stored update is unusable: {e.Message}"); }
        Clean();
        return null;
    }

    static void Clean()
    {
        // The process that updated us runs from there and may still be busy; the next check tries again.
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static bool HasFailed(Version version)
    {
        try { return File.Exists(FailedPath) && File.ReadAllText(FailedPath) == version.ToString(3); }
        catch (IOException) { return false; }
    }

    /// <summary>Tells the process that updated us that this version runs.</summary>
    public static void MarkStarted()
    {
        if (!Directory.Exists(Folder)) return;
        try { File.WriteAllText(Path.Combine(Folder, Started), Current.ToString(3)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"update: {e.Message}"); }
    }
}
