using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Storage;
using VolumeControlApp.Models;
using VolumeControlApp.Services;

namespace VolumeControlApp.ViewModels;
public partial class MainViewModel
{
    [ObservableProperty] private bool _smartProfilesEnabled;
    [ObservableProperty] private string _smartProfileStatus = "Tự chuyển profile đang tắt";
    [ObservableProperty] private string _ruleName = "Custom rule";
    [ObservableProperty] private string _ruleProcesses = "";
    [ObservableProperty] private int _ruleStartHour;
    [ObservableProperty] private int _ruleEndHour;
    [ObservableProperty] private bool _ruleForegroundOnly = true;
    [ObservableProperty] private StudioProfile? _ruleTargetProfile;
    [ObservableProperty] private SmartProfileRule? _selectedSmartRule;
    [ObservableProperty] private bool _visualizerEnabled = true;
    [ObservableProperty] private string _visualizerMode = "Circular";
    [ObservableProperty] private AudioAnalysisFrame _audioFrame = AudioAnalysisFrame.Silent;
    [ObservableProperty] private string _visualizerStatus = "Chưa có tín hiệu";
    [ObservableProperty] private double _visualizerSensitivity = 1;
    [ObservableProperty] private double _visualizerSmoothing = .65;
    [ObservableProperty] private int _visualizerFps = 20;
    public IReadOnlyList<AudioMixerChannel> ApplicationChannels => _systemVolumeService.GetAppChannels();
    public IReadOnlyList<string> ActiveAppNames => _systemVolumeService.GetActiveAudioProcesses().Order().ToArray();
    public void SetApplicationVolume(string key, double value) => _systemVolumeService.SetAppChannelVolume(key, value);
    private HashSet<string> _lastActiveProcesses = new(StringComparer.OrdinalIgnoreCase);
    private long _lastStudioCheck;
    private bool _visualsActive = true;
    private bool _followProfileApplications;
    [ObservableProperty] private string _knobMaterial = "Aluminum";
    [ObservableProperty] private bool _beatLedEnabled = true;
    [ObservableProperty] private bool _limitFeedbackEnabled = true;
    [ObservableProperty] private double _beatLevel;
    public ObservableCollection<SmartProfileRule> SmartRules { get; } = new();
    // Android hands out one mixed channel, so left and right cannot be told apart there.
    public string[] VisualizerModes { get; } = OperatingSystem.IsAndroid() ? ["Circular", "Bars", "Wave", "Bass"] : ["Circular", "Bars", "Wave", "Bass", "Stereo"];
    public string[] KnobMaterials { get; } = ["Aluminum", "Carbon", "Glass", "Black"];
    public int[] RuleHours { get; } = Enumerable.Range(0, 24).ToArray();
    private IDispatcherTimer? _studioTimer;
    private string? _candidateRuleId, _autoRuleId, _previousManualProfile;
    private int _candidateTicks;
    private bool _applyingAutomaticProfile;
    private DateTime _smartPausedUntil;
#if WINDOWS
    private readonly Platforms.Windows.WindowsLoopbackAnalyzer _loopbackAnalyzer = new();
#elif ANDROID
    private const int IdleInterval = 400;
    private readonly Platforms.Android.AndroidPlaybackAnalyzer _playbackAnalyzer = new();
    /// <summary>Android protects playing sound with the microphone permission; it is asked for only when the user taps the button.</summary>
    [ObservableProperty] private bool _needsAudioPermission;
    private static bool CanReadPlayback => AndroidX.Core.Content.ContextCompat.CheckSelfPermission(Android.App.Application.Context, Android.Manifest.Permission.RecordAudio) == Android.Content.PM.Permission.Granted;

    [RelayCommand]
    private async Task AllowVisualizerAsync()
    {
        var status = await Permissions.RequestAsync<Permissions.Microphone>();
        // After two refusals Android no longer shows the question; only its settings can change it.
        if (status != PermissionStatus.Granted && !Permissions.ShouldShowRationale<Permissions.Microphone>()) AppInfo.Current.ShowSettingsUI();
        StudioTick();
    }
#else
    public bool NeedsAudioPermission => false;
    public IRelayCommand AllowVisualizerCommand { get; } = new RelayCommand(() => { });
#endif
#if WINDOWS
    public bool NeedsAudioPermission => false;
    public IRelayCommand AllowVisualizerCommand { get; } = new RelayCommand(() => { });
#endif
    private void InitializeSmartStudio()
    {
        SmartProfilesEnabled = Preferences.Default.Get("smartProfilesEnabled", false);
        VisualizerEnabled = Preferences.Default.Get("visualizerEnabled", true);
        VisualizerMode = Preferences.Default.Get("visualizerMode", "Circular");
        VisualizerSensitivity = Preferences.Default.Get("visualizerSensitivity", 1d);
        VisualizerSmoothing = Preferences.Default.Get("visualizerSmoothing", .65d);
        VisualizerFps = Preferences.Default.Get("visualizerFps", 20);
        KnobMaterial = Preferences.Default.Get("knobMaterial", "Aluminum");
        BeatLedEnabled = Preferences.Default.Get("beatLedEnabled", !OperatingSystem.IsAndroid()); // redraws the 3D knob all the time, which drains a phone
        LimitFeedbackEnabled = Preferences.Default.Get("limitFeedbackEnabled", true);
        try
        {
            var rules = JsonSerializer.Deserialize<List<SmartProfileRule>>(Preferences.Default.Get("smartRulesJson", "[]"));
            foreach (var rule in rules ?? []) SmartRules.Add(rule);
        }
        catch { SmartProfileStatus = "Không thể đọc rules đã lưu"; }
        if (!Preferences.Default.Get("smartDefaultsSeeded", false))
        {
            AddBuiltIn("Gaming", "Game", .7, "#5AE2B7", "valorant,cs2,dota2,leagueoflegends,fortnite,overwatch,minecraft", 0, 0, true, .55);
            AddBuiltIn("Music", "Music", .55, "#8065F5", "spotify,vlc,foobar2000,aimp,applemusic,music.ui", 0, 0, false, .6);
            AddBuiltIn("Meeting", "Meeting", .45, "#39BDF2", "teams,ms-teams,zoom,webex,ciscocollabhost", 0, 0, false, .85);
            AddBuiltIn("Night", "Night", .2, "#8CA9DB", "", 22, 7, false, .5);
            var priority = new[] { "Meeting", "Gaming", "Night", "Music" };
            var ordered = SmartRules.OrderBy(r => Array.IndexOf(priority, r.Name)).ToList();
            SmartRules.Clear(); foreach (var rule in ordered) SmartRules.Add(rule);
            SaveProfiles(); SaveSmartRules(); Preferences.Default.Set("smartDefaultsSeeded", true);
        }
        RuleTargetProfile = SelectedProfile;
    }
    private void AddBuiltIn(string ruleName, string profileName, double volume, string color, string processes, int start, int end, bool foreground, double microphone)
    {
        var profile = Profiles.FirstOrDefault(p => p.Name == profileName);
        if (profile is null)
        {
            profile = new StudioProfile { Name = profileName, MasterVolume = volume, LedColorHex = color, MicrophoneVolume = microphone,
                AppVolumes = new() { ["music"] = profileName == "Meeting" ? .15 : .7, ["browser"] = profileName == "Meeting" ? .35 : .65 },
                EqBands = [new() { Frequency = 80, GainDb = profileName == "Music" ? 3 : profileName == "Night" ? -4 : 0, FilterType = EqFilterType.LowShelf }, new() { Frequency = 2200, GainDb = profileName == "Meeting" ? 3 : 0 }] };
            Profiles.Add(profile);
        }
        SmartRules.Add(new() { Name = ruleName, ProfileId = profile.Id, ProcessNames = processes, StartHour = start, EndHour = end, ForegroundOnly = foreground });
    }
    public void StartStudioMonitoring()
    {
        if (_studioTimer is null)
        {
            _studioTimer = Application.Current!.Dispatcher.CreateTimer();
            _studioTimer.Interval = TimeSpan.FromMilliseconds(1000d / 30);
            _studioTimer.Tick += (_, _) => StudioTick();
        }
        _studioTimer.Start();
    }
    /// <summary>False while nothing that shows audio is on screen; capture stops and only the one-second profile check runs.</summary>
    public void SetVisualsActive(bool active)
    {
        if (_visualsActive == active) return;
        _visualsActive = active;
        StudioTick();
    }
    private bool IsAnalyzing => _visualsActive && (VisualizerEnabled || (BeatLedEnabled && EnableAnimations));
    public void StopStudioMonitoring()
    {
        _studioTimer?.Stop();
#if WINDOWS
        _loopbackAnalyzer.Dispose();
#elif ANDROID
        _playbackAnalyzer.Dispose();
#endif
        AudioFrame = AudioAnalysisFrame.Silent; BeatLevel = 0;
    }
    private void StudioTick()
    {
#if WINDOWS
        var now = Environment.TickCount64;
        if (IsAnalyzing)
        {
            if (now - _lastStudioCheck >= 1000 || !_loopbackAnalyzer.IsRunning) _loopbackAnalyzer.Start(_systemVolumeService.ActiveOutputDeviceId);
            AudioFrame = SmoothFrame(_loopbackAnalyzer.ReadFrame());
            BeatLevel = BeatLedEnabled && EnableAnimations ? AudioFrame.Bass : 0;
            VisualizerStatus = _loopbackAnalyzer.Status;
        }
        else { _loopbackAnalyzer.Dispose(); AudioFrame = AudioAnalysisFrame.Silent; BeatLevel = 0; if (_visualsActive) VisualizerStatus = "Visualizer đang tắt"; }
#elif ANDROID
        var now = Environment.TickCount64;
        NeedsAudioPermission = VisualizerEnabled && _visualsActive && !CanReadPlayback;
        if (IsAnalyzing && CanReadPlayback)
        {
            AudioFrame = SmoothFrame(_playbackAnalyzer.ReadFrame());
            BeatLevel = BeatLedEnabled && EnableAnimations ? AudioFrame.Bass : 0;
            VisualizerStatus = _playbackAnalyzer.Status;
        }
        else
        {
            _playbackAnalyzer.Dispose(); AudioFrame = AudioAnalysisFrame.Silent; BeatLevel = 0;
            if (_visualsActive) VisualizerStatus = NeedsAudioPermission ? "App không ghi âm và không gửi âm thanh đi đâu." : "Visualizer đang tắt";
        }
#else
        var now = Environment.TickCount64;
        VisualizerStatus = "Visualizer chưa hỗ trợ thiết bị này";
#endif
        if (now - _lastStudioCheck >= 990) { _lastStudioCheck = now; ApplyProfileToNewSessions(); EvaluateSmartProfiles(); }
#if WINDOWS
        var interval = TimeSpan.FromMilliseconds(IsAnalyzing ? 1000 / Math.Clamp(VisualizerFps, 10, 30) : 1000);
#elif ANDROID
        // Android refreshes the captured sound 20 times a second; while it is quiet a few looks are enough.
        var interval = TimeSpan.FromMilliseconds(!IsAnalyzing ? 1000 : _playbackAnalyzer.IsRunning || !ReferenceEquals(AudioFrame, AudioAnalysisFrame.Silent) ? 1000 / Math.Clamp(VisualizerFps, 10, 20) : IdleInterval);
#else
        var interval = TimeSpan.FromSeconds(1);
#endif
        if (_studioTimer is not null && _studioTimer.Interval != interval) _studioTimer.Interval = interval;
    }
    private void ApplyProfileToNewSessions()
    {
        if (!_followProfileApplications || SelectedProfile is null) return;
        var active = _systemVolumeService.GetActiveAudioProcesses();
        var started = active.Except(_lastActiveProcesses).ToList();
        foreach (var app in SelectedProfile.AppVolumes)
        {
            var process = app.Key.StartsWith("process:", StringComparison.OrdinalIgnoreCase) ? app.Key[8..] : app.Key;
            if (started.Any(p => app.Key is "music" or "browser" || p.Equals(process, StringComparison.OrdinalIgnoreCase)))
                _systemVolumeService.SetAppChannelVolume(app.Key, app.Value);
        }
        _lastActiveProcesses = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
    }
    private void EvaluateSmartProfiles()
    {
        if (!SmartProfilesEnabled) { SmartProfileStatus = "Tự chuyển profile đang tắt"; return; }
        if (DateTime.Now < _smartPausedUntil) { SmartProfileStatus = $"Tạm dừng đến {_smartPausedUntil:HH:mm}"; return; }
        var foreground = SmartProfileMatcher.ForegroundProcess();
        var active = _systemVolumeService.GetActiveAudioProcesses();
        // First matching rule wins. Custom rules are inserted first.
        var matches = SmartRules.Where(r => SmartProfileMatcher.Matches(r, foreground, active, DateTime.Now.Hour) && Profiles.Any(p => p.Id == r.ProfileId)).ToList();
        var match = matches.FirstOrDefault();
        if (_candidateRuleId != match?.Id) { _candidateRuleId = match?.Id; _candidateTicks = 0; }
        if (++_candidateTicks < 3) return;
        if (_autoRuleId == match?.Id) { SmartProfileStatus = match is null ? "Đang theo dõi ứng dụng và giờ" : $"Auto · {match.Name}"; return; }
        if (match is not null)
        {
            if (_autoRuleId is null) _previousManualProfile = SelectedProfile?.Id;
            _applyingAutomaticProfile = true;
            try { ApplyProfile(Profiles.First(p => p.Id == match.ProfileId)); }
            finally { _applyingAutomaticProfile = false; }
            _autoRuleId = match.Id;
            SmartProfileStatus = $"Auto · {match.Name}";
        }
        else
        {
            _autoRuleId = null;
            var previous = Profiles.FirstOrDefault(p => p.Id == _previousManualProfile);
            if (previous is not null) { _applyingAutomaticProfile = true; try { ApplyProfile(previous); } finally { _applyingAutomaticProfile = false; } }
            SmartProfileStatus = "Đã trở về profile thủ công";
        }
    }
    private Dictionary<string, double> CaptureApplicationVolumes() => _systemVolumeService.GetAppChannels().Where(c => c.IsAvailable && c.Key.StartsWith("process:", StringComparison.OrdinalIgnoreCase)).ToDictionary(c => c.Key, c => c.Volume, StringComparer.OrdinalIgnoreCase);
    private void OnManualProfileApplied()
    {
        _followProfileApplications = true;
        _lastActiveProcesses = new HashSet<string>(_systemVolumeService.GetActiveAudioProcesses(), StringComparer.OrdinalIgnoreCase);
        if (!_applyingAutomaticProfile && SmartProfilesEnabled) { _smartPausedUntil = DateTime.Now.AddMinutes(30); _autoRuleId = null; _previousManualProfile = SelectedProfile?.Id; SmartProfileStatus = "Chọn thủ công · tạm dừng tự chuyển 30 phút"; }
    }
    [RelayCommand] private void ResumeSmartProfiles() { _smartPausedUntil = DateTime.MinValue; _candidateRuleId = null; _candidateTicks = 0; _autoRuleId = null; SmartProfilesEnabled = true; EvaluateSmartProfiles(); }
    [RelayCommand] private void AddSmartRule()
    {
        if (RuleTargetProfile is null || string.IsNullOrWhiteSpace(RuleName)) { SmartProfileStatus = "Nhập tên và chọn profile cho rule"; return; }
        SmartRules.Insert(0, new() { Name = RuleName.Trim(), ProcessNames = RuleProcesses.Trim(), ProfileId = RuleTargetProfile.Id, StartHour = Math.Clamp(RuleStartHour, 0, 23), EndHour = Math.Clamp(RuleEndHour, 0, 23), ForegroundOnly = RuleForegroundOnly });
        SaveSmartRules(); SmartProfileStatus = "Đã lưu rule · rule mới có ưu tiên cao nhất";
    }
    [RelayCommand] private void DeleteSmartRule() { if (SelectedSmartRule is null) return; SmartRules.Remove(SelectedSmartRule); SelectedSmartRule = null; SaveSmartRules(); }
    private void SaveSmartRules() => Preferences.Default.Set("smartRulesJson", JsonSerializer.Serialize(SmartRules.ToList()));
    private AudioAnalysisFrame SmoothFrame(AudioAnalysisFrame frame)
    {
        // Let the bars fall smoothly, then stop producing frames until there is sound again.
        if (ReferenceEquals(frame, AudioAnalysisFrame.Silent) && (ReferenceEquals(AudioFrame, frame) || AudioFrame.Spectrum.Max() < .01f)) return frame;
        double smoothing = Math.Clamp(VisualizerSmoothing, 0, .95), sensitivity = Math.Clamp(VisualizerSensitivity, .25, 3);
        var spectrum = new float[frame.Spectrum.Length];
        for (int i = 0; i < spectrum.Length; i++)
        {
            double target = Math.Clamp(frame.Spectrum[i] * sensitivity, 0, 1);
            spectrum[i] = (float)(AudioFrame.Spectrum[i] * smoothing + target * (1 - smoothing));
        }
        return new(spectrum, frame.Waveform.Select(v => (float)Math.Clamp(v * sensitivity, -1, 1)).ToArray(), frame.Left, frame.Right, frame.Bass);
    }
    partial void OnVisualizerSensitivityChanged(double value) => SaveSoon("visualizerSensitivity", Math.Clamp(value, .25, 3));
    partial void OnVisualizerSmoothingChanged(double value) => SaveSoon("visualizerSmoothing", Math.Clamp(value, 0, .95));
    partial void OnVisualizerFpsChanged(int value) => Preferences.Default.Set("visualizerFps", Math.Clamp(value, 10, 30));
    partial void OnSmartProfilesEnabledChanged(bool value) { Preferences.Default.Set("smartProfilesEnabled", value); if (!value) { _autoRuleId = null; _candidateRuleId = null; _smartPausedUntil = DateTime.MinValue; } }
    partial void OnVisualizerEnabledChanged(bool value) => Preferences.Default.Set("visualizerEnabled", value);
    partial void OnVisualizerModeChanged(string value) => Preferences.Default.Set("visualizerMode", value);
    partial void OnKnobMaterialChanged(string value) => Preferences.Default.Set("knobMaterial", value);
    partial void OnBeatLedEnabledChanged(bool value) => Preferences.Default.Set("beatLedEnabled", value);
    partial void OnLimitFeedbackEnabledChanged(bool value) => Preferences.Default.Set("limitFeedbackEnabled", value);
}
