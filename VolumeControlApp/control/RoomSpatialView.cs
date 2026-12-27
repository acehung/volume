using VolumeControlApp.Services;

namespace VolumeControlApp.Controls;

/// <summary>The speakers around the listener and a dot that is dragged to where the sound should come from.</summary>
public sealed class RoomSpatialView : GraphicsView, IDrawable
{
    private const float DotRadius = 13, SpeakerHalf = 17, TouchRadius = 34;
    private static readonly IReadOnlyDictionary<string, double> NoLevels = new Dictionary<string, double>();

    private static BindableProperty Create<T>(string name, T value, BindingMode mode = BindingMode.OneWay) =>
        BindableProperty.Create(name, typeof(T), typeof(RoomSpatialView), value, mode, propertyChanged: (view, _, _) => ((RoomSpatialView)view).Redraw());

    public static readonly BindableProperty SpeakerLevelsProperty = Create(nameof(SpeakerLevels), NoLevels);
    public static readonly BindableProperty HasRearSpeakersProperty = Create(nameof(HasRearSpeakers), false);
    public static readonly BindableProperty SelectedSpeakerCodeProperty = Create(nameof(SelectedSpeakerCode), "L", BindingMode.TwoWay);
    public static readonly BindableProperty SoundXProperty = Create(nameof(SoundX), 0d, BindingMode.TwoWay);
    public static readonly BindableProperty SoundYProperty = Create(nameof(SoundY), 0d, BindingMode.TwoWay);
    public static readonly BindableProperty AccentColorProperty = Create(nameof(AccentColor), Color.FromArgb("#8065F5"));
    public static readonly BindableProperty TextColorProperty = Create(nameof(TextColor), Color.FromArgb("#8791AA"));
    public static readonly BindableProperty AnalysisFrameProperty = BindableProperty.Create(nameof(AnalysisFrame), typeof(AudioAnalysisFrame), typeof(RoomSpatialView), AudioAnalysisFrame.Silent,
        propertyChanged: (view, _, value) => ((RoomSpatialView)view).OnFrame(value as AudioAnalysisFrame));

    public IReadOnlyDictionary<string, double> SpeakerLevels { get => (IReadOnlyDictionary<string, double>)GetValue(SpeakerLevelsProperty) ?? NoLevels; set => SetValue(SpeakerLevelsProperty, value); }
    public bool HasRearSpeakers { get => (bool)GetValue(HasRearSpeakersProperty); set => SetValue(HasRearSpeakersProperty, value); }
    public string SelectedSpeakerCode { get => (string)GetValue(SelectedSpeakerCodeProperty); set => SetValue(SelectedSpeakerCodeProperty, value); }
    public double SoundX { get => (double)GetValue(SoundXProperty); set => SetValue(SoundXProperty, value); }
    public double SoundY { get => (double)GetValue(SoundYProperty); set => SetValue(SoundYProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public Color TextColor { get => (Color)GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public AudioAnalysisFrame AnalysisFrame { get => (AudioAnalysisFrame)GetValue(AnalysisFrameProperty); set => SetValue(AnalysisFrameProperty, value); }

    /// <summary>Set by the page: false while the tab cannot be seen, so nothing is drawn.</summary>
    public bool IsActive { get => _isActive; set { if (_isActive == value) return; _isActive = value; Redraw(); } }

    public event EventHandler? DragStarted;
    public event EventHandler? DragCompleted;

    private bool _isActive, _dragging;
    private double _loudness;
    private PointF _grab;
    private string? _pressedSpeaker;

    public RoomSpatialView()
    {
        Drawable = this;
        StartInteraction += OnStart;
        DragInteraction += OnDrag;
        EndInteraction += (_, _) => OnEnd();
        CancelInteraction += (_, _) => OnEnd();
    }

    private void Redraw() { if (_isActive) Invalidate(); }

    private void OnFrame(AudioAnalysisFrame? frame)
    {
        var loudness = frame is null ? 0 : Math.Sqrt(Math.Max(frame.Left, frame.Right));
        if (Math.Abs(loudness - _loudness) < 0.02 && (loudness > 0 || _loudness == 0)) return;
        _loudness = loudness;
        Redraw();
    }

    // Two speakers stand left and right of the dot's track; more of them stand around the listener.
    private PointF PlaceOf(string code, float width, float height)
    {
        var (x, y) = !HasRearSpeakers && code is "L" or "R" ? (code == "L" ? 0.09 : 0.91, 0.36) : code switch
        {
            "L" => (0.12, 0.18), "C" => (0.50, 0.14), "R" => (0.88, 0.18), "LFE" => (0.70, 0.14), "LS" => (0.12, 0.80), _ => (0.88, 0.80)
        };
        return new((float)x * width, (float)y * height);
    }

    private (PointF Middle, float RangeX, float RangeY) Track(float width, float height) => HasRearSpeakers
        ? (new(width * 0.5f, height * 0.49f), width * 0.27f, height * 0.27f)
        : (new(width * 0.5f, height * 0.36f), width * 0.27f, 0);

    private PointF DotPlace(float width, float height)
    {
        var (middle, rangeX, rangeY) = Track(width, height);
        return new(middle.X + (float)SoundX * rangeX, middle.Y + (float)SoundY * rangeY);
    }

    private void OnStart(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0 || !IsEnabled) return;
        var touch = e.Touches[0];
        var dot = DotPlace((float)Width, (float)Height);
        _pressedSpeaker = SpeakerLevels.Keys.Where(code => PlaceOf(code, (float)Width, (float)Height).Distance(touch) < TouchRadius)
            .OrderBy(code => PlaceOf(code, (float)Width, (float)Height).Distance(touch)).FirstOrDefault();
        if (_pressedSpeaker is not null && PlaceOf(_pressedSpeaker, (float)Width, (float)Height).Distance(touch) < dot.Distance(touch)) { SelectedSpeakerCode = _pressedSpeaker; return; }
        if (dot.Distance(touch) > TouchRadius) return;
        _dragging = true;
        _grab = new(touch.X - dot.X, touch.Y - dot.Y);
        KeepTouch();
        DragStarted?.Invoke(this, EventArgs.Empty);
    }

    private void OnDrag(object? sender, TouchEventArgs e)
    {
        if (!_dragging || e.Touches.Length == 0) return;
        var (middle, rangeX, rangeY) = Track((float)Width, (float)Height);
        SoundX = Snap((e.Touches[0].X - _grab.X - middle.X) / rangeX);
        if (rangeY > 0) SoundY = Snap((e.Touches[0].Y - _grab.Y - middle.Y) / rangeY);
    }

    private void OnEnd()
    {
        if (!_dragging) return;
        _dragging = false;
        Redraw();
        DragCompleted?.Invoke(this, EventArgs.Empty);
    }

    // Whole percents, and a small catch in the middle.
    private static double Snap(double value) => Math.Abs(value) < 0.04 ? 0 : Math.Round(Math.Clamp(value, -1, 1), 2);

    // The page scrolls, and would otherwise take the finger over as soon as it moves up or down.
    private void KeepTouch()
    {
#if ANDROID
        (Handler?.PlatformView as Android.Views.View)?.Parent?.RequestDisallowInterceptTouchEvent(true);
#endif
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        float width = bounds.Width, height = bounds.Height;
        if (width < 60 || height < 60) return;
        var accent = AccentColor;
        var levels = SpeakerLevels;
        var dot = DotPlace(width, height);
        var (middle, rangeX, rangeY) = Track(width, height);
        var listener = HasRearSpeakers ? middle : new PointF(width * 0.5f, height * 0.84f);
        var loudest = levels.Count == 0 ? 0 : levels.Values.Max();

        // Where the dot can go
        canvas.StrokeColor = TextColor.WithAlpha(0.35f);
        canvas.StrokeSize = 1.5f;
        if (rangeY > 0) canvas.DrawRoundedRectangle(middle.X - rangeX, middle.Y - rangeY, rangeX * 2, rangeY * 2, 12);
        else
        {
            canvas.DrawLine(middle.X - rangeX, middle.Y, middle.X + rangeX, middle.Y);
            canvas.DrawLine(middle.X, middle.Y - 5, middle.X, middle.Y + 5);
        }

        canvas.FontSize = 10;
        canvas.FontColor = TextColor;
        canvas.StrokeColor = TextColor.WithAlpha(0.7f);
        canvas.DrawCircle(listener, 9);
        canvas.DrawString("BẠN", listener.X - 25, listener.Y + 10, 50, 14, HorizontalAlignment.Center, VerticalAlignment.Center);

        foreach (var (code, level) in levels)
        {
            var place = PlaceOf(code, width, height);
            // Share of the sound this speaker gets, so the picture shows the balance and not the volume.
            var share = loudest < 0.001 ? 0 : (float)(level / loudest);
            var selected = code == SelectedSpeakerCode;

            // Beam towards the listener: wider and stronger for the speaker that gets more
            if (share > 0.01f)
            {
                canvas.StrokeColor = accent.WithAlpha(0.10f + 0.40f * share);
                canvas.StrokeSize = 1 + 6 * share;
                canvas.DrawLine(place, listener);
                // Rings that follow the sound being played
                var pulse = (float)_loudness * share;
                canvas.StrokeSize = 2;
                for (var ring = 1; ring <= 3 && pulse > 0.03f; ring++)
                {
                    canvas.StrokeColor = accent.WithAlpha(Math.Min(0.8f, pulse) / ring);
                    canvas.DrawCircle(place, SpeakerHalf + 2 + ring * 7 * pulse);
                }
            }

            canvas.FillColor = selected ? accent : Color.FromArgb("#2A3148");
            canvas.FillRoundedRectangle(place.X - SpeakerHalf, place.Y - 12, SpeakerHalf * 2, 24, 7);
            canvas.StrokeColor = selected ? Colors.White : accent.WithAlpha(0.35f + 0.65f * share);
            canvas.StrokeSize = 1.5f;
            canvas.DrawRoundedRectangle(place.X - SpeakerHalf, place.Y - 12, SpeakerHalf * 2, 24, 7);
            canvas.FontColor = Colors.White;
            canvas.DrawString(code, place.X - SpeakerHalf, place.Y - 7, SpeakerHalf * 2, 14, HorizontalAlignment.Center, VerticalAlignment.Center);
            canvas.FontColor = TextColor;
            canvas.DrawString($"{level * 100:0}%", place.X - 25, place.Y + 14, 50, 14, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        if (levels.Count == 0) return;
        canvas.FillColor = accent.WithAlpha(0.28f);
        canvas.FillCircle(dot, DotRadius + (_dragging ? 9 : 5));
        canvas.FillColor = accent;
        canvas.FillCircle(dot, DotRadius);
        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 2;
        canvas.DrawCircle(dot, DotRadius);
    }
}
