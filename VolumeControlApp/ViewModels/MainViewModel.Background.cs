using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Storage;

namespace VolumeControlApp.ViewModels;

public sealed partial class BackgroundPhoto(string path) : ObservableObject
{
    public string FilePath { get; } = path;
    // Filled in once a screen-sized copy exists, and only while the photo is in use.
    [ObservableProperty] private ImageSource? _source;
    [ObservableProperty] private ImageSource? _thumbnail;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutlineWidth), nameof(Description))]
    private bool _isSelected;
    public double OutlineWidth => IsSelected ? 3 : 0;
    public string Description => IsSelected ? "Ảnh nền đang dùng" : "Dùng ảnh nền này";
}

public partial class MainViewModel
{
    private const long MaxPhotoBytes = 30 * 1024 * 1024;
    private static string PhotoFolder => Path.Combine(FileSystem.AppDataDirectory, "backgrounds");

    private const uint ViewPixels = 2560, ThumbnailPixels = 320;
    private static string PhotoCacheFolder => Path.Combine(FileSystem.CacheDirectory, "backgrounds");
    private static string PhotoCachePath(string path, uint size) =>
        Path.Combine(PhotoCacheFolder, $"{Path.GetFileNameWithoutExtension(path)}-{size}.img");

    /// <summary>Path of a reduced copy; decoding a 12 MP original would hold about 48 MB per picture.</summary>
    private static async Task<string> ReducedPhotoAsync(string path, uint size)
    {
#if WINDOWS || ANDROID
        var reduced = PhotoCachePath(path, size);
        if (!File.Exists(reduced))
        {
            Directory.CreateDirectory(PhotoCacheFolder);
#if WINDOWS
            await Task.Run(() => Platforms.Windows.WindowsPhotoCodec.ScaleAsync(path, reduced, size));
#else
            await Task.Run(() => Platforms.Android.AndroidPhotoCodec.Scale(path, reduced, (int)size));
#endif
        }
        return reduced;
#else
        await Task.CompletedTask;
        return path;
#endif
    }
    private static ImageSource PhotoSource(string path) => ImageSource.FromStream(() => File.OpenRead(path));

    private async Task ShowPhotoAsync(BackgroundPhoto photo)
    {
        try
        {
            var path = await ReducedPhotoAsync(photo.FilePath, ViewPixels);
            if (ReferenceEquals(SelectedPhoto, photo)) photo.Source = PhotoSource(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { PhotoStatus = "Không đọc được ảnh nền đã chọn."; }
    }
    private static async Task LoadThumbnailAsync(BackgroundPhoto photo) =>
        photo.Thumbnail = PhotoSource(await ReducedPhotoAsync(photo.FilePath, ThumbnailPixels));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackgroundPhoto))]
    private BackgroundPhoto? _selectedPhoto;
    [ObservableProperty] private double _photoDim = Math.Clamp(Preferences.Default.Get("photoDim", .45d), 0, .9);
    [ObservableProperty] private double _panelOpacity = Math.Clamp(Preferences.Default.Get("panelOpacity", .75d), .3, 1);
    [ObservableProperty] private string _photoFit = Preferences.Default.Get("photoFit", "Lấp đầy");
    [ObservableProperty] private string? _photoStatus;

    public ObservableCollection<BackgroundPhoto> BackgroundPhotos { get; } = [];
    public IReadOnlyList<string> PhotoFits { get; } = ["Lấp đầy", "Vừa khung", "Kéo giãn"];
    public bool HasBackgroundPhoto => SelectedPhoto is not null;

    partial void OnPhotoDimChanged(double value) => SaveSoon("photoDim", value);
    partial void OnPanelOpacityChanged(double value) => SaveSoon("panelOpacity", value);
    partial void OnPhotoFitChanged(string value) => Preferences.Default.Set("photoFit", value);
    partial void OnSelectedPhotoChanged(BackgroundPhoto? value)
    {
        foreach (var photo in BackgroundPhotos)
        {
            photo.IsSelected = ReferenceEquals(photo, value);
            if (!photo.IsSelected) photo.Source = null;
        }
        if (value is not null) _ = ShowPhotoAsync(value);
        Preferences.Default.Set("backgroundPhoto", value is null ? "" : Path.GetFileName(value.FilePath));
    }

    public void LoadBackgroundPhotos()
    {
        if (!Directory.Exists(PhotoFolder)) return;
        var selected = Preferences.Default.Get("backgroundPhoto", "");
        foreach (var path in Directory.EnumerateFiles(PhotoFolder).OrderBy(File.GetCreationTimeUtc))
            BackgroundPhotos.Add(new BackgroundPhoto(path));
        SelectedPhoto = BackgroundPhotos.FirstOrDefault(photo => Path.GetFileName(photo.FilePath) == selected);
        _ = LoadThumbnailsAsync(BackgroundPhotos.ToArray());
    }
    private static async Task LoadThumbnailsAsync(BackgroundPhoto[] photos)
    {
        foreach (var photo in photos)
        {
            try { await LoadThumbnailAsync(photo); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
    }

    [RelayCommand]
    private async Task AddPhotos()
    {
        PhotoStatus = null;
        try
        {
            var files = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Chọn ảnh nền",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"],
                    [DevicePlatform.Android] = ["image/*"],
                    [DevicePlatform.iOS] = ["public.image"],
                    [DevicePlatform.MacCatalyst] = ["public.image"]
                })
            });
            BackgroundPhoto? last = null;
            var failed = new List<string>();
            foreach (var file in files ?? [])
            {
                if (file is null) continue;
                try { last = await CopyPhotoAsync(file); BackgroundPhotos.Add(last); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { failed.Add(file.FileName); }
            }
            if (last is not null) SelectedPhoto = last;
            if (failed.Count > 0) PhotoStatus = $"Không thêm được: {string.Join(", ", failed)}. Cần ảnh JPG, PNG, BMP, GIF hoặc WebP dưới 30 MB.";
        }
        catch (Exception ex) { PhotoStatus = $"Không mở được ảnh: {ex.Message}"; }
    }

    // Photos are copied into the app's folder so they survive the original being moved or deleted.
    private static async Task<BackgroundPhoto> CopyPhotoAsync(FileResult file)
    {
        using var memory = new MemoryStream();
        await using (var input = await file.OpenReadAsync())
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                if (memory.Length + read > MaxPhotoBytes) throw new InvalidDataException();
                memory.Write(buffer, 0, read);
            }
        }
        var bytes = memory.ToArray();
        var extension = PhotoExtension(bytes) ?? throw new InvalidDataException();
        Directory.CreateDirectory(PhotoFolder);
        var path = Path.Combine(PhotoFolder, $"{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes);
        var photo = new BackgroundPhoto(path);
        // Decoding here rejects damaged or absurdly large images before they are used.
        try { await LoadThumbnailAsync(photo); }
        catch { File.Delete(path); throw; }
        return photo;
    }

    private static string? PhotoExtension(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg"
        : bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? ".png"
        : bytes.StartsWith("GIF8"u8) ? ".gif"
        : bytes.StartsWith("BM"u8) ? ".bmp"
        : bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? ".webp"
        : null;

    [RelayCommand] private void ClearPhoto() => SelectedPhoto = null;

    [RelayCommand]
    private void DeletePhoto()
    {
        if (SelectedPhoto is not { } photo) return;
        try
        {
            File.Delete(photo.FilePath);
            if (Directory.Exists(PhotoCacheFolder))
                foreach (var size in new[] { ViewPixels, ThumbnailPixels }) File.Delete(PhotoCachePath(photo.FilePath, size));
            SelectedPhoto = null;
            BackgroundPhotos.Remove(photo);
            PhotoStatus = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { PhotoStatus = $"Không xóa được ảnh: {ex.Message}"; }
    }
}
