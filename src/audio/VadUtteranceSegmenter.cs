using System.Buffers.Binary;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;
using NAudio.Wave;

namespace LiveCaptionsTranslator.audio
{
    public readonly record struct VadConfig(
        double Sensitivity,
        int SilencePauseMs,
        int MinUtteranceMs,
        int MaxUtteranceSeconds,
        int PreRollMs)
    {
        public static VadConfig FromSetting(TwoWaySetting setting) => new(
            setting.VadSensitivity,
            setting.SilencePauseMs,
            setting.MinUtteranceMs,
            setting.MaxUtteranceSeconds,
            setting.PreRollMs);
    }

    public sealed record UtteranceChunk(
        byte[] WavBytes,
        SpeakerSide ChannelHint,
        TimeSpan Duration,
        DateTime TimestampUtc);

    public sealed class VadUtteranceSegmenter
    {
        public const int TargetSampleRate = 16000;
        private const int FrameMs = 20;
        private const int FrameSamples = TargetSampleRate * FrameMs / 1000; // 320 samples
        private const int KeepTrailingSilenceMs = 160;
        private const int SoftSplitSilenceMs = 180;
        private const int SplitSearchWindowMs = 400;

        private readonly SpeakerSide _channelHint;
        private readonly Func<VadConfig> _configProvider;
        private readonly Action<UtteranceChunk> _onUtterance;
        private readonly Action<bool>? _onSpeakingChanged;
        private readonly Action<double>? _onLevelChanged;

        private readonly object _sync = new();
        private readonly List<short> _framePending = new(FrameSamples * 2);
        private readonly List<short> _utteranceSamples = new(TargetSampleRate * 4);
        private float[] _monoScratch = Array.Empty<float>();
        private short[] _resampleScratch = Array.Empty<short>();
        private short[] _preRollBuffer = Array.Empty<short>();
        private int _preRollWritePos;
        private int _preRollCount;

        private bool _inSpeech;
        private int _speechMs;
        private int _trailingSilenceMs;
        private long _lastBufferTicks;
        private double _resamplePhase;
        private float _lastSample;
        private bool _hasLastSample;

        public bool IsSpeaking
        {
            get
            {
                lock (_sync)
                    return _inSpeech;
            }
        }

        public VadUtteranceSegmenter(
            SpeakerSide channelHint,
            Func<VadConfig> configProvider,
            Action<UtteranceChunk> onUtterance,
            Action<bool>? onSpeakingChanged = null,
            Action<double>? onLevelChanged = null)
        {
            _channelHint = channelHint;
            _configProvider = configProvider ?? throw new ArgumentNullException(nameof(configProvider));
            _onUtterance = onUtterance ?? throw new ArgumentNullException(nameof(onUtterance));
            _onSpeakingChanged = onSpeakingChanged;
            _onLevelChanged = onLevelChanged;
        }

        public void ProcessRawBuffer(byte[] buffer, int bytesRecorded, WaveFormat format)
        {
            if (bytesRecorded <= 0 || format.Channels <= 0 || format.SampleRate <= 0)
                return;

            List<UtteranceChunk>? emitted;
            bool? speakingEvent;
            double? levelEvent;

            lock (_sync)
            {
                _lastBufferTicks = DateTime.UtcNow.Ticks;
                int monoCount = DecodeToMonoFloat(buffer, bytesRecorded, format);
                if (monoCount <= 0)
                    return;

                int pcmCount = ResampleTo16kPcm(_monoScratch.AsSpan(0, monoCount), format.SampleRate);
                if (pcmCount <= 0)
                    return;

                ProcessPcm16kUnlocked(_resampleScratch.AsSpan(0, pcmCount), out emitted, out speakingEvent, out levelEvent);
            }

            DispatchEvents(emitted, speakingEvent, levelEvent);
        }

        public void ProcessPcm16k(ReadOnlySpan<short> samples)
        {
            if (samples.IsEmpty)
                return;

            List<UtteranceChunk>? emitted;
            bool? speakingEvent;
            double? levelEvent;

            lock (_sync)
            {
                _lastBufferTicks = DateTime.UtcNow.Ticks;
                ProcessPcm16kUnlocked(samples, out emitted, out speakingEvent, out levelEvent);
            }

            DispatchEvents(emitted, speakingEvent, levelEvent);
        }

        private void ProcessPcm16kUnlocked(
            ReadOnlySpan<short> samples,
            out List<UtteranceChunk>? emitted,
            out bool? speakingEvent,
            out double? levelEvent)
        {
            emitted = null;
            speakingEvent = null;
            levelEvent = null;

            var cfg = _configProvider();
            EnsurePreRollCapacity(cfg.PreRollMs);

            for (int i = 0; i < samples.Length; i++)
                _framePending.Add(samples[i]);

            int offset = 0;
            while (_framePending.Count - offset >= FrameSamples)
            {
                var (chunk, speakChanged, level) = ProcessSingleFrame(offset, cfg);
                levelEvent = level;
                if (speakChanged.HasValue)
                    speakingEvent = speakChanged.Value;
                if (chunk != null)
                {
                    emitted ??= new List<UtteranceChunk>(1);
                    emitted.Add(chunk);
                }
                offset += FrameSamples;
            }

            if (offset > 0)
                _framePending.RemoveRange(0, offset);
        }

        private void DispatchEvents(List<UtteranceChunk>? emitted, bool? speakingEvent, double? levelEvent)
        {
            if (levelEvent.HasValue)
                _onLevelChanged?.Invoke(levelEvent.Value);
            if (speakingEvent.HasValue)
                _onSpeakingChanged?.Invoke(speakingEvent.Value);
            if (emitted != null)
            {
                foreach (var chunk in emitted)
                    _onUtterance(chunk);
            }
        }

        public void FlushPending() => FlushInternal(staleThresholdTicks: null, nowTicks: 0);

        public bool FlushIfStale(DateTime nowUtc, int silencePauseMs) =>
            FlushInternal(TimeSpan.FromMilliseconds(Math.Max(200, silencePauseMs)).Ticks, nowUtc.Ticks);

        private bool FlushInternal(long? staleThresholdTicks, long nowTicks)
        {
            UtteranceChunk? emitted = null;
            bool stoppedSpeaking = false;

            lock (_sync)
            {
                if (!_inSpeech)
                    return false;
                if (staleThresholdTicks.HasValue &&
                    (_lastBufferTicks <= 0 || nowTicks - _lastBufferTicks < staleThresholdTicks.Value))
                    return false;

                var cfg = _configProvider();
                if (_speechMs >= cfg.MinUtteranceMs && _utteranceSamples.Count > 0)
                    emitted = BuildUtteranceChunk(_utteranceSamples, _channelHint);
                ResetUtteranceState();
                stoppedSpeaking = true;
            }

            if (stoppedSpeaking)
                _onSpeakingChanged?.Invoke(false);
            if (emitted != null)
                _onUtterance(emitted);
            return true;
        }

        public void Reset()
        {
            bool wasSpeaking;
            lock (_sync)
            {
                wasSpeaking = _inSpeech;
                ResetUtteranceState();
                _lastBufferTicks = 0;
                _framePending.Clear();
                _preRollWritePos = 0;
                _preRollCount = 0;
                _resamplePhase = 0;
                _hasLastSample = false;
            }

            if (wasSpeaking)
                _onSpeakingChanged?.Invoke(false);
        }

        private (UtteranceChunk? Chunk, bool? SpeakingChanged, double Level) ProcessSingleFrame(int offset, VadConfig cfg)
        {
            double sumSq = 0;
            for (int i = 0; i < FrameSamples; i++)
            {
                double normalized = _framePending[offset + i] / 32768.0;
                sumSq += normalized * normalized;
            }
            double rms = Math.Sqrt(sumSq / FrameSamples);
            double uiLevel = Math.Clamp(rms / Math.Max(cfg.Sensitivity * 4.0, 0.05), 0.0, 1.0);

            bool? speakChanged = null;
            UtteranceChunk? chunk = null;

            double startThreshold = Math.Clamp(cfg.Sensitivity, 0.001, 0.5);
            // Slight hysteresis avoids splitting words on brief low-energy consonants.
            double continueThreshold = startThreshold * 0.75;

            if (!_inSpeech)
            {
                if (rms >= startThreshold)
                {
                    _inSpeech = true;
                    _speechMs = FrameMs;
                    _trailingSilenceMs = 0;
                    _utteranceSamples.Clear();
                    AppendPreRollToUtterance();
                    AppendFrameToUtterance(offset);
                    speakChanged = true;
                }
                else
                {
                    WriteFrameToPreRoll(offset);
                }

                return (null, speakChanged, uiLevel);
            }

            AppendFrameToUtterance(offset);
            if (rms >= continueThreshold)
            {
                _speechMs += FrameMs;
                _trailingSilenceMs = 0;
            }
            else
            {
                _trailingSilenceMs += FrameMs;
            }

            int maxSamples = Math.Clamp(cfg.MaxUtteranceSeconds, 3, 60) * TargetSampleRate;
            int silencePauseMs = Math.Clamp(cfg.SilencePauseMs, 200, 3000);
            int minUtteranceMs = Math.Clamp(cfg.MinUtteranceMs, 100, 2000);
            int softSplitSamples = maxSamples * 55 / 100;
            bool softSplitReady = _utteranceSamples.Count >= softSplitSamples &&
                                  _trailingSilenceMs >= Math.Min(silencePauseMs, SoftSplitSilenceMs);

            if (_trailingSilenceMs >= silencePauseMs || softSplitReady)
            {
                if (_speechMs >= minUtteranceMs)
                {
                    int trimMs = Math.Max(0, _trailingSilenceMs - KeepTrailingSilenceMs);
                    int trimSamples = Math.Min(trimMs * TargetSampleRate / 1000, Math.Max(0, _utteranceSamples.Count - FrameSamples));
                    int count = _utteranceSamples.Count - trimSamples;
                    chunk = BuildUtteranceChunk(_utteranceSamples, _channelHint, count);
                }

                ResetUtteranceState();
                speakChanged = false;
            }
            else if (_utteranceSamples.Count >= maxSamples)
            {
                int minSplitSamples = Math.Max(FrameSamples, minUtteranceMs * TargetSampleRate / 1000);
                int splitIndex = FindLowestEnergySplitIndex(_utteranceSamples, minSplitSamples);

                if (_speechMs >= minUtteranceMs)
                    chunk = BuildUtteranceChunk(_utteranceSamples, _channelHint, splitIndex);

                // Carry audio after the lowest-energy dip into the next segment so words aren't sliced mid-syllable.
                if (splitIndex < _utteranceSamples.Count)
                {
                    _utteranceSamples.RemoveRange(0, splitIndex);
                    _speechMs = _utteranceSamples.Count * 1000 / TargetSampleRate;
                }
                else
                {
                    _utteranceSamples.Clear();
                    _speechMs = 0;
                }
                _trailingSilenceMs = 0;
            }

            return (chunk, speakChanged, uiLevel);
        }

        private static int FindLowestEnergySplitIndex(List<short> samples, int minSplitSamples)
        {
            int total = samples.Count;
            int searchSamples = SplitSearchWindowMs * TargetSampleRate / 1000;
            int start = Math.Max(minSplitSamples, total - searchSamples);
            if (start + FrameSamples >= total)
                return total;

            int bestIndex = total;
            double bestEnergy = double.MaxValue;
            for (int pos = start; pos + FrameSamples <= total; pos += FrameSamples)
            {
                double energy = 0;
                for (int i = 0; i < FrameSamples; i++)
                {
                    double s = samples[pos + i];
                    energy += s * s;
                }

                if (energy < bestEnergy)
                {
                    bestEnergy = energy;
                    bestIndex = pos + FrameSamples / 2;
                }
            }

            return bestIndex;
        }

        private void EnsurePreRollCapacity(int preRollMs)
        {
            int targetSamples = Math.Clamp(preRollMs, 0, 1000) * TargetSampleRate / 1000;
            if (_preRollBuffer.Length == targetSamples)
                return;

            _preRollBuffer = targetSamples > 0 ? new short[targetSamples] : Array.Empty<short>();
            _preRollWritePos = 0;
            _preRollCount = 0;
        }

        private void WriteFrameToPreRoll(int offset)
        {
            int cap = _preRollBuffer.Length;
            if (cap == 0)
                return;

            for (int i = 0; i < FrameSamples; i++)
            {
                _preRollBuffer[_preRollWritePos] = _framePending[offset + i];
                _preRollWritePos = (_preRollWritePos + 1) % cap;
                if (_preRollCount < cap)
                    _preRollCount++;
            }
        }

        private void AppendPreRollToUtterance()
        {
            int cap = _preRollBuffer.Length;
            if (cap == 0 || _preRollCount == 0)
                return;

            int readStart = (_preRollWritePos - _preRollCount + cap) % cap;
            for (int i = 0; i < _preRollCount; i++)
                _utteranceSamples.Add(_preRollBuffer[(readStart + i) % cap]);

            _preRollWritePos = 0;
            _preRollCount = 0;
        }

        private void AppendFrameToUtterance(int offset)
        {
            for (int i = 0; i < FrameSamples; i++)
                _utteranceSamples.Add(_framePending[offset + i]);
        }

        private void ResetUtteranceState()
        {
            _inSpeech = false;
            _speechMs = 0;
            _trailingSilenceMs = 0;
            _utteranceSamples.Clear();
        }

        private int DecodeToMonoFloat(byte[] buffer, int bytesRecorded, WaveFormat format)
        {
            int channels = format.Channels;
            int bytesPerSample = format.BitsPerSample / 8;
            int frameBytes = channels * bytesPerSample;
            if (frameBytes <= 0)
                return 0;

            int frameCount = bytesRecorded / frameBytes;
            if (frameCount <= 0)
                return 0;

            bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (format is WaveFormatExtensible ext && ext.SubFormat == AudioSubtypes.IeeeFloat);

            if (_monoScratch.Length < frameCount)
                _monoScratch = new float[frameCount];

            for (int f = 0; f < frameCount; f++)
            {
                double acc = 0;
                int baseIdx = f * frameBytes;
                for (int c = 0; c < channels; c++)
                {
                    int sampleIdx = baseIdx + c * bytesPerSample;
                    if (isFloat && bytesPerSample == 4)
                    {
                        acc += BitConverter.ToSingle(buffer, sampleIdx);
                    }
                    else if (bytesPerSample == 2)
                    {
                        acc += BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(sampleIdx, 2)) / 32768.0;
                    }
                    else if (bytesPerSample == 3)
                    {
                        int s24 = buffer[sampleIdx] | (buffer[sampleIdx + 1] << 8) | ((sbyte)buffer[sampleIdx + 2] << 16);
                        acc += s24 / 8388608.0;
                    }
                    else if (bytesPerSample == 4)
                    {
                        acc += BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(sampleIdx, 4)) / 2147483648.0;
                    }
                }
                _monoScratch[f] = (float)(acc / channels);
            }

            return frameCount;
        }

        private int ResampleTo16kPcm(ReadOnlySpan<float> mono, int inputRate)
        {
            if (inputRate == TargetSampleRate)
            {
                if (_resampleScratch.Length < mono.Length)
                    _resampleScratch = new short[mono.Length];
                for (int i = 0; i < mono.Length; i++)
                    _resampleScratch[i] = FloatToPcm16(mono[i]);
                _lastSample = mono[^1];
                _hasLastSample = true;
                return mono.Length;
            }

            double step = (double)inputRate / TargetSampleRate;
            int estimated = (int)Math.Ceiling(mono.Length / step) + 4;
            if (_resampleScratch.Length < estimated)
                _resampleScratch = new short[estimated];

            int count = 0;
            double pos = _resamplePhase;
            while (pos < mono.Length)
            {
                int idx = (int)Math.Floor(pos);
                double frac = pos - idx;
                float s0 = idx < 0
                    ? (_hasLastSample ? _lastSample : mono[0])
                    : mono[idx];
                float s1 = idx + 1 < mono.Length ? mono[idx + 1] : mono[^1];
                float interpolated = (float)(s0 + (s1 - s0) * frac);
                if (count >= _resampleScratch.Length)
                    Array.Resize(ref _resampleScratch, _resampleScratch.Length * 2);
                _resampleScratch[count++] = FloatToPcm16(interpolated);
                pos += step;
            }

            _resamplePhase = pos - mono.Length;
            _lastSample = mono[^1];
            _hasLastSample = true;
            return count;
        }

        private static short FloatToPcm16(float sample)
        {
            if (!float.IsFinite(sample))
                return 0;
            float clamped = Math.Clamp(sample, -1.0f, 1.0f);
            return (short)Math.Round(clamped * short.MaxValue);
        }

        private static UtteranceChunk BuildUtteranceChunk(List<short> samples, SpeakerSide hint, int? countOverride = null)
        {
            int count = countOverride.HasValue
                ? Math.Clamp(countOverride.Value, 0, samples.Count)
                : samples.Count;
            byte[] wav = EncodeWav16kMono(samples, count);
            TimeSpan duration = TimeSpan.FromSeconds((double)count / TargetSampleRate);
            return new UtteranceChunk(wav, hint, duration, DateTime.UtcNow);
        }

        public static byte[] EncodeWav16kMono(IReadOnlyList<short> samples, int count)
        {
            int dataBytes = count * 2;
            var wav = new byte[44 + dataBytes];
            var span = wav.AsSpan();

            // Canonical 44-byte RIFF/WAVE header (PCM 16kHz 16-bit mono).
            wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), 36 + dataBytes);
            wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';
            wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), 16);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(20, 2), 1); // PCM
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(22, 2), 1); // Mono
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), TargetSampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), TargetSampleRate * 2);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(32, 2), 2);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(34, 2), 16);
            wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), dataBytes);

            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteInt16LittleEndian(span.Slice(44 + i * 2, 2), samples[i]);

            return wav;
        }

        private static class AudioSubtypes
        {
            public static readonly Guid IeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
        }
    }
}
