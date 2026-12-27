using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Input;
using VolumeControlApp.Controls;
using global::Windows.System;

namespace VolumeControlApp.Platforms.Windows;

public sealed class KnobFaceHandler : GraphicsViewHandler
{
    protected override PlatformTouchGraphicsView CreatePlatformView() => new KnobFaceView(((KnobFace)VirtualView).Knob);
}

/// <summary>Mouse, wheel, keyboard and screen reader input for a knob.</summary>
public sealed partial class KnobFaceView : PlatformTouchGraphicsView
{
    private readonly StudioKnob _knob;

    public KnobFaceView(StudioKnob knob)
    {
        _knob = knob;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        // Keeps the surrounding scroll view from taking over a touch drag.
        ManipulationMode = ManipulationModes.None;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler((_, e) => { ReleasePointerCapture(e.Pointer); _knob.EndDrag(); }), true);
        PointerCaptureLost += (_, _) => _knob.EndDrag();
        PointerCanceled += (_, _) => _knob.EndDrag();
        PointerEntered += (_, _) => _knob.SetHovered(true);
        PointerExited += (_, _) => _knob.SetHovered(false);
        PointerWheelChanged += OnWheel;
        DoubleTapped += (_, e) => { _knob.ResetToDefault(); e.Handled = true; };
        KeyDown += OnKeyDown;
        Unloaded += (_, _) => { _knob.EndDrag(); _knob.SetHovered(false); };
    }

    private static bool IsShift(PointerRoutedEventArgs e) => e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift);

    // Measured against the window, because the knob itself may scroll while it is held.
    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (point.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        Focus(FocusState.Pointer);
        if (CapturePointer(e.Pointer)) _knob.BeginDrag(point.Position.Y);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e) => _knob.DragTo(e.GetCurrentPoint(null).Position.Y, IsShift(e));

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!_knob.IsEnabled) return;
        _knob.Turn(e.GetCurrentPoint(this).Properties.MouseWheelDelta / 120d, IsShift(e));
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var fine = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Up or VirtualKey.Right: _knob.Turn(1, fine); break;
            case VirtualKey.Down or VirtualKey.Left: _knob.Turn(-1, fine); break;
            case VirtualKey.PageUp: _knob.Turn(10, fine); break;
            case VirtualKey.PageDown: _knob.Turn(-10, fine); break;
            case VirtualKey.Home: _knob.SetValueFromOutside(_knob.Minimum); break;
            case VirtualKey.End: _knob.SetValueFromOutside(_knob.Maximum); break;
            case VirtualKey.Enter: _knob.BeginEdit(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KnobPeer(this, _knob);

    private sealed partial class KnobPeer(KnobFaceView owner, StudioKnob knob) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => nameof(StudioKnob);
        protected override string GetNameCore() => knob.Description is { Length: > 0 } text ? text : knob.Title;
        protected override string GetItemStatusCore() => knob.ValueText;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override bool IsEnabledCore() => knob.IsEnabled;
        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);

        public bool IsReadOnly => !knob.IsEnabled;
        public double Value => knob.Value;
        public double Minimum => knob.Minimum;
        public double Maximum => knob.Maximum;
        public double SmallChange => (knob.Maximum - knob.Minimum) * knob.StepPercent / 100;
        public double LargeChange => SmallChange * 10;
        public void SetValue(double value) => knob.SetValueFromOutside(value);
    }
}
