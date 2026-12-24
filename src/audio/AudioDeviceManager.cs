using System.Runtime.InteropServices;
using LiveCaptionsTranslator.utils;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace LiveCaptionsTranslator.audio
{
    public sealed record AudioDeviceOption(string Id, string FriendlyName, bool IsDefault);

    public readonly record struct MicActivitySnapshot(
        bool HasDevice,
        bool IsMuted,
        double PeakLevel,
        string DeviceName,
        bool IsBlocked = false);

    /// <summary>
    /// Passive read-only WASAPI mic meter (never opens a capture stream, so it never conflicts with LiveCaptions).
    /// </summary>
    public sealed class PassiveMicMeter : IDisposable
    {
        private const long RefreshDeviceIntervalMs = 2500;
        private readonly object _sync = new();
        private MMDevice? _cachedDevice;
        private string? _cachedRequestedId;
        private string _cachedName = string.Empty;
        private bool _cachedBlocked;
        private long _lastResolveTick;
        private bool _disposed;

        public MicActivitySnapshot Sample(string? preferredDeviceId = null)
        {
            lock (_sync)
            {
                if (_disposed)
                    return new MicActivitySnapshot(false, false, 0.0, string.Empty);

                string reqId = preferredDeviceId?.Trim() ?? string.Empty;
                long now = Environment.TickCount64;
                bool needsResolve = _cachedDevice == null ||
                                    !string.Equals(_cachedRequestedId, reqId, StringComparison.OrdinalIgnoreCase) ||
                                    now - _lastResolveTick >= RefreshDeviceIntervalMs;

                if (needsResolve)
                {
                    RefreshDeviceUnlocked(reqId);
                    _lastResolveTick = now;
                }

                if (_cachedDevice == null)
                    return new MicActivitySnapshot(false, false, 0.0, string.Empty);

                try
                {
                    bool muted = false;
                    try { muted = _cachedDevice.AudioEndpointVolume?.Mute ?? false; } catch { }

                    double peak = 0.0;
                    if (!muted)
                    {
                        float rawPeak = _cachedDevice.AudioMeterInformation?.MasterPeakValue ?? 0f;
                        // Boost soft conversational speech slightly so quiet voices remain visible on the 12px meter.
                        peak = double.IsFinite(rawPeak) ? Math.Clamp(Math.Sqrt(Math.Max(0.0, rawPeak)), 0.0, 1.0) : 0.0;
                    }

                    return new MicActivitySnapshot(true, muted, peak, _cachedName, _cachedBlocked);
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException)
                {
                    DisposeCachedUnlocked();
                    return new MicActivitySnapshot(false, false, 0.0, string.Empty);
                }
            }
        }

        public static void ComputeEqualizerBars(double normalizedLevel, int phaseTick, Span<double> outHeights, double minHeight = 3.0, double maxHeight = 12.0)
        {
            if (outHeights.Length < 4)
                return;

            double level = double.IsFinite(normalizedLevel) ? Math.Clamp(normalizedLevel, 0.0, 1.0) : 0.0;
            if (level < 0.03)
            {
                outHeights[0] = minHeight;
                outHeights[1] = minHeight + 0.5;
                outHeights[2] = minHeight + 0.5;
                outHeights[3] = minHeight;
                return;
            }

            // Center-weighted organic bar profile so all 4 bars animate naturally with voice cadence.
            ReadOnlySpan<double> weights = [0.68, 1.0, 0.88, 0.62];
            double span = Math.Max(0.0, maxHeight - minHeight);
            for (int i = 0; i < 4; i++)
            {
                double wave = 0.86 + 0.14 * Math.Sin((phaseTick * 0.65) + (i * 1.35));
                double factor = Math.Clamp(level * weights[i] * wave, 0.0, 1.0);
                outHeights[i] = minHeight + span * factor;
            }
        }

        private void RefreshDeviceUnlocked(string reqId)
        {
            DisposeCachedUnlocked();
            _cachedRequestedId = reqId;
            _cachedBlocked = AudioDeviceManager.IsMicrophoneBlockedByWindows();
            try
            {
                _cachedDevice = AudioDeviceManager.ResolveDevice(DataFlow.Capture, reqId);
                _cachedName = _cachedDevice?.FriendlyName ?? string.Empty;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                DisposeCachedUnlocked();
            }
        }

        private void DisposeCachedUnlocked()
        {
            try { _cachedDevice?.Dispose(); } catch { }
            _cachedDevice = null;
            _cachedName = string.Empty;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                    return;
                _disposed = true;
                DisposeCachedUnlocked();
            }
        }
    }

    public static class AudioDeviceManager
    {
        public static List<AudioDeviceOption> GetCaptureDevices() => EnumerateDevices(DataFlow.Capture);

        public static List<AudioDeviceOption> GetPlaybackDevices() => EnumerateDevices(DataFlow.Render);

        private static List<AudioDeviceOption> EnumerateDevices(DataFlow flow)
        {
            var results = new List<AudioDeviceOption>();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                string defaultId = TryGetDefaultDeviceId(enumerator, flow);

                var collection = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
                foreach (var device in collection)
                {
                    using (device)
                    {
                        string id = device.ID ?? string.Empty;
                        string name = device.FriendlyName ?? id;
                        bool isDefault = !string.IsNullOrEmpty(defaultId) &&
                                         string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        results.Add(new AudioDeviceOption(id, name, isDefault));
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                AppError.Log($"AudioDeviceManager.Enumerate({flow})", ex);
            }

            return results
                .OrderByDescending(d => d.IsDefault)
                .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>Windows Settings > Privacy &amp; security > Microphone, for this device or this user.</summary>
        public static bool IsMicrophoneBlockedByWindows()
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            return new[] { Registry.LocalMachine, Registry.CurrentUser }.Any(root =>
            {
                using var key = root.OpenSubKey(path);
                return key?.GetValue("Value") as string == "Deny";
            });
        }

        public static bool IsMicrophoneUsable()
        {
            using var device = ResolveDevice(DataFlow.Capture, null);
            return device != null && !IsMicrophoneBlockedByWindows();
        }

        public static MMDevice? ResolveDevice(DataFlow flow, string? deviceId)
        {
            using var enumerator = new MMDeviceEnumerator();

            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                try
                {
                    var selected = enumerator.GetDevice(deviceId.Trim());
                    if (selected != null && selected.State == DeviceState.Active)
                        return selected;
                    selected?.Dispose();
                }
                catch (Exception ex) when (ex is COMException or ArgumentException)
                {
                    // Fall back to system default if saved device was unplugged or removed.
                }
            }

            try
            {
                return enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            }
            catch (COMException)
            {
                try
                {
                    return enumerator.GetDefaultAudioEndpoint(flow, Role.Communications);
                }
                catch (COMException)
                {
                    return null;
                }
            }
        }

        private static string TryGetDefaultDeviceId(MMDeviceEnumerator enumerator, DataFlow flow)
        {
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
                return def?.ID ?? string.Empty;
            }
            catch (COMException)
            {
                return string.Empty;
            }
        }
    }
}
