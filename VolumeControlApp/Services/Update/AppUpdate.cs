using System.Security.Cryptography;
using System.Text.Json;

namespace VolumeControlApp.Services.Update;

/// <summary>A newer version on the project's GitHub releases page.</summary>
public sealed record AppUpdate(Version Version, Uri Url, long Size, string Sha256)
{
    public const string ApiUrl = "https://api.github.com/repos/acehung/volume/releases/latest";
    private const string DownloadPrefix = "https://github.com/acehung/volume/releases/download/";
    public const string AndroidFile = "VolumeControlApp-android.apk", WindowsFile = "VolumeControlApp-Setup-win-x64.exe";
    private const long MaxSize = 200L * 1024 * 1024;

    /// <summary>Reads GitHub's answer. Null when there is nothing newer, or anything about the file is not as expected.</summary>
    public static AppUpdate? Read(string json, Version current, string fileName)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var release = document.RootElement;
            if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || Normalize(version) <= Normalize(current)) return null;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != fileName) continue;
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                var size = asset.GetProperty("size").GetInt64();
                var digest = asset.GetProperty("digest").GetString() ?? "";
                if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal) || size is <= 0 or > MaxSize || !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71) return null;
                return new(version, new Uri(url), size, digest[7..]);
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { }
        return null;
    }

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    /// <summary>Saves the file only when its size and SHA-256 are the published ones.</summary>
    public async Task SaveAsync(Stream source, string path, IProgress<double>? progress, CancellationToken cancellation)
    {
        var partial = path + ".part";
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = File.Create(partial))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                var shown = 0;
                for (int read; (read = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false)) > 0;)
                {
                    if ((total += read) > Size) throw new InvalidDataException("The file is larger than published.");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                    var percent = (int)(total * 100 / Size);
                    if (percent != shown) progress?.Report((shown = percent) / 100d);
                }
                if (total != Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The file does not match the published one.");
            }
            File.Move(partial, path, overwrite: true);
        }
        finally { try { File.Delete(partial); } catch (IOException) { } }
    }
}
