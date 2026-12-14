using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using VolumeControlApp.Models;

namespace VolumeControlApp.Controls;

public partial class RoomSpatialView : ContentView
{
	public static readonly BindableProperty AdjustableSpeakersProperty = BindableProperty.Create(
		nameof(AdjustableSpeakers), typeof(IReadOnlySet<string>), typeof(RoomSpatialView), null,
		propertyChanged: (b, _, _) => ((RoomSpatialView)b).Invalidate());

	public static readonly BindableProperty SelectedSpeakerCodeProperty = BindableProperty.Create(
		nameof(SelectedSpeakerCode), typeof(string), typeof(RoomSpatialView), "L", BindingMode.TwoWay,
		propertyChanged: (b, _, _) => ((RoomSpatialView)b).Invalidate());

	public static readonly BindableProperty AccentColorProperty = BindableProperty.Create(
		nameof(AccentColor), typeof(Color), typeof(RoomSpatialView), Color.FromArgb("#8065F5"),
		propertyChanged: (b, _, _) => ((RoomSpatialView)b).Invalidate());

	private readonly RoomSpatialDrawable _drawable = new();

	public RoomSpatialView()
	{
		InitializeComponent();
		RoomGraphicsView.Drawable = _drawable;
	}

	public IReadOnlySet<string>? AdjustableSpeakers
	{
		get => (IReadOnlySet<string>?)GetValue(AdjustableSpeakersProperty);
		set => SetValue(AdjustableSpeakersProperty, value);
	}

	public string SelectedSpeakerCode
	{
		get => (string)GetValue(SelectedSpeakerCodeProperty);
		set => SetValue(SelectedSpeakerCodeProperty, value);
	}

	public Color AccentColor
	{
		get => (Color)GetValue(AccentColorProperty);
		set => SetValue(AccentColorProperty, value);
	}

	public void Invalidate()
	{
		_drawable.AdjustableSpeakers = AdjustableSpeakers;
		_drawable.SelectedSpeakerCode = SelectedSpeakerCode;
		_drawable.AccentColor = AccentColor;
		RoomGraphicsView.Invalidate();
	}

	private void OnStartInteraction(object? sender, TouchEventArgs e)
	{
		if (e.Touches.Length == 0 || RoomGraphicsView.Width <= 0 || RoomGraphicsView.Height <= 0)
			return;

		var pt = e.Touches[0];
		var nodes = RoomSpatialDrawable.Speakers;
		foreach (var node in nodes)
		{
			var sx = node.XNorm * RoomGraphicsView.Width;
			var sy = node.YNorm * RoomGraphicsView.Height;
			var dx = pt.X - sx;
			var dy = pt.Y - sy;
			if (Math.Sqrt(dx * dx + dy * dy) < 26)
			{
				SelectedSpeakerCode = node.Code;
				Invalidate();
				break;
			}
		}
	}
}

internal sealed class RoomSpatialDrawable : IDrawable
{
	public IReadOnlySet<string>? AdjustableSpeakers { get; set; }
	public string SelectedSpeakerCode { get; set; } = "L";
	public Color AccentColor { get; set; } = Color.FromArgb("#8065F5");

	public static IReadOnlyList<SpeakerNode> Speakers { get; } =
	[
		new("L", 0.22, 0.20),
		new("C", 0.50, 0.14),
		new("R", 0.78, 0.20),
		new("LFE", 0.65, 0.22),
		new("LS", 0.18, 0.76),
		new("RS", 0.82, 0.76)
	];

	public void Draw(ICanvas canvas, RectF dirtyRect)
	{
		var w = dirtyRect.Width;
		var h = dirtyRect.Height;
		if (w <= 20 || h <= 20)
			return;

		var cx = w * 0.5f;
		var cy = h * 0.52f;

		// Acoustic listening rings
		canvas.StrokeSize = 1;
		canvas.StrokeColor = Color.FromArgb("#2C2C35");
		canvas.DrawCircle(cx, cy, Math.Min(w, h) * 0.24f);
		canvas.DrawCircle(cx, cy, Math.Min(w, h) * 0.40f);

		// Listener sweet spot
		canvas.FillColor = Color.FromArgb("#39BDF2").WithAlpha(0.22f);
		canvas.FillCircle(cx, cy, 13f);
		canvas.StrokeColor = Color.FromArgb("#39BDF2");
		canvas.StrokeSize = 1.5f;
		canvas.DrawCircle(cx, cy, 13f);
		canvas.FontColor = Color.FromArgb("#A0A0A8");
		canvas.FontSize = 9;
		canvas.DrawString("SWEET SPOT", cx - 30, cy + 18, HorizontalAlignment.Left);

		foreach (var spk in Speakers)
		{
			var sx = (float)(spk.XNorm * w);
			var sy = (float)(spk.YNorm * h);
			var isSelected = spk.Code == SelectedSpeakerCode;
			var isSupported = AdjustableSpeakers?.Contains(spk.Code) == true;

			if (isSupported)
			{
				canvas.StrokeColor = Color.FromArgb("#39BDF2").WithAlpha(0.25f);
				canvas.StrokeSize = 1;
				canvas.DrawLine(cx, cy, sx, sy);
			}

			if (isSelected)
			{
				canvas.FillColor = AccentColor.WithAlpha(0.32f);
				canvas.FillCircle(sx, sy, 18f);
			}

			canvas.FillColor = isSupported
				? (isSelected ? AccentColor : Color.FromArgb("#2A2A32"))
				: Color.FromArgb("#1B1B20");
			canvas.FillRoundedRectangle(sx - 15, sy - 11, 30, 22, 6);

			canvas.StrokeSize = isSelected ? 1.8f : 1f;
			canvas.StrokeColor = isSelected ? Colors.White : (isSupported ? Color.FromArgb("#39BDF2") : Color.FromArgb("#3A3A44"));
			canvas.DrawRoundedRectangle(sx - 15, sy - 11, 30, 22, 6);

			canvas.FontColor = isSupported ? Colors.White : Color.FromArgb("#666672");
			canvas.FontSize = 10;
			canvas.DrawString(spk.Code, sx - 15, sy - 6, 30, 14, HorizontalAlignment.Center, VerticalAlignment.Center);
		}
	}
}
