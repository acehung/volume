using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
using VolumeControlApp.Models;
using VolumeControlApp.Services;

namespace VolumeControlApp.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IAudioPlaybackService _audioPlaybackService;
    private readonly ISystemVolumeService _systemVolumeService;
    private readonly IWindowModeService _windowModeService;
    private readonly MusicLibrary _musicLibrary;
    private readonly WebEqualizerService _webEqualizer;
    private readonly WebTabVolumeService _webTabs;
    private readonly ISystemEqualizer? _systemEqualizer;
    private readonly Stopwatch _latency = new();
    private bool _syncingFromSystem;
    private double _preDimVolume = 0.5d;
    private List<EqBand>? _copiedEqBands;
    private bool _systemEqUpdateQueued;
    private bool _systemEqApplied;
    private string? _systemEqOutputId;
    private bool _webStopping;
    private bool _loadingDeviceLists;
    private long _lastDeviceScan;

    public MainViewModel(
        IAudioPlaybackService audioPlaybackService,
        ISystemVolumeService systemVolumeService,
        IWindowModeService windowModeService,
        MusicLibrary musicLibrary,
        WebEqualizerService webEqualizer,
        WebTabVolumeService webTabs,
        ISystemEqualizer? systemEqualizer = null)
    {
        _audioPlaybackService = audioPlaybackService;
        _systemVolumeService = systemVolumeService;
        _windowModeService = windowModeService;
        _musicLibrary = musicLibrary;
        _webEqualizer = webEqualizer;
        _webTabs = webTabs;
        if (SupportsWebEqualizer) _webTabs.Start();
        _systemEqualizer = systemEqualizer;
        OutputDevices = new ObservableCollection<AudioOutputDevice>();
        InputDevices = new ObservableCollection<AudioOutputDevice>();
        Profiles = new ObservableCollection<StudioProfile>();
        EqBands = new ObservableCollection<EqBand>();

        LoadOutputDevices();
        LoadInputDevices();

        Volume = Math.Clamp(
            IsSystemVolumeAvailable ? _systemVolumeService.Volume : Preferences.Default.Get("volume", 0.5d), 0d, 1d);
        IsMuted = IsSystemVolumeAvailable && _systemVolumeService.IsMuted;
        UseKnob = Preferences.Default.Get("useKnob", true);
        IsDarkTheme = Preferences.Default.Get("darkTheme", true);
        EnableMouseDrag = Preferences.Default.Get("enableMouseDrag", true);
        EnableMouseWheel = Preferences.Default.Get("enableMouseWheel", true);
        RotationSensitivity = Preferences.Default.Get("rotationSensitivity", 1.0d);
        StepPercent = Preferences.Default.Get("stepPercent", 1);
        MaxAngleDegrees = Preferences.Default.Get("maxAngleDegrees", 135);
        LedColorHex = Preferences.Default.Get("ledColorHex", "#8065F5");
        KnobSizeMode = Preferences.Default.Get("knobSizeMode", "Standard");
        EnableAnimations = Preferences.Default.Get("enableAnimations", true);
        EnableTransitions = Preferences.Default.Get("enableTransitions", true);
        MiniAlwaysOnTop = Preferences.Default.Get("miniAlwaysOnTop", true);
        EnableFeedbackSound = Preferences.Default.Get("enableFeedbackSound", false);
        TestSoundVolume = Preferences.Default.Get("testSoundVolume", 0.7d);
        StartWithWindows = Preferences.Default.Get("startWithWindows", false);
        MinimizeToTray = Preferences.Default.Get("minimizeToTray", true);
        AutoSavePreferences = Preferences.Default.Get("autoSavePreferences", true);
        LoadAudioTracks();

        LoadProfiles();
        var restoreSystemEq = _systemEqualizer is not null && Preferences.Default.Get("systemEqualizerEnabled", false);
        LoadProfileEqualizer((restoreSystemEq ? ReadSystemEqualizerPreset() : null) ?? SelectedProfile);
        RefreshMixerChannelsInternal();
        IsSystemEqualizerEnabled = restoreSystemEq;
        if (restoreSystemEq)
            ApplySystemEqualizer();
        else if (SupportsWebEqualizer && Preferences.Default.Get("webEqualizerEnabled", false))
            StartWebEqualizer();
        ApplyTheme();
        ApplyPlaybackVolume();
        _audioPlaybackService.SetMuted(IsMuted);
        _audioPlaybackService.PlaybackStateChanged += OnPlaybackStateChanged;
        _systemVolumeService.VolumeChanged += OnSystemVolumeChanged;
        InitializeSmartStudio();
        InitializeRemoteHost();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumePercent), nameof(VolumeText))]
    private double _volume = 0.5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputStateText))]
    private bool _isMuted;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DimButtonText), nameof(DimButtonBackground), nameof(OutputStateText))]
    private bool _isDimmed;

    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _useKnob = true;
    [ObservableProperty] private bool _isDarkTheme = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsDashboardSection), nameof(IsDevicesSection),
        nameof(IsProfilesSection), nameof(IsSettingsSection))]
    private string _activeNavSection = "Dashboard";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEqSubTab), nameof(IsRoomSubTab), nameof(IsMonitoringSubTab))]
    private string _activeStudioSubTab = "EQ";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStandardMode), nameof(CompactButtonText))]
    private bool _isCompactMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudioTab), nameof(IsControlsTab), nameof(IsAppearanceTab), nameof(IsSoundTab), nameof(IsStartupTab))]
    private string _activeSettingsTab = "Audio";

    [ObservableProperty] private AudioOutputDevice? _selectedOutputDevice;
    [ObservableProperty] private AudioOutputDevice? _selectedInputDevice;
    [ObservableProperty] private bool _isLoadingDevices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AudioStatusText), nameof(HasAudioError), nameof(TrackStatusText))]
    private string? _audioError;

    [ObservableProperty] private double _touchLatencyMs;
    [ObservableProperty] private int _gestureCount;

    // Real WASAPI Mixer Channels
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophonePercentText))]
    private bool _isMicrophoneAvailable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophonePercentText))]
    private double _microphoneVolume = 0.5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MusicPercentText))]
    private bool _isMusicAvailable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MusicPercentText))]
    private bool _isMusicMuted;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MusicPercentText))]
    private double _musicVolume;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrowserPercentText))]
    private bool _isBrowserAvailable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrowserPercentText))]
    private bool _isBrowserMuted;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrowserPercentText))]
    private double _browserVolume;

    // Profiles
    [ObservableProperty] private StudioProfile? _selectedProfile;
    [ObservableProperty] private string _activeProfileName = "Studio Reference";
    [ObservableProperty] private string _newProfileName = string.Empty;

    // EQ & Setup Mode
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(SelectedBandFreq), nameof(SelectedBandGain), nameof(SelectedBandQ),
        nameof(SelectedBandFrequencyPosition), nameof(SelectedBandFilterType), nameof(HasSelectedBand), nameof(CanAdjustBandGain))]
    private EqBand? _selectedEqBand;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EqBypassText), nameof(EqBypassBackground))]
    private bool _eqBypassed;

    [ObservableProperty] private string? _eqNoticeText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SystemEqualizerButtonText))]
    private bool _isSystemEqualizerEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EqScopeText))]
    private string? _systemEqualizerStatus;

    [ObservableProperty] private bool _isWebEqualizerEnabled;

    [ObservableProperty] private string? _webPairingCode;
    [ObservableProperty] private string? _webEqualizerStatus;
    [ObservableProperty] private string? _webPairingFeedback;

    // Room / Spatial Audio
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoomChannelSummary))]
    private int _outputChannelCount = 2;

    [ObservableProperty]
    private string _selectedSpeakerCode = "L";

    [ObservableProperty] private IReadOnlySet<string> _adjustableSpeakers = new HashSet<string>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdjustSpeaker), nameof(SelectedSpeakerStatusText))]
    private double? _selectedSpeakerLevel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophoneSignalText))]
    private double _microphonePeak;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophoneSignalText))]
    private bool _hasMicrophoneMeter;

    // Control settings
    [ObservableProperty] private bool _enableMouseDrag = true;
    [ObservableProperty] private bool _enableMouseWheel = true;
    [ObservableProperty] private double _rotationSensitivity = 1.0d;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepDownText), nameof(StepUpText))]
    private int _stepPercent = 1;

    [ObservableProperty] private int _maxAngleDegrees = 135;

    // Appearance settings
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccentColor))]
    private string _ledColorHex = "#8065F5";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KnobDisplaySize))]
    private string _knobSizeMode = "Standard";

    [ObservableProperty] private bool _enableAnimations = true;

    [ObservableProperty]
    private bool _enableTransitions = true;
    [ObservableProperty] private bool _miniAlwaysOnTop = true;

    // Sound settings
    [ObservableProperty] private bool _enableFeedbackSound;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText), nameof(HasSelectedMusic), nameof(SelectedTrackTitle))]
    [NotifyCanExecuteChangedFor(nameof(TogglePlayCommand))]
    private AudioTrack? _selectedTrack;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackStatusText), nameof(PlayButtonText), nameof(CanChooseTrack))]
    [NotifyCanExecuteChangedFor(nameof(ImportMusicCommand))]
    private bool _isPreparingPlayback;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseTrack))]
    [NotifyCanExecuteChangedFor(nameof(TogglePlayCommand))]
    private bool _isImportingMusic;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackStatusText), nameof(PlayButtonText))]
    private bool _isPlaybackPaused;
    [ObservableProperty] private string? _musicImportStatus;
    [ObservableProperty] private double _testSoundVolume = 0.7d;

    // Startup settings
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MinimizeButtonDescription))]
    private bool _minimizeToTray = true;
    [ObservableProperty] private bool _autoSavePreferences = true;

    public int VolumePercent => (int)Math.Round(Volume * 100);
    public string VolumeText => IsMuted ? "MUTE" : (IsDimmed ? $"DIM {VolumePercent}%" : $"{VolumePercent}%");
    public string OutputStateText => IsMuted ? "Đã tắt tiếng" : IsDimmed ? "Đang giảm 20 dB" : "";
    public string MicrophonePercentText => IsMicrophoneAvailable ? $"{(int)Math.Round(MicrophoneVolume * 100)}%" : "N/A";
    public string MusicPercentText => IsMusicMuted ? "Tắt" : IsMusicAvailable ? $"{MusicVolume:P0}" : "—";
    public string BrowserPercentText => IsBrowserMuted ? "Tắt" : IsBrowserAvailable ? $"{BrowserVolume:P0}" : "—";
    public string MicrophoneSignalText => HasMicrophoneMeter ? $"Tín hiệu mic · {MicrophonePeak:P0}" : "Thiết bị chưa cung cấp mức tín hiệu mic";

    public string MuteButtonText => IsMuted ? "Bật tiếng" : "Tắt tiếng";
    public string DimButtonText => IsDimmed ? "Bỏ giảm" : "Giảm 20 dB";
    public Color DimButtonBackground => IsDimmed ? Color.FromArgb("#39BDF2") : Color.FromArgb("#2A2A30");
    public string PlayButtonText => IsPreparingPlayback ? "Đang tải…" : IsPlaying ? "Tạm dừng"
        : IsPlaybackPaused ? "Tiếp tục" : HasSelectedMusic ? "Phát nhạc" : "Phát thử";
    public bool HasSelectedMusic => SelectedTrack?.IsMusic == true;
    public string? SelectedTrackTitle => SelectedTrack?.Title;
    public bool CanChooseTrack => !IsPreparingPlayback && !IsImportingMusic;
    public string TrackStatusText => AudioError ?? (IsPreparingPlayback ? "Đang mở âm thanh…"
        : IsPlaying ? "Đang phát" : IsPlaybackPaused ? "Đã tạm dừng" : "Sẵn sàng phát");
    public string MusicFormatsText => string.Join(" · ", _audioPlaybackService.MusicExtensions.Select(extension => extension[1..].ToUpperInvariant()));
    public Color MuteButtonBackground => IsMuted ? Color.FromArgb("#372C5C") : Color.FromArgb("#2A2A30");
    public Color PlaybackButtonBackground => IsPlaying ? Color.FromArgb("#322C4A") : AccentColor;
    public Color AccentColor => Color.FromArgb(LedColorHex);
    public string ModeText => UseKnob ? "3D KNOB + MIXER" : "SLIDER MODE";
    public string ThemeButtonText => IsDarkTheme ? "Sáng" : "Tối";
    public string SystemVolumeStatusText => IsSystemVolumeAvailable ? "Âm thanh hệ thống" : "Âm thanh trong ứng dụng";
    public string ConnectionStatusText => IsLoadingDevices
        ? "Đang tải thiết bị…"
        : IsSystemVolumeAvailable
            ? (OutputDevices.Count > 0 ? "Đã kết nối WASAPI" : "Không có thiết bị")
            : "Không hỗ trợ";
    public string DefaultDeviceName => OutputDevices.FirstOrDefault(d => d.IsDefault && d.Id is not null)?.Name ?? "Default Output";
    public string VolumeTargetText => IsSystemVolumeAvailable
        ? $"{SelectedOutputDevice?.Name ?? "Thiết bị mặc định"}"
        : "In-App Audio Player";
    public string AudioStatusText => AudioError ?? (IsPlaying ? "PLAYING" : "READY");
    public bool HasAudioError => !string.IsNullOrWhiteSpace(AudioError);
    public bool UseSlider => !UseKnob;
    public bool IsStandardMode => !IsCompactMode;
    public bool IsCompactModeSupported => _windowModeService.IsSupported;
    public string CompactButtonText => IsCompactMode ? "Mở rộng" : "Mini";
    public string MinimizeButtonDescription => MinimizeToTray ? "Thu nhỏ xuống khay hệ thống" : "Thu nhỏ cửa sổ";
    public string StepDownText => $"− {StepPercent}%";
    public string StepUpText => $"+ {StepPercent}%";
    public double KnobDisplaySize => KnobSizeMode switch
    {
        "Compact" => 240d,
        "Large" => 320d,
        _ => 280d
    };

    public bool SupportsEqualizer => _audioPlaybackService.SupportsEqualizer;
    public bool SupportsSystemEqualizer => _systemEqualizer is not null;
    public bool SupportsWebEqualizer => DeviceInfo.Platform == DevicePlatform.WinUI;
    public string SystemEqualizerButtonText => IsSystemEqualizerEnabled ? "Tắt EQ hệ thống" : "Bật EQ hệ thống";
    public string EqScopeText => IsSystemEqualizerEnabled ? "EQ đang được gửi tới thiết bị đầu ra qua Equalizer APO." : (SupportsEqualizer
        ? "EQ áp dụng cho âm thanh phát trong ứng dụng. Chọn pink noise để nghe rõ thay đổi trên nhiều dải tần."
        : "Đồ thị EQ · Thiết bị này chưa hỗ trợ xử lý âm thanh.");
    public string EqBypassText => EqBypassed ? "EQ tắt" : "EQ bật";
    public Color EqBypassBackground => EqBypassed ? Color.FromArgb("#2A2A30") : AccentColor;
    public bool HasSelectedBand => SelectedEqBand is not null;
    public bool CanAdjustBandGain => SelectedEqBand?.FilterType is EqFilterType.Peak or EqFilterType.LowShelf or EqFilterType.HighShelf;
    public bool SelectedBandEnabled
    {
        get => SelectedEqBand?.IsEnabled == true;
        set
        {
            if (SelectedEqBand is null || SelectedEqBand.IsEnabled == value) return;
            SelectedEqBand.IsEnabled = value;
            OnPropertyChanged();
            UpdateEqualizer();
        }
    }
    public string EqResponseSummary
    {
        get
        {
            var filters = EqBypassed ? [] : EqBands.Where(band => band.IsEnabled).Select(EqFilterCoefficients.Create).ToArray();
            var range = Enumerable.Range(0, 121).Select(index =>
            {
                var z = System.Numerics.Complex.FromPolarCoordinates(1, -2 * Math.PI * 20 * Math.Pow(1000, index / 120d) / EqFilterCoefficients.SampleRate);
                return filters.Sum(filter => filter.GainAt(z, z * z));
            }).ToArray();
            var clipped = range.Any(gain => gain < -12 || gain > 12) ? " · Một phần đáp tuyến vượt khung ±12 dB." : "";
            return $"Đường tím là tổng bộ lọc. Dự phòng chống vỡ tiếng −{EqFilterCoefficients.CalculateHeadroom(filters):0.0} dB.{clipped}";
        }
    }

    public double SelectedBandFrequencyPosition
    {
        get => Math.Log10(Math.Clamp(SelectedBandFreq, 20, 20000) / 20) / 3;
        set => SelectedBandFreq = 20 * Math.Pow(1000, Math.Clamp(value, 0, 1));
    }

    public double SelectedBandFreq
    {
        get => SelectedEqBand?.Frequency ?? 1000d;
        set
        {
            if (SelectedEqBand is null) return;
            var frequency = Math.Round(Math.Clamp(value, 20d, 20000d));
            if (SelectedEqBand.Frequency == frequency) return;
            SelectedEqBand.Frequency = frequency;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedBandFrequencyPosition));
            UpdateEqualizer();
        }
    }

    public double SelectedBandGain
    {
        get => SelectedEqBand?.GainDb ?? 0d;
        set
        {
            if (SelectedEqBand is null) return;
            var gain = Math.Round(Math.Clamp(value, -12d, 12d), 1);
            if (SelectedEqBand.GainDb == gain) return;
            SelectedEqBand.GainDb = gain;
            OnPropertyChanged();
            UpdateEqualizer();
        }
    }

    public double SelectedBandQ
    {
        get => SelectedEqBand?.Q ?? 1.0d;
        set
        {
            if (SelectedEqBand is null) return;
            var q = Math.Round(Math.Clamp(value, 0.3d, 8.0d), 2);
            if (SelectedEqBand.Q == q) return;
            SelectedEqBand.Q = q;
            OnPropertyChanged();
            UpdateEqualizer();
        }
    }

    public EqFilterType SelectedBandFilterType
    {
        get => SelectedEqBand?.FilterType ?? EqFilterType.Peak;
        set
        {
            if (SelectedEqBand is null || SelectedEqBand.FilterType == value) return;
            SelectedEqBand.FilterType = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAdjustBandGain));
            UpdateEqualizer();
        }
    }

    public string RoomChannelSummary => OutputChannelCount > 0
        ? $"Thiết bị đầu ra có {OutputChannelCount} kênh · Chọn loa để chỉnh mức âm."
        : "Chưa tìm thấy thiết bị đầu ra hỗ trợ chỉnh từng kênh.";

    public bool CanAdjustSpeaker => SelectedSpeakerLevel.HasValue;
    public string SelectedSpeakerStatusText => SelectedSpeakerLevel is { } level
        ? $"Kênh {SelectedSpeakerCode} · {level:P0}"
        : $"Thiết bị không cung cấp điều chỉnh cho kênh {SelectedSpeakerCode}";

    public double SpeakerVolume
    {
        get => SelectedSpeakerLevel ?? 0;
        set
        {
            if (!CanAdjustSpeaker || Math.Abs(value - SpeakerVolume) < 0.0001) return;
            _systemVolumeService.SetSpeakerVolume(SelectedSpeakerCode, value);
            RefreshSpeakerLevel();
        }
    }

    public bool IsDashboardSection => ActiveNavSection == "Dashboard";
    public bool IsDevicesSection => ActiveNavSection == "Devices";
    public bool IsProfilesSection => ActiveNavSection == "Profiles";
    public bool IsSettingsSection => ActiveNavSection == "Settings";

    public bool IsEqSubTab => ActiveStudioSubTab == "EQ";
    public bool IsRoomSubTab => ActiveStudioSubTab == "Room";
    public bool IsMonitoringSubTab => ActiveStudioSubTab == "Monitoring";

    public bool IsAudioTab => ActiveSettingsTab == "Audio";
    public bool IsControlsTab => ActiveSettingsTab == "Controls";
    public bool IsAppearanceTab => ActiveSettingsTab == "Appearance";
    public bool IsSoundTab => ActiveSettingsTab == "Sound";
    public bool IsStartupTab => ActiveSettingsTab == "Startup";

    public bool IsSystemVolumeAvailable => _systemVolumeService.IsAvailable;
    public string InputDeviceStatus => SelectedInputDevice is { IsAvailable: false } device
        ? $"{device.DisplayName}. Chọn mic khác hoặc kết nối lại thiết bị."
        : InputDevices.Any(device => device.Id is not null && device.IsAvailable)
            ? "Danh sách đầu vào gồm các mic mà Windows nhận được."
            : "Windows chưa nhận được mic đang hoạt động.";
    public string OutputDeviceStatus => SelectedOutputDevice is { IsAvailable: false } device
        ? $"{device.DisplayName}. Tạm phát qua đầu ra mặc định, tự trở lại khi thiết bị sẵn sàng."
        : "Tai nghe dùng jack có thể được Windows gộp chung dưới tên Speakers / Realtek.";
    public string BrowserOutputStatus => "Nhạc web dùng đầu ra của trình duyệt trong Windows. Danh sách Loa / tai nghe áp dụng cho nhạc trong ứng dụng và mixer của thiết bị đó.";
    public ObservableCollection<AudioOutputDevice> OutputDevices { get; }
    public ObservableCollection<AudioOutputDevice> InputDevices { get; }
    public ObservableCollection<StudioProfile> Profiles { get; }
    public ObservableCollection<EqBand> EqBands { get; }

    public IReadOnlyList<int> AvailableStepPercents { get; } = new[] { 1, 2, 5, 10 };
    public IReadOnlyList<int> AvailableMaxAngles { get; } = new[] { 120, 135, 150 };
    public IReadOnlyList<string> AvailableKnobSizes { get; } = new[] { "Compact", "Standard", "Large" };
    public ObservableCollection<AudioTrack> AudioTracks { get; } = new();
    public IReadOnlyList<EqFilterType> AvailableFilterTypes { get; } = Enum.GetValues<EqFilterType>();

    public event EventHandler? EqCurveInvalidated;

    public void NotifyEqBandAdjusted()
    {
        OnPropertyChanged(nameof(SelectedBandFreq));
        OnPropertyChanged(nameof(SelectedBandFrequencyPosition));
        OnPropertyChanged(nameof(SelectedBandGain));
        OnPropertyChanged(nameof(SelectedBandQ));
        OnPropertyChanged(nameof(SelectedBandFilterType));
        UpdateEqualizer();
    }

    partial void OnEqBypassedChanged(bool value) => UpdateEqualizer();

    private void UpdateEqualizer()
    {
        ApplyTestEqualizer();
        if (IsWebEqualizerEnabled)
            _webEqualizer.Update(EqBands, EqBypassed);
        if (IsSystemEqualizerEnabled && !_systemEqUpdateQueued)
            _ = QueueSystemEqualizerUpdateAsync();
        EqCurveInvalidated?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(SelectedBandEnabled));
        if (!_eqSummaryQueued) _ = RefreshEqSummaryAsync();
    }

    private bool _eqSummaryQueued;

    // The sentence below the curve takes hundreds of filter evaluations and cannot be read while a knob is turning.
    private async Task RefreshEqSummaryAsync()
    {
        _eqSummaryQueued = true;
        await Task.Delay(200);
        _eqSummaryQueued = false;
        OnPropertyChanged(nameof(EqResponseSummary));
    }

    partial void OnSelectedEqBandChanged(EqBand? value) => OnPropertyChanged(nameof(SelectedBandEnabled));

    private void ApplyTestEqualizer() => _audioPlaybackService.SetEqualizer(EqBands, EqBypassed || _systemEqApplied);

    [RelayCommand]
    private async Task GetWebPairingCode()
    {
        if (_webStopping)
            return;
        WebPairingFeedback = null;
        if (!IsWebEqualizerEnabled)
        {
            try
            {
                if (IsSystemEqualizerEnabled)
                    DisableSystemEqualizer();
                StartWebEqualizer();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                WebEqualizerStatus = "Không chuyển được từ EQ hệ thống sang EQ web. Hãy tắt EQ hệ thống rồi thử lại.";
            }
        }

        if (!IsWebEqualizerEnabled || WebPairingCode is not { } code)
            return;

        try
        {
#if WINDOWS
            // The code is a credential: keep it out of clipboard history and cloud sync.
            var package = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(code);
            if (!global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(package,
                new() { IsAllowedInHistory = false, IsRoamable = false })) throw new InvalidOperationException();
            global::Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
            await Task.CompletedTask;
#else
            await Clipboard.Default.SetTextAsync(code);
#endif
            WebPairingFeedback = "Đã sao chép mã. Nhấn Ctrl+V trong ô Mã kết nối của tiện ích.";
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            WebPairingFeedback = "Không sao chép tự động được. Bôi đen mã bên trên rồi nhấn Ctrl+C.";
        }
    }

    [RelayCommand]
    private async Task RotateWebPairingCode()
    {
        await StopWebEqualizer();
        StartWebEqualizer();
        WebPairingFeedback = "Đã đổi mã; mã cũ đã thu hồi. Ghép lại tiện ích.";
    }

    private void StartWebEqualizer()
    {
        Preferences.Default.Remove("webEqualizerCode");
        var pairingCode = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        try
        {
            _webEqualizer.Update(EqBands, EqBypassed);
            _webEqualizer.Start(pairingCode);
            WebPairingCode = pairingCode;
            IsWebEqualizerEnabled = true;

            Preferences.Default.Set("webEqualizerEnabled", true);
            RefreshWebEqualizerStatus();
        }
        catch (SocketException error)
        {
            WebEqualizerStatus = error.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? "Cổng 38962 đang được sử dụng. Đóng phiên VolumeControlApp khác rồi thử lại."
                : $"Không mở được kết nối EQ web ({error.SocketErrorCode}).";
        }
    }

    [RelayCommand]
    private async Task StopWebEqualizer()
    {
        _webStopping = true;
        IsWebEqualizerEnabled = false;
        await _webEqualizer.StopAsync();
        _webStopping = false;
        WebPairingCode = null;
        WebPairingFeedback = null;
        WebEqualizerStatus = null;
        Preferences.Default.Set("webEqualizerEnabled", false);
    }

    public void RefreshWebEqualizerStatus()
    {
        if (IsWebEqualizerEnabled)
            WebEqualizerStatus = _webEqualizer.Status;
    }

    private async Task QueueSystemEqualizerUpdateAsync()
    {
        _systemEqUpdateQueued = true;
        await Task.Delay(150);
        _systemEqUpdateQueued = false;
        if (IsSystemEqualizerEnabled)
            ApplySystemEqualizer();
    }

    [RelayCommand]
    private async Task ToggleSystemEqualizer()
    {
        if (_systemEqualizer is null)
            return;

        try
        {
            if (IsSystemEqualizerEnabled)
            {
                DisableSystemEqualizer();
                return;
            }

            if (!_systemEqualizer.IsInstalled)
            {
                SystemEqualizerStatus = "Chưa có Equalizer APO. Cài và chọn đúng loa hoặc tai nghe trong Device Selector.";
                return;
            }

            _systemEqualizer.Connect();
            if (IsWebEqualizerEnabled)
                await StopWebEqualizer();
            IsSystemEqualizerEnabled = true;
            Preferences.Default.Set("systemEqualizerEnabled", true);
            ApplySystemEqualizer();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowSystemEqualizerError(error);
        }
    }

    private void DisableSystemEqualizer()
    {
        _systemEqualizer?.Disable();
        IsSystemEqualizerEnabled = false;
        _systemEqApplied = false;
        SystemEqualizerStatus = null;
        Preferences.Default.Set("systemEqualizerEnabled", false);
        ApplyTestEqualizer();
    }

    private void ApplySystemEqualizer()
    {
        if (_systemEqualizer is null)
            return;

        var deviceId = _systemVolumeService.ActiveOutputDeviceId;
        _systemEqOutputId = deviceId;
        try
        {
            _systemEqualizer.Apply(deviceId, EqBands, EqBypassed);
            if (!_systemEqApplied)
            {
                _systemEqApplied = true;
                ApplyTestEqualizer();
            }

            var preset = new StudioProfile { EqBands = EqBands.ToList(), EqBypassed = EqBypassed };
            Preferences.Default.Set("systemEqualizerPreset", JsonSerializer.Serialize(preset));
            SystemEqualizerStatus = deviceId is null
                ? "EQ hệ thống đang chờ thiết bị đầu ra."
                : EqBypassed
                    ? "EQ hệ thống đang ở chế độ bypass."
                    : "Đã gửi EQ tới Equalizer APO. Thiết bị đầu ra phải được bật trong Device Selector.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowSystemEqualizerError(error);
        }
    }

    private void ShowSystemEqualizerError(Exception error)
    {
        SystemEqualizerStatus = error is InvalidOperationException ? error.Message : "Không ghi được cấu hình Equalizer APO. Kiểm tra quyền ghi hoặc đóng trình chỉnh cấu hình đang mở.";
    }

    private static StudioProfile? ReadSystemEqualizerPreset()
    {
        try { return JsonSerializer.Deserialize<StudioProfile>(Preferences.Default.Get("systemEqualizerPreset", "null")); }
        catch (JsonException) { return null; }
    }

    partial void OnSelectedSpeakerCodeChanged(string value)
    {
        RefreshSpeakerLevel();
        OnPropertyChanged(nameof(SelectedSpeakerStatusText));
    }

    private void RefreshSpeakerLevel()
    {
        SelectedSpeakerLevel = _systemVolumeService.GetSpeakerVolume(SelectedSpeakerCode);
        OnPropertyChanged(nameof(SpeakerVolume));
    }

    private void RefreshRoom()
    {
        string[] speakerCodes = ["L", "R", "C", "LFE", "LS", "RS"];
        var available = speakerCodes.Where(code => _systemVolumeService.GetSpeakerVolume(code).HasValue).ToHashSet();
        if (!AdjustableSpeakers.SetEquals(available))
            AdjustableSpeakers = available;

        RefreshSpeakerLevel();
    }

    public void ConfigureWindow()
    {
        _windowModeService.SetMinimizeToTray(MinimizeToTray);
        _windowModeService.ConfigureMainWindow();
    }
    public void MoveWindowBy(int dx, int dy) => _windowModeService.MoveWindowBy(dx, dy);

    partial void OnVolumeChanging(double value) => _latency.Restart();

    partial void OnVolumeChanged(double value)
    {
        var clamped = Math.Clamp(value, 0, 1);
        var snapped = _syncingFromSystem ? clamped : Math.Round(clamped, 2);
        if (Math.Abs(snapped - value) > 1e-9)
        {
            Volume = snapped;
            return;
        }

        ApplyPlaybackVolume();
        if (IsSystemVolumeAvailable && !_syncingFromSystem)
            _systemVolumeService.SetVolume(snapped);
        SavePref("volume", snapped);
        _latency.Stop();
        TouchLatencyMs = Math.Round(_latency.Elapsed.TotalMilliseconds, 2);
    }

    partial void OnMicrophoneVolumeChanged(double value)
    {
        if (IsMicrophoneAvailable && !_syncingFromSystem)
            _systemVolumeService.SetMicrophoneVolume(value);
    }

    partial void OnMusicVolumeChanged(double value)
    {
        if (IsMusicAvailable && !_syncingFromSystem)
            _systemVolumeService.SetAppChannelVolume("music", value);
    }

    partial void OnBrowserVolumeChanged(double value)
    {
        if (IsBrowserAvailable && !_syncingFromSystem)
            _systemVolumeService.SetAppChannelVolume("browser", value);
    }

    partial void OnSelectedInputDeviceChanged(AudioOutputDevice? value)
    {
        if (_loadingDeviceLists || value is null)
            return;
        _systemVolumeService.SelectInputDevice(value.Id);
        OnPropertyChanged(nameof(InputDeviceStatus));
        RefreshMixerChannelsInternal();
    }

    partial void OnUseKnobChanged(bool value)
    {
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(UseSlider));
        SavePref("useKnob", value);
    }

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(PlaybackButtonBackground));
        OnPropertyChanged(nameof(AudioStatusText));
        OnPropertyChanged(nameof(TrackStatusText));
    }

    partial void OnIsMutedChanged(bool value)
    {
        _audioPlaybackService.SetMuted(value);
        if (IsSystemVolumeAvailable && !_syncingFromSystem)
            _systemVolumeService.SetMuted(value);
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(MuteButtonText));
        OnPropertyChanged(nameof(MuteButtonBackground));
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        ApplyTheme();
        OnPropertyChanged(nameof(ThemeButtonText));
        SavePref("darkTheme", value);
    }

    partial void OnIsCompactModeChanged(bool value) => _windowModeService.SetCompactMode(value, MiniAlwaysOnTop);

    partial void OnMiniAlwaysOnTopChanged(bool value)
    {
        SavePref("miniAlwaysOnTop", value);
        if (IsCompactMode)
            _windowModeService.SetCompactMode(true, value);
    }

    partial void OnEnableMouseDragChanged(bool value) => SavePref("enableMouseDrag", value);
    partial void OnEnableMouseWheelChanged(bool value) => SavePref("enableMouseWheel", value);
    partial void OnRotationSensitivityChanged(double value) => SavePref("rotationSensitivity", Math.Round(value, 2));
    partial void OnStepPercentChanged(int value) => SavePref("stepPercent", value);
    partial void OnMaxAngleDegreesChanged(int value) => SavePref("maxAngleDegrees", value);
    partial void OnLedColorHexChanged(string value)
    {
        SavePref("ledColorHex", value);
        OnPropertyChanged(nameof(PlaybackButtonBackground));
        OnPropertyChanged(nameof(EqBypassBackground));
    }
    partial void OnKnobSizeModeChanged(string value) => SavePref("knobSizeMode", value);
    partial void OnEnableAnimationsChanged(bool value) => SavePref("enableAnimations", value);
    partial void OnEnableTransitionsChanged(bool value) => SavePref("enableTransitions", value);
    partial void OnEnableFeedbackSoundChanged(bool value) => SavePref("enableFeedbackSound", value);
    partial void OnSelectedTrackChanged(AudioTrack? value)
    {
        if (value is null)
            return;

        SavePref("selectedAudioTrack", value.Id);
        IsPlaybackPaused = false;
        AudioError = null;
        if (_audioPlaybackService.IsPlaying)
            _audioPlaybackService.Pause();
    }
    partial void OnTestSoundVolumeChanged(double value)
    {
        SavePref("testSoundVolume", Math.Round(value, 2));
        ApplyPlaybackVolume();
    }
    partial void OnStartWithWindowsChanged(bool value) => SavePref("startWithWindows", value);
    partial void OnMinimizeToTrayChanged(bool value)
    {
        _windowModeService.SetMinimizeToTray(value);
        SavePref("minimizeToTray", value);
    }
    partial void OnAutoSavePreferencesChanged(bool value) => Preferences.Default.Set("autoSavePreferences", value);

    partial void OnSelectedOutputDeviceChanged(AudioOutputDevice? value)
    {
        if (_loadingDeviceLists || value is null)
            return;

        _systemVolumeService.SelectDevice(value.Id);
        OnPropertyChanged(nameof(VolumeTargetText));
        OnPropertyChanged(nameof(OutputDeviceStatus));
        OnSystemVolumeChanged(this, EventArgs.Empty);
        RefreshMixerChannelsInternal();
    }

    [RelayCommand] private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void ToggleDim()
    {
        if (!IsDimmed)
        {
            _preDimVolume = Volume;
            IsDimmed = true;
            if (_systemVolumeService.IsAvailable)
            {
                _systemVolumeService.DimOutput(20);
                OnSystemVolumeChanged(this, EventArgs.Empty);
            }
            else
            {
                Volume = _preDimVolume * 0.1;
            }
        }
        else
        {
            IsDimmed = false;
            Volume = _preDimVolume;
        }
        OnPropertyChanged(nameof(VolumeText));
    }

    [RelayCommand]
    private void ResetVolume()
    {
        IsMuted = false;
        IsDimmed = false;
        Volume = 0.5d;
    }

    [RelayCommand(CanExecute = nameof(CanTogglePlay))]
    private async Task TogglePlay()
    {
        if (_audioPlaybackService.IsPlaying)
        {
            IsPlaybackPaused = true;
            _audioPlaybackService.Pause();
            IsPlaying = false;
            return;
        }

        var track = SelectedTrack;
        if (track is null)
            return;

        try
        {
            AudioError = null;
            IsPreparingPlayback = true;
            IsPlaybackPaused = false;
            await _audioPlaybackService.PlayAsync(track.Source, track.IsMusic);
            IsPlaying = _audioPlaybackService.IsPlaying;
        }
        catch (Exception)
        {
            IsPlaying = false;
            AudioError = track.IsMusic ? $"Không thể phát «{track.Title}». Hãy kiểm tra định dạng tệp." : "Không thể phát âm thanh kiểm tra.";
        }
        finally
        {
            IsPreparingPlayback = false;
        }
    }

    private bool CanTogglePlay() => !IsImportingMusic && SelectedTrack is not null;

    [RelayCommand(CanExecute = nameof(CanImportMusic))]
    private async Task ImportMusic()
    {
        IsImportingMusic = true;
        MusicImportStatus = null;
        try
        {
            var extensions = _audioPlaybackService.MusicExtensions;
            var files = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Chọn tệp nhạc",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = extensions,
                    [DevicePlatform.Android] = ["audio/*"],
                    [DevicePlatform.iOS] = ["public.audio"],
                    [DevicePlatform.MacCatalyst] = ["public.audio"]
                })
            });

            AudioTrack? first = null;
            var added = 0;
            var failed = 0;
            foreach (var file in files ?? [])
            {
                MusicImportStatus = $"Đang thêm «{file.FileName}»…";
                try
                {
                    await using var stream = await file.OpenReadAsync();
                    var track = await _musicLibrary.ImportAsync(file.FileName, stream, extensions);
                    AudioTracks.Add(track);
                    first ??= track;
                    added++;
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                {
                    failed++;
                }
            }

            if (first is not null)
            {
                SelectedTrack = first;
                MusicImportStatus = failed == 0 ? $"Đã thêm {added} bài." : $"Đã thêm {added} bài. Không đọc được {failed} tệp.";
            }
            else if (failed > 0)
            {
                MusicImportStatus = "Không thêm được tệp đã chọn. Hãy kiểm tra định dạng và quyền đọc tệp.";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            MusicImportStatus = "Không mở được bộ chọn nhạc.";
        }
        finally
        {
            IsImportingMusic = false;
        }
    }

    private bool CanImportMusic() => !IsPreparingPlayback;

    private void LoadAudioTracks()
    {
        foreach (var source in _audioPlaybackService.TestSources)
        {
            var title = source == "sample.wav" ? "Âm thử mặc định" : source;
            AudioTracks.Add(new AudioTrack(source, title, source, IsMusic: false));
        }

        try
        {
            foreach (var track in _musicLibrary.Load(_audioPlaybackService.MusicExtensions))
                AudioTracks.Add(track);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MusicImportStatus = "Không đọc được thư viện nhạc đã lưu.";
        }

        var previous = Preferences.Default.Get("selectedTestSound", "sample.wav");
        var selection = Preferences.Default.Get("selectedAudioTrack", previous);
        SelectedTrack = AudioTracks.FirstOrDefault(track => track.Id == selection) ?? AudioTracks[0];
    }

    [RelayCommand] private void SelectNavSection(string section) => ActiveNavSection = section;
    [RelayCommand]
    private void SelectStudioSubTab(string tab)
    {
        ActiveStudioSubTab = tab;
        if (IsRoomSubTab)
            RefreshRoom();
        if (IsMonitoringSubTab)
            RefreshMicrophoneMeter();
    }
    [RelayCommand] private void ToggleMode() => UseKnob = !UseKnob;
    [RelayCommand] private void ToggleTheme() => IsDarkTheme = !IsDarkTheme;
    [RelayCommand] private void ToggleSettings() => ActiveNavSection = IsSettingsSection ? "Dashboard" : "Settings";
    [RelayCommand] private void CloseSettings() => ActiveNavSection = "Dashboard";
    [RelayCommand] private void SelectSettingsTab(string tab) => ActiveSettingsTab = tab;
    [RelayCommand] private void ToggleCompactMode() => IsCompactMode = !IsCompactMode;
    [RelayCommand] private void SelectLedColor(string hex) => LedColorHex = hex;
    [RelayCommand] private void SelectKnobSize(string size) => KnobSizeMode = size;
    [RelayCommand] private void SelectStepPercent(int step) => StepPercent = step;
    [RelayCommand] private void SelectMaxAngle(int angle) => MaxAngleDegrees = angle;
    [RelayCommand] private void MinimizeWindow() => _windowModeService.MinimizeWindow(MinimizeToTray);
    [RelayCommand] private void CloseWindow() => _windowModeService.CloseWindow();

    // EQ & Setup Mode Commands
    [RelayCommand] private void ToggleEqBypass() => EqBypassed = !EqBypassed;

    [RelayCommand]
    private void AddEqBand()
    {
        if (EqBands.Count >= 8) return;
        var band = new EqBand { Frequency = 1000, GainDb = 0, Q = 1.2, FilterType = EqFilterType.Peak };
        EqBands.Add(band);
        SelectedEqBand = band;
        UpdateEqualizer();
    }

    [RelayCommand]
    private void RemoveSelectedEqBand()
    {
        if (SelectedEqBand is null || EqBands.Count <= 1) return;
        EqBands.Remove(SelectedEqBand);
        SelectedEqBand = EqBands.FirstOrDefault();
        UpdateEqualizer();
    }

    [RelayCommand]
    private void ResetEq()
    {
        LoadDefaultEqBands();
        EqBypassed = false;
        EqNoticeText = null;
        UpdateEqualizer();
    }

    [RelayCommand]
    private void CopyEqSettings()
    {
        _copiedEqBands = EqBands.Select(b => b.Clone()).ToList();
        EqNoticeText = $"Đã copy {_copiedEqBands.Count} điểm EQ";
    }

    [RelayCommand]
    private void PasteEqSettings()
    {
        if (_copiedEqBands is null || _copiedEqBands.Count == 0) return;
        EqBands.Clear();
        foreach (var b in _copiedEqBands)
            EqBands.Add(b.Clone());
        SelectedEqBand = EqBands.FirstOrDefault();
        EqNoticeText = "Đã dán cấu hình EQ";
        UpdateEqualizer();
    }

    [RelayCommand]
    private void SaveEqPreset()
    {
        if (SelectedProfile is not null)
        {
            SelectedProfile.EqBypassed = EqBypassed;
            SelectedProfile.EqBands = EqBands.Select(b => b.Clone()).ToList();
            SaveProfiles();
            EqNoticeText = $"Đã lưu EQ vào Profile '{SelectedProfile.Name}'";
        }
    }

    // Profile Manager Commands
    [RelayCommand]
    private void ApplyProfile(StudioProfile? profile)
    {
        if (profile is null) return;
        SelectedProfile = profile;
        ActiveProfileName = profile.Name;
        Volume = Math.Clamp(profile.MasterVolume, 0d, 1d);
        StepPercent = profile.StepPercent;
        LedColorHex = profile.LedColorHex;
        LoadProfileEqualizer(profile);
        MicrophoneVolume = Math.Clamp(profile.MicrophoneVolume, 0, 1);
        _systemVolumeService.SetMicrophoneVolume(MicrophoneVolume);
        foreach (var app in profile.AppVolumes) _systemVolumeService.SetAppChannelVolume(app.Key, app.Value);
        OnManualProfileApplied();
        Preferences.Default.Set("activeStudioProfileId", profile.Id);
    }

    [RelayCommand]
    private void CreateProfile()
    {
        var name = string.IsNullOrWhiteSpace(NewProfileName)
            ? $"Profile {Profiles.Count + 1}"
            : NewProfileName.Trim();
        var created = new StudioProfile
        {
            Name = name,
            MicrophoneVolume = MicrophoneVolume,
            AppVolumes = CaptureApplicationVolumes(),
            MasterVolume = Volume,
            StepPercent = StepPercent,
            LedColorHex = LedColorHex,
            EqBypassed = EqBypassed,
            EqBands = EqBands.Select(b => b.Clone()).ToList()
        };
        Profiles.Add(created);
        NewProfileName = string.Empty;
        ApplyProfile(created);
        SaveProfiles();
    }

    [RelayCommand]
    private void DuplicateProfile(StudioProfile? profile)
    {
        var src = profile ?? SelectedProfile;
        if (src is null) return;
        var copy = new StudioProfile
        {
            Name = $"{src.Name} (Copy)",
            MicrophoneVolume = src.MicrophoneVolume,
            AppVolumes = new(src.AppVolumes),
            MasterVolume = src.MasterVolume,
            StepPercent = src.StepPercent,
            LedColorHex = src.LedColorHex,
            EqBypassed = src.EqBypassed,
            EqBands = src.EqBands.Select(b => b.Clone()).ToList()
        };
        Profiles.Add(copy);
        ApplyProfile(copy);
        SaveProfiles();
    }

    [RelayCommand]
    private void RenameSelectedProfile()
    {
        if (SelectedProfile is null || string.IsNullOrWhiteSpace(NewProfileName)) return;
        SelectedProfile.Name = NewProfileName.Trim();
        ActiveProfileName = SelectedProfile.Name;
        NewProfileName = string.Empty;
        var idx = Profiles.IndexOf(SelectedProfile);
        if (idx >= 0)
        {
            var item = SelectedProfile;
            Profiles.RemoveAt(idx);
            Profiles.Insert(idx, item);
            SelectedProfile = item;
        }
        SaveProfiles();
    }

    [RelayCommand]
    private void DeleteProfile(StudioProfile? profile)
    {
        var target = profile ?? SelectedProfile;
        if (target is null || target.IsDefault || Profiles.Count <= 1) return;
        Profiles.Remove(target);
        if (SelectedProfile == target)
            ApplyProfile(Profiles[0]);
        SaveProfiles();
    }

    [RelayCommand]
    private void SaveCurrentToSelectedProfile()
    {
        if (SelectedProfile is null) return;
        SaveCurrentToProfile(SelectedProfile);
    }

    private void SaveCurrentToProfile(StudioProfile profile)
    {
        profile.MicrophoneVolume = MicrophoneVolume;
        profile.AppVolumes = CaptureApplicationVolumes();
        profile.MasterVolume = Volume;
        profile.StepPercent = StepPercent;
        profile.LedColorHex = LedColorHex;
        profile.EqBypassed = EqBypassed;
        profile.EqBands = EqBands.Select(b => b.Clone()).ToList();
        SaveProfiles();
    }

    [RelayCommand] private void StepDown() => Volume = Math.Clamp(Volume - StepPercent / 100d, 0d, 1d);
    [RelayCommand] private void StepUp() => Volume = Math.Clamp(Volume + StepPercent / 100d, 0d, 1d);
    [RelayCommand] private void Step(string delta) => Volume = Math.Clamp(
        Volume + double.Parse(delta, CultureInfo.InvariantCulture) / 100d, 0, 1);

    [RelayCommand] private void RefreshMixerChannels() => RefreshMixerChannelsInternal();

    [RelayCommand]
    private void RefreshOutputDevices()
    {
        IsLoadingDevices = true;
        OnPropertyChanged(nameof(ConnectionStatusText));
        try
        {
            LoadOutputDevices();
            LoadInputDevices();
            RefreshMixerChannelsInternal();
            OnPropertyChanged(nameof(DefaultDeviceName));
            OnPropertyChanged(nameof(VolumeTargetText));
        }
        finally
        {
            IsLoadingDevices = false;
            OnPropertyChanged(nameof(ConnectionStatusText));
        }
    }

    public void RegisterGesture() => GestureCount++;

    private void LoadDefaultEqBands()
    {
        EqBands.Clear();
        EqBands.Add(new EqBand { Frequency = 80, Q = 0.9, FilterType = EqFilterType.LowShelf });
        EqBands.Add(new EqBand { Frequency = 350, Q = 1.2 });
        EqBands.Add(new EqBand { Frequency = 2200 });
        EqBands.Add(new EqBand { Frequency = 10000, Q = 0.8, FilterType = EqFilterType.HighShelf });
        SelectedEqBand = EqBands[0];
    }

    private void LoadProfileEqualizer(StudioProfile? profile)
    {
        if (profile?.EqBands is { Count: > 0 } bands)
        {
            EqBands.Clear();
            foreach (var band in bands.Take(8))
                EqBands.Add(band.Clone());
            SelectedEqBand = EqBands[0];
        }
        else
        {
            LoadDefaultEqBands();
        }

        EqBypassed = profile?.EqBypassed == true;
        EqNoticeText = null;
        UpdateEqualizer();
    }

    private void LoadProfiles()
    {
        Profiles.Clear();
        var json = Preferences.Default.Get("studioProfilesJson", string.Empty);
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<List<StudioProfile>>(json);
                if (loaded is { Count: > 0 })
                {
                    foreach (var p in loaded) Profiles.Add(p);
                    var activeProfileId = Preferences.Default.Get("activeStudioProfileId", string.Empty);
                    SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == activeProfileId) ?? Profiles[0];
                    ActiveProfileName = SelectedProfile.Name;
                    return;
                }
            }
            catch { }
        }

        Profiles.Add(new StudioProfile { Name = "Studio Reference", IsDefault = true, MasterVolume = 0.65, StepPercent = 1, LedColorHex = "#8065F5" });
        Profiles.Add(new StudioProfile { Name = "Night Mode", MasterVolume = 0.25, StepPercent = 1, LedColorHex = "#39BDF2" });
        Profiles.Add(new StudioProfile { Name = "Cinema Boost", MasterVolume = 0.85, StepPercent = 2, LedColorHex = "#8065F5" });
        SelectedProfile = Profiles[0];
        ActiveProfileName = SelectedProfile.Name;
    }

    private void SaveProfiles()
    {
        try
        {
            var json = JsonSerializer.Serialize(Profiles.ToList());
            Preferences.Default.Set("studioProfilesJson", json);
        }
        catch { }
    }

    public void RefreshMicrophoneMeter()
    {
        var peak = _systemVolumeService.MicrophonePeak;
        HasMicrophoneMeter = peak.HasValue;
        MicrophonePeak = Math.Clamp(peak ?? 0, 0, 1);
    }

    private IReadOnlyList<AudioMixerChannel> _lastChannels = [];

    public void RefreshMixerChannelsInternal()
    {
        RefreshOutputRouting();

        _syncingFromSystem = true;
        try
        {
            OutputChannelCount = _systemVolumeService.OutputChannelCount;
            if (IsRoomSubTab)
                RefreshRoom();
            IsMicrophoneAvailable = _systemVolumeService.IsMicrophoneAvailable;
            MicrophoneVolume = IsMicrophoneAvailable ? Math.Clamp(_systemVolumeService.MicrophoneVolume, 0d, 1d) : 0d;

            var channels = _lastChannels = _systemVolumeService.GetAppChannels();
            var music = channels.FirstOrDefault(c => c.Key == "music");
            var browser = channels.FirstOrDefault(c => c.Key == "browser");

            IsMusicAvailable = music?.IsAvailable == true;
            IsMusicMuted = music?.IsMuted == true;
            MusicVolume = IsMusicAvailable ? Math.Clamp(music!.Volume, 0d, 1d) : 0d;

            IsBrowserAvailable = browser?.IsAvailable == true;
            IsBrowserMuted = browser?.IsMuted == true;
            BrowserVolume = IsBrowserAvailable ? Math.Clamp(browser!.Volume, 0d, 1d) : 0d;
        }
        finally
        {
            _syncingFromSystem = false;
        }
    }

    public void RefreshOutputRouting(bool scanDevices = true)
    {
        if (scanDevices && Environment.TickCount64 - _lastDeviceScan > 2000)
        {
            _lastDeviceScan = Environment.TickCount64;
            LoadOutputDevices();
            LoadInputDevices();
        }
        var oldDeviceId = _systemVolumeService.ActiveOutputDeviceId;
        _systemVolumeService.RefreshOutputDevice();
        var deviceId = _systemVolumeService.ActiveOutputDeviceId;
        _audioPlaybackService.SetOutputDevice(deviceId);
        OnPropertyChanged(nameof(IsSystemVolumeAvailable));
        OnPropertyChanged(nameof(SystemVolumeStatusText));
        OnPropertyChanged(nameof(ConnectionStatusText));
        OnPropertyChanged(nameof(VolumeTargetText));
        if (oldDeviceId != deviceId)
            OnSystemVolumeChanged(this, EventArgs.Empty);

        if (IsSystemEqualizerEnabled && !string.Equals(_systemEqOutputId, deviceId, StringComparison.OrdinalIgnoreCase))
            ApplySystemEqualizer();
    }

    private void LoadOutputDevices()
    {
        var devices = _systemVolumeService.GetOutputDevices();
        var list = new List<AudioOutputDevice> { new(null, "Theo đầu ra mặc định của Windows") };
        list.AddRange(devices);
        UpdateDeviceList(OutputDevices, list, _systemVolumeService.SelectedDeviceId, isInput: false);
    }

    private void LoadInputDevices()
    {
        var list = new List<AudioOutputDevice> { new(null, "Theo mic mặc định của Windows") };
        list.AddRange(_systemVolumeService.GetInputDevices());
        UpdateDeviceList(InputDevices, list, _systemVolumeService.SelectedInputDeviceId, isInput: true);
    }

    private void UpdateDeviceList(ObservableCollection<AudioOutputDevice> target, List<AudioOutputDevice> devices,
        string? selectedId, bool isInput)
    {
        if (selectedId is not null && devices.All(device => device.Id != selectedId))
        {
            var previous = target.FirstOrDefault(device => device.Id == selectedId);
            devices.Add(new AudioOutputDevice(selectedId, previous?.Name ?? "Thiết bị đã chọn", false, AudioDeviceAvailability.NotPresent));
        }
        if (target.SequenceEqual(devices))
            return;

        _loadingDeviceLists = true;
        try
        {
            target.Clear();
            foreach (var device in devices)
                target.Add(device);
            var selection = target.FirstOrDefault(device => device.Id == selectedId) ?? target[0];
            if (isInput)
                SelectedInputDevice = selection;
            else
                SelectedOutputDevice = selection;
        }
        finally { _loadingDeviceLists = false; }
        OnPropertyChanged(isInput ? nameof(InputDeviceStatus) : nameof(OutputDeviceStatus));
    }

    private void ApplyPlaybackVolume() =>
        _audioPlaybackService.SetVolume(Math.Clamp((_systemVolumeService.IsAvailable ? 1 : Volume) * TestSoundVolume, 0d, 1d));

    // Every Preferences write rewrites the whole settings file, so slider and knob movements are saved once they settle.
    private readonly Dictionary<string, double> _pendingPreferences = [];
    private IDispatcherTimer? _preferenceTimer;
    private void SaveSoon(string key, double value)
    {
        if (Application.Current?.Dispatcher is not { } dispatcher) { Preferences.Default.Set(key, value); return; }
        _pendingPreferences[key] = value;
        if (_preferenceTimer is null)
        {
            _preferenceTimer = dispatcher.CreateTimer();
            _preferenceTimer.Interval = TimeSpan.FromMilliseconds(400);
            _preferenceTimer.IsRepeating = false;
            _preferenceTimer.Tick += (_, _) => FlushPreferences();
        }
        _preferenceTimer.Stop();
        _preferenceTimer.Start();
    }
    public void FlushPreferences()
    {
        _preferenceTimer?.Stop();
        foreach (var (key, value) in _pendingPreferences) Preferences.Default.Set(key, value);
        _pendingPreferences.Clear();
    }

    private void SavePref<T>(string key, T value)
    {
        if (!AutoSavePreferences) return;
        switch (value)
        {
            case double d: SaveSoon(key, d); break;
            case bool b: Preferences.Default.Set(key, b); break;
            case int i: Preferences.Default.Set(key, i); break;
            case string s: Preferences.Default.Set(key, s); break;
        }
    }

    private void OnPlaybackStateChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            IsPlaying = _audioPlaybackService.IsPlaying;
            AudioError = _audioPlaybackService.PlaybackError;
        });

    private void OnSystemVolumeChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!IsSystemVolumeAvailable) return;
            _syncingFromSystem = true;
            try
            {
                Volume = Math.Clamp(_systemVolumeService.Volume, 0d, 1d);
                IsMuted = _systemVolumeService.IsMuted;
            }
            finally
            {
                _syncingFromSystem = false;
            }
        });
    }

    private void ApplyTheme()
    {
        if (Application.Current is { } app)
            app.UserAppTheme = IsDarkTheme ? AppTheme.Dark : AppTheme.Light;
    }
}
