using Android.Bluetooth;
using Android.Content;
using Android.OS;
using Java.Util;
using VolumeControlApp.Services.Remote;

namespace VolumeControlApp.Platforms.Android;

public sealed class AndroidRemoteLink : IRemoteLink
{
    private static BluetoothAdapter? Adapter =>
        (global::Android.App.Application.Context.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;

    public bool IsOn => Adapter?.IsEnabled == true;

    public async Task<bool> RequestAccessAsync()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31)) return true;
        var status = await Permissions.CheckStatusAsync<ConnectPermission>();
        if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<ConnectPermission>();
        return status == PermissionStatus.Granted;
    }

    public IReadOnlyList<RemoteDevice> GetPairedComputers() =>
        [.. (Adapter?.BondedDevices ?? [])
            // Headphones and watches cannot run the app. A few laptops report no class, so those stay in the list.
            .Where(device => device.BluetoothClass?.MajorDeviceClass is null or MajorDeviceClass.Computer or MajorDeviceClass.Uncategorized or MajorDeviceClass.Misc)
            .Select(device => new RemoteDevice(device.Address!, device.Name ?? device.Address!)).OrderBy(device => device.Name)];

    public async Task<RemoteChannel> ConnectAsync(RemoteDevice device, CancellationToken cancellation)
    {
        var remote = Adapter?.GetRemoteDevice(device.Address) ?? throw new IOException("Bluetooth is off.");
        // The secure variant: encrypted, and only with the paired device.
        var socket = remote.CreateRfcommSocketToServiceRecord(UUID.FromString(RemoteProtocol.ServiceId.ToString())) ?? throw new IOException("No socket.");
        var owner = new SocketOwner(socket);
        try
        {
            // Connect blocks and can only be interrupted by closing the socket.
            await using var closing = cancellation.Register(owner.Dispose);
            await Task.Run(socket.Connect, CancellationToken.None).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            return new RemoteChannel(socket.InputStream!, socket.OutputStream!, owner);
        }
        catch (Exception error)
        {
            owner.Dispose();
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("The laptop did not answer.", error);
        }
    }

    public void OpenSettings()
    {
        var intent = new Intent(global::Android.Provider.Settings.ActionBluetoothSettings);
        intent.AddFlags(ActivityFlags.NewTask);
        global::Android.App.Application.Context.StartActivity(intent);
    }

    private sealed class SocketOwner(BluetoothSocket socket) : IDisposable
    {
        public void Dispose() { try { socket.Close(); } catch (Java.IO.IOException) { } }
    }

    private sealed class ConnectPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            Build.VERSION.SdkInt >= BuildVersionCodes.S ? [(global::Android.Manifest.Permission.BluetoothConnect, true)] : [];
    }
}
