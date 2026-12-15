using System.Runtime.InteropServices;
using LiveCaptionsTranslator.utils;
using NAudio.CoreAudioApi;

namespace LiveCaptionsTranslator.audio
{
    public sealed record AudioDeviceOption(string Id, string FriendlyName, bool IsDefault);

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
