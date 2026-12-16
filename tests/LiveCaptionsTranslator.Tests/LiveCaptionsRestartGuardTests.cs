using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LiveCaptionsRestartGuardTests
    {
        [Fact]
        public void RecordFailure_AppliesProgressiveBackoff_ThenTripsCircuitBreaker()
        {
            var guard = new LiveCaptionsRestartGuard(maxRestartsInWindow: 3, window: TimeSpan.FromSeconds(60));
            var t0 = new DateTime(2026, 12, 16, 9, 40, 0, DateTimeKind.Utc);

            Assert.False(guard.IsTripped);
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(7)));
            Assert.Equal(10000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(18)));
            Assert.False(guard.IsTripped);

            // 4th rapid crash inside 60s trips circuit breaker to stop infinite warning/restart spam.
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(32)));
            Assert.True(guard.IsTripped);
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(40)));
        }

        [Fact]
        public void RecordFailure_PrunesOldFailuresOutsideWindow_AndResetClearsTrip()
        {
            var guard = new LiveCaptionsRestartGuard(maxRestartsInWindow: 3, window: TimeSpan.FromSeconds(60));
            var t0 = new DateTime(2026, 12, 16, 9, 40, 0, DateTimeKind.Utc);

            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0));
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(10)));
            Assert.Equal(10000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(20)));

            // After 70s of stable operation, older crashes expire and do not trip the breaker.
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(95)));
            Assert.False(guard.IsTripped);

            // Force trip then verify Reset() allows recovery cleanly.
            Assert.Equal(5000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(100)));
            Assert.Equal(10000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(105)));
            Assert.Equal(-1, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(110)));
            Assert.True(guard.IsTripped);

            guard.Reset();
            Assert.False(guard.IsTripped);
            Assert.Equal(2000, guard.RecordFailureAndGetDelayMs(t0.AddSeconds(115)));
        }
    }
}
