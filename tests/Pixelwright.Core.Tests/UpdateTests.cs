using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pixelwright.Core.Updates;

namespace Pixelwright.Core.Tests;

public class UpdateTests
{
    const string Setup = "Pixelwright-Setup-x64.exe";
    static readonly byte[] File1 = "installer"u8.ToArray();
    static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData(File1));
    readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());
    string Sign(byte[] content) => Convert.ToBase64String(_key.SignData(content, HashAlgorithmName.SHA256));
    SignedSums Read(string text)
    {
        var content = Encoding.UTF8.GetBytes(text);
        return new(content, Sign(content), PublicKey);
    }

    [Fact]
    public void Signed_sums_are_accepted()
    {
        var sums = Read($"# Pixelwright 1.2.0\n{Hash}  {Setup}\n");
        Assert.Equal(new Version(1, 2, 0), sums.Version);
        Assert.True(sums.Matches(Setup, new MemoryStream(File1)));
        Assert.False(sums.Matches(Setup, new MemoryStream("INSTALLER"u8.ToArray())));
        Assert.False(sums.Matches("other.exe", new MemoryStream(File1)));
        Assert.True(sums.Contains(Setup));
        Assert.False(sums.Contains("other.exe"));
    }

    [Fact]
    public void Changed_content_wrong_key_or_missing_signature_is_rejected()
    {
        var content = Encoding.UTF8.GetBytes($"# Pixelwright 1.2.0\n{Hash}  {Setup}\n");
        var signature = Sign(content);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Throws<InvalidDataException>(() => new SignedSums([.. content, (byte)'\n'], signature, PublicKey));
        Assert.Throws<InvalidDataException>(() => new SignedSums(content, signature, Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())));
        Assert.Throws<InvalidDataException>(() => new SignedSums(content, "", PublicKey));
        Assert.Throws<InvalidDataException>(() => new SignedSums(content, "not base64!", PublicKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("# Pixelwright 1.2\n")]
    [InlineData("# Pixelwright 1.2.0-beta\n")]
    [InlineData("# Dockwright 1.2.0\n")]
    [InlineData("# Pixelwright 1.2.0\nabc  file.exe\n")]
    public void Odd_sums_are_rejected_even_when_signed(string text) => Assert.Throws<InvalidDataException>(() => Read(text));

    [Fact]
    public void The_same_file_twice_is_rejected() => Assert.Throws<InvalidDataException>(() => Read($"# Pixelwright 1.2.0\n{Hash}  a\n{Hash}  a\n"));

    [Theory]
    [InlineData("""{"tag_name":"v1.10.0"}""", "1.10.0")]
    [InlineData("""{"tag_name":"v1.10.0","prerelease":true}""", null)]
    [InlineData("""{"tag_name":"v1.10.0","draft":true}""", null)]
    [InlineData("""{"tag_name":"v1.10.0-rc.1"}""", null)]
    [InlineData("""{"tag_name":"1.10.0"}""", null)]
    [InlineData("""{"tag_name":"v01.10.0"}""", null)]
    [InlineData("{}", null)]
    public void Only_final_releases_count(string json, string? version)
        => Assert.Equal(version, JsonSerializer.Deserialize(json, GitHubJson.Default.GitHubRelease)!.Version?.ToString());

    [Fact]
    public void Finds_the_address_of_a_file()
    {
        var release = JsonSerializer.Deserialize("""{"tag_name":"v1.0.0","assets":[{"name":"a","browser_download_url":"https://github.com/x/a"}]}""", GitHubJson.Default.GitHubRelease)!;
        Assert.Equal("https://github.com/x/a", release.UrlOf("a")!.ToString());
        Assert.Null(release.UrlOf("b"));
    }

    [Theory]
    [InlineData("0.2.0", "0.1.9", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.1.0", "0.2.0", false)]
    public void Never_the_same_or_older(string candidate, string current, bool newer) => Assert.Equal(newer, Versions.IsNewer(Version.Parse(candidate), Version.Parse(current + ".0")));

    [Theory]
    [InlineData("https://api.github.com/repos", true)]
    [InlineData("https://github.com/x", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("http://github.com/x", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://evilgithubusercontent.com/x", false)]
    [InlineData("https://github.com:8443/x", false)]
    [InlineData("https://github.com@evil.example/x", false)]
    public void Only_github_over_https(string url, bool allowed) => Assert.Equal(allowed, Hosts.IsAllowed(new Uri(url)));

    [Theory]
    [InlineData(false, false, false, null, true)]
    [InlineData(true, false, false, 90, false)]
    [InlineData(false, true, false, 90, false)]
    [InlineData(false, false, true, 19, false)]
    [InlineData(false, false, true, 20, true)]
    [InlineData(false, false, false, 5, true)]
    public void Installs_only_at_a_good_moment(bool window, bool motion, bool battery, int? percent, bool open)
        => Assert.Equal(open, InstallGate.IsOpen(window, motion, battery, percent));
}
