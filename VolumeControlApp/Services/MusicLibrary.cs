using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public sealed class MusicLibrary
{
    internal const long MaxTrackBytes = 512L * 1024 * 1024;
    private const int MaxTracks = 1000;
    private readonly string _directory;

    public MusicLibrary() : this(Path.Combine(FileSystem.AppDataDirectory, "Music")) { }

    internal MusicLibrary(string directory) => _directory = Path.GetFullPath(directory);

    internal static bool IsSafeLocalFile(string path, string root)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (!full.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;
            EnsureNoReparsePoints(full);
            var info = new FileInfo(full);
            return info.Exists && info.Length > 0 && info.Length <= MaxTrackBytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    private static void EnsureNoReparsePoints(string path)
    {
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked music paths are not supported.");
        }
    }

    public IReadOnlyList<AudioTrack> Load(IReadOnlyList<string> extensions)
    {
        try { return LoadCore(extensions); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private IReadOnlyList<AudioTrack> LoadCore(IReadOnlyList<string> extensions)
    {
        if (!Directory.Exists(_directory))
            return [];

        EnsureNoReparsePoints(_directory);
        var tracks = new List<AudioTrack>();
        foreach (var folder in Directory.EnumerateDirectories(_directory).Take(MaxTracks))
        {
            if (tracks.Count >= MaxTracks) break;
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
            var id = Path.GetFileName(folder);
            if (!Guid.TryParseExact(id, "N", out _))
                continue;

            var file = Directory.EnumerateFiles(folder).Take(64)
                .FirstOrDefault(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && IsSafeLocalFile(path, _directory));
            if (file is not null)
                tracks.Add(CreateTrack(id, file));
        }

        return tracks.OrderBy(track => track.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<AudioTrack> ImportAsync(string fileName, Stream input, IReadOnlyList<string> extensions)
    {
        var name = Path.GetFileName(fileName);
        if (!extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException("Định dạng nhạc chưa được hỗ trợ.");

        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains(':'))
            throw new InvalidDataException("Invalid music file name.");
        EnsureNoReparsePoints(_directory);
        if (input.CanSeek && input.Length - input.Position > MaxTrackBytes)
            throw new InvalidDataException("Music file exceeds the 512 MiB limit.");
        var id = Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(Path.Combine(_directory, id));
        var temporary = Path.Combine(folder.FullName, "import.partial");
        var destination = Path.Combine(folder.FullName, name);
        try
        {
            EnsureNoReparsePoints(folder.FullName);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory())) != 0)
                {
                    total += read;
                    if (total > MaxTrackBytes) throw new InvalidDataException("Music file exceeds the 512 MiB limit.");
                    await output.WriteAsync(buffer.AsMemory(0, read));
                }
                if (output.Length == 0)
                    throw new InvalidDataException("Tệp nhạc trống.");
            }

            EnsureNoReparsePoints(folder.FullName);
            File.Move(temporary, destination);
            return CreateTrack(id, destination);
        }
        catch
        {
            // Cleanup must not follow a replaced directory junction or mask the import error.
            try { EnsureNoReparsePoints(folder.FullName); File.Delete(temporary); folder.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static AudioTrack CreateTrack(string id, string file) => new($"music:{id}", Path.GetFileNameWithoutExtension(file), file, IsMusic: true);
}
