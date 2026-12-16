using System.IO;
using System.Text;
using System.Globalization;
using Microsoft.Data.Sqlite;
using CsvHelper;

using LiveCaptionsTranslator.models;

namespace LiveCaptionsTranslator.utils
{
    public static class SQLiteHistoryLogger
    {
        public const string DATABASE_FILENAME = "translation_history.db";

        private static SqliteConnection? _sharedConnection;
        private static bool _schemaInitialized;
        private static readonly object _connectionLock = new object();
        private static readonly SemaphoreSlim _dbGate = new(1, 1);

        public static string GetDatabaseFilePath(string? directoryOverride = null)
        {
            string? dir = directoryOverride ?? Translator.Setting?.DatabaseDirectory;
            return string.IsNullOrWhiteSpace(dir)
                ? Path.Combine(AppError.GetAppDirectory(), DATABASE_FILENAME)
                : Path.Combine(dir, DATABASE_FILENAME);
        }

        public static string ConnectionString => $"Data Source={GetDatabaseFilePath()};";

        static SQLiteHistoryLogger()
        {
            try
            {
                InitializeDatabase();
            }
            catch (Exception ex)
            {
                AppError.Log("SQLiteHistoryLogger.StaticInit", ex);
            }
        }

        private static void InitializeDatabase()
        {
            lock (_connectionLock)
            {
                var conn = GetConnectionUnlocked();
                InitializeSchemaUnlocked(conn);
                _schemaInitialized = true;
            }
        }

        private static void InitializeSchemaUnlocked(SqliteConnection conn)
        {
            using (var command = new SqliteCommand(@"
                CREATE TABLE IF NOT EXISTS TranslationHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Timestamp TEXT,
                    SourceText TEXT,
                    TranslatedText TEXT,
                    TargetLanguage TEXT,
                    ApiUsed TEXT,
                    SourceLanguage TEXT DEFAULT '',
                    SpeakerSide TEXT DEFAULT ''
                );", conn))
            {
                command.ExecuteNonQuery();
            }

            EnsureColumnExists(conn, "SourceLanguage", "TEXT DEFAULT ''");
            EnsureColumnExists(conn, "SpeakerSide", "TEXT DEFAULT ''");
        }

        private static void EnsureColumnExists(SqliteConnection conn, string columnName, string columnDef)
        {
            bool exists = false;
            using (var pragma = new SqliteCommand("PRAGMA table_info(TranslationHistory);", conn))
            using (var reader = pragma.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
            }

            if (!exists)
            {
                using var alter = new SqliteCommand(
                    $"ALTER TABLE TranslationHistory ADD COLUMN {columnName} {columnDef};", conn);
                alter.ExecuteNonQuery();
            }
        }

        private static SqliteConnection GetConnection()
        {
            lock (_connectionLock)
            {
                var conn = GetConnectionUnlocked();
                if (!_schemaInitialized)
                {
                    InitializeSchemaUnlocked(conn);
                    _schemaInitialized = true;
                }
                return conn;
            }
        }

        private static SqliteConnection GetConnectionUnlocked()
        {
            if (_sharedConnection == null)
            {
                _sharedConnection = new SqliteConnection(ConnectionString);
                _sharedConnection.Open();
            }
            else if (_sharedConnection.State != System.Data.ConnectionState.Open)
            {
                try
                {
                    _sharedConnection.Open();
                }
                catch
                {
                    _sharedConnection.Dispose();
                    _sharedConnection = new SqliteConnection(ConnectionString);
                    _sharedConnection.Open();
                }
            }

            return _sharedConnection;
        }

        public static async Task SwitchDatabaseDirectoryAsync(string? newDirectory, bool copyExistingDb = true)
        {
            string targetDir = string.IsNullOrWhiteSpace(newDirectory)
                ? string.Empty
                : Path.GetFullPath(newDirectory.Trim());

            string oldDbPath = GetDatabaseFilePath();
            string newDbPath = GetDatabaseFilePath(targetDir);

            if (string.Equals(oldDbPath, newDbPath, StringComparison.OrdinalIgnoreCase))
            {
                if (Translator.Setting != null)
                    Translator.Setting.DatabaseDirectory = targetDir;
                return;
            }

            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
                // Verify write permission before closing the active connection.
                string probePath = Path.Combine(targetDir, $".lct_write_test_{Guid.NewGuid():N}");
                using (File.Create(probePath, 1, FileOptions.DeleteOnClose))
                {
                }
            }

            await _dbGate.WaitAsync();
            try
            {
                lock (_connectionLock)
                {
                    if (_sharedConnection != null)
                    {
                        if (_sharedConnection.State != System.Data.ConnectionState.Closed)
                            _sharedConnection.Close();
                        SqliteConnection.ClearPool(_sharedConnection);
                        _sharedConnection.Dispose();
                        _sharedConnection = null;
                    }
                    _schemaInitialized = false;
                    SqliteConnection.ClearAllPools();

                    if (copyExistingDb && File.Exists(oldDbPath) && !File.Exists(newDbPath))
                        File.Copy(oldDbPath, newDbPath, overwrite: false);

                    if (Translator.Setting != null)
                        Translator.Setting.DatabaseDirectory = targetDir;

                    InitializeDatabase();
                }
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static Task LogTranslation(string sourceText, string translatedText,
            string targetLanguage, string apiUsed, CancellationToken token = default) =>
            LogTranslation(sourceText, translatedText, targetLanguage, apiUsed, string.Empty, string.Empty, token);

        public static async Task LogTranslation(string sourceText, string translatedText,
            string targetLanguage, string apiUsed, string sourceLanguage, string speakerSide,
            CancellationToken token = default)
        {
            string insertQuery = @"
                INSERT INTO TranslationHistory (Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed, SourceLanguage, SpeakerSide)
                VALUES (@Timestamp, @SourceText, @TranslatedText, @TargetLanguage, @ApiUsed, @SourceLanguage, @SpeakerSide)";

            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(insertQuery, GetConnection());
                command.Parameters.AddWithValue("@Timestamp", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                command.Parameters.AddWithValue("@SourceText", sourceText);
                command.Parameters.AddWithValue("@TranslatedText", translatedText);
                command.Parameters.AddWithValue("@TargetLanguage", targetLanguage);
                command.Parameters.AddWithValue("@ApiUsed", apiUsed);
                command.Parameters.AddWithValue("@SourceLanguage", sourceLanguage ?? string.Empty);
                command.Parameters.AddWithValue("@SpeakerSide", speakerSide ?? string.Empty);
                await command.ExecuteNonQueryAsync(token);
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static async Task<(List<TranslationHistoryEntry>, int)> LoadHistoryAsync(
            int page, int maxRow, string searchText, CancellationToken token = default)
        {
            var history = new List<TranslationHistoryEntry>();
            int totalCount = 0;
            bool needsTimestampMigration = false;

            await _dbGate.WaitAsync(token);
            try
            {
                using (var command = new SqliteCommand(@"
                    SELECT COUNT(*) 
                    FROM TranslationHistory
                    WHERE SourceText LIKE @search OR TranslatedText LIKE @search", GetConnection()))
                {
                    command.Parameters.AddWithValue("@search", $"%{searchText}%");
                    totalCount = Convert.ToInt32(await command.ExecuteScalarAsync(token));
                }

                int maxPage = Math.Max(1, (int)Math.Ceiling(totalCount / (double)maxRow));
                int offset = Math.Max(0, (page - 1) * maxRow);

                using (var command = new SqliteCommand(@"
                    SELECT Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed,
                           COALESCE(SourceLanguage, '') AS SourceLanguage,
                           COALESCE(SpeakerSide, '') AS SpeakerSide
                    FROM TranslationHistory
                    WHERE SourceText LIKE @search OR TranslatedText LIKE @search
                    ORDER BY Timestamp DESC
                    LIMIT @maxRow OFFSET @offset", GetConnection()))
                {
                    command.Parameters.AddWithValue("@search", $"%{searchText}%");
                    command.Parameters.AddWithValue("@maxRow", maxRow);
                    command.Parameters.AddWithValue("@offset", offset);

                    using var reader = await command.ExecuteReaderAsync(token);
                    while (await reader.ReadAsync(token))
                    {
                        string unixTime = reader.GetString(reader.GetOrdinal("Timestamp"));
                        DateTime localTime;
                        try
                        {
                            localTime = DateTimeOffset.FromUnixTimeSeconds((long)Convert.ToDouble(unixTime)).LocalDateTime;
                        }
                        catch (FormatException)
                        {
                            needsTimestampMigration = true;
                            break;
                        }
                        history.Add(new TranslationHistoryEntry
                        {
                            Timestamp = localTime.ToString("yyyy-MM-dd HH:mm"),
                            TimestampFull = localTime.ToString("yyyy-MM-dd HH:mm:ss"),
                            SourceText = reader.GetString(reader.GetOrdinal("SourceText")),
                            TranslatedText = reader.GetString(reader.GetOrdinal("TranslatedText")),
                            TargetLanguage = reader.GetString(reader.GetOrdinal("TargetLanguage")),
                            ApiUsed = reader.GetString(reader.GetOrdinal("ApiUsed")),
                            SourceLanguage = reader.GetString(reader.GetOrdinal("SourceLanguage")),
                            SpeakerSide = reader.GetString(reader.GetOrdinal("SpeakerSide"))
                        });
                    }
                }

                if (needsTimestampMigration)
                    await MigrateOldTimestampFormatUnlocked();
                else
                    return (history, maxPage);
            }
            finally
            {
                _dbGate.Release();
            }

            return await LoadHistoryAsync(page, maxRow, string.Empty, token);
        }

        public static async Task ClearHistory(CancellationToken token = default)
        {
            string selectQuery = "DELETE FROM TranslationHistory; DELETE FROM sqlite_sequence WHERE NAME='TranslationHistory'";
            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(selectQuery, GetConnection());
                await command.ExecuteNonQueryAsync(token);
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static async Task<string> LoadLastSourceText(CancellationToken token = default)
        {
            string selectQuery = @"
                SELECT SourceText
                FROM TranslationHistory
                ORDER BY Id DESC
                LIMIT 1";

            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(selectQuery, GetConnection());
                using var reader = await command.ExecuteReaderAsync(token);
                if (await reader.ReadAsync(token))
                    return reader.GetString(reader.GetOrdinal("SourceText"));
                return string.Empty;
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static async Task<TranslationHistoryEntry?> LoadLastTranslation(CancellationToken token = default)
        {
            string selectQuery = @"
                SELECT Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed,
                       COALESCE(SourceLanguage, '') AS SourceLanguage,
                       COALESCE(SpeakerSide, '') AS SpeakerSide
                FROM TranslationHistory
                ORDER BY Id DESC
                LIMIT 1";

            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(selectQuery, GetConnection());
                using var reader = await command.ExecuteReaderAsync(token);
                if (await reader.ReadAsync(token))
                {
                    string unixTime = reader.GetString(reader.GetOrdinal("Timestamp"));
                    DateTime localTime = DateTimeOffset.FromUnixTimeSeconds((long)Convert.ToDouble(unixTime)).LocalDateTime;
                    return new TranslationHistoryEntry
                    {
                        Timestamp = localTime.ToString("yyyy-MM-dd HH:mm"),
                        TimestampFull = localTime.ToString("yyyy-MM-dd HH:mm:ss"),
                        SourceText = reader.GetString(reader.GetOrdinal("SourceText")),
                        TranslatedText = reader.GetString(reader.GetOrdinal("TranslatedText")),
                        TargetLanguage = reader.GetString(reader.GetOrdinal("TargetLanguage")),
                        ApiUsed = reader.GetString(reader.GetOrdinal("ApiUsed")),
                        SourceLanguage = reader.GetString(reader.GetOrdinal("SourceLanguage")),
                        SpeakerSide = reader.GetString(reader.GetOrdinal("SpeakerSide"))
                    };
                }
                return null;
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static async Task DeleteLastTranslation(CancellationToken token = default)
        {
            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(@"
                    DELETE FROM TranslationHistory
                    WHERE Id IN (SELECT Id FROM TranslationHistory ORDER BY Id DESC LIMIT 1)",
                    GetConnection());
                await command.ExecuteNonQueryAsync(token);
            }
            finally
            {
                _dbGate.Release();
            }
        }

        public static async Task ExportToCSV(string filePath, CancellationToken token = default)
        {
            var rows = await LoadExportRowsAsync(ascending: false, token);
            var history = rows.Select(r => r.Entry).ToList();

            using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));
            using var csvWriter = new CsvWriter(writer, CultureInfo.InvariantCulture);
            await csvWriter.WriteRecordsAsync(history, token);
        }

        public static async Task ExportToTXT(string filePath, CancellationToken token = default)
        {
            var rows = await LoadExportRowsAsync(ascending: true, token);
            using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));

            foreach (var (entry, _) in rows)
            {
                string speakerTag = FormatSpeakerTag(entry);
                await writer.WriteLineAsync(string.IsNullOrEmpty(speakerTag)
                    ? $"[{entry.TimestampFull}]"
                    : $"[{entry.TimestampFull}] {speakerTag}");
                await writer.WriteLineAsync($"Source: {entry.SourceText}");
                await writer.WriteLineAsync($"Translation: {entry.TranslatedText}");
                await writer.WriteLineAsync();
            }
        }

        public static async Task ExportToSRT(string filePath, CancellationToken token = default)
        {
            var rows = await LoadExportRowsAsync(ascending: true, token);
            using var writer = new StreamWriter(filePath, false, new UTF8Encoding(true));
            if (rows.Count == 0)
                return;

            long baseUnix = rows[0].UnixSeconds;
            for (int i = 0; i < rows.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                long startSec = Math.Max(0, rows[i].UnixSeconds - baseUnix);
                long endSec = (i + 1 < rows.Count)
                    ? Math.Clamp(rows[i + 1].UnixSeconds - baseUnix, startSec + 1, startSec + 8)
                    : startSec + 4;

                string startStamp = TimeSpan.FromSeconds(startSec).ToString(@"hh\:mm\:ss\,fff");
                string endStamp = TimeSpan.FromSeconds(endSec).ToString(@"hh\:mm\:ss\,fff");
                var entry = rows[i].Entry;

                string speakerTag = FormatSpeakerTag(entry);
                await writer.WriteLineAsync((i + 1).ToString(CultureInfo.InvariantCulture));
                await writer.WriteLineAsync($"{startStamp} --> {endStamp}");
                await writer.WriteLineAsync(string.IsNullOrEmpty(speakerTag)
                    ? entry.TranslatedText
                    : $"{speakerTag} {entry.TranslatedText}");
                if (!string.IsNullOrWhiteSpace(entry.SourceText) &&
                    !string.Equals(entry.SourceText, entry.TranslatedText, StringComparison.Ordinal))
                    await writer.WriteLineAsync(entry.SourceText);
                await writer.WriteLineAsync();
            }
        }

        private static string FormatSpeakerTag(TranslationHistoryEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.SpeakerSide) && string.IsNullOrWhiteSpace(entry.SourceLanguage))
                return string.Empty;

            string dir = !string.IsNullOrWhiteSpace(entry.SourceLanguage) && !string.IsNullOrWhiteSpace(entry.TargetLanguage)
                ? $"{entry.SourceLanguage} -> {entry.TargetLanguage}"
                : entry.TargetLanguage;
            return string.IsNullOrWhiteSpace(entry.SpeakerSide)
                ? $"[{dir}]"
                : $"[{entry.SpeakerSide} | {dir}]";
        }

        private static async Task<List<(TranslationHistoryEntry Entry, long UnixSeconds)>> LoadExportRowsAsync(
            bool ascending, CancellationToken token)
        {
            var rows = new List<(TranslationHistoryEntry, long)>();
            string orderDir = ascending ? "ASC" : "DESC";
            string selectQuery = $@"
                SELECT Timestamp, SourceText, TranslatedText, TargetLanguage, ApiUsed,
                       COALESCE(SourceLanguage, '') AS SourceLanguage,
                       COALESCE(SpeakerSide, '') AS SpeakerSide
                FROM TranslationHistory
                ORDER BY Id {orderDir}";

            await _dbGate.WaitAsync(token);
            try
            {
                using var command = new SqliteCommand(selectQuery, GetConnection());
                using var reader = await command.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token))
                {
                    string unixTime = reader.GetString(reader.GetOrdinal("Timestamp"));
                    long unixSeconds = (long)Convert.ToDouble(unixTime, CultureInfo.InvariantCulture);
                    DateTime localTime = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
                    var entry = new TranslationHistoryEntry
                    {
                        Timestamp = localTime.ToString("yyyy-MM-dd HH:mm:ss"),
                        TimestampFull = localTime.ToString("yyyy-MM-dd HH:mm:ss"),
                        SourceText = reader.GetString(reader.GetOrdinal("SourceText")),
                        TranslatedText = reader.GetString(reader.GetOrdinal("TranslatedText")),
                        TargetLanguage = reader.GetString(reader.GetOrdinal("TargetLanguage")),
                        ApiUsed = reader.GetString(reader.GetOrdinal("ApiUsed")),
                        SourceLanguage = reader.GetString(reader.GetOrdinal("SourceLanguage")),
                        SpeakerSide = reader.GetString(reader.GetOrdinal("SpeakerSide"))
                    };
                    rows.Add((entry, unixSeconds));
                }
                return rows;
            }
            finally
            {
                _dbGate.Release();
            }
        }

        // DEPRECATED
        private static async Task MigrateOldTimestampFormatUnlocked()
        {
            var records = new List<(long id, string timestamp)>();
            using (var command = new SqliteCommand("SELECT Id, Timestamp FROM TranslationHistory", GetConnection()))
            using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    long id = reader.GetInt64(reader.GetOrdinal("Id"));
                    string timestamp = reader.GetString(reader.GetOrdinal("Timestamp"));
                    records.Add((id, timestamp));
                }
            }

            foreach (var (id, timestamp) in records)
            {
                if (DateTime.TryParse(timestamp, out DateTime dt))
                {
                    long unixTime = ((DateTimeOffset)dt).ToUnixTimeSeconds();
                    using var updateCommand = new SqliteCommand(
                        "UPDATE TranslationHistory SET Timestamp = @Timestamp WHERE Id = @Id",
                        GetConnection());
                    updateCommand.Parameters.AddWithValue("@Id", id);
                    updateCommand.Parameters.AddWithValue("@Timestamp", unixTime.ToString());
                    await updateCommand.ExecuteNonQueryAsync();
                }
            }
        }
    }
}