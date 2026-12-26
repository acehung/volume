using Windows.Media.Control;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;

namespace VolumeControlApp.Platforms.Windows;

internal sealed record MiniMediaInfo(string Title, string Artist, byte[]? Cover, string? Accent);
internal static class WindowsMediaMetadata
{
    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    public static async Task<MiniMediaInfo?> ReadAsync(string? localPath)
    {
        string title, artist; IRandomAccessStream? artwork = null;
        if (!string.IsNullOrWhiteSpace(localPath) &&
            !Services.MusicLibrary.IsSafeLocalFile(localPath, Path.Combine(FileSystem.AppDataDirectory, "Music")))
            return null;
        if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(localPath));
            var music = await file.Properties.GetMusicPropertiesAsync();
            title = string.IsNullOrWhiteSpace(music.Title) ? Path.GetFileNameWithoutExtension(localPath) : music.Title;
            artist = music.Artist;
            artwork = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 128);
        }
        else
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager.GetCurrentSession();
            if (session is null) return null;
            var media = await session.TryGetMediaPropertiesAsync();
            title = media.Title; artist = media.Artist;
            if (media.Thumbnail is not null) artwork = await media.Thumbnail.OpenReadAsync();
        }
        byte[]? bytes = null; string? accent = null;
        using (artwork)
        {
            if (artwork is { Size: >0 and < 8000000 })
            {
                try
                {
                    // Inspect dimensions before asking the codec for bounded RGBA output.
                    artwork.Seek(0);
                    var decoder = await BitmapDecoder.CreateAsync(artwork);
                    if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                        decoder.PixelWidth > 8192 || decoder.PixelHeight > 8192 ||
                        (ulong)decoder.PixelWidth * decoder.PixelHeight > 32_000_000)
                        return new(LimitText(title, 512), LimitText(artist, 256), null, null);
                    var ratio = Math.Min(1d, 128d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
                    var width = Math.Max(1u, (uint)Math.Round(decoder.PixelWidth * ratio));
                    var height = Math.Max(1u, (uint)Math.Round(decoder.PixelHeight * ratio));
                    var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight,
                        new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Linear },
                        ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                    var data = pixels.DetachPixelData();
                    if (data.Length != checked((int)(width * height * 4))) return new(LimitText(title, 512), LimitText(artist, 256), null, null);
                    // Never forward the original encoded artwork to the UI decoder.
                    using var encoded = new InMemoryRandomAccessStream();
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded);
                    encoder.SetPixelData(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight, width, height, 96, 96, data);
                    await encoder.FlushAsync();
                    if (encoded.Size > 256 * 1024) return new(LimitText(title, 512), LimitText(artist, 256), null, null);
                    using var reader = new DataReader(encoded.GetInputStreamAt(0));
                    var loaded = await reader.LoadAsync((uint)encoded.Size);
                    if (loaded != encoded.Size) return new(LimitText(title, 512), LimitText(artist, 256), null, null);
                    bytes = new byte[(int)loaded]; reader.ReadBytes(bytes);
                    double r=0,g=0,b=0;
                    for (int i=0;i<data.Length;i+=4) { r+=data[i];g+=data[i+1];b+=data[i+2]; }
                    var count=data.Length/4d; r/=count;g/=count;b/=count;
                    var max=Math.Max(r,Math.Max(g,b)); var scale=max>0?Math.Max(1,180/max):1;
                    accent=$"#{(byte)Math.Clamp(r*scale,80,255):X2}{(byte)Math.Clamp(g*scale,80,255):X2}{(byte)Math.Clamp(b*scale,80,255):X2}";
                }
                catch { bytes = null; accent = null; }
            }
        }
        return new(LimitText(title, 512), LimitText(artist, 256), bytes, accent);
    }
    private static string LimitText(string? text, int maximum) =>
        new((text ?? "").Where(c => !char.IsControl(c)).Take(maximum).ToArray());
}
