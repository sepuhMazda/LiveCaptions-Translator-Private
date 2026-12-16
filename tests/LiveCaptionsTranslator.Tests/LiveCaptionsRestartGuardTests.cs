using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LiveCaptionsRestartGuardTests
    {
        [Fact]
        public void RecordFailure_AppliesProgressiveBackoff_ThenTripsCircuitBreaker()
        {
            var guard = new LiveCaptionsRestartGuard();
            var t0 = new DateTime(2026, 12, 16, 9, 45, 0, DateTimeKind.Utc);

            // Even crashes spaced 25-30s apart (real Windows LiveCaptions crash-cycle cadence) must trip within 3 minutes.
            Assert.False(guard.IsTripped);
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(26)));
            Assert.False(guard.IsTripped);

            // 3rd crash within 3 minutes trips the circuit breaker and stops restart spam.
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(55)));
            Assert.True(guard.IsTripped);
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(70)));
        }

        [Fact]
        public void RecordFailure_PrunesOldFailuresOutsideWindow_AndResetClearsTrip()
        {
            var guard = new LiveCaptionsRestartGuard(maxRestartsInWindow: 2, window: TimeSpan.FromMinutes(3));
            var t0 = new DateTime(2026, 12, 16, 9, 45, 0, DateTimeKind.Utc);

            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(30)));

            // After >3 minutes of stable operation, older crashes expire and do not trip the breaker.
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(4)));
            Assert.False(guard.IsTripped);

            // Force trip then verify Reset() allows recovery cleanly.
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(4).AddSeconds(25)));
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(4).AddSeconds(50)));
            Assert.True(guard.IsTripped);

            guard.Reset();
            Assert.False(guard.IsTripped);
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(5)));

            // Explicit Trip() (e.g. startup failure) halts background auto-restarts immediately.
            guard.Trip();
            Assert.True(guard.IsTripped);
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddMinutes(6)));
        }

        [Fact]
        public void IsLiveCaptionsAlert_IdentifiesStaleLiveCaptionsWarningsOnly()
        {
            Assert.True(Translator.IsLiveCaptionsAlert("[WARNING] LiveCaptions closed unexpectedly, restarting in 2s..."));
            Assert.True(Translator.IsLiveCaptionsAlert("[WARNING] Windows LiveCaptions keeps crashing."));
            Assert.False(Translator.IsLiveCaptionsAlert("[ERROR] Network connection failed"));
            Assert.False(Translator.IsLiveCaptionsAlert(string.Empty));
        }
    }
}
