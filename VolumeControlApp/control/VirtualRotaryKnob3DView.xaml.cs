using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;
#if WINDOWS
using System.IO;
#endif

namespace VolumeControlApp.Controls;

public partial class VirtualRotaryKnob3DView : ContentView
{
	public static readonly BindableProperty ValueProperty = BindableProperty.Create(
		nameof(Value), typeof(double), typeof(VirtualRotaryKnob3DView), 0d, BindingMode.TwoWay,
		coerceValue: (_, value) => double.IsFinite((double)value) ? Math.Clamp((double)value, 0d, 1d) : 0d,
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

	// WebView2 cannot show XAML content behind it, so it must be given an opaque colour matching its panel.
	public static readonly BindableProperty SurfaceColorProperty = BindableProperty.Create(
		nameof(SurfaceColor), typeof(Color), typeof(VirtualRotaryKnob3DView), Colors.Transparent,
		propertyChanged: (bindable, _, _) => ((VirtualRotaryKnob3DView)bindable).ApplySurfaceColor());
	public Color SurfaceColor { get => (Color)GetValue(SurfaceColorProperty); set => SetValue(SurfaceColorProperty, value); }

	private void ApplySurfaceColor()
	{
#if WINDOWS
		if (KnobWebView.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 webView2)
			return;
		(SurfaceColor ?? Colors.Transparent).ToRgba(out var red, out var green, out var blue, out var alpha);
		webView2.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(alpha, red, green, blue);
#endif
	}

	public static readonly BindableProperty MaterialNameProperty = BindableProperty.Create(nameof(MaterialName), typeof(string), typeof(VirtualRotaryKnob3DView), "Aluminum", propertyChanged: OnConfigChanged);
    public static readonly BindableProperty BeatLevelProperty = BindableProperty.Create(nameof(BeatLevel), typeof(double), typeof(VirtualRotaryKnob3DView), 0d, propertyChanged: OnBeatChanged);
    public static readonly BindableProperty EnableLimitFeedbackProperty = BindableProperty.Create(nameof(EnableLimitFeedback), typeof(bool), typeof(VirtualRotaryKnob3DView), true, propertyChanged: OnConfigChanged);
    public string MaterialName { get => (string)GetValue(MaterialNameProperty); set => SetValue(MaterialNameProperty, value); }
    public double BeatLevel { get => (double)GetValue(BeatLevelProperty); set => SetValue(BeatLevelProperty, value); }
    public bool EnableLimitFeedback { get => (bool)GetValue(EnableLimitFeedbackProperty); set => SetValue(EnableLimitFeedbackProperty, value); }
    private static async void OnBeatChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var knob = (VirtualRotaryKnob3DView)bindable;
        if (!knob._isReady || !knob.IsActive || Math.Abs((double)newValue - knob._sentBeat) < BeatStep && (double)newValue != 0) return;
        knob._sentBeat = (double)newValue;
        try { await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setAudioBeat({(double.IsFinite((double)newValue) ? Math.Clamp((double)newValue, 0, 1) : 0).ToString("0.###", CultureInfo.InvariantCulture)});"); } catch { }
    }

    // Set by the page: false while this knob cannot be seen, so it is not loaded, updated or kept running.
    public static readonly BindableProperty IsActiveProperty = BindableProperty.Create(nameof(IsActive), typeof(bool), typeof(VirtualRotaryKnob3DView), true, propertyChanged: OnIsActiveChanged);
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    // Every change redraws the 3D scene; a phone gets by with fewer of them.
    private static readonly double BeatStep = OperatingSystem.IsAndroid() ? .06 : .01;
    private double _sentBeat;
    private bool _controlLoaded, _started;
    private int _activityVersion;
#if WINDOWS
    private static readonly TimeSpan UnloadDelay = TimeSpan.FromSeconds(10);
    // The embedded browser is most of the app's memory, so it is closed when the knob stays hidden
    // and a fresh one is created when the knob is shown again.
    private void UnloadBrowser()
    {
        var old = KnobWebView;
        _isReady = false;
        _started = false;
        _sentBeat = 0;
        if (_coreWebView2 is not null) _coreWebView2.WebMessageReceived -= OnCoreWebView2MessageReceived;
        _coreWebView2 = null;
        _packagedHtml = null;
        old.HandlerChanged -= OnWebViewHandlerChanged;
        old.Navigating -= OnWebViewNavigating;
        old.Navigated -= OnWebViewNavigated;
        var native = old.Handler?.PlatformView as Microsoft.UI.Xaml.Controls.WebView2;
        Content = null;
        old.Handler?.DisconnectHandler();
        native?.Close();
        WriteKnobDiagnostic("browser closed");
    }
    private void CreateBrowser()
    {
        KnobWebView = new WebView { BackgroundColor = Colors.Transparent };
        KnobWebView.Navigating += OnWebViewNavigating;
        KnobWebView.Navigated += OnWebViewNavigated;
        KnobWebView.HandlerChanged += OnWebViewHandlerChanged;
        Content = KnobWebView;
    }
#endif
    private static async void OnIsActiveChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var knob = (VirtualRotaryKnob3DView)bindable;
        var version = ++knob._activityVersion;
        try
        {
            if (!knob._started)
            {
#if WINDOWS
                if (knob.IsActive && knob.Content is null) knob.CreateBrowser();
#endif
                await knob.StartAsync();
                return;
            }
#if WINDOWS
            if (knob._coreWebView2 is not { } core) return;
            if (!knob.IsActive)
            {
                // The browser can only be suspended after the control has actually been hidden.
                await Task.Delay(700);
                if (knob.IsActive || !knob._isReady) return;
                core.MemoryUsageTargetLevel = Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low;
                var suspended = await core.TrySuspendAsync();
                WriteKnobDiagnostic("suspended: " + suspended);
                if (!knob.IsActive)
                {
                    await Task.Delay(UnloadDelay);
                    if (version == knob._activityVersion && !knob.IsActive && !knob._initializingScene) knob.UnloadBrowser();
                    return;
                }
            }
            if (core.IsSuspended) core.Resume();
            core.MemoryUsageTargetLevel = Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Normal;
#endif
            if (!knob._isReady || !knob.IsActive) return;
            await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobConfig({knob.BuildConfigJson()});");
            await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobValue({knob.Value.ToString("0.####", CultureInfo.InvariantCulture)});");
        }
        catch (Exception ex) { WriteKnobDiagnostic("activity change failed: " + ex.GetType().Name); }
    }
	private string? _packagedHtml;
    private bool _isReady;
    private bool _initializingScene;
	private bool _updatingFromWeb;

	public VirtualRotaryKnob3DView()
	{
		InitializeComponent();
		Loaded += OnControlLoaded;
#if WINDOWS
		KnobWebView.HandlerChanged += OnWebViewHandlerChanged;
#else
		// A rebuilt screen brings a new, empty browser that loads the page again; the scene has to follow.
		KnobWebView.HandlerChanged += (_, _) => _isReady = false;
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
			ApplySurfaceColor();
			if (webView2.CoreWebView2 is not null)
				HookCoreWebView2(webView2.CoreWebView2);

			webView2.CoreWebView2Initialized += (_, _) =>
			{
				ApplySurfaceColor();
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

        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.NavigationStarting += (_, e) =>
        {
            WriteKnobDiagnostic("native navigation: " + (IsTrustedDocument(e.Uri) ? "packaged blank" : "blocked"));
            if (!IsTrustedDocument(e.Uri)) e.Cancel = true;
        };
        core.DOMContentLoaded += async (_, _) => await InitializeNativeSceneAsync(core);
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            // This exact document is served from the packaged bytes in memory.
            // No request for the virtual host is ever forwarded to the network.
            if (string.Equals(e.Request.Uri, PackagedDocumentBase, StringComparison.Ordinal) && _packagedHtml is not null)
            {
                // Only the packaged inline script carries the nonce; injected markup cannot run.
                var nonce = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                var bytes = System.Text.Encoding.UTF8.GetBytes(_packagedHtml.Replace("<script>", $"<script nonce=\"{nonce}\">", StringComparison.Ordinal));
                var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
                e.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK",
                    $"Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; script-src 'nonce-{nonce}'; style-src 'unsafe-inline'; img-src data: blob:; connect-src data: blob:; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'");
            }
            else if (!IsLocalRenderResource(e.Request.Uri))
                e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        };
		_coreWebView2 = core;
		_coreWebView2.WebMessageReceived += OnCoreWebView2MessageReceived;
	}

	private void OnCoreWebView2MessageReceived(
		Microsoft.Web.WebView2.Core.CoreWebView2 sender,
		Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
	{
        if (!_isReady || !IsTrustedDocument(args.Source) || !IsTrustedDocument(sender.Source)) return;
        try { ApplyValueFromWeb(args.TryGetWebMessageAsString()); }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (System.Runtime.InteropServices.COMException) { }
	}
#endif

    private static bool IsLocalRenderResource(string source) =>
        source.StartsWith("blob:https://knob.virtualvolume.invalid/", StringComparison.Ordinal) ||
        source.StartsWith("blob:null/", StringComparison.Ordinal) ||
        source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("data:application/octet-stream", StringComparison.OrdinalIgnoreCase);
    private static void WriteKnobDiagnostic(string message)
    {
#if DEBUG
        try
        {
            var outputDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? FileSystem.CacheDirectory;
            var path = Path.Combine(outputDirectory, "knob-diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length > 32768) File.Delete(path);
            File.AppendAllText(path, DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
#endif
    }

    private const string PackagedDocumentBase = "https://knob.virtualvolume.invalid/";
    private static bool IsTrustedDocument(string? source) =>
        string.Equals(source, PackagedDocumentBase, StringComparison.Ordinal)
#if !WINDOWS
        || string.Equals(source, "about:blank", StringComparison.OrdinalIgnoreCase)
#endif
        ;

	private void ApplyValueFromWeb(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64)
			return;

		if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var next) || !double.IsFinite(next) || next < 0 || next > 1)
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
        _controlLoaded = true;
        await StartAsync();
    }
    private async Task StartAsync()
    {
        if (_started || !_controlLoaded || !IsActive) return;
        _started = true;
        WriteKnobDiagnostic("control loaded");
        try
        {
#if WINDOWS
            if (KnobWebView.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 native)
            {
                WriteKnobDiagnostic("WebView handler not ready");
                _started = false;
                return;
            }
            await native.EnsureCoreWebView2Async();
            HookCoreWebView2(native.CoreWebView2);
            _packagedHtml = await ReadAssetTextAsync("knob3d.html");
            WriteKnobDiagnostic("loading packaged HTML through intercepted virtual document");
            native.CoreWebView2.Navigate(PackagedDocumentBase);
#else
            var html = await ReadAssetTextAsync("knob3d.html");
            KnobWebView.Source = new HtmlWebViewSource { Html = html, BaseUrl = PackagedDocumentBase };
#endif
        }
        catch (Exception ex) { WriteKnobDiagnostic("load failed: " + ex.GetType().Name); }
    }
#if WINDOWS
    private async Task InitializeNativeSceneAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        if (_isReady || _initializingScene || !IsTrustedDocument(core.Source)) return;
        _initializingScene = true;
        try
        {
            var hasDocument = await core.ExecuteScriptAsync("typeof window.initKnobScene === 'function'");
            if (hasDocument != "true") { WriteKnobDiagnostic("blank document before packaged HTML"); return; }
            WriteKnobDiagnostic("initializing native packaged scene");
            var three = await ReadAssetTextAsync("three.min.js");
            var loader = await ReadAssetTextAsync("GLTFLoader.js");
            var model = await ReadAssetBase64Async("virtual_volume_knob.glb");
            await core.ExecuteScriptAsync(three);
            await core.ExecuteScriptAsync(loader);
            var initial = Value.ToString("0.####", CultureInfo.InvariantCulture);
            await core.ExecuteScriptAsync($"window.initKnobScene('{model}', {initial}, {BuildConfigJson()});");
            _isReady = true;
            var status = await core.ExecuteScriptAsync("JSON.stringify({three:!!window.THREE,init:typeof window.initKnobScene,canvas:!!document.querySelector('canvas')})");
            WriteKnobDiagnostic("native renderer initialized: " + status);
        }
        catch (Exception ex) { WriteKnobDiagnostic("scene failed: " + ex.GetType().Name); }
        finally { _initializingScene = false; }
    }
#endif

	private async void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
	{
#if WINDOWS
        await Task.CompletedTask;
        return;
#else
        if (_isReady || e.Result != WebNavigationResult.Success) return;
#if WINDOWS
        // MAUI's event URL can be the HtmlWebViewSource base rather than the
        // native document origin. Authenticate the actual CoreWebView2 source.
        if (KnobWebView.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 wv2 ||
            wv2.CoreWebView2 is null || !IsTrustedDocument(wv2.CoreWebView2.Source))
        {
            WriteKnobDiagnostic("navigation rejected: native source was not packaged blank");
            return;
        }
        HookCoreWebView2(wv2.CoreWebView2);
#else
        if (!IsTrustedDocument(e.Url)) return;
#endif
        WriteKnobDiagnostic("trusted navigation complete; initializing packaged renderer");

		var threeJs = await ReadAssetTextAsync("three.min.js");
		var gltfLoaderJs = await ReadAssetTextAsync("GLTFLoader.js");
		var glbBase64 = await ReadAssetBase64Async("virtual_volume_knob.glb");

		await KnobWebView.EvaluateJavaScriptAsync(threeJs);
		await KnobWebView.EvaluateJavaScriptAsync(gltfLoaderJs);

		var initial = Value.ToString("0.####", CultureInfo.InvariantCulture);
		var cfgJson = BuildConfigJson();
		await KnobWebView.EvaluateJavaScriptAsync($"window.initKnobScene('{glbBase64}', {initial}, {cfgJson});");
        _isReady = true;
        var rendererStatus = await KnobWebView.EvaluateJavaScriptAsync(
            "JSON.stringify({three:!!window.THREE,init:typeof window.initKnobScene,canvas:!!document.querySelector('canvas')})");
        WriteKnobDiagnostic("renderer initialized: " + rendererStatus);
#endif
	}

	private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
	{
#if WINDOWS
        // Native NavigationStarting is installed before NavigateToString and is
        // the Windows origin boundary; MAUI's synthetic URL is not trusted data.
        return;
#else
        if (IsTrustedDocument(e.Url)) return;
        e.Cancel = true;
#if !WINDOWS
        const string prefix = "app://knob?v=";
        if (_isReady && e.Url.StartsWith(prefix, StringComparison.Ordinal))
            ApplyValueFromWeb(e.Url[prefix.Length..]);
#endif
#endif
	}

	private static async void OnValueChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var knob = (VirtualRotaryKnob3DView)bindable;
		if (!knob._isReady || !knob.IsActive || knob._updatingFromWeb)
			return;

		var val = ((double)newValue).ToString("0.####", CultureInfo.InvariantCulture);
		await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobValue({val});");
	}

	private static async void OnConfigChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var knob = (VirtualRotaryKnob3DView)bindable;
		if (!knob._isReady || !knob.IsActive)
			return;

		await knob.KnobWebView.EvaluateJavaScriptAsync($"window.setKnobConfig({knob.BuildConfigJson()});");
	}

	private string BuildConfigJson() => JsonSerializer.Serialize(new
	{
		ledColor = LedColorHex,
		sensitivity = double.IsFinite(Sensitivity) ? Math.Clamp(Sensitivity, .5, 2) : 1,
		maxAngle = Math.Clamp(MaxAngleDegrees, 30, 180),
		enableDrag = EnableMouseDrag,
		enableWheel = EnableMouseWheel,
		enableAnimations = EnableAnimations,
		materialName = MaterialName,
        enableLimitFeedback = EnableLimitFeedback,
        stepPercent = Math.Clamp(StepPercent, 1, 100)
	});

	private static async Task<string> ReadAssetTextAsync(string fileName)
	{
        if (fileName is not ("knob3d.html" or "three.min.js" or "GLTFLoader.js" or "virtual_volume_knob.glb"))
            throw new InvalidDataException("Unknown knob asset.");
		using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);
		using var reader = new StreamReader(stream);
		var text = new System.Text.StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) != 0)
        {
            if (text.Length + read > 4 * 1024 * 1024) throw new InvalidDataException("Knob script exceeds limit.");
            text.Append(buffer, 0, read);
        }
        return text.ToString();
	}

	private static async Task<string> ReadAssetBase64Async(string fileName)
	{
        if (fileName is not ("knob3d.html" or "three.min.js" or "GLTFLoader.js" or "virtual_volume_knob.glb"))
            throw new InvalidDataException("Unknown knob asset.");
		using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);
		using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory())) != 0)
        {
            if (ms.Length + read > 16 * 1024 * 1024) throw new InvalidDataException("Knob asset exceeds limit.");
            await ms.WriteAsync(buffer.AsMemory(0, read));
        }
		return Convert.ToBase64String(ms.ToArray());
	}
}
