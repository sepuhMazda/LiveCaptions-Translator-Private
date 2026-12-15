# ROADMAP.md — Spesifikasi Implementasi Sekuensial (M1–M5)

Setiap Milestone di bawah ini **wajib dieksekusi secara berurutan**. Dilarang memulai Milestone berikutnya sebelum seluruh kriteria pada `docs/VERIFICATION_GATES.md` untuk Milestone aktif terverifikasi lulus dan dicatat pada `docs/PROGRESS.md`.

---

## Milestone 1 (M1) — Fondasi Konfigurasi, Lokalisasi 4 Bahasa & Stabilitas Core

### Tujuan
Menyiapkan sistem lokalisasi live 4 bahasa (`en-US`, `id-ID`, `zh-CN`, `zh-TW`), pemetaan bahasa target `id-ID` di seluruh API, skema `Setting` baru yang *backward-compatible*, serta memperbaiki bug *idle CPU busy-loop* dan *HTTP header race condition* — tanpa menambah abstraksi wrapper baru (sesuai Ponytail).

### Daftar File yang Dibuat / Diubah
1. **`src/Translator.cs`** *(Ubah)*:
   - Pada `SyncLoop()` saat `string.IsNullOrEmpty(fullText)`, tambahkan `Thread.Sleep(25);` sebelum `continue;`.
2. **`src/apis/TranslateAPI.cs`** *(Ubah)*:
   - Hapus seluruh pemanggilan `client.DefaultRequestHeaders.Clear()` dan `client.DefaultRequestHeaders.Add(...)`.
   - Gunakan `using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };` beserta header per-request (`request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);`) melalui `await client.SendAsync(request, token)` pada `OpenAI`, `Ollama`, `LMStudio`, `OpenRouter`, `DeepL`, dan `MTranServer`.
3. **`src/models/TranslateAPIConfig.cs`** *(Ubah)*:
   - Tambahkan entri `"id-ID"` ke seluruh 6 kamus `SupportedLanguages`:
     - `TranslateAPIConfig`: `{ "id-ID", "id-ID" }`
     - `DeepLConfig`: `{ "id-ID", "ID" }`
     - `YoudaoConfig`: `{ "id-ID", "id" }`
     - `MTranServerConfig`: `{ "id-ID", "id" }`
     - `BaiduConfig`: `{ "id-ID", "id" }`
     - `LibreTranslateConfig`: `{ "id-ID", "id" }`
4. **`src/utils/StyleEnums.cs`** *(Ubah)*:
   - Tambahkan enum:
     - `ConversationViewMode { Feed = 0, Split = 1, Compact = 2 }`
     - `TranslatorStatus { Listening = 0, Translating = 1, Standby = 2, Paused = 3, Reconnecting = 4 }`
     - `TvTheme { PureBlack = 0, DeepNavy = 1, HighContrastGold = 2 }`
   - Perbarui konstanta ukuran font: `MAX_FONT_SIZE = 140`, `MAX_MAIN_FONT_SIZE = 48`, `MAX_TV_FONT_SIZE = 140`.
5. **`src/models/WindowState.cs` & `src/models/Setting.cs`** *(Ubah)*:
   - Buat class `TvWindowState : INotifyPropertyChanged` di `WindowState.cs`:
     - `TargetMonitorDevice` (`string`, default `""`)
     - `FontSize` (`int`, default `64`)
     - `AutoScale4K` (`bool`, default `true`)
     - `Theme` (`TvTheme`, default `TvTheme.PureBlack`)
     - `ShowSourceText` (`bool`, default `true`)
     - `ActiveTextColor` (`string`, default `"#FFFFFF"`)
     - `HistoryTextColor` (`string`, default `"#7C8798"`)
     - `SourceTextColor` (`string`, default `"#38BDF8"`)
     - `MaxHistoryItems` (`int`, default `4`)
   - Tambahkan properti pada `Setting.cs` (lengkap dengan inisialisasi fallback bila `null` pada `Setting.Load()`):
     - `UILanguage` (`string`, default `"en-US"`)
     - `IsPowerUserMode` (`bool`, default `false`)
     - `ViewMode` (`ConversationViewMode`, default `ConversationViewMode.Feed`)
     - `DatabaseDirectory` (`string`, default `""`)
     - `TvWindow` (`TvWindowState`, default `new TvWindowState()`)
6. **`src/resources/localization/Strings.<lang>.xaml` & `src/utils/LocalizationManager.cs`** *(Baru)*:
   - Buat 4 file kamus bahasa (`en-US`, `id-ID`, `zh-CN`, `zh-TW`) dengan key seragam berawalan `Loc.` (mis. `Loc.Nav.Caption`, `Loc.Nav.Setting`, `Loc.Nav.History`, `Loc.Nav.Info`, `Loc.Status.Listening`, `Loc.Status.Standby`, `Loc.Status.Paused`, `Loc.Tv.Launch`, `Loc.Setting.PowerUserMode`, dll.).
   - Muat kamus menggunakan **Pack URI** (`pack://application:,,,/src/resources/localization/Strings.{culture}.xaml`) agar aman pada mode `PublishSingleFile=true`.
   - Hubungkan label navigasi `MainWindow.xaml` ke `{DynamicResource Loc.Nav.*}` dan inisialisasi bahasa aktif di `App.xaml` / `App.xaml.cs`.

### Batasan Lingkup M1
- Jangan merombak layout `CaptionPage`, `SettingPage`, atau membuat `PresentationWindow` pada tahap M1. Fokus murni pada fondasi, konfigurasi, lokalisasi, dan stabilitas.

---

## Milestone 2 (M2) — Engine "Stay-Active" & Multi-Mode UI Ala Microsoft Translator

### Tujuan
Memastikan teks terjemahan dan riwayat percakapan **selalu aktif dan tetap tampil saat hening**, memisahkan error teknis dari teks terjemahan, membebaskan ukuran `MainWindow`, serta menyediakan 3 mode percakapan (`Conversation Feed`, `Split View`, `Compact Bar`).

### Daftar File yang Dibuat / Diubah
1. **`src/models/ConversationEntry.cs`** *(Baru)*:
   - Class `ConversationEntry : INotifyPropertyChanged` mengikuti pola model eksisting dengan properti: `Timestamp` (`DateTime`), `TimeDisplay` (`string`, `"HH:mm"`), `SourceText` (`string`), `TranslatedText` (`string`), `IsActive` (`bool`), `IsInterim` (`bool`).
2. **`src/models/Caption.cs` & `src/Translator.cs` & `src/models/TranslationTaskQueue.cs`** *(Ubah)*:
   - Tambahkan `ObservableCollection<ConversationEntry> SessionFeed` (maks 200 item; semua mutasi di-marshal ke UI `Dispatcher`).
   - Tambahkan properti `TranslatorStatus CurrentStatus` dan `string OperatorAlertMessage`.
   - Hapus efek penghapusan layar saat `LiveCaptions` hening atau restart: `SessionFeed` **hanya** boleh dikosongkan lewat metode `ClearSessionFeed()` saat pengguna menekan tombol *Clear Session*.
   - Pisahkan error `[ERROR]` / `[WARNING]` agar dikirim ke `OperatorAlertMessage` (dan ditampilkan lewat `SnackbarHost` / indikator operator), bukan mengganti teks terjemahan yang tampil di `SessionFeed`.
   - Saat kalimat aktif sedang diterjemahkan bertahap (*overwrite/interim*), perbarui item terakhir secara *in-place*; saat kalimat selesai dan kalimat baru dimulai, ubah item lama menjadi `IsActive = false, IsInterim = false` dan tambahkan item baru dengan `IsActive = true`.
3. **`src/windows/MainWindow.xaml` & `MainWindow.xaml.cs`** *(Ubah)*:
   - Ubah `MinWidth="420"`, `MinHeight="160"`, `ShowMaximize="True"`.
   - Nonaktifkan pemaksaan tinggi `AutoHeightAdjust` ketika `Setting.ViewMode != ConversationViewMode.Compact`.
5. **`src/views/modes/` & `src/pages/CaptionPage.xaml` (+ `.cs`)** *(Baru & Ubah)*:
   - `ConversationFeedView.xaml`: Daftar kartu percakapan ala Microsoft Translator dengan warna berbeda antara teks asli dan terjemahan, sorotan kalimat terbaru, serta *Smart Auto-Scroll* (otomatis ke bawah kecuali user sedang *scroll* ke atas + tombol melayang *"↓ Terbaru"*).
   - `SplitConversationView.xaml`: 2 panel proporsional (responsif Atas-Bawah saat portrait, Kiri-Kanan saat landscape) untuk teks sumber dan teks terjemahan.
   - `CompactBarView.xaml`: Tampilan bar ringkas 2 baris seperti desain awal.
   - `CaptionPage.xaml`: Header/status bar tipis berisi indikator status *Stay-Active* (`Listening` / `Standby` / `Paused`), dropdown pemilih mode `ui:DropDownButton` (`Feed` | `Split` | `Compact`), tombol *Pause*, dan tombol *Clear Session*.
   - Pastikan `OverlayWindow` tetap terhubung ke properti `OverlayOriginalCaption` & `OverlayCurrentTranslation` tanpa regresi.

---

## Milestone 3 (M3) — Dedicated TV Presentation Mode (75"+)

### Tujuan
Menyediakan jendela presentasi khusus layar TV 75"+ (`PresentationWindow`) yang mendukung skenario **Dual-Screen (Laptop Operator + TV Audiens)** maupun **Single-Screen Fullscreen**, dengan keterbacaan jarak jauh (font hingga `140pt`, skala 4K, tema High-Contrast 3 warna, dan Clean View bebas error teknis).

### Daftar File yang Dibuat / Diubah
1. **`src/apis/WindowsAPI.cs` & `src/utils/MonitorManager.cs`** *(Ubah & Baru)*:
   - Tambahkan P/Invoke `EnumDisplayMonitors`, `GetMonitorInfoW` (`MONITORINFOEX`), dan `GetDpiForMonitor` (`Shcore.dll`).
   - Buat `MonitorInfoModel` (`DeviceName`, `FriendlyName`, `BoundsPx`, `WorkAreaPx`, `DpiX`, `DpiY`, `IsPrimary`).
   - Buat helper `MonitorManager.MoveWindowToMonitorFullscreen(Window window, string? targetDeviceName)` menggunakan Win32 `MoveWindow` pada `WindowInteropHelper(window).Handle` saat `SourceInitialized` diikuti `WindowState.Maximized` agar akurat 100% pada skala DPI 4K (150%–300%).
   - Dengarkan `SystemEvents.DisplaySettingsChanged` untuk fallback aman jika kabel HDMI TV dilepas.
2. **`src/windows/PresentationWindow.xaml` (+ `.cs`)** *(Baru)*:
   - Mengikat langsung ke `Translator.Caption` dan `Translator.Setting.TvWindow` (mengikuti pola codebase eksisting tanpa wrapper ViewModel tambahan).
   - **Clean View Murni**: `WindowStyle="None"`, `ResizeMode="NoResize"`, tanpa titlebar, tanpa pesan `[ERROR]` / `[WARNING]` / `[xxx ms]`.
   - **Hierarki Visual 3-Warna**:
     - Kalimat Aktif (`IsActive == true`): Warna kontras utama (`#FFFFFF` / `#FFE600`), ukuran font penuh (`32pt`–`140pt`), dilengkapi *accent bar* vertikal di kiri + transisi masuk halus (150–200 ms).
     - Kalimat Riwayat (`IsActive == false`): Warna lebih redup/berbeda (`#6B7280` / `#64748B`), ukuran font ~78% dari kalimat aktif.
     - Teks Bahasa Asli (jika `ShowSourceText == true`): Warna aksen pembeda (`#38BDF8` / `#FBBF24`), ukuran font ~58% dari kalimat aktif.
   - **Auto-Hide Controls untuk Single-Screen**: Mini-toolbar melayang di sudut kanan atas (Ganti Tema, `A+`/`A-`, Toggle Teks Asli, Tutup `Esc`) dan kursor mouse otomatis disembunyikan setelah 2.5 detik tanpa gerakan mouse; shortcut `Esc` dan `F11` menutup mode TV.
4. **Integrasi Tombol TV di `MainWindow`** *(Ubah)*:
   - Hubungkan tombol **TV Mode** (`TvModeButton`) di TitleBar `MainWindow` untuk membuka/menutup `PresentationWindow` langsung di monitor target dan menampilkan status indikator aktif (*LIVE ON TV* + warna aksen hijau).

---

## Milestone 4 (M4) — Dual-Persona Settings (Simple vs Power User) & Manajemen Log/Ekspor

### Tujuan
Menata ulang pengaturan menjadi ramah pengguna awam (**Simple Mode — Tinggal Pakai**) sekaligus lengkap bagi **Power User** (lewat *toggle switch*), mendukung pemindahan folder penyimpanan database SQLite secara aman, dan menyediakan ekspor transkrip ke `CSV`, `TXT`, dan `SRT`.

### Daftar File yang Dibuat / Diubah
1. **`src/pages/SettingPage.xaml` (+ `.cs`)** *(Ubah)*:
   - Mengikat langsung ke `Translator.Setting` (tanpa wrapper `SettingViewModel` tambahan).
   - Ganti layout 5 kolom horizontal lama menjadi kartu terpadu yang ringkas (*Grouped Compact Cards* 2-kolom) dan seluruh teksnya memakai `{DynamicResource Loc.Setting.*}`.
   - **Zona Simple Mode (Selalu Tampil)**:
     - Kartu **Umum**: Pilihan Bahasa Aplikasi (`en-US`, `id-ID`, `zh-CN`, `zh-TW`) dan Bahasa Tujuan Terjemahan dalam 2 kolom *(pemilih Mode Percakapan cukup lewat dropdown di `CaptionPage`)*.
     - Kartu **Layar TV 75"+** (1 kartu terpadu): Pilih Monitor Target + tombol *Refresh Monitor*, Tema TV, Ukuran Font TV, Skala Otomatis 4K, dan Tampilkan Teks Asli *(tombol buka/tutup TV cukup di TitleBar `MainWindow`)*.
   - **Kartu Switch `Power User Mode` (`IsPowerUserMode`)**:
     - Saat `false`: seluruh kartu Power User di bawahnya `Visibility.Collapsed`, **tanpa mengubah/mereset** engine API atau parameter yang sudah disimpan sebelumnya.
     - Saat `true`: menampilkan 3 kartu lanjutan terkelompok:
       - Pilihan `Translate API` + tombol konfigurasi `SettingWindow` (termasuk editor System Prompt) + slider `API Interval` (`MaxSyncInterval`).
       - Grid 2×2 `Context Aware`, `Show Latency`, `NumContexts`, dan `DisplaySentences`.
       - Kontrol proses Windows `LiveCaptions.exe` (Show / Hide / Restart), Lokasi Folder Log SQLite (`DatabaseDirectory` + *Browse* / *Reset Default*), dan Kunci PIN Power User.
2. **`src/utils/HistoryLogger.cs`** *(Ubah)*:
   - Buat path database dinamis dari `Setting.DatabaseDirectory` (fallback ke `AppContext.BaseDirectory` / working directory bila kosong).
   - Implementasikan `SwitchDatabaseDirectoryAsync(string newDirectory, bool copyExistingDb)`:
     - Validasi izin tulis folder tujuan.
     - Di dalam `lock (_connectionLock)`: tutup & `Dispose()` `_sharedConnection`, lalu panggil `SqliteConnection.ClearPool(...)` agar file lama tidak terkunci.
     - Salin file `translation_history.db` lama jika diminta dan belum ada di lokasi baru, lalu panggil `InitializeDatabase()`.
   - Tambahkan metode ekspor baru di samping `ExportToCSV`:
     - `ExportToTXT(string filePath, ...)` (UTF-8 dengan BOM agar karakter Mandarin & Indonesia terbaca di semua editor Windows).
     - `ExportToSRT(string filePath, ...)` (penomoran subtitle `1..N` dengan rentang waktu `HH:mm:ss,fff --> HH:mm:ss,fff` relatif terhadap awal sesi/riwayat).
3. **`src/pages/HistoryPage.xaml` (+ `.cs`)** *(Ubah)*:
   - Perbarui dialog Export untuk mendukung pilihan filter `CSV (*.csv)`, `Text Transcript (*.txt)`, dan `SubRip Subtitle (*.srt)`, serta terapkan lokalisasi `{DynamicResource Loc.History.*}`.

---

## Milestone 5 (M5) — Backlog Fase 2 (Ditunda Pasca-Rilis M4)

> **PERHATIAN AGEN**: Jangan mengerjakan item M5 sebelum M1–M4 berstatus `VERIFIED_DONE` dan pengguna secara eksplisit meminta memulai Fase 2.

1. ~~**Preset Profil Cepat (*Quick Profiles*)**~~: *(Dihapus pada `2026-12-14` atas permintaan pengguna agar UI Setting tetap sederhana dan bebas duplikasi)*.
2. **Proteksi PIN Opsional Power User**: Kunci PIN 4 digit opsional sebelum mengaktifkan `IsPowerUserMode` pada perangkat di area publik.

---

## Milestone 6 (M6, `v0.6.0`) — Fondasi Terjemahan 2-Arah, Konfigurasi Zero-Hardcode & Migrasi Data

### Tujuan
Menyiapkan seluruh fondasi model, konfigurasi 2-arah yang sepenuhnya berada di `setting.json` (*zero hardcoded configuration*), metadata pembicara di `ConversationEntry`/`Caption`, migrasi aman SQLite, serta dukungan target bahasa dinamis + konteks dialog 2-arah di `TranslateAPI` — tanpa menggeser UI/UX `v0.5.1`.

### Daftar File yang Dibuat / Diubah
1. **`src/utils/StyleEnums.cs`** *(Ubah)*: Tambah `AudioInputTopology`, `TwoWayEngineProvider`, `TwoWayLayoutMode`, `TvTwoWayLayoutMode`, `SpeakerSide`, serta `TranslatorStatus.Speaking`.
2. **`src/models/TwoWaySetting.cs`** *(Baru)*, **`src/models/WindowState.cs`** & **`src/models/Setting.cs`** *(Ubah)*:
   - Buat `TwoWaySetting : INotifyPropertyChanged` menyimpan seluruh konfigurasi 2-arah secara penuh di `setting.json` (bahasa A/B, topologi audio, ID device Mic/Loopback, provider, layout, parameter VAD, URL/model/directory Local Whisper, URL/Key/Model/Prompt Gemini & OpenAI-Compatible STT, serta jumlah giliran konteks).
   - Tambah `TvTwoWayLayoutMode TwoWayLayout` pada `TvWindowState`.
   - Inisialisasi fallback aman `setting.twoWay ??= new TwoWaySetting()` di `Setting.Load()`.
3. **`src/models/ConversationEntry.cs`** & **`src/models/Caption.cs`** *(Ubah)*:
   - Tambah `SpeakerSide`, `SourceLanguage`, `TargetLanguage`, dan `DirectionBadge` pada `ConversationEntry`.
   - Perluas `UpsertSessionEntry(...)` dengan parameter opsional *backward-compatible* serta tambah `GetBidirectionalContextSummary(int turns)`.
4. **`src/apis/TranslateAPI.cs`** *(Ubah)*:
   - Tambah `TranslateWithTargetAsync(text, targetLanguage, sourceLanguage, dialogueContext, token)` berbasis `AsyncLocal` per-request untuk seluruh 11 provider tanpa memutasi `Setting.TargetLanguage`.
5. **`src/models/TranslationHistoryEntry.cs`** & **`src/utils/HistoryLogger.cs`** *(Ubah)*:
   - Migrasi SQLite non-destruktif (`SourceLanguage`, `SpeakerSide`) dan dukungan baca/tulis kolom baru secara *backward-compatible*.

---

## Milestone 7 (M7, `v0.7.0`) — Pipa Audio WASAPI & Segmenter Giliran Bicara (VAD)

### Tujuan
Menambahkan tangkap audio `NAudio.Wasapi` (1 Mic Tatap Muka & System Loopback + Mic Rapat Online) dengan resampling 16kHz mono PCM/WAV, *pre-roll buffer*, filter noise singkat, dan deteksi jeda selesai kalimat yang mematuhi *Stay-Active*.

### Daftar File yang Dibuat / Diubah
1. **`LiveCaptionsTranslator.csproj`**: Tambah paket `NAudio.Wasapi` (satu-satunya tambahan NuGet).
2. **`src/audio/AudioDeviceManager.cs`**, **`src/audio/VadUtteranceSegmenter.cs`**, **`src/audio/TwoWayAudioPipeline.cs`** *(Baru)*.
3. **`src/Translator.cs`** *(Ubah)*: Integrasi lifecycle pindah 1-Arah ↔ 2-Arah tanpa menghapus `SessionFeed` dan 0 overhead audio saat 2-Arah mati.

---

## Milestone 8 (M8, `v0.8.0`) — Engine Pengenal Bahasa Otomatis, On-Demand Local Whisper & BYOK Cloud

### Tujuan
Menjalankan deteksi bahasa terkunci pasangan (`LanguageA ⇄ LanguageB`) dan terjemahan kontekstual lewat jalur **Local Whisper (opsional unduh on-demand)** maupun **BYOK Cloud (Gemini Multimodal Audio + OpenAI-Compatible STT)** dengan semua URL/model/prompt dibaca dari `setting.json`.

### Daftar File yang Dibuat / Diubah
1. **`src/apis/LanguagePairRouter.cs`** *(Baru)*: Routing bahasa berbasis kanal (`Loopback`/`Mic`) atau skrip + skor bahasa + konteks dialog.
2. **`src/apis/LocalWhisperManager.cs`** *(Baru)*: Unduh/hapus on-demand `whisper-server` + model GGML dari URL terkonfigurasi ke direktori terkonfigurasi, lifecycle proses `127.0.0.1` bersih.
3. **`src/apis/TwoWayCloudClient.cs`** *(Baru)*: Klien **Gemini Multimodal Audio** (+ *fetch models*) & **OpenAI-Compatible STT** (`/v1/audio/transcriptions`), seluruh URL/model/prompt dibaca dari `TwoWaySetting`.
4. **`src/Translator.cs`** *(Ubah)*: Sambungkan output `TwoWayAudioPipeline` ke engine aktif, `Caption.UpsertSessionEntry`, dan `SQLiteHistoryLogger` dengan isolasi error ke `OperatorAlertMessage`.

---

## Milestone 9 (M9, `v0.9.0`) — UI Multi-Layout 2-Arah (MainWindow + TV 75"+), Isolasi Power User & Rilis `0.9.0`

### Tujuan
Menghadirkan dropdown semua layout 2-arah (`ChatBubbles`, `FeedWithBadges`, `DualColumn`, `Compact`) di `MainWindow` dan (`UnifiedTwoColor`, `SplitBilingual5050`) di `PresentationWindow` tanpa menggeser UI `v0.5.1`, isolasi ketat konfigurasi teknis di `PowerUserSection`, lokalisasi 4 bahasa, ekspor berlabel pembicara, dan rilis **`0.9.0`**.
