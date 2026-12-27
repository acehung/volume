using Plugin.Maui.Audio;

namespace VolumeControlApp.Services;

public sealed class AudioPlaybackService(IAudioManager audioManager) : IAudioPlaybackService
{
    private readonly SemaphoreSlim _playerLock = new(1, 1);
    private IAudioPlayer? _player;
    private Stream? _audioStream;
    private double _volume = 0.5;
    private double _balance;
    private bool _isMuted;
    private bool _playbackEnded;
    private bool _disposed;
    private string? _source;

    public event EventHandler? PlaybackStateChanged;

    public bool IsPlaying => !_disposed && _player?.IsPlaying == true;

    public async Task PlayAsync(string source, bool isMusic = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _playerLock.WaitAsync();
        try
        {
            if (_player is null || _source != source || (_playbackEnded && !_player.CanSeek))
            {
                ReleasePlayer();
                var stream = isMusic ? File.OpenRead(source) : await FileSystem.OpenAppPackageFileAsync(source);
                try
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    _player = audioManager.CreatePlayer(stream);
                    _audioStream = stream;
                    _source = source;
                }
                catch
                {
                    await stream.DisposeAsync();
                    throw;
                }

                _player.PlaybackEnded += OnPlaybackEnded;
            }

            if (_playbackEnded && _player.CanSeek)
                _player.Seek(0);

            _playbackEnded = false;
            ApplyVolume();
            _player.Play();
            PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _playerLock.Release();
        }
    }

    public void Pause()
    {
        if (_player?.IsPlaying != true)
            return;

        _player.Pause();
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetVolume(double volume)
    {
        _volume = Math.Clamp(volume, 0d, 1d);
        ApplyVolume();
    }

    public bool SupportsBalance => true;

    public void SetBalance(double balance)
    {
        _balance = Math.Clamp(balance, -1d, 1d);
        ApplyVolume();
    }

    public void SetMuted(bool isMuted)
    {
        _isMuted = isMuted;
        ApplyVolume();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleasePlayer();
        PlaybackStateChanged = null;
    }

    private void ReleasePlayer()
    {
        if (_player is not null)
        {
            _player.PlaybackEnded -= OnPlaybackEnded;
            _player.Dispose();
            _player = null;
        }

        _audioStream?.Dispose();
        _audioStream = null;
        _playbackEnded = false;
    }

    private void ApplyVolume()
    {
        if (_player is null) return;
        _player.Balance = _balance;
        _player.Volume = _isMuted ? 0d : _volume;
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _player))
            return;

        _playbackEnded = true;
        PlaybackStateChanged?.Invoke(this, EventArgs.Empty);
    }
}
