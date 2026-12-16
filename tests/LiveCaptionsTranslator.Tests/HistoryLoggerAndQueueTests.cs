using System.IO;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    [Collection("SQLiteSequential")]
    public sealed class HistoryLoggerAndQueueTests
    {
        [Fact]
        public async Task SQLiteHistoryLogger_MigratesLegacySchema_HandlesConcurrency_AndExportsAllFormats()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_db_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string originalDbDir = Translator.Setting?.DatabaseDirectory ?? string.Empty;

            try
            {
                // Seed a legacy v0.5.1 database missing SourceLanguage and SpeakerSide columns.
                string dbPath = Path.Combine(tempDir, SQLiteHistoryLogger.DATABASE_FILENAME);
                using (var seedConn = new SqliteConnection($"Data Source={dbPath};"))
                {
                    seedConn.Open();
                    using var cmd = new SqliteCommand(@"
                        CREATE TABLE TranslationHistory (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT,
                            SourceText TEXT,
                            TranslatedText TEXT,
                            TargetLanguage TEXT,
                            ApiUsed TEXT
                        );
                        INSERT INTO TranslationHistory (Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed)
                        VALUES ('1700000000', 'Legacy Hello', 'Halo Lama', 'id-ID', 'Google');", seedConn);
                    cmd.ExecuteNonQuery();
                }
                SqliteConnection.ClearAllPools();

                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(tempDir, copyExistingDb: false);

                // Concurrent writes + reads must serialize cleanly through _dbGate without race errors.
                var tasks = new List<Task>();
                for (int i = 0; i < 12; i++)
                {
                    int idx = i;
                    tasks.Add(SQLiteHistoryLogger.LogTranslation(
                        $"Source {idx}", $"Translated {idx}", "id-ID", "Google",
                        idx % 2 == 0 ? "zh-CN" : "id-ID",
                        idx % 2 == 0 ? "SpeakerA" : "SpeakerB"));
                    tasks.Add(SQLiteHistoryLogger.LoadHistoryAsync(1, 20, string.Empty));
                }
                await Task.WhenAll(tasks);

                var (rows, _) = await SQLiteHistoryLogger.LoadHistoryAsync(1, 50, string.Empty);
                Assert.Equal(13, rows.Count);
                Assert.Contains(rows, r => r.SourceText == "Legacy Hello" && r.TranslatedText == "Halo Lama");
                Assert.Contains(rows, r => r.SpeakerSide == "SpeakerA" && r.SourceLanguage == "zh-CN");

                // Export CSV, TXT, and SRT and verify 2-way speaker metadata is preserved.
                string csvPath = Path.Combine(tempDir, "out.csv");
                string txtPath = Path.Combine(tempDir, "out.txt");
                string srtPath = Path.Combine(tempDir, "out.srt");

                await SQLiteHistoryLogger.ExportToCSV(csvPath);
                await SQLiteHistoryLogger.ExportToTXT(txtPath);
                await SQLiteHistoryLogger.ExportToSRT(srtPath);

                Assert.Contains("SpeakerA", File.ReadAllText(csvPath));
                Assert.Contains("[SpeakerA | zh-CN -> id-ID]", File.ReadAllText(txtPath));
                Assert.Contains("-->", File.ReadAllText(srtPath));
                Assert.Contains("[SpeakerA | zh-CN -> id-ID]", File.ReadAllText(srtPath));
            }
            finally
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(originalDbDir, copyExistingDb: false);
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
        }

        [Fact]
        public async Task TranslationTaskQueue_IgnoresStaleCompletion_WhenNewerTaskCompletesFirst()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_queue_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string originalDbDir = Translator.Setting?.DatabaseDirectory ?? string.Empty;

            try
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(tempDir, copyExistingDb: false);
                var queue = new TranslationTaskQueue();
                var releaseStale = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool staleTokenCancelled = false;

                // Enqueue slow task #1 that ignores cancellation and resolves later with stale output.
                queue.Enqueue(async ct =>
                {
                    ct.Register(() => staleTokenCancelled = true);
                    return await releaseStale.Task;
                }, "Old text.");

                // Enqueue fast task #2 that finishes first.
                queue.Enqueue(_ => Task.FromResult(("Newest translation", false)), "New text.");

                // Wait briefly for task #2 completion.
                for (int i = 0; i < 40 && queue.Output.translatedText != "Newest translation"; i++)
                    await Task.Delay(25);

                Assert.Equal("Newest translation", queue.Output.translatedText);
                Assert.True(staleTokenCancelled);

                // Resolve stale task #1 after it was already pruned from queue.
                releaseStale.SetResult(("Stale translation", false));
                await Task.Delay(100);

                // Output must still be the newer task's result, never overwritten by stale task #1.
                Assert.Equal("Newest translation", queue.Output.translatedText);
            }
            finally
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(originalDbDir, copyExistingDb: false);
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
        }

        [Fact]
        public async Task TranslationTaskQueue_Reset_CancelsInFlightWork_AndBlocksLateCompletionLeak()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_reset_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string originalDbDir = Translator.Setting?.DatabaseDirectory ?? string.Empty;

            try
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(tempDir, copyExistingDb: false);
                Translator.Caption?.ClearSessionFeed();

                var queue = new TranslationTaskQueue();
                var releaseInFlight = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool tokenCancelled = false;

                queue.Enqueue(async ct =>
                {
                    ct.Register(() => tokenCancelled = true);
                    return await releaseInFlight.Task;
                }, "Stale 1-Way sentence.");

                // Resetting (as on mode switch, Clear, or Pause) cancels token and clears Output immediately.
                queue.Reset();
                Assert.True(tokenCancelled);
                Assert.Equal(string.Empty, queue.Output.translatedText);

                // Even if the HTTP task ignores cancellation and finishes later, generation guard drops it.
                releaseInFlight.SetResult(("Late 1-Way translation", true));
                await Task.Delay(100);

                Assert.Equal(string.Empty, queue.Output.translatedText);
                Assert.Empty(Translator.Caption!.SessionFeed);
                var (rows, _) = await SQLiteHistoryLogger.LoadHistoryAsync(1, 10, string.Empty);
                Assert.Empty(rows);
            }
            finally
            {
                Translator.Caption?.ClearSessionFeed();
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(originalDbDir, copyExistingDb: false);
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
        }

        [Fact]
        public async Task SQLiteHistoryLogger_MigratesLegacyAndUnparseableTimestamps_WithoutInfiniteRecursion()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_ts_mig_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string originalDbDir = Translator.Setting?.DatabaseDirectory ?? string.Empty;

            try
            {
                string dbPath = Path.Combine(tempDir, SQLiteHistoryLogger.DATABASE_FILENAME);
                using (var seedConn = new SqliteConnection($"Data Source={dbPath};"))
                {
                    seedConn.Open();
                    using var cmd = new SqliteCommand(@"
                        CREATE TABLE TranslationHistory (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT,
                            SourceText TEXT,
                            TranslatedText TEXT,
                            TargetLanguage TEXT,
                            ApiUsed TEXT
                        );
                        INSERT INTO TranslationHistory (Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed)
                        VALUES
                            ('2024-08-15 14:30:00', 'Valid date', 'Tanggal valid', 'id-ID', 'Google'),
                            ('unparseable-locale-date', 'Bad date', 'Tanggal rusak', 'id-ID', 'Google'),
                            ('', 'Empty date', 'Kosong', 'id-ID', 'Google'),
                            (NULL, 'Null date', 'Nihil', 'id-ID', 'Google'),
                            ('2024-08-16 15:31:05', 'Next day', 'Hari berikutnya', 'id-ID', 'Google');", seedConn);
                    cmd.ExecuteNonQuery();
                }
                SqliteConnection.ClearAllPools();

                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(tempDir, copyExistingDb: false);

                var (rows, maxPage) = await SQLiteHistoryLogger.LoadHistoryAsync(1, 30, string.Empty);
                Assert.Equal(1, maxPage);
                Assert.Equal(5, rows.Count);

                var (filtered, _) = await SQLiteHistoryLogger.LoadHistoryAsync(1, 30, "Bad date");
                Assert.Single(filtered);
                Assert.Equal("Tanggal rusak", filtered[0].TranslatedText);

                string srtPath = Path.Combine(tempDir, "migrated.srt");
                await SQLiteHistoryLogger.ExportToSRT(srtPath);
                Assert.True(File.Exists(srtPath));

                string srtContent = File.ReadAllText(srtPath);
                Assert.Contains("25:01:05,000 --> 25:01:09,000", srtContent, StringComparison.Ordinal);

                var cueLines = srtContent.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .Where(l => l.Contains(" --> ", StringComparison.Ordinal))
                    .ToList();
                Assert.Equal(5, cueLines.Count);
                long prevEndMs = 0;
                foreach (string line in cueLines)
                {
                    var parts = line.Split(" --> ");
                    long startMs = ParseSrtMs(parts[0]);
                    long endMs = ParseSrtMs(parts[1]);
                    Assert.True(startMs >= prevEndMs, $"SRT cues overlapped/went backwards: '{line}' after {prevEndMs}ms");
                    Assert.True(endMs > startMs, $"SRT cue duration must be positive: '{line}'");
                    prevEndMs = endMs;
                }
            }
            finally
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(originalDbDir, copyExistingDb: false);
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
        }

        [Fact]
        public async Task TranslationTaskQueue_BackpressuresAndCoalescesInterims_WithoutStarvingOldestOrFinal()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_bp_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string originalDbDir = Translator.Setting?.DatabaseDirectory ?? string.Empty;

            try
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(tempDir, copyExistingDb: false);
                var queue = new TranslationTaskQueue();
                var cancelled = new bool[3];
                var gates = Enumerable.Range(0, 3)
                    .Select(_ => new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously))
                    .ToArray();

                for (int i = 0; i < 3; i++)
                {
                    int idx = i;
                    queue.Enqueue(async ct =>
                    {
                        ct.Register(() => cancelled[idx] = true);
                        return await gates[idx].Task;
                    }, $"Interim {idx}");
                }

                bool staleInterimStarted = false;
                bool latestInterimStarted = false;
                var latestInterimGate = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);

                // While 3 tasks are in-flight, new interims must NOT cancel tasks[0] and must coalesce to the latest one.
                queue.Enqueue(_ =>
                {
                    staleInterimStarted = true;
                    return Task.FromResult(("Stale interim", false));
                }, "Interim superseded");
                queue.Enqueue(async _ =>
                {
                    latestInterimStarted = true;
                    return await latestInterimGate.Task;
                }, "Interim latest tail");

                Assert.False(cancelled[0]);
                Assert.False(cancelled[1]);
                Assert.False(cancelled[2]);
                Assert.False(staleInterimStarted);
                Assert.False(latestInterimStarted);

                // Completing tasks[0] frees a slot and automatically starts the latest pending interim (skipping the superseded one).
                gates[0].SetResult(("Done 0", false));
                for (int i = 0; i < 40 && !latestInterimStarted; i++)
                    await Task.Delay(25);

                Assert.True(latestInterimStarted);
                Assert.False(staleInterimStarted);

                // Punctuated revisions of the same sentence coalesce in the pending slot while at capacity (no burst).
                bool rev1Started = false;
                bool rev2Started = false;
                bool distinctFinalStarted = false;
                var rev2Gate = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
                var distinctFinalGate = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);

                queue.Enqueue(_ =>
                {
                    rev1Started = true;
                    return Task.FromResult(("Rev 1", true));
                }, "The budget is approved.");
                queue.Enqueue(async _ =>
                {
                    rev2Started = true;
                    return await rev2Gate.Task;
                }, "The budget is approved today.");

                Assert.False(rev1Started);
                Assert.False(rev2Started);

                // A distinct new sentence promotes the pending final ("The budget is approved today.") so no completed sentence is lost.
                queue.Enqueue(async _ =>
                {
                    distinctFinalStarted = true;
                    return await distinctFinalGate.Task;
                }, "Next we review the schedule.");

                Assert.True(rev2Started);
                Assert.False(rev1Started);
                Assert.False(distinctFinalStarted);
                Assert.False(cancelled[1]);
                Assert.False(cancelled[2]);

                queue.Reset();
                foreach (var g in gates)
                    g.TrySetCanceled();
                latestInterimGate.TrySetCanceled();
                rev2Gate.TrySetCanceled();
                distinctFinalGate.TrySetCanceled();
                await Task.Delay(30);
            }
            finally
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(originalDbDir, copyExistingDb: false);
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }
            }
        }

        private static long ParseSrtMs(string stamp)
        {
            var commaParts = stamp.Split(',');
            var hms = commaParts[0].Split(':');
            long h = long.Parse(hms[0]);
            long m = long.Parse(hms[1]);
            long s = long.Parse(hms[2]);
            long ms = long.Parse(commaParts[1]);
            return ((h * 3600) + (m * 60) + s) * 1000 + ms;
        }
    }
}
