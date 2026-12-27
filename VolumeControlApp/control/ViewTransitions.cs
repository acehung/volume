namespace VolumeControlApp.Controls;

/// <summary>
/// Motion between views, using the values of transitions.dev
/// (page-side-by-side: 250 ms, 8 px, cross-fade; panel-reveal: 400 ms; both cubic-bezier(.22,1,.36,1)).
/// The small CSS blur is left out: MAUI has no cheap equivalent for live controls.
/// </summary>
public static class ViewTransitions
{
    public const uint PageDuration = 250;
    public const uint PanelDuration = 400;
    public const double Distance = 8;
    private const string AnimationName = "ViewTransition";

    public static readonly Easing EaseOut = CubicBezier(0.22, 1, 0.36, 1);

    /// <summary>
    /// The app's own setting decides, not the Windows "Animation effects" switch,
    /// so the motion can be used on machines where that is off.
    /// </summary>
    public static bool Enabled { get; set; } = true;

    private static readonly Dictionary<View, View> WebContent = [];

    /// <summary>A WebView2 shows wrong colours while an ancestor is translucent, so it stays hidden until the fade is nearly over.</summary>
    public static void RegisterWebContent(View container, View webContent) => WebContent[container] = webContent;

    internal static void Fade(View view, double opacity)
    {
        view.Opacity = opacity;
        if (WebContent.TryGetValue(view, out var web)) web.Opacity = opacity >= 0.97 ? 1 : 0;
    }

    public static void Reveal(View view)
    {
        if (!Enabled || view.Handler is null) return;
        Fade(view, 0);
        view.TranslationY = Distance;
        view.Animate(AnimationName, t =>
        {
            Fade(view, t);
            view.TranslationY = Distance * (1 - t);
        }, 16, PanelDuration, EaseOut, (_, cancelled) =>
        {
            if (cancelled) return;
            Fade(view, 1);
            view.TranslationY = 0;
        });
    }

    internal static void Slide(View view, double opacity, double x, Action? completed = null)
    {
        view.AbortAnimation(AnimationName);
        double fromOpacity = view.Opacity, fromX = view.TranslationX;
        view.Animate(AnimationName, t =>
        {
            Fade(view, fromOpacity + (opacity - fromOpacity) * t);
            view.TranslationX = fromX + (x - fromX) * t;
        }, 16, PageDuration, EaseOut, (_, cancelled) =>
        {
            if (cancelled) return;
            Fade(view, opacity);
            view.TranslationX = x;
            completed?.Invoke();
        });
    }

    internal static void Snap(View view, bool visible)
    {
        view.AbortAnimation(AnimationName);
        view.IsVisible = visible;
        Fade(view, 1);
        view.TranslationX = 0;
    }

    private static Easing CubicBezier(double x1, double y1, double x2, double y2)
    {
        static double At(double a, double b, double t) => 3 * a * t * (1 - t) * (1 - t) + 3 * b * t * t * (1 - t) + t * t * t;
        return new Easing(x =>
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            double low = 0, high = 1;
            for (var i = 0; i < 20; i++)
            {
                var middle = (low + high) / 2;
                if (At(x1, x2, middle) < x) low = middle; else high = middle;
            }
            return At(y1, y2, (low + high) / 2);
        });
    }
}

/// <summary>Shows one of several overlapping views; the others slide out towards their side.</summary>
public sealed class ViewSwitcher(params View[] views)
{
    private int _current = -1;

    public void Show(View next, bool animate)
    {
        var index = Array.IndexOf(views, next);
        if (index == _current) return;
        var previous = _current;
        _current = index;
        animate = animate && previous >= 0 && ViewTransitions.Enabled && next.Handler is not null;

        for (var i = 0; i < views.Length; i++)
            if (i != index && (!animate || i != previous)) ViewTransitions.Snap(views[i], false);
        if (!animate)
        {
            ViewTransitions.Snap(next, true);
            return;
        }

        var direction = index > previous ? 1 : -1;
        // A view caught while still leaving turns around from where it is.
        if (!next.IsVisible)
        {
            ViewTransitions.Fade(next, 0);
            next.TranslationX = direction * ViewTransitions.Distance;
            next.IsVisible = true;
        }
        ViewTransitions.Slide(next, 1, 0);
        var leaving = views[previous];
        ViewTransitions.Slide(leaving, 0, -direction * ViewTransitions.Distance, () => ViewTransitions.Snap(leaving, false));
    }

    public void ShowAll()
    {
        _current = -1;
        foreach (var view in views) ViewTransitions.Snap(view, true);
    }
}
