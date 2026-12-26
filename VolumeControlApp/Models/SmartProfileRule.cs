namespace VolumeControlApp.Models;
public sealed class SmartProfileRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Custom rule";
    public string ProfileId { get; set; } = "";
    public string ProcessNames { get; set; } = "";
    public bool ForegroundOnly { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public int StartHour { get; set; }
    public int EndHour { get; set; }
    public override string ToString() => $"{Name} · {(ProcessNames.Length == 0 ? "Theo giờ" : ProcessNames)} · {StartHour:00}:00–{EndHour:00}:00";
}
