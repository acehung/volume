using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VolumeControlApp.Services.Update;

namespace VolumeControlApp.ViewModels;

/// <summary>Updates the Android app from inside the app. Android itself refuses a file that is not signed with the same key as the installed one.</summary>
public sealed partial class AppUpdateViewModel : ObservableObject
{
    private const string LastCheckKey = "updateLastCheck";
    private AppUpdate? _update;

    [ObservableProperty] private string _status = $"Phiên bản {AppInfo.VersionString}";
    [ObservableProperty] private double _progress;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanInstall))] private bool _isWorking;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanInstall), nameof(IsUpToDate))] private bool _isAvailable;

    public bool IsUpToDate => !IsAvailable;
    public bool CanCheck => !IsWorking && !IsAvailable;
    public bool CanInstall => !IsWorking && IsAvailable;

    private static string FilePath => Path.Combine(FileSystem.CacheDirectory, "update.apk");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VolumeControlApp"); // GitHub requires one
        return client;
    }

    /// <summary>At most once a day, without a word when there is no connection.</summary>
    public async Task CheckDailyAsync()
    {
        if (DateTime.UtcNow - Preferences.Default.Get(LastCheckKey, DateTime.MinValue) < TimeSpan.FromDays(1)) return;
        await CheckAsync(quiet: true);
    }

    [RelayCommand] private Task Check() => CheckAsync(quiet: false);

    private async Task CheckAsync(bool quiet)
    {
        if (IsWorking || IsAvailable) return;
        IsWorking = true;
        if (!quiet) Status = "Đang kiểm tra…";
        try
        {
            using var client = CreateClient();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var json = await client.GetStringAsync(AppUpdate.ApiUrl, limit.Token);
            Preferences.Default.Set(LastCheckKey, DateTime.UtcNow);
            _update = AppUpdate.Read(json, AppInfo.Version);
            IsAvailable = _update is not null;
            if (_update is null) try { File.Delete(FilePath); } catch (IOException) { }
            Status = _update is { } update ? $"Có bản {update.Version} ({update.Size / 1048576d:0} MB)" : $"Phiên bản {AppInfo.VersionString} là mới nhất";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            if (!quiet) Status = "Không kiểm tra được. Hãy xem lại kết nối mạng.";
        }
        finally { IsWorking = false; }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (IsWorking || _update is not { } update) return;
        IsWorking = true;
        Progress = 0;
        try
        {
            Status = $"Đang tải bản {update.Version}…";
            var progress = new Progress<double>(value => Progress = value);
            await Task.Run(async () =>
            {
                using var client = CreateClient();
                await using var source = await client.GetStreamAsync(update.Url);
                await update.SaveAsync(source, FilePath, progress, CancellationToken.None);
            });
            Status = "Đã tải xong. Bấm “Cập nhật” trên màn hình của Android.";
            await Launcher.Default.OpenAsync(new OpenFileRequest("Cập nhật", new ReadOnlyFile(FilePath, "application/vnd.android.package-archive")));
        }
        catch (InvalidDataException) { Status = "Tệp tải về không khớp mã kiểm tra nên đã bị xóa. Hãy thử lại."; }
        catch (Exception) { Status = "Chưa cập nhật được. Kiểm tra mạng và dung lượng trống rồi thử lại."; }
        finally { IsWorking = false; }
    }
}
