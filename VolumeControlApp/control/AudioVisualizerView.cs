using VolumeControlApp.Services;
namespace VolumeControlApp.Controls;

public sealed class AudioVisualizerView : GraphicsView, IDrawable
{
    public static readonly BindableProperty AnalysisFrameProperty = BindableProperty.Create(nameof(AnalysisFrame), typeof(AudioAnalysisFrame), typeof(AudioVisualizerView), AudioAnalysisFrame.Silent, propertyChanged: Redraw);
    public static readonly BindableProperty ModeProperty = BindableProperty.Create(nameof(Mode), typeof(string), typeof(AudioVisualizerView), "Bars", propertyChanged: Redraw);
    public static readonly BindableProperty LedColorHexProperty = BindableProperty.Create(nameof(LedColorHex), typeof(string), typeof(AudioVisualizerView), "#8065F5", propertyChanged: Redraw);
    public AudioAnalysisFrame AnalysisFrame { get => (AudioAnalysisFrame)GetValue(AnalysisFrameProperty); set => SetValue(AnalysisFrameProperty, value); }
    public string Mode { get => (string)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public string LedColorHex { get => (string)GetValue(LedColorHexProperty); set => SetValue(LedColorHexProperty, value); }
    public AudioVisualizerView() { Drawable = this; InputTransparent = true; HeightRequest = 120; }
    private static void Redraw(BindableObject bindable, object oldValue, object newValue) => ((AudioVisualizerView)bindable).Invalidate();
    public void Draw(ICanvas canvas, RectF bounds)
    {
        var frame = AnalysisFrame ?? AudioAnalysisFrame.Silent;
        var color = Color.FromArgb(LedColorHex ?? "#8065F5");
        canvas.StrokeColor = color; canvas.FillColor = color; canvas.StrokeSize = 2;
        float width = bounds.Width, height = bounds.Height;
        if (width < 1 || height < 1) return;
        switch (Mode)
        {
            case "Circular":
                float radius = Math.Min(width, height) * .28f;
                for (int i = 0; i < frame.Spectrum.Length; i++)
                {
                    double angle = i * Math.PI * 2 / frame.Spectrum.Length - Math.PI / 2;
                    float extension = 2 + frame.Spectrum[i] * radius * .65f;
                    canvas.Alpha = .25f + frame.Spectrum[i] * .75f;
                    canvas.DrawLine(width / 2 + radius * (float)Math.Cos(angle), height / 2 + radius * (float)Math.Sin(angle), width / 2 + (radius + extension) * (float)Math.Cos(angle), height / 2 + (radius + extension) * (float)Math.Sin(angle));
                }
                canvas.Alpha = .5f; canvas.DrawCircle(width / 2, height / 2, radius - 5);
                break;
            case "Wave":
                var path = new PathF(); path.MoveTo(0, height / 2);
                for (int i = 0; i < frame.Waveform.Length; i++) path.LineTo(i * width / Math.Max(1, frame.Waveform.Length - 1), height / 2 - frame.Waveform[i] * height * .45f);
                canvas.DrawPath(path); break;
            case "Bass":
                canvas.Alpha = .15f; canvas.FillCircle(width / 2, height / 2, height * .4f);
                canvas.Alpha = .7f; canvas.FillCircle(width / 2, height / 2, height * (.05f + (float)frame.Bass * .35f)); break;
            case "Stereo":
                for (int channel = 0; channel < 2; channel++)
                {
                    float level = (float)Math.Sqrt(channel == 0 ? frame.Left : frame.Right);
                    canvas.Alpha = .12f; canvas.FillRoundedRectangle(24, height * (.25f + channel * .35f), width - 48, 14, 7);
                    canvas.Alpha = .85f; canvas.FillRoundedRectangle(24, height * (.25f + channel * .35f), Math.Max(0, (width - 48) * level), 14, 7);
                }
                break;
            default:
                float step = width / frame.Spectrum.Length;
                for (int i = 0; i < frame.Spectrum.Length; i++)
                {
                    float size = Math.Max(2, frame.Spectrum[i] * (height - 8)); canvas.Alpha = .25f + frame.Spectrum[i] * .75f;
                    canvas.FillRoundedRectangle(i * step + 1, height - size - 3, Math.Max(1, step - 3), size, 2);
                }
                break;
        }
        canvas.Alpha = 1;
    }
}
