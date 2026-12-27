using VolumeControlApp.Services.Remote;
using global::Windows.Devices.Bluetooth;
using global::Windows.Devices.Bluetooth.Rfcomm;
using global::Windows.Devices.Radios;
using global::Windows.Networking.Sockets;

namespace VolumeControlApp.Platforms.Windows;

public enum RemoteServerStatus { Stopped, NoAdapter, BluetoothOff, Ready, Failed }

/// <summary>Offers the remote control over Bluetooth. Windows itself only lets paired devices in, over an encrypted link.</summary>
public sealed class WindowsRemoteServer(RemoteHost host, Action onChanged) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RfcommServiceProvider? _provider;
    private StreamSocketListener? _listener;
    private Radio? _radio;
    private bool _wanted;

    public RemoteServerStatus Status { get; private set; }

    public Task StartAsync() { _wanted = true; return UpdateAsync(); }
    public Task StopAsync() { _wanted = false; return UpdateAsync(); }

    private async Task UpdateAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_wanted) { Close(); SetStatus(RemoteServerStatus.Stopped); return; }
            if (_radio is null)
            {
                var adapter = await BluetoothAdapter.GetDefaultAsync();
                if (adapter is not { IsClassicSupported: true }) { SetStatus(RemoteServerStatus.NoAdapter); return; }
                _radio = await adapter.GetRadioAsync();
                _radio.StateChanged += OnRadioStateChanged;
            }
            if (_radio.State != RadioState.On) { Close(); SetStatus(RemoteServerStatus.BluetoothOff); return; }
            if (_listener is not null) return;

            _provider = await RfcommServiceProvider.CreateAsync(RfcommServiceId.FromUuid(RemoteProtocol.ServiceId));
            var listener = new StreamSocketListener();
            listener.ConnectionReceived += OnConnectionReceived;
            _listener = listener;
            await listener.BindServiceNameAsync(_provider.ServiceId.AsString(), SocketProtectionLevel.BluetoothEncryptionWithAuthentication);
            _provider.StartAdvertising(listener);
            SetStatus(RemoteServerStatus.Ready);
        }
        catch (Exception)
        {
            // Typically the radio was switched off while starting.
            Close();
            SetStatus(_radio is { State: not RadioState.On } ? RemoteServerStatus.BluetoothOff : RemoteServerStatus.Failed);
        }
        finally { _gate.Release(); }
    }

    private void OnRadioStateChanged(Radio sender, object args) => _ = UpdateAsync();

    private void OnConnectionReceived(StreamSocketListener sender, StreamSocketListenerConnectionReceivedEventArgs args)
    {
        var socket = args.Socket;
        _ = host.ServeAsync(new RemoteChannel(socket.InputStream.AsStreamForRead(0), socket.OutputStream.AsStreamForWrite(0), socket));
    }

    private void SetStatus(RemoteServerStatus status)
    {
        if (Status == status) return;
        Status = status;
        onChanged();
    }

    private void Close()
    {
        try { _provider?.StopAdvertising(); } catch { /* Already gone with the radio. */ }
        _provider = null;
        _listener?.Dispose();
        _listener = null;
        host.DisconnectAll();
    }

    public void Dispose()
    {
        _wanted = false;
        if (_radio is not null) _radio.StateChanged -= OnRadioStateChanged;
        Close();
    }
}
