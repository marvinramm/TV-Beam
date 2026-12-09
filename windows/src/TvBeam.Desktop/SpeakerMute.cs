using NAudio.CoreAudioApi;
using TvBeam.Core;

namespace TvBeam.Desktop;

/// <summary>
/// "Sound plays on: TV": the PC's speakers are muted while the TV gets the sound, and unmuted again
/// when casting ends. The muted device is remembered in the settings, so a crash never leaves the
/// PC silent: the next start restores it.
/// </summary>
public static class SpeakerMute
{
    /// <summary>
    /// Audio for the TV with the PC's speakers muted. Preferably captured from the apps themselves,
    /// which muting the speakers doesn't affect. Without that (Windows before 10 2004), speaker
    /// loopback is used, and the speakers are only muted if the device mutes in hardware - a
    /// software mute would silence the TV as well.
    /// </summary>
    public static IAudioSource CreateTvOnlySource(AppSettings settings) =>
        ProcessLoopbackAudioSource.TryCreate() is { } apps
            ? new MutingAudioSource(apps, settings, needsHardwareMute: false)
            : new MutingAudioSource(new LoopbackAudioSource(), settings, needsHardwareMute: true);

    /// <summary>Unmutes the speakers if TV Beam muted them and didn't get to undo it.</summary>
    public static void Restore(AppSettings settings)
    {
        if (settings.MutedSpeaker is not { } id) return;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(id);
            device.AudioEndpointVolume.Mute = false;
        }
        catch (Exception)
        {
            // Device removed: nothing to restore.
        }
        settings.MutedSpeaker = null;
        settings.Save();
    }

    private sealed class MutingAudioSource(IAudioSource inner, AppSettings settings, bool needsHardwareMute) : IAudioSource
    {
        private int _disposed;

        public int SampleRate => inner.SampleRate;
        public int Channels => inner.Channels;

        public event Action<byte[], int>? DataAvailable
        {
            add => inner.DataAvailable += value;
            remove => inner.DataAvailable -= value;
        }

        public void Start()
        {
            inner.Start();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var volume = device.AudioEndpointVolume;
                if (volume.Mute) return; // muted by the user already: leave it alone
                if (needsHardwareMute && !volume.HardwareSupport.HasFlag(EEndpointHardwareSupport.Mute)) return;
                settings.MutedSpeaker = device.ID;
                settings.Save();
                volume.Mute = true;
            }
            catch (Exception)
            {
                // No output device or no access: the sound simply keeps playing on the PC too.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Restore(settings);
            inner.Dispose();
        }
    }
}
