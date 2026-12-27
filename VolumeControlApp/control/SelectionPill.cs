using System.Diagnostics;

namespace VolumeControlApp.Controls;

/// <summary>
/// The highlight that glides behind a group of tab buttons. Uses the indicator spring of beUI Tabs
/// (https://beui.dev/components/motion/tabs): stiffness 245, damping 36, mass 1.2.
/// Drawn on a canvas so that moving and resizing it never triggers a layout pass.
/// </summary>
public sealed class SelectionPill : GraphicsView, IDrawable
{
    private const double Stiffness = 245, Damping = 36, Mass = 1.2;
    private const double Step = 1 / 240d;
    private const string AnimationName = "SelectionPill";

    private readonly double[] _position = new double[4]; // x, y, width, height
    private readonly double[] _velocity = new double[4];
    private readonly double[] _target = new double[4];
    private readonly HashSet<VisualElement> _watched = [];
    private View? _selected;
    private Color _color = Colors.Transparent;
    private bool _placed;

    public SelectionPill()
    {
        InputTransparent = true;
        Drawable = this;
    }

    public Color PillColor
    {
        get => _color;
        set { _color = value; Invalidate(); }
    }

    public void Select(View view, bool animate)
    {
        if (ReferenceEquals(_selected, view)) return;
        _selected = view;
        // Buttons move when the window is resized or the menu wraps; the pill has to stay with them.
        for (Element? element = view; element is VisualElement visual && !ReferenceEquals(visual, Parent); element = element.Parent)
            if (_watched.Add(visual)) visual.PropertyChanged += OnWatchedPropertyChanged;
        MoveToSelected(animate);
    }

    private void OnWatchedPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(X) or nameof(Y) or nameof(Width) or nameof(Height))
            MoveToSelected(this.AnimationIsRunning(AnimationName));
    }

    private void MoveToSelected(bool animate)
    {
        if (_selected is not { Width: > 0, Height: > 0 } view) return;
        double x = 0, y = 0;
        for (Element? element = view; element is VisualElement visual && !ReferenceEquals(visual, Parent); element = element.Parent)
        {
            x += visual.X;
            y += visual.Y;
        }
        _target[0] = x - X;
        _target[1] = y - Y;
        _target[2] = view.Width;
        _target[3] = view.Height;

        if (!animate || !_placed || Handler is null)
        {
            this.AbortAnimation(AnimationName);
            Settle();
            return;
        }
        // A running spring picks up the new target and keeps its velocity.
        if (this.AnimationIsRunning(AnimationName)) return;
        var clock = Stopwatch.StartNew();
        var simulated = 0d;
        this.Animate(AnimationName, _ =>
        {
            // After a stall, continue from where the pill was instead of jumping to the end.
            var now = clock.Elapsed.TotalSeconds;
            if (now - simulated > 0.05) simulated = now - 0.05;
            for (; simulated < now; simulated += Step) Advance();
            Invalidate();
        }, 16, 1000, Easing.Linear, (_, cancelled) => { if (!cancelled) Settle(); }, () => !IsSettled());
    }

    private void Advance()
    {
        for (var i = 0; i < 4; i++)
        {
            _velocity[i] += (Stiffness * (_target[i] - _position[i]) - Damping * _velocity[i]) / Mass * Step;
            _position[i] += _velocity[i] * Step;
        }
    }

    private bool IsSettled()
    {
        for (var i = 0; i < 4; i++)
            if (Math.Abs(_target[i] - _position[i]) > 0.1 || Math.Abs(_velocity[i]) > 1) return false;
        return true;
    }

    private void Settle()
    {
        _target.CopyTo(_position, 0);
        Array.Clear(_velocity);
        _placed = true;
        Invalidate();
    }

    // Fills whatever the buttons need, and never asks for room itself.
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        base.MeasureOverride(widthConstraint, heightConstraint);
        return DesiredSize = Size.Zero;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (!_placed) return;
        canvas.Antialias = true;
        canvas.FillColor = _color;
        canvas.FillRoundedRectangle((float)_position[0], (float)_position[1], (float)_position[2], (float)_position[3], 10);
    }
}
