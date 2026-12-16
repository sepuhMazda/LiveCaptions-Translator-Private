using System.Threading.Channels;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LiveCaptionsTranslator.audio
{
    public sealed class TwoWayAudioPipeline : IDisposable
    {
        private const int MaxQueuedUtterances = 8;
        private const long LevelThrottleTicks = TimeSpan.TicksPerMillisecond * 65;

        private readonly object _lifecycleLock = new();
        private readonly Channel<UtteranceChunk> _utteranceChannel = Channel.CreateBounded<UtteranceChunk>(
            new BoundedChannelOptions(MaxQueuedUtterances)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false
            });

        private MMDevice? _micDevice;
        private WasapiCapture? _micCapture;
        private VadUtteranceSegmenter? _micSegmenter;

        private MMDevice? _loopbackDevice;
        private WasapiLoopbackCapture? _loopbackCapture;
        private VadUtteranceSegmenter? _loopbackSegmenter;

        private long _lastLevelReportTicks;
        private long _lastActivityTicks;
        private Func<int>? _silencePauseMsProvider;
        private int _isRunning;
        private bool _disposed;

        public ChannelReader<UtteranceChunk> Utterances => _utteranceChannel.Reader;

        public bool IsRunning => Volatile.Read(ref _isRunning) == 1;

        public bool IsSpeaking
        {
            get
            {
                var mic = _micSegmenter;
                var loop = _loopbackSegmenter;
                return (mic?.IsSpeaking ?? false) || (loop?.IsSpeaking ?? false);
            }
        }

        public DateTime LastActivityUtc => new(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);

        public event Action<bool>? SpeakingStateChanged;
        public event Action<double>? AudioLevelChanged;
        public event Action<string>? PipelineError;
        public event Action<Exception>? PipelineStoppedUnexpectedly;

        public void Start(TwoWaySetting setting)
        {
            if (setting == null)
                throw new ArgumentNullException(nameof(setting));

            lock (_lifecycleLock)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(TwoWayAudioPipeline));

                StopCore(flushPending: false);

                try
                {
                    var micHint = setting.AudioTopology == AudioInputTopology.OnlineLoopbackAndMic
                        ? SpeakerSide.SpeakerB
                        : SpeakerSide.None;

                    _micDevice = AudioDeviceManager.ResolveDevice(DataFlow.Capture, setting.MicDeviceId)
                        ?? throw new InvalidOperationException("No active microphone device found.");

                    _micSegmenter = new VadUtteranceSegmenter(
                        micHint,
                        () => VadConfig.FromSetting(setting),
                        EnqueueUtterance,
                        _ => NotifySpeakingChanged(),
                        NotifyLevelChanged);

                    _micCapture = new WasapiCapture(_micDevice);
                    _micCapture.DataAvailable += OnMicDataAvailable;
                    _micCapture.RecordingStopped += OnCaptureRecordingStopped;

                    if (setting.AudioTopology == AudioInputTopology.OnlineLoopbackAndMic)
                    {
                        _loopbackDevice = AudioDeviceManager.ResolveDevice(DataFlow.Render, setting.LoopbackDeviceId)
                            ?? throw new InvalidOperationException("No active audio playback device found for loopback.");

                        _loopbackSegmenter = new VadUtteranceSegmenter(
                            SpeakerSide.SpeakerA,
                            () => VadConfig.FromSetting(setting),
                            EnqueueUtterance,
                            _ => NotifySpeakingChanged(),
                            NotifyLevelChanged);

                        _loopbackCapture = new WasapiLoopbackCapture(_loopbackDevice);
                        _loopbackCapture.DataAvailable += OnLoopbackDataAvailable;
                        _loopbackCapture.RecordingStopped += OnCaptureRecordingStopped;
                    }

                    _silencePauseMsProvider = () => setting.SilencePauseMs;
                    Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
                    // Mark running before StartRecording so immediate capture-thread errors aren't dropped by OnCaptureRecordingStopped.
                    Interlocked.Exchange(ref _isRunning, 1);
                    _micCapture.StartRecording();
                    _loopbackCapture?.StartRecording();
                    AppError.LogInfo("TwoWayAudioPipeline",
                        $"Started ({setting.AudioTopology}) | Mic='{_micDevice.FriendlyName}'" +
                        (_loopbackDevice != null ? $" | Loopback='{_loopbackDevice.FriendlyName}'" : string.Empty));
                }
                catch
                {
                    StopCore(flushPending: false);
                    throw;
                }
            }
        }

        public void Stop(bool flushPending = true)
        {
            lock (_lifecycleLock)
                StopCore(flushPending);
        }

        public void ResetBufferedAudio()
        {
            lock (_lifecycleLock)
            {
                _micSegmenter?.Reset();
                _loopbackSegmenter?.Reset();
            }

            while (_utteranceChannel.Reader.TryRead(out _))
            {
            }

            AudioLevelChanged?.Invoke(0.0);
        }

        public void FlushStaleUtterances(DateTime nowUtc)
        {
            if (!IsRunning)
                return;

            int silencePauseMs = _silencePauseMsProvider?.Invoke() ?? 500;
            _loopbackSegmenter?.FlushIfStale(nowUtc, silencePauseMs);
            _micSegmenter?.FlushIfStale(nowUtc, silencePauseMs);
        }

        private void StopCore(bool flushPending)
        {
            Interlocked.Exchange(ref _isRunning, 0);

            if (_micCapture != null)
            {
                _micCapture.DataAvailable -= OnMicDataAvailable;
                _micCapture.RecordingStopped -= OnCaptureRecordingStopped;
                try { _micCapture.StopRecording(); } catch { }
                try { _micCapture.Dispose(); } catch { }
                _micCapture = null;
            }

            if (_loopbackCapture != null)
            {
                _loopbackCapture.DataAvailable -= OnLoopbackDataAvailable;
                _loopbackCapture.RecordingStopped -= OnCaptureRecordingStopped;
                try { _loopbackCapture.StopRecording(); } catch { }
                try { _loopbackCapture.Dispose(); } catch { }
                _loopbackCapture = null;
            }

            if (flushPending)
            {
                _micSegmenter?.FlushPending();
                _loopbackSegmenter?.FlushPending();
            }
            else
            {
                _micSegmenter?.Reset();
                _loopbackSegmenter?.Reset();
            }

            _micSegmenter = null;
            _loopbackSegmenter = null;

            try { _micDevice?.Dispose(); } catch { }
            _micDevice = null;
            try { _loopbackDevice?.Dispose(); } catch { }
            _loopbackDevice = null;

            AudioLevelChanged?.Invoke(0.0);
            SpeakingStateChanged?.Invoke(false);
        }

        private void OnMicDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (Translator.LogOnlyFlag || e.BytesRecorded <= 0)
                return;

            var capture = _micCapture;
            var segmenter = _micSegmenter;
            if (capture == null || segmenter == null)
                return;

            try
            {
                segmenter.ProcessRawBuffer(e.Buffer, e.BytesRecorded, capture.WaveFormat);
            }
            catch (Exception ex)
            {
                AppError.Log("TwoWayAudioPipeline.MicData", ex);
            }
        }

        private void OnLoopbackDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (Translator.LogOnlyFlag || e.BytesRecorded <= 0)
                return;

            var capture = _loopbackCapture;
            var segmenter = _loopbackSegmenter;
            if (capture == null || segmenter == null)
                return;

            try
            {
                segmenter.ProcessRawBuffer(e.Buffer, e.BytesRecorded, capture.WaveFormat);
            }
            catch (Exception ex)
            {
                AppError.Log("TwoWayAudioPipeline.LoopbackData", ex);
            }
        }

        private void OnCaptureRecordingStopped(object? sender, StoppedEventArgs e) =>
            HandleRecordingStopped(e.Exception);

        internal void HandleRecordingStopped(Exception? exception)
        {
            // Ignore normal stops and duplicate stop notifications when both Mic and Loopback fault together.
            if (exception == null || Interlocked.CompareExchange(ref _isRunning, 0, 1) != 1)
                return;

            AudioLevelChanged?.Invoke(0.0);
            SpeakingStateChanged?.Invoke(false);
            AppError.Log("TwoWayAudioPipeline.RecordingStopped", exception);
            PipelineError?.Invoke($"[WARNING] {AppError.FormatUserMessage(exception)}");
            PipelineStoppedUnexpectedly?.Invoke(exception);
        }

        private void EnqueueUtterance(UtteranceChunk chunk)
        {
            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
            _utteranceChannel.Writer.TryWrite(chunk);
        }

        private void NotifySpeakingChanged()
        {
            bool speaking = IsSpeaking;
            if (speaking)
                Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
            SpeakingStateChanged?.Invoke(speaking);
        }

        private void NotifyLevelChanged(double level)
        {
            long now = DateTime.UtcNow.Ticks;
            long prev = Interlocked.Read(ref _lastLevelReportTicks);
            if (now - prev < LevelThrottleTicks && level > 0.0)
                return;

            Interlocked.Exchange(ref _lastLevelReportTicks, now);
            AudioLevelChanged?.Invoke(level);
        }

        public void Dispose()
        {
            lock (_lifecycleLock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                StopCore(flushPending: false);
                _utteranceChannel.Writer.TryComplete();
            }
        }
    }
}
