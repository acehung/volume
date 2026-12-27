using CommunityToolkit.Mvvm.ComponentModel;
using VolumeControlApp.Models;

namespace VolumeControlApp.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private VolumeTarget? _miniTarget = VolumeTarget.Master;
    private IReadOnlyList<VolumeTarget> _miniTargets = [VolumeTarget.Master];
    private IReadOnlyList<Services.AudioMixerChannel> _miniChannels = [];
    private bool _readingTargets;
    private bool _miniActive;

    public IReadOnlyList<VolumeTarget> MiniTargets => _miniTargets;

    /// <summary>Set by the page while the list is open, so that it does not change under the pointer.</summary>
    public Func<bool>? IsChoosingMiniTarget { get; set; }

    // The list holds the newest title; the selected object may be from an earlier read.
    private VolumeTarget CurrentTarget => _miniTargets.FirstOrDefault(t => t.Equals(MiniTarget)) ?? MiniTarget ?? VolumeTarget.Master;

    // A tab has its own volume only through the browser extension.
    private Services.WebTab? CurrentTab => CurrentTarget is { TabId: { } id, Process: { } browser } ? _webTabs.GetTab(browser, id) : null;

    public void SetMiniActive(bool active)
    {
        _miniActive = active;
        WatchCurrentTab();
    }

    // The extension follows one tab at a time; the one picked on a connected phone goes first.
    private void WatchCurrentTab()
    {
        if (_remoteTarget is { TabId: not null } picked) _webTabs.SetFocus(true, picked.Process, picked.TabId);
        else _webTabs.SetFocus(_miniActive || _remoteActive, _miniActive ? CurrentTarget.Process : null, _miniActive ? CurrentTarget.TabId : null);
    }

    // With the extension connected its tab list replaces the read-only one from the tab strip.
    private IEnumerable<VolumeTarget> WithWebTabs(IReadOnlyList<VolumeTarget> open)
    {
        foreach (var target in open)
        {
            if (target.Process is not { } process || !_webTabs.IsConnected(process)) { yield return target; continue; }
            if (target.IsTab) continue;
            yield return target;
            foreach (var tab in _webTabs.GetTabs(process))
            {
                var title = tab.Title.Length > 60 ? tab.Title[..59].TrimEnd() + "…" : tab.Title;
                if (string.IsNullOrWhiteSpace(title)) title = "Trang chưa có tên";
                yield return new VolumeTarget($"web:{process}:{tab.Id}", tab.IsAudible ? "♪ " + title : title, process, target.Name, tab.Id);
            }
        }
    }

    private Services.AudioMixerChannel? CurrentChannel => CurrentTarget.Process is { } process
        ? _miniChannels.FirstOrDefault(c => c.Key.Equals("process:" + process, StringComparison.OrdinalIgnoreCase)) : null;

    public void RefreshMiniTargets()
    {
        _miniChannels = ApplicationChannels;
        RefreshMiniVolume();
    }

    public async Task RefreshOpenTargetsAsync()
    {
        if (_readingTargets) return;
        _readingTargets = true;
        try
        {
            IReadOnlyList<VolumeTarget> open = [];
#if WINDOWS
            open = await Platforms.Windows.WindowsOpenTargets.ReadAsync();
#else
            await Task.CompletedTask;
#endif
            if (IsChoosingMiniTarget?.Invoke() == true) return;
            _miniChannels = ApplicationChannels;
            // Apps can play from the tray without a window; keep those reachable too.
            var background = ActiveAppNames.Where(name => !name.Equals("VolumeControlApp", StringComparison.OrdinalIgnoreCase)
                    && !open.Any(t => name.Equals(t.Process, StringComparison.OrdinalIgnoreCase)))
                .Select(name => new VolumeTarget("app:" + name.ToLowerInvariant(), name, name));
            VolumeTarget[] next = [VolumeTarget.Master, .. WithWebTabs(open), .. background];
            if (!next.Select(t => (t.Key, t.Display)).SequenceEqual(_miniTargets.Select(t => (t.Key, t.Display))))
            {
                // A closed tab falls back to its browser, a closed app to the system.
                if (MiniTarget is null || !next.Contains(MiniTarget))
                    MiniTarget = next.FirstOrDefault(t => !t.IsTab && t.Process is not null && t.Process == MiniTarget?.Process && _miniTargets.Contains(t)) ?? VolumeTarget.Master;
                _miniTargets = next;
                OnPropertyChanged(nameof(MiniTargets));
            }
            RefreshMiniVolume();
        }
        catch { /* A closing app must not disrupt volume controls. */ }
        finally { _readingTargets = false; }
    }

    public double MiniVolume
    {
        get => CurrentTarget.Process is null ? Volume : CurrentTarget.IsTab ? CurrentTab?.Volume ?? 0 : CurrentChannel?.Volume ?? 0;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (CurrentTarget.Process is null) Volume = value;
            else if (CurrentTarget.IsTab)
            {
                // Until the tab's real volume is known, the knob's initial 0 must not be sent to it.
                if (CurrentTab is { Volume: { } current } tab && Math.Abs(current - value) > 0.002) _webTabs.SetVolume(tab.Browser, tab.Id, value);
            }
            else if (CurrentChannel is { IsAvailable: true } channel && Math.Abs(channel.Volume - value) > 0.002)
            {
                SetApplicationVolume(channel.Key, value);
                _miniChannels = _miniChannels.Select(c => c.Key == channel.Key ? c with { Volume = value } : c).ToArray();
            }
            RefreshMiniVolume();
        }
    }

    public bool MiniTargetAvailable => CurrentTarget.Process is null || (CurrentTarget.IsTab ? CurrentTab?.Volume is not null : CurrentChannel?.IsAvailable == true);
    public string MiniVolumeText => $"{MiniVolume:P0}";
    // The number comes first so that a long tab title cannot push it out of view.
    public string MiniHeaderText => MiniTargetAvailable ? $"{MiniVolumeText} · {CurrentTarget.Name}" : CurrentTarget.Name;
    public string MiniTargetCaption => CurrentTarget switch
    {
        { IsTab: true, TabId: null } => "Cần bật tiện ích để chỉnh riêng trang này",
        { IsTab: true } tab => $"Âm lượng riêng của trang này · {tab.Browser}",
        _ when !MiniTargetAvailable => "Ứng dụng chưa phát âm thanh",
        _ => "Đối tượng âm lượng"
    };

    partial void OnMiniTargetChanged(VolumeTarget? value)
    {
        WatchCurrentTab();
        RefreshMiniVolume();
    }

    public void RefreshMiniVolume()
    {
        OnPropertyChanged(nameof(MiniVolume));
        OnPropertyChanged(nameof(MiniVolumeText));
        OnPropertyChanged(nameof(MiniHeaderText));
        OnPropertyChanged(nameof(MiniTargetCaption));
        OnPropertyChanged(nameof(MiniTargetAvailable));
    }
}
