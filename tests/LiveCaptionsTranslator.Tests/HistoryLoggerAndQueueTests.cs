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
    }
}
