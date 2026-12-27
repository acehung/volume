using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VolumeControlApp.Services.Remote;

namespace VolumeControlApp.ViewModels;

public enum RemoteStage { Choose, Connecting, Code, Connected }

/// <summary>The phone's remote control screen.</summary>
public sealed partial class RemoteViewModel(IRemoteLink link) : ObservableObject
{
    private const string LastDeviceKey = "remoteLastDevice";
    private const int HoldTime = 700; // a control just moved here ignores older readings for this long

    private readonly Dictionary<string, (double Value, long Until)> _held = [];
    private RemoteClient? _client;
    private RemoteState? _state;
    private CancellationTokenSource? _session;
    private TaskCompletionSource<string>? _codeEntry;
    private RemoteDevice? _device;
    private IDispatcherTimer? _timer;
    private bool _applying;
    private string? _selectedKey;
    private (IReadOnlyList<RemoteTarget>? Targets, string? Key) _shown;

    public AppUpdateViewModel Update { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsConnecting), nameof(NeedsCode), nameof(IsConnected), nameof(IsNotConnected), nameof(IsBusy))]
    private RemoteStage _stage;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _title = "Điều khiển laptop";
    [ObservableProperty] private string _output = "";
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private IReadOnlyList<RemoteDevice> _devices = [];
    [ObservableProperty] private IReadOnlyList<RemoteTargetItem> _targets = [];

    [ObservableProperty][NotifyPropertyChangedFor(nameof(MasterText))] private double _master;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(PlayerText))] private double _player;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MicText))] private double _mic;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MusicText))] private double _music;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(BrowserText))] private double _browser;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(TargetText))] private double _target;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MicText))] private bool _hasMic;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MusicText))] private bool _hasMusic;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(BrowserText))] private bool _hasBrowser;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(TargetText))] private bool _hasTargetVolume;
    [ObservableProperty] private bool _hasTarget;
    [ObservableProperty] private bool _needsExtension;
    [ObservableProperty] private string _targetName = "";
    [ObservableProperty] private string _targetHint = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MuteText), nameof(MasterText))] private bool _muted;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(DimText))] private bool _dimmed;

    public bool IsChoosing => Stage == RemoteStage.Choose;
    public bool IsConnecting => Stage == RemoteStage.Connecting;
    public bool NeedsCode => Stage == RemoteStage.Code;
    public bool IsConnected => Stage == RemoteStage.Connected;
    public bool IsNotConnected => !IsConnected;
    public bool IsBusy => Stage != RemoteStage.Choose;
    public string MasterText => Muted ? "Đã tắt tiếng" : Percent(Master, true);
    public string PlayerText => Percent(Player, true);
    public string MicText => Percent(Mic, HasMic);
    public string MusicText => Percent(Music, HasMusic);
    public string BrowserText => Percent(Browser, HasBrowser);
    public string TargetText => Percent(Target, HasTargetVolume);
    public string MuteText => Muted ? "Bật tiếng" : "Tắt tiếng";
    public string DimText => Dimmed ? "Bỏ giảm" : "Giảm 20 dB";

    private static string Percent(double value, bool available) => available ? $"{Math.Round(value * 100)}%" : "—";
    private static string TokenKey(RemoteDevice device) => "remoteToken-" + device.Address.Replace(":", "");
    public static bool HasUsedRemote => Preferences.Default.ContainsKey(LastDeviceKey);

    private static string PhoneId
    {
        get
        {
            var id = Preferences.Default.Get("remotePhoneId", "");
            if (Guid.TryParseExact(id, "N", out _)) return id;
            Preferences.Default.Set("remotePhoneId", id = Guid.NewGuid().ToString("N"));
            return id;
        }
    }

    /// <summary>Called when the screen opens or the app comes back to the front.</summary>
    public async Task ResumeAsync()
    {
        if (_session is not null) return;
        await RefreshAsync();
        var last = _device?.Address ?? Preferences.Default.Get(LastDeviceKey, "");
        if (Devices.FirstOrDefault(device => device.Address == last) is { } known) Connect(known);
    }

    /// <summary>For the devices screen: connects to the laptop used last, and never starts a pairing.</summary>
    public async Task WatchAsync()
    {
        if (_session is not null) return;
        _device = null; // another laptop may have been chosen in the meantime
        if (HasUsedRemote) await ResumeAsync();
        else Status = "Chưa kết nối laptop nào.";
    }

    /// <summary>Nothing runs in the background: the connection ends with the screen.</summary>
    public void Pause()
    {
        _timer?.Stop();
        _session?.Cancel();
        _session = null;
        _client?.Dispose();
        _client = null;
        _codeEntry?.TrySetCanceled();
        Stage = RemoteStage.Choose;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!await link.RequestAccessAsync())
        {
            Devices = [];
            Status = "Hãy cho phép quyền “Thiết bị ở gần” để dùng Bluetooth.";
            return;
        }
        Devices = link.IsOn ? link.GetPairedComputers() : [];
        Status = !link.IsOn ? "Bluetooth trên điện thoại đang tắt."
            : Devices.Count == 0 ? "Chưa ghép đôi với laptop nào. Hãy ghép đôi trong cài đặt Bluetooth trước."
            : "Chọn laptop cần điều khiển.";
    }

    [RelayCommand] private void OpenSettings() => link.OpenSettings();

    [RelayCommand]
    private void Disconnect()
    {
        // Asked for by the user, so do not reconnect by itself next time.
        Preferences.Default.Remove(LastDeviceKey);
        _device = null;
        Pause();
        Status = "Đã ngắt kết nối.";
    }

    [RelayCommand]
    private void Connect(RemoteDevice device)
    {
        Pause();
        _device = device;
        _session = new();
        _ = KeepConnectedAsync(device, _session.Token);
    }

    [RelayCommand]
    private void SubmitCode()
    {
        var digits = new string([.. Code.Where(char.IsAsciiDigit)]);
        if (digits.Length != 6) { Status = "Mã gồm 6 chữ số."; return; }
        _codeEntry?.TrySetResult(digits);
    }

    // Runs on the UI thread; only the connection itself works in the background.
    private async Task KeepConnectedAsync(RemoteDevice device, CancellationToken cancellation)
    {
        Title = device.Name;
        Stage = RemoteStage.Connecting;
        Status = "Đang kết nối…";
        while (!cancellation.IsCancellationRequested)
        {
            RemoteClient? client = null;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                client = _client = new(await link.ConnectAsync(device, limit.Token), PhoneId, DeviceInfo.Name);
                var token = await ReadTokenAsync(device);
                if (!await client.OpenAsync(token)) await PairAsync(client, device, cancellation);
                cancellation.ThrowIfCancellationRequested();

                Preferences.Default.Set(LastDeviceKey, device.Address);
                _state = null;
                _held.Clear();
                Status = "Đã kết nối";
                if (_selectedKey is { } key) client.Send(new("select") { Key = key });
                await client.RunAsync(state => MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (client != _client) return;
                    _state = state with { Targets = state.Targets ?? _state?.Targets ?? [], Eq = state.Eq ?? _state?.Eq, Devices = state.Devices ?? _state?.Devices };
                    ApplyState();
                    Stage = RemoteStage.Connected;
                }));
            }
            catch (RemoteDeniedException denied)
            {
                SecureStorage.Default.Remove(TokenKey(device));
                if (denied.Reason is RemoteDenial.Version or RemoteDenial.Impostor)
                {
                    if (cancellation.IsCancellationRequested) return;
                    Pause();
                    Status = denied.Reason == RemoteDenial.Version ? "Hai bên khác phiên bản. Hãy cập nhật app trên cả laptop và điện thoại."
                        : "Laptop này không chứng minh được danh tính nên đã ngắt. Hãy kết nối lại và nhập mã mới.";
                    return;
                }
            }
            catch (Exception) { /* Out of range, laptop asleep or app closed: keep trying while the screen is open. */ }
            finally { client?.Dispose(); }

            if (cancellation.IsCancellationRequested) return;
            _timer?.Stop();
            Stage = RemoteStage.Connecting;
            Status = link.IsOn ? "Chưa kết nối được, đang thử lại. Kiểm tra laptop đang mở app và đã bật “Cho phép điện thoại điều khiển”."
                : "Bluetooth trên điện thoại đang tắt.";
            try { await Task.Delay(2500, cancellation); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task PairAsync(RemoteClient client, RemoteDevice device, CancellationToken cancellation)
    {
        Status = "Trên laptop: Cài đặt → Điều khiển → Thêm điện thoại, rồi nhập mã 6 số vào đây.";
        while (true)
        {
            Code = "";
            Stage = RemoteStage.Code;
            _codeEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var code = await _codeEntry.Task;
            cancellation.ThrowIfCancellationRequested();
            Stage = RemoteStage.Connecting;
            try
            {
                await client.PairAsync(code);
                await SecureStorage.Default.SetAsync(TokenKey(device), client.NewToken!);
                return;
            }
            catch (RemoteDeniedException denied) when (denied.Reason is RemoteDenial.WrongCode or RemoteDenial.NoCode)
            {
                Status = denied.Reason == RemoteDenial.WrongCode ? "Mã chưa đúng, hãy nhập lại."
                    : "Laptop chưa hiện mã hoặc mã đã hết hạn. Bấm “Thêm điện thoại” trên laptop để lấy mã mới.";
            }
        }
    }

    private static async Task<string?> ReadTokenAsync(RemoteDevice device)
    {
        try { return await SecureStorage.Default.GetAsync(TokenKey(device)); }
        catch { return null; }
    }

    private void StartTimer()
    {
        if (_timer is null)
        {
            _timer = Application.Current!.Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(250);
            _timer.Tick += (_, _) => { ApplyState(); if (_held.Count == 0) _timer.Stop(); };
        }
        if (!_timer.IsRunning) _timer.Start();
    }

    private void ApplyState()
    {
        if (_state is not { } state) return;
        _applying = true;
        try
        {
            Master = Current("master", state.Master);
            Player = Current("player", state.Player);
            HasMic = state.Mic is not null;
            Mic = Current("mic", state.Mic ?? 0);
            HasMusic = state.Music is not null;
            Music = Current("music", state.Music ?? 0);
            HasBrowser = state.Browser is not null;
            Browser = Current("browser", state.Browser ?? 0);
            Muted = Current("mute", state.Muted ? 1 : 0) > 0;
            Dimmed = Current("dim", state.Dimmed ? 1 : 0) > 0;
            Output = state.Output;
            ApplyEq(state.Eq);
            ApplyDevices(state.Devices);

            var targets = state.Targets ?? [];
            var selected = targets.FirstOrDefault(target => target.Key == _selectedKey);
            if (selected is null) _selectedKey = null; // closed on the laptop
            // The laptop sends the list only when it changed; rows are kept because building them again is slow on a phone.
            if (ReferenceEquals(_shown.Targets, state.Targets) && _shown.Key == _selectedKey) { }
            else if (targets.Count == Targets.Count && targets.Zip(Targets).All(pair => pair.First.Key == pair.Second.Key))
                for (var i = 0; i < targets.Count; i++) Targets[i].Update(targets[i], targets[i].Key == _selectedKey);
            else Targets = [.. targets.Select(target => new RemoteTargetItem(target, target.Key == _selectedKey, SelectCommand))];
            _shown = (state.Targets, _selectedKey);
            NeedsExtension = !targets.Any(target => target.IsTab);
            HasTarget = selected is not null;
            HasTargetVolume = selected?.Volume is not null;
            TargetName = selected?.Name ?? "";
            TargetHint = selected is null ? "" : selected.Volume is not null ? selected.Detail ?? "Ứng dụng"
                : selected.IsTab ? "Đang đọc âm lượng của trang…" : "Ứng dụng này chưa phát âm thanh.";
            if (selected is not null) Target = Current(selected.Key, selected.Volume ?? 0);
        }
        finally { _applying = false; }
    }

    private double Current(string key, double reported)
    {
        if (!_held.TryGetValue(key, out var held)) return reported;
        if (Environment.TickCount64 < held.Until) return held.Value;
        _held.Remove(key);
        return reported;
    }

    private void Hold(string key, double value)
    {
        _held[key] = (value, Environment.TickCount64 + HoldTime);
        StartTimer(); // runs only until the laptop's own readings count again
    }

    private void SendVolume(string key, double value)
    {
        if (_applying || _client is null) return;
        value = Math.Round(Math.Clamp(value, 0, 1), 3);
        Hold(key, value);
        _client.Send(new("volume") { Key = key, Volume = value });
    }

    partial void OnMasterChanged(double value) => SendVolume("master", value);
    partial void OnPlayerChanged(double value) => SendVolume("player", value);
    partial void OnMicChanged(double value) => SendVolume("mic", value);
    partial void OnMusicChanged(double value) => SendVolume("music", value);
    partial void OnBrowserChanged(double value) => SendVolume("browser", value);
    partial void OnTargetChanged(double value) { if (_selectedKey is { } key) SendVolume(key, value); }

    /// <summary>The phone's volume keys. False when there is no laptop to change.</summary>
    public bool StepMaster(bool louder)
    {
        if (!IsConnected) return false;
        if (louder && Muted) ToggleMute();
        Master = Math.Clamp(Math.Round(Master, 2) + (louder ? 0.02 : -0.02), 0, 1);
        return true;
    }

    [RelayCommand] private void ToggleMute() => Switch("mute", Muted = !Muted);
    [RelayCommand] private void ToggleDim() => Switch("dim", Dimmed = !Dimmed);

    private void Switch(string type, bool on)
    {
        Hold(type, on ? 1 : 0);
        _client?.Send(new(type) { On = on });
    }

    [RelayCommand]
    private void Select(string key)
    {
        if (_state?.Targets?.Any(target => target.Key == key) != true) return;
        _selectedKey = _selectedKey == key ? null : key;
        _client?.Send(new("select") { Key = _selectedKey });
        ApplyState();
    }
}

public sealed partial class RemoteTargetItem(RemoteTarget source, bool selected, IRelayCommand<string> select) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Detail), nameof(VolumeText))]
    private RemoteTarget _source = source;
    [ObservableProperty] private bool _isSelected = selected;

    public IRelayCommand<string> Select { get; } = select;
    public string Key => Source.Key;
    public string Name => Source.Name;
    public string Detail => Source.Detail ?? "Ứng dụng";
    public string VolumeText => Source.Volume is { } volume ? $"{Math.Round(volume * 100)}%" : "";

    public void Update(RemoteTarget source, bool selected)
    {
        Source = source;
        IsSelected = selected;
    }
}
