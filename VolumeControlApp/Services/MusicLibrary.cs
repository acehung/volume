using VolumeControlApp.Models;

namespace VolumeControlApp.Services;

public sealed class MusicLibrary
{
    private readonly string _directory;

    public MusicLibrary() : this(Path.Combine(FileSystem.AppDataDirectory, "Music")) { }

    internal MusicLibrary(string directory) => _directory = directory;

    public IReadOnlyList<AudioTrack> Load(IReadOnlyList<string> extensions)
    {
        if (!Directory.Exists(_directory))
            return [];

        var tracks = new List<AudioTrack>();
        foreach (var folder in Directory.EnumerateDirectories(_directory))
        {
            var id = Path.GetFileName(folder);
            if (!Guid.TryParseExact(id, "N", out _))
                continue;

            var file = Directory.EnumerateFiles(folder)
                .FirstOrDefault(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));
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

        var id = Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(Path.Combine(_directory, id));
        var temporary = Path.Combine(folder.FullName, "import.partial");
        var destination = Path.Combine(folder.FullName, name);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await input.CopyToAsync(output);
                if (output.Length == 0)
                    throw new InvalidDataException("Tệp nhạc trống.");
            }

            File.Move(temporary, destination);
            return CreateTrack(id, destination);
        }
        catch
        {
            File.Delete(temporary);
            folder.Delete();
            throw;
        }
    }

    private static AudioTrack CreateTrack(string id, string file) => new($"music:{id}", Path.GetFileNameWithoutExtension(file), file, IsMusic: true);
}
