using Microsoft.Maui.Graphics;

namespace VolumeControlApp.Controls;

/// <summary>
/// Paints a hardware-style knob: recessed level ring, printed scale, contact shadow, bevelled skirt,
/// knurled grip, brushed metal rim and a dished matte cap. The light is fixed at the top left, so only
/// the grip and the indicator turn; highlights stay where they are, as on a real knob.
/// That also lets everything fixed live on its own canvas (<see cref="Body"/>), which is not repainted while turning.
/// </summary>
internal sealed class StudioKnobDrawable : IDrawable
{
    private const float FirstAngle = 135f; // screen degrees, clockwise from three o'clock: -135° from the top
    private const float Sweep = 270f;
    private const float LightAngle = 225f; // top left
    private const int ScaleSteps = 30;
    private const int Ridges = 44;
    private const int RimSegments = 90;

    // Fixed grain, so that the brushed metal does not shimmer between frames.
    private static readonly float[] Grain = CreateGrain();

    public double Position { get; set; }
    public double Glow { get; set; }
    public Color Accent { get; set; } = Color.FromArgb("#B77E50");
    public Color ScaleColor { get; set; } = Colors.Gray;

    private static float[] CreateGrain()
    {
        var random = new Random(7);
        var grain = new float[RimSegments];
        for (var i = 0; i < grain.Length; i++) grain[i] = (float)random.NextDouble() - 0.5f;
        return grain;
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        var size = Math.Min(bounds.Width, bounds.Height);
        if (size < 8) return;
        canvas.Antialias = true;
        var c = bounds.Center;
        var position = (float)Math.Clamp(Position, 0, 1);
        var angle = FirstAngle + Sweep * position;

        DrawGlow(canvas, c, size);
        DrawReachedScale(canvas, c, size, position);
        DrawLevel(canvas, c, size, position, angle);
        DrawGrip(canvas, c, size, angle);
        DrawIndicator(canvas, c, size, angle);
    }

    /// <summary>The parts that never move.</summary>
    public sealed class Body : IDrawable
    {
        public Color ScaleColor { get; set; } = Colors.Gray;

        public void Draw(ICanvas canvas, RectF bounds)
        {
            var size = Math.Min(bounds.Width, bounds.Height);
            if (size < 8) return;
            canvas.Antialias = true;
            var c = bounds.Center;
            for (var i = 0; i <= ScaleSteps; i++) DrawTick(canvas, c, size, i, ScaleColor, reached: false);
            DrawGroove(canvas, c, size);
            DrawShadows(canvas, c, size);
            DrawSkirt(canvas, c, size);
            DrawRim(canvas, c, size);
            DrawCap(canvas, c, size);
        }
    }

    private void DrawReachedScale(ICanvas canvas, PointF c, float size, float position)
    {
        for (var i = 0; i <= (int)(position * ScaleSteps + 0.003f); i++) DrawTick(canvas, c, size, i, ScaleColor, reached: true);
    }

    private static void DrawTick(ICanvas canvas, PointF c, float size, int index, Color color, bool reached)
    {
        var major = index % 3 == 0;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeSize = size * (major ? 0.013f : 0.009f);
        // Reached ticks are painted over the dim ones; together they come to 95 %.
        canvas.StrokeColor = color.WithAlpha((reached ? 0.91f : 0.45f) * (major ? 1f : 0.7f));
        var a = FirstAngle + Sweep * index / ScaleSteps;
        canvas.DrawLine(At(c, size * (major ? 0.462f : 0.470f), a), At(c, size * 0.490f, a));
    }

    private static void DrawGroove(ICanvas canvas, PointF c, float size)
    {
        var radius = size * 0.425f;
        canvas.StrokeLineCap = LineCap.Round;
        // Groove: dark inside, with light caught by its lower right lip.
        canvas.StrokeSize = size * 0.036f;
        canvas.StrokeColor = Colors.White.WithAlpha(0.10f);
        DrawArc(canvas, new PointF(c.X + size * 0.006f, c.Y + size * 0.006f), radius, FirstAngle, FirstAngle + Sweep);
        canvas.StrokeColor = Color.FromArgb("#101216");
        DrawArc(canvas, c, radius, FirstAngle, FirstAngle + Sweep);
        canvas.StrokeSize = size * 0.022f;
        canvas.StrokeColor = Color.FromArgb("#34383F");
        DrawArc(canvas, c, radius, FirstAngle, FirstAngle + Sweep);
    }

    private void DrawLevel(ICanvas canvas, PointF c, float size, float position, float angle)
    {
        if (position < 0.002f) return;
        var radius = size * 0.425f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        var level = Arc(c, radius, FirstAngle, angle);
        var glow = (float)Glow;
        for (var i = 3; i >= 1; i--)
        {
            canvas.StrokeSize = size * (0.026f + 0.026f * i);
            canvas.StrokeColor = Accent.WithAlpha(0.05f + 0.11f * glow);
            canvas.DrawPath(level);
        }
        canvas.StrokeSize = size * 0.028f;
        canvas.StrokeColor = Blend(Accent, Colors.White, 0.12f * glow);
        canvas.DrawPath(level);
        canvas.StrokeSize = size * 0.006f;
        canvas.StrokeColor = Blend(Accent, Colors.White, 0.35f).WithAlpha(0.35f);
        canvas.DrawPath(level);
    }

    private void DrawGlow(ICanvas canvas, PointF c, float size)
    {
        if (Glow <= 0.01) return;
        // Only the ring around the knob; the body on the canvas below must stay clear.
        Fill(canvas, c, size * 0.47f, Radial(0.5, 0.5, 0.5,
            (0f, Accent.WithAlpha(0f)), (0.785f, Accent.WithAlpha(0f)), (0.795f, Accent.WithAlpha(0.26f * (float)Glow)), (1f, Accent.WithAlpha(0f))));
    }

    private static void DrawShadows(ICanvas canvas, PointF c, float size)
    {
        // Soft cast shadow, away from the light, then a tight one where the knob meets the panel.
        Fill(canvas, new PointF(c.X + size * 0.032f, c.Y + size * 0.050f), size * 0.430f, Radial(0.5, 0.5, 0.5,
            (0f, Colors.Black.WithAlpha(0.80f)), (0.76f, Colors.Black.WithAlpha(0.62f)), (0.88f, Colors.Black.WithAlpha(0.24f)), (1f, Colors.Black.WithAlpha(0f))));
        Fill(canvas, new PointF(c.X + size * 0.008f, c.Y + size * 0.012f), size * 0.385f, Radial(0.5, 0.5, 0.5,
            (0f, Colors.Black), (0.94f, Colors.Black.WithAlpha(0.85f)), (1f, Colors.Black.WithAlpha(0f))));
    }

    private static void DrawSkirt(ICanvas canvas, PointF c, float size)
    {
        // Two opposed gradients make the bevelled edge.
        Fill(canvas, c, size * 0.370f, Lit("#74787F", "#2A2C30", "#08090A"));
        Fill(canvas, c, size * 0.358f, Lit("#303237", "#1B1C1F", "#101113"));
        Fill(canvas, c, size * 0.350f, new SolidPaint(Color.FromArgb("#08090A"))); // gaps between the ridges
    }

    private static void DrawGrip(ICanvas canvas, PointF c, float size, float angle)
    {
        canvas.StrokeLineCap = LineCap.Butt;
        const float step = 360f / Ridges;
        for (var i = 0; i < Ridges; i++)
        {
            var middle = angle + i * step;
            // Each ridge has two flanks facing slightly different ways.
            Flank(middle - step * 0.40f, middle, middle - 38f);
            Flank(middle, middle + step * 0.40f, middle + 38f);
        }

        void Flank(float from, float to, float facing)
        {
            var light = MathF.Max(0f, Cos(facing - LightAngle));
            var shade = 0.085f + 0.36f * light * light;
            var middleOfFlank = (from + to) / 2f;
            canvas.StrokeSize = size * 0.331f * (to - from) * MathF.PI / 180f;
            canvas.StrokeColor = new Color(shade, shade, shade * 1.04f);
            canvas.DrawLine(At(c, size * 0.3125f, middleOfFlank), At(c, size * 0.350f, middleOfFlank));
        }
    }

    private static void DrawRim(ICanvas canvas, PointF c, float size)
    {
        Fill(canvas, c, size * 0.312f, new SolidPaint(Color.FromArgb("#060708")));
        // Brushed metal reflects in two opposite lobes; the one facing the light is stronger.
        canvas.StrokeLineCap = LineCap.Butt;
        canvas.StrokeSize = size * 0.026f;
        const float step = 360f / RimSegments;
        for (var i = 0; i < RimSegments; i++)
        {
            var a = i * step;
            var facing = Cos(a - LightAngle);
            var shade = 0.17f + (facing > 0 ? 0.62f : 0.27f) * MathF.Pow(MathF.Abs(facing), 5) + 0.07f * Grain[i];
            canvas.StrokeColor = new Color(shade, shade * 0.985f, shade * 0.965f);
            canvas.DrawLine(At(c, size * 0.291f, a - step * 0.62f), At(c, size * 0.291f, a + step * 0.62f));
        }
        // Chamfer down to the cap: the side away from the light is the bright one.
        Fill(canvas, c, size * 0.279f, Lit("#050506", "#1D1F22", "#6A6D73"));
    }

    private static void DrawCap(ICanvas canvas, PointF c, float size)
    {
        var radius = size * 0.271f;
        Fill(canvas, c, radius, Radial(0.30, 0.26, 0.86, (0f, Color.FromArgb("#4A4D53")), (0.42f, Color.FromArgb("#2A2C30")), (1f, Color.FromArgb("#111214"))));
        // Faint anisotropic sheen of a turned face.
        for (var i = 0; i < 12; i++)
        {
            var half = 4f + i * 2.6f;
            Wedge(LightAngle, half, 0.013f);
            Wedge(LightAngle + 180f, half * 0.8f, 0.006f);
        }
        canvas.StrokeSize = Math.Max(0.4f, size * 0.004f);
        for (var i = 1; i <= 7; i++)
        {
            canvas.StrokeColor = i % 2 == 0 ? Colors.Black.WithAlpha(0.13f) : Colors.White.WithAlpha(0.035f);
            canvas.DrawCircle(c, radius * (0.10f + 0.115f * i));
        }
        // Shallow dish: shaded where it falls away from the light, lit on the far side.
        Fill(canvas, c, radius * 0.80f, Linear((0f, Colors.Black.WithAlpha(0.38f)), (0.5f, Colors.Black.WithAlpha(0.06f)), (1f, Colors.White.WithAlpha(0.10f))));
        Fill(canvas, new PointF(c.X - radius * 0.36f, c.Y - radius * 0.40f), radius * 0.50f,
            Radial(0.5, 0.5, 0.5, (0f, Colors.White.WithAlpha(0.13f)), (1f, Colors.White.WithAlpha(0f))));

        void Wedge(float middle, float half, float alpha)
        {
            var path = new PathF();
            path.MoveTo(c);
            for (var i = 0; i <= 8; i++) path.LineTo(At(c, radius, middle - half + half * i / 4f));
            path.Close();
            canvas.FillColor = Colors.White.WithAlpha(alpha);
            canvas.FillPath(path);
        }
    }

    private static void DrawIndicator(ICanvas canvas, PointF c, float size, float angle)
    {
        var from = At(c, size * 0.125f, angle);
        var to = At(c, size * 0.252f, angle);
        var offset = size * 0.008f;
        canvas.StrokeLineCap = LineCap.Round;
        // Milled slot (dark edge towards the light, bright edge away from it) filled with white paint.
        canvas.StrokeSize = size * 0.046f;
        canvas.StrokeColor = Colors.White.WithAlpha(0.13f);
        canvas.DrawLine(from.X + offset, from.Y + offset, to.X + offset, to.Y + offset);
        canvas.StrokeColor = Color.FromArgb("#050506");
        canvas.DrawLine(from, to);
        canvas.StrokeSize = size * 0.029f;
        canvas.StrokeColor = Color.FromArgb("#F7F5F0");
        canvas.DrawLine(from, to);
    }

    private static float Cos(float degrees) => MathF.Cos(degrees * MathF.PI / 180f);

    private static PointF At(PointF center, float radius, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        return new PointF(center.X + cos * radius, center.Y + sin * radius);
    }

    private static PathF Arc(PointF center, float radius, float from, float to)
    {
        var steps = Math.Max(2, (int)((to - from) / 4f));
        var path = new PathF();
        path.MoveTo(At(center, radius, from));
        for (var i = 1; i <= steps; i++) path.LineTo(At(center, radius, from + (to - from) * i / steps));
        return path;
    }

    private static void DrawArc(ICanvas canvas, PointF center, float radius, float from, float to)
    {
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(Arc(center, radius, from, to));
    }

    private static void Fill(ICanvas canvas, PointF center, float radius, Paint paint)
    {
        canvas.SetFillPaint(paint, new RectF(center.X - radius, center.Y - radius, radius * 2, radius * 2));
        canvas.FillCircle(center, radius);
    }

    private static Color Blend(Color from, Color to, float amount) => new(
        from.Red + (to.Red - from.Red) * amount, from.Green + (to.Green - from.Green) * amount, from.Blue + (to.Blue - from.Blue) * amount);

    private static Paint Lit(string light, string middle, string dark) =>
        Linear((0f, Color.FromArgb(light)), (0.5f, Color.FromArgb(middle)), (1f, Color.FromArgb(dark)));

    // Runs from the top left to the bottom right of the circle.
    private static LinearGradientPaint Linear(params (float Offset, Color Color)[] stops) =>
        new(Stops(stops), new Point(0.15, 0.15), new Point(0.85, 0.85));

    private static RadialGradientPaint Radial(double x, double y, double radius, params (float Offset, Color Color)[] stops) =>
        new(Stops(stops), new Point(x, y), radius);

    private static PaintGradientStop[] Stops((float Offset, Color Color)[] stops) =>
        Array.ConvertAll(stops, stop => new PaintGradientStop(stop.Offset, stop.Color));
}
