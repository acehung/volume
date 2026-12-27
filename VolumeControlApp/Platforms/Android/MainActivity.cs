using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.Views;

namespace VolumeControlApp;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    /// <summary>Set by the main page. Returns false to leave the key to Android.</summary>
    internal static Func<bool, bool>? VolumeStep { get; set; }

    public override bool DispatchKeyEvent(KeyEvent? e) => HandleVolumeKey(e, VolumeStep) || base.DispatchKeyEvent(e);

    private static bool _taken;

    /// <summary>The volume keys: <paramref name="step"/> gets true for louder. Holding a key repeats it.</summary>
    internal static bool HandleVolumeKey(KeyEvent? e, Func<bool, bool>? step)
    {
        if (e?.KeyCode is not (Keycode.VolumeUp or Keycode.VolumeDown)) return false;
        if (e.Action != KeyEventActions.Down) return _taken; // the release belongs to whoever took the press
        // During a call the keys belong to the call.
        var audio = Android.App.Application.Context.GetSystemService(Context.AudioService) as AudioManager;
        return _taken = audio?.Mode is not (Mode.InCall or Mode.InCommunication) && step?.Invoke(e.KeyCode == Keycode.VolumeUp) == true;
    }
}

/// <summary>A page opened on top is a dialog of its own, and the activity never sees its keys.</summary>
internal sealed class VolumeKeyListener(Func<bool, bool> step) : Java.Lang.Object, IDialogInterfaceOnKeyListener
{
    public bool OnKey(IDialogInterface? dialog, Keycode keyCode, KeyEvent? e) => MainActivity.HandleVolumeKey(e, step);

    public static void Attach(Func<bool, bool> step)
    {
        if (Platform.CurrentActivity is not AndroidX.Fragment.App.FragmentActivity activity) return;
        foreach (var fragment in activity.SupportFragmentManager.Fragments)
            if (fragment is AndroidX.Fragment.App.DialogFragment { Dialog: { } dialog }) dialog.SetOnKeyListener(new VolumeKeyListener(step));
    }
}
