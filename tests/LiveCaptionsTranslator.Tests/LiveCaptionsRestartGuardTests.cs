using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LiveCaptionsRestartGuardTests
    {
        [Fact]
        public void RecordFailure_PausesLongerEachTime_ButNeverGivesUp()
        {
            var guard = new LiveCaptionsRestartGuard();
            var t0 = new DateTime(2026, 12, 16, 9, 45, 0, DateTimeKind.Utc);

            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(26)));
            Assert.Equal(10000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(55)));

            // A LiveCaptions that never recovers settles at one attempt per minute (75 s = pause + launch time).
            for (int i = 1; i <= 20; i++)
                Assert.Equal(60000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(55 + 75 * i)));
            Assert.False(guard.IsTripped);
        }

        [Fact]
        public void RecordFailure_PrunesOldFailuresOutsideWindow_AndResetClearsTrip()
        {
            var guard = new LiveCaptionsRestartGuard();
            var t0 = new DateTime(2026, 12, 16, 9, 45, 0, DateTimeKind.Utc);

            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(30)));

            // After >5 minutes of stable operation, older crashes expire and the pause starts short again.
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(6)));

            // Trip() marks a problem only the user can fix; Reset() resumes with a short pause.
            guard.Trip();
            Assert.True(guard.IsTripped);
            guard.Reset();
            Assert.False(guard.IsTripped);
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(7)));
        }

        [Fact]
        public void IsLiveCaptionsAlert_IdentifiesStaleLiveCaptionsWarningsOnly()
        {
            Assert.True(Translator.IsLiveCaptionsAlert("[WARNING] LiveCaptions closed unexpectedly, restarting in 2s..."));
            Assert.True(Translator.IsLiveCaptionsAlert("[WARNING] LiveCaptions: 仍需允许在此设备上处理语音。"));
            Assert.False(Translator.IsLiveCaptionsAlert("[ERROR] Network connection failed"));
            Assert.False(Translator.IsLiveCaptionsAlert(string.Empty));
        }
    }
}
