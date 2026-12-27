				using Microsoft.Extensions.Logging;
using Plugin.Maui.Audio;
#if WINDOWS
using VolumeControlApp.Platforms.Windows;
#endif
using VolumeControlApp.Services;
using VolumeControlApp.ViewModels;

#if WINDOWS
// Native calls load only from System32, never from the app or current folder.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
#endif

namespace VolumeControlApp;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
#if WINDOWS
		Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "00000000");
		// The knob page is packaged and offline, so the embedded browser needs no background traffic or extra services.
		Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
			"--disable-background-networking --disable-sync --disable-extensions --disable-features=Translate,OptimizationHints,MediaRouter");
#endif
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.AddAudio()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

#if WINDOWS
		builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Controls.KnobFace, KnobFaceHandler>());
#endif

		builder.Services.AddSingleton<MainViewModel>();
		builder.Services.AddSingleton<MainPage>();
		builder.Services.AddSingleton<MusicLibrary>();
		builder.Services.AddSingleton<WebEqualizerService>();
		builder.Services.AddSingleton<WebTabVolumeService>();
#if WINDOWS
		builder.Services.AddSingleton<IAudioPlaybackService, WindowsAudioPlaybackService>();
		builder.Services.AddSingleton<ISystemEqualizer, WindowsSystemEqualizer>();
		builder.Services.AddSingleton<ISystemVolumeService, WindowsSystemVolumeService>();
		builder.Services.AddSingleton<IWindowModeService, WindowsWindowModeService>();
#else
#if ANDROID
		builder.Services.AddSingleton<Services.Remote.IRemoteLink, Platforms.Android.AndroidRemoteLink>();
		builder.Services.AddTransient<RemoteViewModel>();
		builder.Services.AddTransient<RemotePage>();
		builder.Services.AddTransient<PhoneDevicesViewModel>();
		builder.Services.AddSingleton<ISystemVolumeService, Platforms.Android.AndroidSystemVolumeService>();
#else
		builder.Services.AddSingleton<ISystemVolumeService, UnsupportedSystemVolumeService>();
#endif
		builder.Services.AddSingleton<IAudioPlaybackService, AudioPlaybackService>();
		builder.Services.AddSingleton<IWindowModeService, UnsupportedWindowModeService>();
#endif

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
