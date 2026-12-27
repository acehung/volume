using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace VolumeControlApp.Platforms.Windows;

/// <summary>Writes a bounded, metadata-free copy of a photo so the UI never decodes the original at full size.</summary>
internal static class WindowsPhotoCodec
{
    private const ulong MaxPixels = 120_000_000;

    public static async Task ScaleAsync(string source, string destination, uint longestSide)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = File.OpenRead(source).AsRandomAccessStream())
            {
                var decoder = await BitmapDecoder.CreateAsync(input);
                uint width = decoder.PixelWidth, height = decoder.PixelHeight;
                if (width == 0 || height == 0 || (ulong)width * height > MaxPixels) throw new InvalidDataException();
                var ratio = Math.Min(1d, longestSide / (double)Math.Max(width, height));
                var transform = new BitmapTransform
                {
                    ScaledWidth = Math.Max(1, (uint)Math.Round(width * ratio)),
                    ScaledHeight = Math.Max(1, (uint)Math.Round(height * ratio)),
                    InterpolationMode = BitmapInterpolationMode.Fant
                };
                var opaque = decoder.BitmapAlphaMode == BitmapAlphaMode.Ignore;
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                    opaque ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied, transform,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
                using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite);
                using var stream = output.AsRandomAccessStream();
                var encoder = opaque
                    ? await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream,
                        [new("ImageQuality", new BitmapTypedValue(0.92f, global::Windows.Foundation.PropertyType.Single))])
                    : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync();
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch (System.Runtime.InteropServices.COMException error) { throw new InvalidDataException("Unreadable image.", error); }
        finally { File.Delete(temporary); }
    }
}
