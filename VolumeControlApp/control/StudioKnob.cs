using System.Globalization;
using System.Text.RegularExpressions;

namespace VolumeControlApp.Controls;

public enum KnobUnit { Percent, Frequency, Decibel, Factor }

/// <summary>
/// A labelled rotary control with the value range of a slider. Drag up or down or use the wheel to turn it,
/// hold Shift for fine steps, double-click to reset, click the number to type a value.
/// On a touch screen a finger turns it like a real knob, by going round it.
/// </summary>
public sealed partial class StudioKnob : ContentView
{
    private const double DragDistance = 200; // pixels for the whole range
    private const double FineFactor = 0.1;
    private const double DefaultFace = 86;
    private const double MinimumFace = 48;

    public static readonly BindableProperty ValueProperty = BindableProperty.Create(nameof(Value), typeof(double), typeof(StudioKnob), 0d,
        BindingMode.TwoWay, propertyChanged: (b, _, _) => ((StudioKnob)b).OnValueChanged());
    public static readonly BindableProperty MinimumProperty = BindableProperty.Create(nameof(Minimum), typeof(double), typeof(StudioKnob), 0d,
        propertyChanged: (b, _, _) => ((StudioKnob)b).OnValueChanged());
    public static readonly BindableProperty MaximumProperty = BindableProperty.Create(nameof(Maximum), typeof(double), typeof(StudioKnob), 1d,
        propertyChanged: (b, _, _) => ((StudioKnob)b).OnValueChanged());
    public static readonly BindableProperty StepPercentProperty = BindableProperty.Create(nameof(StepPercent), typeof(double), typeof(StudioKnob), 1d);
    public static readonly BindableProperty ValueTextProperty = BindableProperty.Create(nameof(ValueText), typeof(string), typeof(StudioKnob), "",
        propertyChanged: (b, _, value) => ((StudioKnob)b)._valueLabel.Text = (string)value);
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(StudioKnob), "",
        propertyChanged: (b, _, value) => { var label = ((StudioKnob)b)._titleLabel; label.Text = (string)value; label.IsVisible = value is string { Length: > 0 }; });
    public static readonly BindableProperty TextColorProperty = BindableProperty.Create(nameof(TextColor), typeof(Color), typeof(StudioKnob), Colors.White,
        propertyChanged: (b, _, value) => ((StudioKnob)b)._valueLabel.TextColor = (Color)value);
    public static readonly BindableProperty MutedColorProperty = BindableProperty.Create(nameof(MutedColor), typeof(Color), typeof(StudioKnob), Colors.Gray,
        propertyChanged: (b, _, value) => ((StudioKnob)b).OnMutedColorChanged((Color)value));

    private readonly StudioKnobDrawable _drawable = new();
    private readonly StudioKnobDrawable.Body _bodyDrawable = new();
    private readonly GraphicsView _body;
    private readonly KnobFace _face;
    private readonly Label _titleLabel;
    private readonly Label _valueLabel;
    private readonly Entry _editor;
    private double _position; // unrounded, so that steps smaller than the bound value's precision add up
    private double _faceSize = DefaultFace;
    private string _description = "";
    private double _lastY;
#if !WINDOWS
    private PointF _touchLast;
    private bool _touchMoved;
    private long _lastTap;
#endif
    private bool _dragging;
    private bool _hovered;
    private bool _editing;
    private string _editStart = "";

    public StudioKnob()
    {
        _body = new GraphicsView { Drawable = _bodyDrawable, InputTransparent = true, HeightRequest = DefaultFace, WidthRequest = DefaultFace, HorizontalOptions = LayoutOptions.Center };
        _face = new KnobFace(this) { Drawable = _drawable, HeightRequest = DefaultFace, WidthRequest = DefaultFace, HorizontalOptions = LayoutOptions.Center };
        _titleLabel = new Label { IsVisible = false, FontSize = 11, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        _valueLabel = new Label { Margin = new Thickness(0, -7, 0, 0), FontSize = 12, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center, MaxLines = 1 };
        _editor = new Entry { IsVisible = false, Margin = new Thickness(0, -7, 0, 0), FontSize = 12, HorizontalTextAlignment = TextAlignment.Center, MaximumWidthRequest = 84 };
        // The app-wide label style turns disabled text nearly black; here the whole knob is dimmed instead.
        foreach (var label in new[] { _titleLabel, _valueLabel })
            VisualStateManager.SetVisualStateGroups(label,
                [new VisualStateGroup { Name = "CommonStates", States = { new VisualState { Name = "Normal" }, new VisualState { Name = "Disabled" } } }]);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => BeginEdit();
        _valueLabel.GestureRecognizers.Add(tap);
        _editor.Completed += (_, _) => EndEdit(commit: true);
        _editor.Unfocused += (_, _) => EndEdit(commit: true);

        var layout = new Grid { RowSpacing = 1, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(new GridLength(19)) } };
        layout.Add(_titleLabel, 0, 0);
        layout.Add(_body, 0, 1);
        layout.Add(_face, 0, 1);
        layout.Add(_valueLabel, 0, 2);
        layout.Add(_editor, 0, 2);
        Content = layout;
        SizeChanged += (_, _) => FitFace();
#if WINDOWS
        _editor.HandlerChanged += (_, _) => SetUpNativeEditor();
#else
        _face.StartInteraction += (_, e) => { if (e.Touches.Length > 0) { _touchLast = e.Touches[0]; _touchMoved = false; BeginDrag(_touchLast.Y); } };
        _face.DragInteraction += (_, e) =>
        {
            if (e.Touches.Length == 0) return;
            var touch = e.Touches[0];
            // A finger never rests quite still; without this a tap would also turn the knob.
            if (!_touchMoved && touch.Distance(_touchLast) <= 6) return;
            if (_touchMoved && _dragging && KnobTurn.Change(_touchLast.X, _touchLast.Y, touch.X, touch.Y, _face.Width) is { } change) MoveTo(_position + change);
            _touchMoved = true;
            _touchLast = touch;
        };
        _face.EndInteraction += (_, _) =>
        {
            EndDrag();
            var now = Environment.TickCount64;
            // Two quick touches must never throw a volume to its default, which can be 100%.
            if (_touchMoved || Unit == KnobUnit.Percent) _lastTap = 0;
            else if (now - _lastTap < 350) { _lastTap = 0; ResetToDefault(); }
            else _lastTap = now;
        };
        _face.CancelInteraction += (_, _) => EndDrag();
#endif
#if ANDROID
        _face.HandlerChanged += (_, _) =>
        {
            if (_face.Handler?.PlatformView is not Android.Views.View view) return;
            // Otherwise the surrounding scroll view takes over a vertical drag.
            view.Touch += (_, e) =>
            {
                if (IsEnabled && e.Event?.ActionMasked == Android.Views.MotionEventActions.Down) view.Parent?.RequestDisallowInterceptTouchEvent(true);
                e.Handled = false;
            };
        };
#endif
    }

    public event EventHandler? DragStarted;
    public event EventHandler? DragCompleted;

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    /// <summary>Wheel and arrow key step, in percent of the range.</summary>
    public double StepPercent { get => (double)GetValue(StepPercentProperty); set => SetValue(StepPercentProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public Color TextColor { get => (Color)GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public Color MutedColor { get => (Color)GetValue(MutedColorProperty); set => SetValue(MutedColorProperty, value); }
    /// <summary>
    /// Tooltip and screen reader name. Not SemanticProperties.Description, which on a container hides the knob inside it.
    /// </summary>
    public string Description { get => _description; set { _description = value; ToolTipProperties.SetText(_face, value); } }
    /// <summary>Largest diameter; the knob shrinks when there is less room.</summary>
    public double FaceSize
    {
        get => _faceSize;
        set
        {
            _faceSize = value;
            _titleLabel.FontSize = value > DefaultFace ? 14 : 11;
            _valueLabel.FontSize = value > 150 ? 22 : value > DefaultFace ? 16 : 12;
            if (value > DefaultFace) ((Grid)Content).RowDefinitions[2].Height = GridLength.Auto;
            FitFace();
        }
    }
    /// <summary>What a double-click restores, in the same scale as <see cref="Value"/>.</summary>
    public double DefaultValue { get; set; }
    /// <summary>How typed numbers are read. A frequency knob holds the 0–1 position on the 20 Hz–20 kHz log scale.</summary>
    public KnobUnit Unit { get; set; }

    private double Range => Math.Max(1e-9, Maximum - Minimum);
    private double ValuePosition => Math.Clamp((Value - Minimum) / Range, 0, 1);

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName != nameof(IsEnabled) || _face is null) return;
        Opacity = IsEnabled ? 1 : 0.45;
        if (IsEnabled) return;
        EndDrag();
        EndEdit(commit: false);
        SetHovered(false);
    }

    private void OnMutedColorChanged(Color color)
    {
        _titleLabel.TextColor = color;
        _drawable.ScaleColor = _bodyDrawable.ScaleColor = color;
        _body.Invalidate();
        _face.Invalidate();
    }

    private void OnValueChanged()
    {
        // Keep the finer position while the bound value is only a rounded copy of it.
        if (!_dragging && Math.Abs(ValuePosition - _position) > 0.006) _position = ValuePosition;
        var shown = _dragging ? _position : ValuePosition;
        if (_drawable.Position == shown) return;
        _drawable.Position = shown;
        _face.Invalidate();
    }

    private void FitFace()
    {
        if (Width <= 0) return;
        var size = Math.Clamp(Math.Floor(Width), MinimumFace, _faceSize);
        if (_faceSize <= DefaultFace) _titleLabel.FontSize = Width < 64 ? 9.5 : 11;
        if (Math.Abs(_face.HeightRequest - size) <= 0.5) return;
        _body.HeightRequest = _body.WidthRequest = size;
        _face.HeightRequest = _face.WidthRequest = size;
    }

    private void MoveTo(double position)
    {
        _position = Math.Clamp(position, 0, 1);
        Value = Minimum + _position * Range;
        OnValueChanged();
    }

    internal void BeginDrag(double y)
    {
        if (!IsEnabled || _dragging) return;
        EndEdit(commit: true);
        _position = ValuePosition;
        _lastY = y;
        _dragging = true;
        AnimateGlow();
        DragStarted?.Invoke(this, EventArgs.Empty);
    }

    internal void DragTo(double y, bool fine)
    {
        if (!_dragging || y == _lastY) return;
        var change = (_lastY - y) / DragDistance * (fine ? FineFactor : 1);
        _lastY = y;
        MoveTo(_position + change);
    }

    internal void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        OnValueChanged();
        AnimateGlow();
        DragCompleted?.Invoke(this, EventArgs.Empty);
    }

    internal void Turn(double steps, bool fine)
    {
        if (!IsEnabled || _dragging) return;
        MoveTo(_position + steps * StepPercent / 100 * (fine ? FineFactor : 1));
    }

    internal void SetValueFromOutside(double value)
    {
        if (IsEnabled) MoveTo((value - Minimum) / Range);
    }

    internal void ResetToDefault() => SetValueFromOutside(DefaultValue);

    internal void SetHovered(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;
        AnimateGlow();
    }

    private void AnimateGlow()
    {
        var target = !IsEnabled ? 0 : _dragging ? 1 : _hovered ? 0.55 : 0;
        var start = _drawable.Glow;
        this.AbortAnimation("KnobGlow");
        if (Handler is null) { _drawable.Glow = target; return; }
        new Animation(progress =>
        {
            _drawable.Glow = start + (target - start) * progress;
            _face.Invalidate();
        }, 0, 1, Easing.CubicOut).Commit(this, "KnobGlow", 16, 160);
    }

    internal void BeginEdit()
    {
        if (!IsEnabled || _editing) return;
        _editing = true;
        _editor.Text = _editStart = FormatForEdit();
        _valueLabel.IsVisible = false;
        _editor.IsVisible = true;
#if WINDOWS
        // Selected at once: MAUI applies focus and selection later, which could swallow the first typed digit.
        if (_editor.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
        {
            box.UpdateLayout();
            box.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            box.SelectAll();
        }
#else
        Dispatcher.Dispatch(() =>
        {
            if (!_editing) return;
            _editor.Focus();
            _editor.CursorPosition = 0;
            _editor.SelectionLength = _editor.Text?.Length ?? 0;
        });
#endif
    }

    private void EndEdit(bool commit)
    {
        if (!_editing) return;
        _editing = false;
        var text = _editor.Text ?? "";
        _editor.IsVisible = false;
        _valueLabel.IsVisible = true;
        // Leaving the field untouched must not write back a rounded value, or one that has changed since.
        if (commit && text != _editStart && TryParse(text, out var value)) SetValueFromOutside(value);
    }

    private string FormatForEdit() => Unit switch
    {
        KnobUnit.Percent => (Value * 100).ToString("0", CultureInfo.CurrentCulture),
        KnobUnit.Frequency => (20 * Math.Pow(1000, Value)).ToString("0", CultureInfo.CurrentCulture),
        KnobUnit.Decibel => Value.ToString("0.0", CultureInfo.CurrentCulture),
        _ => Value.ToString("0.00", CultureInfo.CurrentCulture)
    };

    // Accepts "62", "62%", "-0,3 dB", "1.5k", "1,5 kHz".
    private bool TryParse(string text, out double value)
    {
        value = 0;
        var match = NumberPattern().Match(text.Replace('−', '-'));
        if (!match.Success) return false;
        var digits = match.Groups[1].Value;
        var thousand = match.Groups[2].Success;
        // "1.000" or "12,500" Hz is a grouped number, not a fraction.
        digits = Unit == KnobUnit.Frequency && !thousand && GroupedPattern().IsMatch(digits)
            ? digits.Replace(".", "").Replace(",", "")
            : digits.Replace(',', '.');
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        value = Unit switch
        {
            KnobUnit.Percent => value / 100,
            KnobUnit.Frequency => Math.Log10(Math.Clamp(value * (thousand ? 1000 : 1), 20, 20000) / 20) / 3,
            _ => value
        };
        value = Math.Clamp(value, Minimum, Maximum);
        return true;
    }

    [GeneratedRegex(@"^\s*([+-]?\d+(?:[.,]\d+)?)\s*(k(?:hz)?)?\s*(?:%|db|hz)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
    [GeneratedRegex(@"^\d{1,2}[.,]\d{3}$")]
    private static partial Regex GroupedPattern();

#if WINDOWS
    private void SetUpNativeEditor()
    {
        if (_editor.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox box) return;
        box.MinHeight = 0;
        box.MinWidth = 0;
        box.Padding = new Microsoft.UI.Xaml.Thickness(4, 2, 4, 2);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Escape) return;
            EndEdit(commit: false);
            e.Handled = true;
        };
    }
#endif
}

/// <summary>The part of a <see cref="StudioKnob"/> that is drawn and turned.</summary>
public sealed class KnobFace(StudioKnob knob) : GraphicsView
{
    public StudioKnob Knob { get; } = knob;
}
