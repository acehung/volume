using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Numerics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using VolumeControlApp.Models;

namespace VolumeControlApp.Controls;

public partial class EqualizerEditorView : ContentView
{
	public static readonly BindableProperty BandsProperty = BindableProperty.Create(
		nameof(Bands), typeof(ObservableCollection<EqBand>), typeof(EqualizerEditorView), null,
		propertyChanged: OnBandsChanged);

	public static readonly BindableProperty SelectedBandProperty = BindableProperty.Create(
		nameof(SelectedBand), typeof(EqBand), typeof(EqualizerEditorView), null, BindingMode.TwoWay,
		propertyChanged: (b, _, _) => ((EqualizerEditorView)b).Invalidate());

	public static readonly BindableProperty IsBypassedProperty = BindableProperty.Create(
		nameof(IsBypassed), typeof(bool), typeof(EqualizerEditorView), false,
		propertyChanged: (b, _, _) => ((EqualizerEditorView)b).Invalidate());

	public static readonly BindableProperty AccentColorProperty = BindableProperty.Create(
		nameof(AccentColor), typeof(Color), typeof(EqualizerEditorView), Color.FromArgb("#8065F5"),
		propertyChanged: (b, _, _) => ((EqualizerEditorView)b).Invalidate());

	private readonly EqCurveDrawable _drawable = new();
	private EqBand? _draggingBand;

	public event EventHandler? BandAdjusted;

	public EqualizerEditorView()
	{
		InitializeComponent();
		EqGraphicsView.Drawable = _drawable;
	}

	public ObservableCollection<EqBand>? Bands
	{
		get => (ObservableCollection<EqBand>?)GetValue(BandsProperty);
		set => SetValue(BandsProperty, value);
	}

	public EqBand? SelectedBand
	{
		get => (EqBand?)GetValue(SelectedBandProperty);
		set => SetValue(SelectedBandProperty, value);
	}

	public bool IsBypassed
	{
		get => (bool)GetValue(IsBypassedProperty);
		set => SetValue(IsBypassedProperty, value);
	}

	public Color AccentColor
	{
		get => (Color)GetValue(AccentColorProperty);
		set => SetValue(AccentColorProperty, value);
	}

	public void Invalidate()
	{
		_drawable.Bands = Bands;
		_drawable.SelectedBand = SelectedBand;
		_drawable.IsBypassed = IsBypassed;
		_drawable.AccentColor = AccentColor;
		EqGraphicsView.Invalidate();
	}

	private static void OnBandsChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var view = (EqualizerEditorView)bindable;
		if (oldValue is ObservableCollection<EqBand> oldCol)
			oldCol.CollectionChanged -= view.OnBandsCollectionChanged;
		if (newValue is ObservableCollection<EqBand> newCol)
			newCol.CollectionChanged += view.OnBandsCollectionChanged;
		view.Invalidate();
	}

	private void OnBandsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Invalidate();

	private void OnStartInteraction(object? sender, TouchEventArgs e)
	{
		if (e.Touches.Length == 0 || Bands is null || Bands.Count == 0)
			return;

		var pt = e.Touches[0];
		var w = EqGraphicsView.Width;
		var h = EqGraphicsView.Height;
		if (w <= 0 || h <= 0)
			return;

		EqBand? closest = null;
		double bestDist = 28d;
		foreach (var band in Bands)
		{
			var bx = EqCurveDrawable.FreqToX(band.Frequency, w);
			var by = EqCurveDrawable.DbToY(EqCurveDrawable.HandleGain(band), h);
			var dx = pt.X - bx;
			var dy = pt.Y - by;
			var dist = Math.Sqrt(dx * dx + dy * dy);
			if (dist < bestDist)
			{
				bestDist = dist;
				closest = band;
			}
		}

		if (closest is not null)
		{
			SelectedBand = closest;
			_draggingBand = closest;
#if ANDROID
			// Only a drag that starts on a point belongs to the curve; any other still scrolls the page.
			(EqGraphicsView.Handler?.PlatformView as Android.Views.View)?.Parent?.RequestDisallowInterceptTouchEvent(true);
#endif
		}
	}

	private void OnDragInteraction(object? sender, TouchEventArgs e)
	{
		if (_draggingBand is null || e.Touches.Length == 0)
			return;

		UpdateBandFromPoint(_draggingBand, e.Touches[0]);
	}

	private void OnEndInteraction(object? sender, EventArgs e)
	{
		_draggingBand = null;
	}

	private void UpdateBandFromPoint(EqBand band, PointF pt)
	{
		var w = EqGraphicsView.Width;
		var h = EqGraphicsView.Height;
		if (w <= 0 || h <= 0)
			return;

		band.Frequency = Math.Round(EqCurveDrawable.XToFreq(pt.X, w), 0);
		if (band.FilterType is not (EqFilterType.LowPass or EqFilterType.HighPass))
			band.GainDb = Math.Round(EqCurveDrawable.YToDb(pt.Y, h), 1);
		Invalidate();
		BandAdjusted?.Invoke(this, EventArgs.Empty);
	}
}

internal sealed class EqCurveDrawable : IDrawable
{
	private const double MinFreq = 20d;
	private const double MaxFreq = 20000d;
	private const double MinDb = -12d;
	private const double MaxDb = 12d;
	private const double PadX = 14d;
	private const double PadY = 12d;

	public IList<EqBand>? Bands { get; set; }
	public EqBand? SelectedBand { get; set; }
	public bool IsBypassed { get; set; }
	public Color AccentColor { get; set; } = Color.FromArgb("#8065F5");

	public static double FreqToX(double freq, double width)
	{
		var clamped = Math.Clamp(freq, MinFreq, MaxFreq);
		var norm = Math.Log10(clamped / MinFreq) / Math.Log10(MaxFreq / MinFreq);
		return PadX + norm * Math.Max(1d, width - PadX * 2);
	}

	public static double XToFreq(double x, double width)
	{
		var norm = Math.Clamp((x - PadX) / Math.Max(1d, width - PadX * 2), 0d, 1d);
		return MinFreq * Math.Pow(MaxFreq / MinFreq, norm);
	}

	public static double DbToY(double db, double height)
	{
		var clamped = Math.Clamp(db, MinDb, MaxDb);
		var norm = (MaxDb - clamped) / (MaxDb - MinDb);
		return PadY + norm * Math.Max(1d, height - PadY * 2);
	}

	public static double YToDb(double y, double height)
	{
		var norm = Math.Clamp((y - PadY) / Math.Max(1d, height - PadY * 2), 0d, 1d);
		return MaxDb - norm * (MaxDb - MinDb);
	}

	public void Draw(ICanvas canvas, RectF dirtyRect)
	{
		var w = dirtyRect.Width;
		var h = dirtyRect.Height;
		if (w <= 20 || h <= 20)
			return;

		// Grid lines
		canvas.StrokeSize = 1;
		canvas.StrokeColor = Color.FromArgb("#2E8791AA");
		double[] freqs = [50, 100, 200, 500, 1000, 2000, 5000, 10000];
		foreach (var f in freqs)
		{
			var x = (float)FreqToX(f, w);
			canvas.DrawLine(x, (float)PadY, x, h - (float)PadY);
		}

		double[] dbs = [-12, -6, 0, 6, 12];
		foreach (var db in dbs)
		{
			var y = (float)DbToY(db, h);
			canvas.StrokeColor = db == 0 ? Color.FromArgb("#668791AA") : Color.FromArgb("#2E8791AA");
			canvas.DrawLine((float)PadX, y, w - (float)PadX, y);
		}

		// Frequency labels
		canvas.FontColor = Color.FromArgb("#8791AA");
		canvas.FontSize = 9;
		canvas.DrawString("100", (float)FreqToX(100, w) - 10, h - 11, HorizontalAlignment.Left);
		canvas.DrawString("1k", (float)FreqToX(1000, w) - 6, h - 11, HorizontalAlignment.Left);
		canvas.DrawString("10k", (float)FreqToX(10000, w) - 10, h - 11, HorizontalAlignment.Left);

		var filters = IsBypassed || Bands is null
			? []
			: Bands.Where(band => band.IsEnabled).Select(EqFilterCoefficients.Create).ToArray();
		var path = new PathF();
		var fillPath = new PathF();
		var zeroY = (float)DbToY(0, h);
		canvas.FontSize = 9;
		canvas.FontColor = Color.FromArgb("#8791AA");
		canvas.DrawString("+12 dB", 16, (float)DbToY(12, h) + 10, HorizontalAlignment.Left);
		canvas.DrawString("0 dB", 16, zeroY - 3, HorizontalAlignment.Left);
		canvas.DrawString("−12 dB", 16, (float)DbToY(-12, h) - 3, HorizontalAlignment.Left);

		for (int i = 0; i <= Steps; i++)
		{
			var t = (double)i / Steps;
			var freq = MinFreq * Math.Pow(MaxFreq / MinFreq, t);
			var totalDb = EvaluateTotalDb(filters, Points[i]);
			var px = (float)FreqToX(freq, w);
			var py = (float)DbToY(totalDb, h);
			if (i == 0)
			{
				path.MoveTo(px, py);
				fillPath.MoveTo(px, zeroY);
				fillPath.LineTo(px, py);
			}
			else
			{
				path.LineTo(px, py);
				fillPath.LineTo(px, py);
			}
		}

		fillPath.LineTo((float)FreqToX(MaxFreq, w), zeroY);
		fillPath.Close();

		canvas.FillColor = (IsBypassed ? Color.FromArgb("#555560") : AccentColor).WithAlpha(0.16f);
		canvas.FillPath(fillPath);

		canvas.StrokeSize = 2.2f;
		canvas.StrokeColor = IsBypassed ? Color.FromArgb("#6A6A76") : AccentColor;
		canvas.DrawPath(path);

		// Draw control nodes
		if (Bands is null)
			return;

		for (int i = 0; i < Bands.Count; i++)
		{
			var band = Bands[i];
			var nx = (float)FreqToX(band.Frequency, w);
			var ny = (float)DbToY(HandleGain(band), h);
			var isSelected = ReferenceEquals(band, SelectedBand);

			if (isSelected)
			{
				canvas.FillColor = AccentColor.WithAlpha(0.30f);
				canvas.FillCircle(nx, ny, 11f);
			}

			canvas.FillColor = isSelected ? Colors.White : (band.IsEnabled ? AccentColor : Color.FromArgb("#555560"));
			canvas.FillCircle(nx, ny, isSelected ? 6f : 5f);
			canvas.StrokeSize = 1.5f;
			canvas.StrokeColor = AccentColor;
			canvas.DrawCircle(nx, ny, isSelected ? 6f : 5f);
		}
	}

	public static double HandleGain(EqBand band) =>
		band.FilterType is EqFilterType.LowPass or EqFilterType.HighPass ? 0 : band.GainDb;

	private const int Steps = 120;
	// Where the curve is calculated. The same for every drawing, so worked out only once.
	private static readonly Complex[] Points = [.. Enumerable.Range(0, Steps + 1).Select(i =>
		Complex.FromPolarCoordinates(1, -2 * Math.PI * MinFreq * Math.Pow(MaxFreq / MinFreq, (double)i / Steps) / EqFilterCoefficients.SampleRate))];

	private static double EvaluateTotalDb(EqFilterCoefficients[] filters, Complex z)
	{
		var squared = z * z;
		var gain = 0d;
		foreach (var filter in filters)
			gain += filter.GainAt(z, squared);

		return gain;
	}
}
