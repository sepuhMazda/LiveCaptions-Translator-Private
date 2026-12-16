using System.Buffers.Binary;
using LiveCaptionsTranslator.audio;
using LiveCaptionsTranslator.Utils;
using NAudio.Wave;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class VadSegmenterTests
    {
        private static readonly VadConfig DefaultCfg = new(
            Sensitivity: 0.02,
            SilencePauseMs: 400,
            MinUtteranceMs: 300,
            MaxUtteranceSeconds: 5,
            PreRollMs: 200);

        [Fact]
        public void ProcessRawBuffer_Resamples48kStereoFloat_To16kMonoWav()
        {
            var chunks = new List<UtteranceChunk>();
            var seg = new VadUtteranceSegmenter(SpeakerSide.None, () => DefaultCfg, chunks.Add);

            var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
            byte[] preSilence = GenerateStereoFloat(48000, ms: 300, amplitude: 0f);
            byte[] speech = GenerateStereoFloat(48000, ms: 600, amplitude: 0.25f);
            byte[] postSilence = GenerateStereoFloat(48000, ms: 500, amplitude: 0f);

            seg.ProcessRawBuffer(preSilence, preSilence.Length, format);
            seg.ProcessRawBuffer(speech, speech.Length, format);
            seg.ProcessRawBuffer(postSilence, postSilence.Length, format);

            var chunk = Assert.Single(chunks);
            Assert.Equal(SpeakerSide.None, chunk.ChannelHint);
            Assert.True(chunk.WavBytes.Length > 44);

            // Verify canonical 16kHz 16-bit mono RIFF/WAVE header.
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(chunk.WavBytes, 0, 4));
            Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(chunk.WavBytes, 8, 4));
            Assert.Equal((short)1, BinaryPrimitives.ReadInt16LittleEndian(chunk.WavBytes.AsSpan(22, 2)));
            Assert.Equal(16000, BinaryPrimitives.ReadInt32LittleEndian(chunk.WavBytes.AsSpan(24, 4)));
            Assert.Equal((short)16, BinaryPrimitives.ReadInt16LittleEndian(chunk.WavBytes.AsSpan(34, 2)));
            Assert.True(chunk.Duration.TotalMilliseconds >= 700, $"Expected pre-roll + speech >= 700ms, got {chunk.Duration.TotalMilliseconds}ms");
        }

        [Fact]
        public void ProcessPcm16k_RejectsShortNoiseBurst_BelowMinUtteranceMs()
        {
            var chunks = new List<UtteranceChunk>();
            var seg = new VadUtteranceSegmenter(SpeakerSide.SpeakerA, () => DefaultCfg, chunks.Add);

            seg.ProcessPcm16k(GeneratePcm16k(ms: 120, amplitude: 6000));
            seg.ProcessPcm16k(GeneratePcm16k(ms: 500, amplitude: 0));

            Assert.Empty(chunks);
        }

        [Fact]
        public void ProcessPcm16k_ForceFlushesAtMaxUtteranceSeconds_AndOnFlushPending()
        {
            var chunks = new List<UtteranceChunk>();
            var seg = new VadUtteranceSegmenter(SpeakerSide.SpeakerB, () => DefaultCfg, chunks.Add);

            // Continuous 5.5s speech triggers forced flush at 5s MaxUtteranceSeconds.
            seg.ProcessPcm16k(GeneratePcm16k(ms: 5500, amplitude: 8000));
            Assert.Single(chunks);
            Assert.Equal(SpeakerSide.SpeakerB, chunks[0].ChannelHint);

            // Remaining 0.5s flushes when FlushPending is called.
            seg.FlushPending();
            Assert.Equal(2, chunks.Count);
        }

        [Fact]
        public void ProcessPcm16k_SoftSplitsOnBriefBreathPause_AfterThreshold()
        {
            var cfg = new VadConfig(Sensitivity: 0.02, SilencePauseMs: 650, MinUtteranceMs: 300, MaxUtteranceSeconds: 8, PreRollMs: 200);
            var chunks = new List<UtteranceChunk>();
            var seg = new VadUtteranceSegmenter(SpeakerSide.None, () => cfg, chunks.Add);

            // 4.6s speech (>55% of 8s) followed by a brief 200ms breath pause (<650ms) triggers soft-split immediately.
            seg.ProcessPcm16k(GeneratePcm16k(ms: 4600, amplitude: 7000));
            Assert.Empty(chunks);

            seg.ProcessPcm16k(GeneratePcm16k(ms: 200, amplitude: 0));
            Assert.Single(chunks);
        }

        [Fact]
        public void PassiveMicMeter_ComputesBoundedEqualizerBars_AndHandlesDisposeSafely()
        {
            double[] idle = new double[4];
            PassiveMicMeter.ComputeEqualizerBars(0.0, 0, idle, minHeight: 3.0, maxHeight: 12.0);
            Assert.All(idle, h => Assert.InRange(h, 3.0, 3.6));

            double[] loud = new double[4];
            PassiveMicMeter.ComputeEqualizerBars(0.85, 5, loud, minHeight: 3.0, maxHeight: 12.0);
            Assert.All(loud, h => Assert.InRange(h, 5.0, 12.0));
            Assert.True(loud[1] > loud[3], "Center bar should be taller than outer bar for natural equalizer profile.");

            // NaN/infinity inputs clamp safely without throwing.
            double[] nan = new double[4];
            PassiveMicMeter.ComputeEqualizerBars(double.NaN, 1, nan);
            Assert.All(nan, h => Assert.InRange(h, 3.0, 12.0));

            using var meter = new PassiveMicMeter();
            var sample = meter.Sample();
            Assert.InRange(sample.PeakLevel, 0.0, 1.0);
            meter.Dispose();
            var afterDispose = meter.Sample();
            Assert.False(afterDispose.HasDevice);
        }

        private static byte[] GenerateStereoFloat(int sampleRate, int ms, float amplitude)
        {
            int frames = sampleRate * ms / 1000;
            byte[] bytes = new byte[frames * 2 * sizeof(float)];
            for (int i = 0; i < frames; i++)
            {
                float sample = amplitude == 0f ? 0f : amplitude * MathF.Sin(2f * MathF.PI * 440f * i / sampleRate);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 8, 4), sample);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 8 + 4, 4), sample);
            }
            return bytes;
        }

        private static short[] GeneratePcm16k(int ms, short amplitude)
        {
            int count = VadUtteranceSegmenter.TargetSampleRate * ms / 1000;
            short[] samples = new short[count];
            if (amplitude == 0)
                return samples;

            for (int i = 0; i < count; i++)
                samples[i] = (short)(amplitude * Math.Sin(2.0 * Math.PI * 440.0 * i / VadUtteranceSegmenter.TargetSampleRate));
            return samples;
        }
    }
}
