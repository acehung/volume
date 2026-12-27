namespace VolumeControlApp.Models;

/// <summary>Something the mini window can control: the whole system, an open app or a browser tab.</summary>
/// <param name="Key">"master", "app:process", "web:browser:id" or "tab:id". Titles change while a target stays the same, so only the key counts for equality.</param>
/// <param name="Process">Process that owns the target.</param>
/// <param name="TabId">Set when the browser extension controls this tab; without it a tab is only listed.</param>
public sealed record VolumeTarget(string Key, string Name, string? Process = null, string? Browser = null, int? TabId = null)
{
    public static readonly VolumeTarget Master = new("master", "Master");
    public bool IsTab => Browser is not null;
    public string Display => IsTab ? $"{Name} · {Browser}" : Name;
    public bool Equals(VolumeTarget? other) => other is not null && Key == other.Key;
    public override int GetHashCode() => Key.GetHashCode();
    public override string ToString() => Display;
}
