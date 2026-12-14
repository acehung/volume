using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace VolumeControlApp.Controls;

public partial class VirtualRotaryKnob3DView : ContentView
{
	public static readonly BindableProperty ValueProperty = BindableProperty.Create(
		nameof(Value), typeof(double), typeof(VirtualRotaryKnob3DView), 0d, BindingMode.TwoWay,
		coerceValue: (_, value) => Math.Clamp((double)value, 0d, 1d),
		propertyChanged: OnValueChanged);

	public static readonly BindableProperty LedColorHexProperty = BindableProperty.Create(
		nameof(LedColorHex), typeof(string), typeof(VirtualRotaryKnob3DView), "#8065F5",
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty SensitivityProperty = BindableProperty.Create(
		nameof(Sensitivity), typeof(double), typeof(VirtualRotaryKnob3DView), 1.0d,
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty MaxAngleDegreesProperty = BindableProperty.Create(
		nameof(MaxAngleDegrees), typeof(int), typeof(VirtualRotaryKnob3DView), 135,
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty EnableMouseDragProperty = BindableProperty.Create(
		nameof(EnableMouseDrag), typeof(bool), typeof(VirtualRotaryKnob3DView), true,
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty EnableMouseWheelProperty = BindableProperty.Create(
		nameof(EnableMouseWheel), typeof(bool), typeof(VirtualRotaryKnob3DView), true,
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty EnableAnimationsProperty = BindableProperty.Create(
		nameof(EnableAnimations), typeof(bool), typeof(VirtualRotaryKnob3DView), true,
		propertyChanged: OnConfigChanged);

	public static readonly BindableProperty StepPercentProperty = BindableProperty.Create(
		nameof(StepPercent), typeof(int), typeof(VirtualRotaryKnob3DView), 1,
		propertyChanged: OnConfigChanged);

	private bool _isReady;
	private bool _updatingFromWeb;

	public VirtualRotaryKnob3DView()
	{
		InitializeComponent();
		Loaded += OnControlLoaded;
#if WINDOWS
		KnobWebView.HandlerChanged += OnWebViewHandlerChanged;
#endif
	}

	public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
	public string LedColorHex { get => (string)GetValue(LedColorHexProperty); set => SetValue(LedColorHexProperty, value); }
	public double Sensitivity { get => (double)GetValue(SensitivityProperty); set => SetValue(SensitivityProperty, value); }
	public int MaxAngleDegrees { get => (int)GetValue(MaxAngleDegreesProperty); set => SetValue(MaxAngleDegreesProperty, value); }
	public bool EnableMouseDrag { get => (bool)GetValue(EnableMouseDragProperty); set => SetValue(EnableMouseDragProperty, value); }
	public bool EnableMouseWheel { get => (bool)GetValue(EnableMouseWheelProperty); set => SetValue(EnableMouseWheelProperty, value); }
	public bool EnableAnimations { get => (bool)GetValue(EnableAnimationsProperty); set => SetValue(EnableAnimationsProperty, value); }
	public int StepPercent { get => (int)GetValue(StepPercentProperty); set => SetValue(StepPercentProperty, value); }

#if WINDOWS
	private Microsoft.Web.WebView2.Core.CoreWebView2? _coreWebView2;

	private void OnWebViewHandlerChanged(object? sender, EventArgs e)
	{
		if (KnobWebView.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 webView2)
		{
			webView2.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
			if (webView2.CoreWebView2 is not null)
				HookCoreWebView2(webView2.CoreWebView2);

			webView2.CoreWebView2Initialized += (_, _) =>
			{
				webView2.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
				if (webView2.CoreWebView2 is not null)
					HookCoreWebView2(webView2.CoreWebView2);
			};
		}
	}

	private void HookCoreWebView2(Microsoft.Web.WebView2.Core.CoreWebView2 core)
	{
		if (ReferenceEquals(_coreWebView2, core))
			return;

		if (_coreWebView2 is not null)
			_coreWebView2.WebMessageReceived -= OnCoreWebView2MessageReceived;

		_coreWebView2 = core;
		_coreWebView2.WebMessageReceived += OnCoreWebView2MessageReceived;
	}

	private void OnCoreWebView2MessageReceived(
		Microsoft.Web.WebView2.Core.CoreWebView2 sender,
		Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
	{
		var raw = args.TryGetWebMessageAsString();
		ApplyValueFromWeb(raw);
	}
#endif

	private void ApplyValueFromWeb(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
			return;

		if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var next))
			return;

		MainThread.BeginInvokeOnMainThread(() =>
		{
			_updatingFromWeb = true;
			try
			{
				Value = Math.Clamp(next, 0d, 1d);
			}
			finally
			{
				_updatingFromWeb = false;
			}
		});
	}

	private async void OnControlLoaded(object? sender, EventArgs e)
	{
		Loaded -= OnControlLoaded;
		var html = await ReadAssetTextAsync("knob3d.html");
		KnobWebView.Source = new HtmlWebViewSource { Html = html };
	}

	private async void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
	{
		if (_isReady || e.Result != WebNavigationResult.Success)
			return;

#if WINDOWS
		if (KnobWebView.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.WebView2 wv2 && wv2.CoreWebView2 is not null)
			HookCoreWebView2(wv2.CoreWebView2);
#endif

		var threeJs = await ReadAssetTextAsync("three.min.js");
		var gltfLoaderJs = await ReadAssetTextAsync("GLTFLoader.js");
		var glbBase64 = await ReadAssetBase64Async("virtual_volume_knob.glb");

		await KnobWebView.EvaluateJavaScriptAsync(threeJs);
		await KnobWebView.EvaluateJavaScriptAsync(gltfLoaderJs);

		var initial = Value.ToString("0.####", CultureInfo.InvariantCulture);
		var cfgJson = BuildConfigJson();
		await KnobWebView.EvaluateJavaScriptAsync($"window.initKnobScene('{glbBase64}', {initial}, {cfgJson});");
		_isReady = true;
	}

	private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
	{
		const string prefix = "app://knob?v=";
		if (!e.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			return;

		e.Cancel = true;
		var raw = e.Url[prefix.Length..];
		ApplyValueFromWeb(raw);
	}

	private static async void OnValueChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var knob = (VirtualRotaryKnob3DView)bindable;
		if (!knob._isReady || knob._updatingFromWeb)
			return;

		var val = ((double)newValue).ToString("0.####", CultureInfo.InvariantCulture);
		await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobValue({val});");
	}

	private static async void OnConfigChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var knob = (VirtualRotaryKnob3DView)bindable;
		if (!knob._isReady)
			return;

		await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobConfig({knob.BuildConfigJson()});");
	}

	private string BuildConfigJson() => JsonSerializer.Serialize(new
	{
		ledColor = LedColorHex,
		sensitivity = Sensitivity,
		maxAngle = MaxAngleDegrees,
		enableDrag = EnableMouseDrag,
		enableWheel = EnableMouseWheel,
		enableAnimations = EnableAnimations,
		stepPercent = StepPercent
	});

	private static async Task<string> ReadAssetTextAsync(string fileName)
	{
		using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);
		using var reader = new StreamReader(stream);
		return await reader.ReadToEndAsync();
	}

	private static async Task<string> ReadAssetBase64Async(string fileName)
	{
		using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);
		using var ms = new MemoryStream();
		await stream.CopyToAsync(ms);
		return Convert.ToBase64String(ms.ToArray());
	}
}
