using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace KanColleHourlyNotifier;

/// <summary>
/// Plays OGG audio files on a background thread using NAudio + NAudio.Vorbis.
///
/// Guarantees:
///   - Only one file ever plays at a time.
///   - Calling Play() while audio is playing stops it immediately before starting the new file.
/// </summary>
public sealed class AudioPlayer : IDisposable
{
    // Ensures only one PlaySync body runs at a time.
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly object _stateLock = new();

    private CancellationTokenSource? _cts;
    private WaveOutEvent? _activeWaveOut;

    public bool IsMuted { get; set; } = false;

    /// <summary>Volume 0–100. Applied to every new playback.</summary>
    private float _volume = 1.0f;
    public int Volume
    {
        get => (int)Math.Round(_volume * 100);
        set => _volume = Math.Clamp(value, 0, 100) / 100f;
    }

    /// <summary>
    /// Plays the OGG file at <paramref name="filePath"/> asynchronously.
    /// Any currently playing audio is stopped immediately.
    /// No-ops if muted, path is null, or the file is missing.
    /// </summary>
    public void Play(string? filePath)
    {
        if (IsMuted || filePath is null || !File.Exists(filePath))
            return;

        CancellationTokenSource newCts;

        lock (_stateLock)
        {
            // Cancel the in-flight task and stop WaveOut immediately
            // so the semaphore is released quickly.
            _cts?.Cancel();
            _activeWaveOut?.Stop();
            _cts?.Dispose();

            newCts = new CancellationTokenSource();
            _cts = newCts;
        }

        var token = newCts.Token;
        var volume = _volume; // snapshot so mid-playback changes don't affect current file

        Task.Run(() =>
        {
            // Wait for the previous PlaySync to fully exit (fast because Stop() was called).
            _semaphore.Wait();
            try
            {
                // A newer Play() call may have arrived while we were waiting.
                if (token.IsCancellationRequested)
                    return;

                PlaySync(filePath, volume, token);
            }
            catch (OperationCanceledException) { }
            catch { /* never crash the background thread */ }
            finally
            {
                _semaphore.Release();
            }
        });
    }

    private void PlaySync(string filePath, float volume, CancellationToken token)
    {
        using var vorbisReader = new VorbisWaveReader(filePath);

        // VolumeSampleProvider lets us scale amplitude without resampling.
        var volumeProvider = new VolumeSampleProvider(vorbisReader.ToSampleProvider())
        {
            Volume = volume,
        };

        using var waveOut = new WaveOutEvent();

        lock (_stateLock) { _activeWaveOut = waveOut; }
        try
        {
            waveOut.Init(volumeProvider);
            waveOut.Play();

            while (waveOut.PlaybackState == PlaybackState.Playing)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(50);
            }
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeWaveOut, waveOut))
                    _activeWaveOut = null;
            }
        }
    }

    public void Stop()
    {
        lock (_stateLock)
        {
            _cts?.Cancel();
            _activeWaveOut?.Stop();
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            _cts?.Cancel();
            _activeWaveOut?.Stop();
            _cts?.Dispose();
            _cts = null;
        }

        _semaphore.Dispose();
    }
}
