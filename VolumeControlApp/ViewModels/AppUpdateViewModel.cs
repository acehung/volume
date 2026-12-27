using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VolumeControlApp.Services.Update;

namespace VolumeControlApp.ViewModels;

/// <summary>
/// Updates the app from inside the app. On Android the system asks the user and refuses a file signed with another key;
/// on Windows the published setup runs over the installed version and starts the app again.
/// </summary>
public sealed partial class AppUpdateViewModel : ObservableObject
{
    private const string LastCheckKey = "updateLastCheck";
    private AppUpdate? _update;

    [ObservableProperty] private string _status = $"Phiên bản {Installed}";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(ButtonText))] private double _progress;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanInstall), nameof(ButtonText))] private bool _isWorking;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanInstall), nameof(IsUpToDate), nameof(ButtonText))] private bool _isAvailable;

    public bool IsUpToDate => !IsAvailable;
    public bool CanCheck => !IsWorking && !IsAvailable;
    public bool CanInstall => !IsWorking && IsAvailable;

    public string ButtonText => IsWorking ? $"Đang tải {Progress * 100:0}%" : _failed ? "Thử cập nhật lại" : $"Cập nhật {_update?.Version}";
    private bool _failed;
    // Windows adds the build number as a fourth part.
    private static string Installed => AppInfo.Version.ToString(Math.Min(3, AppInfo.Version.Build < 0 ? 2 : 3));

#if WINDOWS
    private const string FileName = AppUpdate.WindowsFile;
    // A folder of its own: a setup must not pick up other files lying next to it.
    private static string FilePath => Path.Combine(FileSystem.CacheDirectory, "update", FileName);
#else
    private const string FileName = AppUpdate.AndroidFile;
    private static string FilePath => Path.Combine(FileSystem.CacheDirectory, "update.apk");
#endif

    private static void DeleteDownload()
    {
        try
        {
#if WINDOWS
            if (Path.GetDirectoryName(FilePath) is { } folder && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
#else
            File.Delete(FilePath);
#endif
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VolumeControlApp"); // GitHub requires one
        return client;
    }

    /// <summary>At most once a day, without a word when there is no connection.</summary>
    public async Task CheckDailyAsync()
    {
#if WINDOWS
        if (!IsWorking && !IsAvailable) DeleteDownload(); // the setup that installed this version
#endif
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
            _update = AppUpdate.Read(json, AppInfo.Version, FileName);
            IsAvailable = _update is not null;
            if (_update is null) DeleteDownload(); // what the last update left behind
            Status = _update is { } update ? $"Có bản {update.Version} ({update.Size / 1048576d:0} MB)" : $"Phiên bản {Installed} là mới nhất";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            if (!quiet) Status = "Không kiểm tra được. Hãy xem lại kết nối mạng.";
        }
        finally { IsWorking = false; }
    }

    /// <summary>Set on Windows, where the app has to close before its files can be replaced.</summary>
    public Action? CloseApp { get; init; }

    // Stays enabled so that the progress on the button is readable; a second press does nothing.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task InstallAsync()
    {
        if (IsWorking || _update is not { } update) return;
        _failed = true; // until it is done
        Progress = 0;
        IsWorking = true;
        try
        {
            Status = $"Đang tải bản {update.Version}…";
            DeleteDownload();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var progress = new Progress<double>(value => Progress = value);
            await Task.Run(async () =>
            {
                using var client = CreateClient();
                await using var source = await client.GetStreamAsync(update.Url);
                await update.SaveAsync(source, FilePath, progress, CancellationToken.None);
            });
#if WINDOWS
            Status = "Đang cài, app sẽ tự mở lại…";
            // The setup waits for nothing: it replaces the files after this app has closed, and RELAUNCH opens the new one.
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FilePath, "/SILENT /NORESTART /RELAUNCH=1") { UseShellExecute = false })) { }
            CloseApp?.Invoke();
#else
            Status = "Đã tải xong. Bấm “Cập nhật” trên màn hình của Android.";
            await Launcher.Default.OpenAsync(new OpenFileRequest("Cập nhật", new ReadOnlyFile(FilePath, "application/vnd.android.package-archive")));
#endif
            _failed = false;
        }
        catch (InvalidDataException) { Status = "Tệp tải về không khớp mã kiểm tra nên đã bị xóa. Hãy thử lại."; }
        catch (Exception) { Status = "Chưa cập nhật được. Kiểm tra mạng và dung lượng trống rồi thử lại."; }
        finally { IsWorking = false; }
    }
}
