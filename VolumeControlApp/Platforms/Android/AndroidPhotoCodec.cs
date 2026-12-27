using Android.Graphics;
using Android.Media;

namespace VolumeControlApp.Platforms.Android;

/// <summary>
/// Writes a bounded copy of a photo. Android refuses to draw a bitmap above about 100 MB and closes the app,
/// which a 50 MP camera photo (200 MB decoded) reaches on its own.
/// </summary>
internal static class AndroidPhotoCodec
{
    private const long MaxPixels = 250_000_000;

    public static void Scale(string source, string destination, int longestSide)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(source, bounds);
            int width = bounds.OutWidth, height = bounds.OutHeight;
            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) throw new InvalidDataException();

            // Subsampling skips pixels while decoding, so the full-size bitmap never exists in memory.
            var sample = 1;
            while (Math.Max(width, height) / (sample * 2) >= longestSide) sample *= 2;
            using var options = new BitmapFactory.Options { InSampleSize = sample };
            using var decoded = BitmapFactory.DecodeFile(source, options) ?? throw new InvalidDataException();

            using var matrix = Orientation(source);
            var ratio = Math.Min(1f, longestSide / (float)Math.Max(decoded.Width, decoded.Height));
            matrix.PostScale(ratio, ratio);
            // Returns the same bitmap when there is nothing to change.
            var scaled = Bitmap.CreateBitmap(decoded, 0, 0, decoded.Width, decoded.Height, matrix, true)!;
            try
            {
                using var output = File.Create(temporary);
                var format = scaled.HasAlpha ? Bitmap.CompressFormat.Png! : Bitmap.CompressFormat.Jpeg!;
                if (!scaled.Compress(format, 92, output)) throw new IOException();
            }
            finally
            {
                scaled.Recycle();
                decoded.Recycle();
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch (Java.Lang.Throwable error) { throw new InvalidDataException("Unreadable image.", error); }
        finally { File.Delete(temporary); }
    }

    // The copy carries no EXIF data, so the camera's rotation has to be applied to the pixels.
    private static Matrix Orientation(string path)
    {
        var matrix = new Matrix();
        var orientation = 1;
        try
        {
            using var exif = new ExifInterface(path);
            orientation = exif.GetAttributeInt(ExifInterface.TagOrientation, 1);
        }
        catch (Java.IO.IOException) { } // formats without EXIF

        if (orientation is 2 or 5 or 7) matrix.PostScale(-1, 1);
        if (orientation == 4) matrix.PostScale(1, -1);
        var degrees = orientation switch { 3 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 };
        if (degrees != 0) matrix.PostRotate(degrees);
        return matrix;
    }
}
