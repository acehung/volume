using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VolumeControlApp.ViewModels;

/// <summary>The "Không gian" tab: where the sound sits between the speakers.</summary>
public partial class MainViewModel
{
    private static readonly string[] SpeakerCodes = ["L", "R", "C", "LFE", "LS", "RS"];
    private bool _readingSpace;
    private double _appBalance = Math.Clamp(Preferences.Default.Get("appBalance", 0d), -1, 1);

    /// <summary>Level of every speaker that can be adjusted.</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, double> _speakerLevels = new Dictionary<string, double>();
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdjustSpeaker), nameof(SelectedSpeakerStatusText), nameof(SpeakerVolume))]
    private double? _selectedSpeakerLevel;
    [ObservableProperty] private string _selectedSpeakerCode = "L";
    /// <summary>-1 is fully left or front, 1 is fully right or back.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(SpaceText))] private double _soundX;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(SpaceText))] private double _soundY;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(RoomChannelSummary))] private bool _hasRearSpeakers;

    // Where the device has no channel volumes (a phone), the tab moves the music played by this app.
    private bool UsesAppBalance => _audioPlaybackService.SupportsBalance;

    public bool CanMoveSound => SpeakerLevels.ContainsKey("L") && SpeakerLevels.ContainsKey("R");
    public bool CanAdjustSpeaker => SelectedSpeakerLevel.HasValue;
    public string SelectedSpeakerStatusText => SelectedSpeakerLevel is { } level ? $"{SpeakerName(SelectedSpeakerCode)} · {level:P0}" : "Chưa có loa nào chỉnh được";
    public string RoomChannelSummary => !CanMoveSound ? "Thiết bị phát hiện tại không cho chỉnh riêng từng loa."
        : UsesAppBalance ? "Áp dụng cho nhạc phát trong app này. Android không cho app đổi vị trí âm thanh của ứng dụng khác."
        : HasRearSpeakers ? "Áp dụng cho mọi âm thanh của laptop. Chạm một loa để chỉnh riêng loa đó."
        : "Áp dụng cho mọi âm thanh của laptop. Thiết bị này có 2 loa nên chỉ dồn được sang trái hoặc phải.";

    public string SpaceText
    {
        get
        {
            var side = Math.Round(Math.Abs(SoundX) * 100);
            var depth = Math.Round(Math.Abs(SoundY) * 100);
            var text = side == 0 ? "" : $"{(SoundX < 0 ? "Trái" : "Phải")} {side}%";
            if (depth > 0) text += $"{(text.Length > 0 ? " · " : "")}{(SoundY < 0 ? "Trước" : "Sau")} {depth}%";
            return text.Length > 0 ? text : "Chính giữa";
        }
    }

    public double SpeakerVolume
    {
        get => SelectedSpeakerLevel ?? 0;
        set
        {
            if (_readingSpace || !CanAdjustSpeaker || Math.Abs(value - SpeakerVolume) < 0.0001) return;
            WriteSpeakers([new(SelectedSpeakerCode, value)]);
            RefreshRoom();
        }
    }

    private static string SpeakerName(string code) => code switch
    {
        "L" => "Loa trái", "R" => "Loa phải", "C" => "Loa giữa", "LFE" => "Loa trầm", "LS" => "Loa sau trái", _ => "Loa sau phải"
    };

    partial void OnSelectedSpeakerCodeChanged(string value) => ReadSelectedSpeaker();
    partial void OnSoundXChanged(double value) => MoveSound();
    partial void OnSoundYChanged(double value) => MoveSound();

    [RelayCommand]
    private void CenterSound()
    {
        // Every speaker back to the loudest one, also when they were adjusted one by one.
        if (UsesAppBalance) SetAppBalance(0);
        else if (SpeakerLevels.Count > 0)
        {
            var loudest = SpeakerLevels.Values.Max();
            WriteSpeakers(SpeakerLevels.Keys.Select(code => new KeyValuePair<string, double>(code, loudest)));
        }
        RefreshRoom();
    }

    private void MoveSound()
    {
        if (_readingSpace || !CanMoveSound) return;
        if (UsesAppBalance) SetAppBalance(SoundX);
        else
        {
            // The side the sound moves to keeps its level, so the overall volume stays where the user put it.
            var loudest = SpeakerLevels.Values.Max();
            WriteSpeakers(SpeakerLevels.Keys.Where(code => code != "LFE").Select(code => new KeyValuePair<string, double>(code, loudest * Gain(code, SoundX, SoundY))));
        }
        ReadSpeakerLevels();
    }

    private static double Gain(string code, double x, double y)
    {
        var side = code is "L" or "LS" ? 1 - x : code is "R" or "RS" ? 1 + x : 1;
        var depth = code is "LS" or "RS" ? 1 + y : 1 - y;
        return Math.Clamp(side, 0, 1) * Math.Clamp(depth, 0, 1);
    }

    private void SetAppBalance(double balance)
    {
        _appBalance = Math.Clamp(balance, -1, 1);
        _audioPlaybackService.SetBalance(_appBalance);
        SaveSoon("appBalance", _appBalance);
    }

    private void WriteSpeakers(IEnumerable<KeyValuePair<string, double>> levels)
    {
        if (UsesAppBalance)
        {
            foreach (var (code, level) in levels) SetAppBalance(code == "L" ? 1 - level : level - 1);
            return;
        }
        // Louder first: Windows takes the loudest channel as the volume, which would dip otherwise.
        foreach (var (code, level) in levels.Where(item => Math.Abs(item.Value - SpeakerLevels.GetValueOrDefault(item.Key)) > 0.002).OrderByDescending(item => item.Value).ToArray())
            _systemVolumeService.SetSpeakerVolume(code, level);
    }

    private void ReadSpeakerLevels()
    {
        var levels = new Dictionary<string, double>();
        if (UsesAppBalance)
            foreach (var code in new[] { "L", "R" }) levels[code] = Gain(code, _appBalance, 0);
        else
            foreach (var code in SpeakerCodes)
                if (_systemVolumeService.GetSpeakerVolume(code) is { } level) levels[code] = level;

        if (levels.Count != SpeakerLevels.Count || levels.Any(item => Math.Abs(SpeakerLevels.GetValueOrDefault(item.Key, -1) - item.Value) > 0.0005))
        {
            var couldMove = CanMoveSound;
            SpeakerLevels = levels;
            if (couldMove != CanMoveSound) { OnPropertyChanged(nameof(CanMoveSound)); OnPropertyChanged(nameof(RoomChannelSummary)); }
        }
        HasRearSpeakers = levels.ContainsKey("LS") && levels.ContainsKey("RS");
        ReadSelectedSpeaker();
    }

    private void ReadSelectedSpeaker()
    {
        var wasReading = _readingSpace;
        _readingSpace = true;
        SelectedSpeakerLevel = SpeakerLevels.TryGetValue(SelectedSpeakerCode, out var level) ? level : null;
        OnPropertyChanged(nameof(SelectedSpeakerStatusText));
        _readingSpace = wasReading;
    }

    /// <summary>Reads the speakers again and puts the sound where their levels say it is.</summary>
    private void RefreshRoom()
    {
        ReadSpeakerLevels();
        if (!CanMoveSound || SpeakerLevels.Values.Max() < 0.001) return; // silent: the position cannot be told, keep it
        _readingSpace = true;
        SoundX = Position(["L", "LS"], ["R", "RS"]);
        SoundY = HasRearSpeakers ? Position(["L", "R"], ["LS", "RS"]) : 0;
        _readingSpace = false;
    }

    private double Position(string[] first, string[] second)
    {
        var a = first.Max(code => SpeakerLevels.GetValueOrDefault(code));
        var b = second.Max(code => SpeakerLevels.GetValueOrDefault(code));
        var position = a >= b ? (a < 0.001 ? 0 : b / a - 1) : 1 - a / b;
        return Math.Abs(position) < 0.01 ? 0 : Math.Round(position, 3);
    }
}
