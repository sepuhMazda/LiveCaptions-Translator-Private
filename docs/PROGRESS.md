# PROGRESS.md — Status Eksekusi Live & Handover Agen

> **INSTRUKSI WAJIB UNTUK AGEN**:
> 1. Baca file ini pertama kali sebelum memulai perubahan kode apapun.
> 2. Kerjakan **HANYA** Milestone yang berstatus `NEXT_UP` atau `IN_PROGRESS`.
> 3. Perbarui centang `[x]` pada daftar tugas dan daftar Gate Verifikasi segera setelah masing-masing item terverifikasi.
> 4. Tambahkan ringkasan singkat di bagian **Riwayat Handover Sesi** setiap kali mengakhiri giliran besar atau menyelesaikan satu Milestone.

---

## Ringkasan Status Milestone

| Milestone | Nama Tahap | Status | Syarat Masuk |
| :--- | :--- | :--- | :--- |
| **M1** | Fondasi Konfigurasi, Lokalisasi 4 Bahasa & Stabilitas Core | `VERIFIED_DONE` | Persetujuan user (*Proceed*) |
| **M2** | Engine "Stay-Active" & Multi-Mode UI Ala Microsoft Translator | `VERIFIED_DONE` | M1 = `VERIFIED_DONE` |
| **M3** | Dedicated TV Presentation Mode (75"+) | `VERIFIED_DONE` | M2 = `VERIFIED_DONE` |
| **M4** | Dual-Persona Settings & Manajemen Log/Ekspor | `VERIFIED_DONE` | M3 = `VERIFIED_DONE` |
| **M5** | PIN Lock Power User *(Quick Profiles Dihapus)* | `VERIFIED_DONE` | M4 = `VERIFIED_DONE` + Instruksi Fase 2 |
| **M6** | Fondasi 2-Arah, Zero-Hardcode Config & Migrasi Data (`v0.6.0`) | `VERIFIED_DONE` | Persetujuan Plan `v0.9.0` (*Proceed*) |
| **M7** | Pipa Audio WASAPI & Segmenter VAD (`v0.7.0`) | `VERIFIED_DONE` | M6 = `VERIFIED_DONE` |
| **M8** | Engine Auto-Switch Bahasa, Local Whisper On-Demand & BYOK (`v0.8.0`) | `VERIFIED_DONE` | M7 = `VERIFIED_DONE` |
| **M9** | UI Multi-Layout 2-Arah (Main + TV 75"+), Isolasi Power User & Rilis `0.9.0` | `VERIFIED_DONE` | M8 = `VERIFIED_DONE` |

---

## Checklist Detail per Milestone

### Milestone 1 (M1) — Status: `VERIFIED_DONE`
- [x] Perbaiki *idle CPU busy-loop* di `src/Translator.cs` (`Thread.Sleep(25)` saat `fullText` kosong)
- [x] Refactor `src/apis/TranslateAPI.cs` ke `HttpRequestMessage` per-request (hapus `client.DefaultRequestHeaders.Clear()`)
- [x] Tambahkan `"id-ID"` ke seluruh 6 dictionary `SupportedLanguages` di `src/models/TranslateAPIConfig.cs`
- [x] Perbarui enum & batas font (`140pt`) di `src/utils/StyleEnums.cs`
- [x] Tambahkan `TvWindowState` di `src/models/WindowState.cs` & properti baru yang *backward-compatible* di `src/models/Setting.cs`
- [x] Buat 4 kamus bahasa Pack URI (`en-US`, `id-ID`, `zh-CN`, `zh-TW`) + `src/utils/LocalizationManager.cs` + integrasi `App.xaml` & `MainWindow.xaml`
- [x] **Verifikasi Gate M1 (`docs/VERIFICATION_GATES.md` G1.1 – G1.5)** lulus 100%

### Milestone 2 (M2) — Status: `VERIFIED_DONE`
- [x] Buat `src/models/ConversationEntry.cs`
- [x] Implementasikan `SessionFeed` (`Dispatcher`-safe), `CurrentStatus`, & `OperatorAlertMessage` di `Caption.cs` / `Translator.cs` / `TranslationTaskQueue.cs`
- [x] Pastikan perilaku *Stay-Active* saat hening & saat `LiveCaptions.exe` restart tidak menghapus `SessionFeed`
- [x] Bebaskan resize `MainWindow` untuk mode `Feed` dan `Split`
- [x] Buat 3 view percakapan: `ConversationFeedView.xaml`, `SplitConversationView.xaml`, `CompactBarView.xaml` + toolbar status di `CaptionPage.xaml`
- [x] Pastikan `OverlayWindow` bebas regresi
- [x] **Verifikasi Gate M2 (`docs/VERIFICATION_GATES.md` G2.1 – G2.5)** lulus 100%

### Milestone 3 (M3) — Status: `VERIFIED_DONE`
- [x] Tambahkan P/Invoke Multi-Monitor & Per-Monitor DPI di `src/apis/WindowsAPI.cs`
- [x] Buat `src/utils/MonitorManager.cs` dengan dukungan konversi DPI 4K & listener `DisplaySettingsChanged`
- [x] Buat `src/windows/PresentationWindow.xaml` (+ `.cs`) dengan Clean View, font hingga `140pt`, 3 tema High-Contrast, hierarki 3-warna, dan auto-hide toolbar single-screen
- [x] Integrasikan tombol peluncur & indikator status *LIVE ON TV* di `MainWindow` / `CaptionPage`
- [x] **Verifikasi Gate M3 (`docs/VERIFICATION_GATES.md` G3.1 – G3.5)** lulus 100%

### Milestone 4 (M4) — Status: `VERIFIED_DONE`
- [x] Redesain `src/pages/SettingPage.xaml` (+ `.cs`) mengikuti pola binding eksisting (Simple Mode vs Switch Power User Mode)
- [x] Implementasikan dynamic database directory + `SqliteConnection.ClearPool` di `src/utils/HistoryLogger.cs`
- [x] Tambahkan ekspor `.txt` dan `.srt` di `HistoryLogger.cs` & `src/pages/HistoryPage.xaml.cs`
- [x] Lengkapi seluruh binding lokalisasi `{DynamicResource Loc.*}` di semua halaman
- [x] **Verifikasi Gate M4 (`docs/VERIFICATION_GATES.md` G4.1 – G4.5)** lulus 100%

### Milestone 5 (M5) — Status: `VERIFIED_DONE`
- [x] ~~Buat `src/models/QuickProfile.cs` dengan 3 preset bawaan~~ *(Dihapus pada `2026-12-14` atas permintaan pengguna karena membingungkan dan dirasa tidak diperlukan)*
- [x] Implementasikan hashing SHA-256 4-digit PIN Power User di `src/models/Setting.cs`
- [x] Tambahkan PIN Lock dialog di `SettingPage.xaml` (+ `.cs`) + lokalisasi 4 bahasa
- [x] **Verifikasi Gate M5 (`docs/VERIFICATION_GATES.md` G5.1 – G5.3)** lulus 100%

### Milestone 6 (M6, `v0.6.0`) — Status: `VERIFIED_DONE`
- [x] Tambahkan enum 2-arah di `src/utils/StyleEnums.cs`
- [x] Buat `src/models/TwoWaySetting.cs` (zero hardcoded config) + integrasi `Setting.cs` & `TvWindowState` (`WindowState.cs`)
- [x] Perluas `ConversationEntry.cs` & `Caption.cs` (metadata pembicara/bahasa + `GetBidirectionalContextSummary`)
- [x] Tambah dukungan target bahasa dinamis & konteks dialog di `src/apis/TranslateAPI.cs`
- [x] Implementasikan migrasi aman SQLite (`SourceLanguage`, `SpeakerSide`) di `HistoryLogger.cs` & `TranslationHistoryEntry.cs`
- [x] **Verifikasi Gate M6 (`docs/VERIFICATION_GATES.md` G6.1 – G6.4)** lulus 100%

### Milestone 7 (M7, `v0.7.0`) — Status: `VERIFIED_DONE`
- [x] Tambah NuGet `NAudio.Wasapi` + buat `AudioDeviceManager`, `VadUtteranceSegmenter`, `TwoWayAudioPipeline`
- [x] **Verifikasi Gate M7 (`docs/VERIFICATION_GATES.md` G7.1 – G7.3)** lulus 100%

### Milestone 8 (M8, `v0.8.0`) — Status: `VERIFIED_DONE`
- [x] Buat `LanguagePairRouter`, `LocalWhisperManager` (on-demand), `TwoWayCloudClient` (Gemini + OpenAI-Compat) & integrasi `Translator.cs`
- [x] **Verifikasi Gate M8 (`docs/VERIFICATION_GATES.md` G8.1 – G8.3)** lulus 100%

### Milestone 9 (M9, `v0.9.0`) — Status: `VERIFIED_DONE`
- [x] UI Multi-Layout Dropdown (`MainWindow` + `PresentationWindow` 75"+), Isolasi Ketat Simple vs Power User di `SettingPage`, Lokalisasi 4 bahasa, Ekspor 2-arah & rilis `0.9.0`
- [x] **Verifikasi Gate M9 (`docs/VERIFICATION_GATES.md` G9.1 – G9.4)** lulus 100%

---

## Riwayat Handover Sesi

- **2026-12-11 (Inisiasi & Perencanaan Arsitektur)**:
  - Analisis penuh codebase selesai dilakukan.
  - Wawancara kebutuhan selesai: fokus pada UI/UX ala Microsoft Translator yang *stay-active* saat hening, mendukung multi-mode percakapan, ramah 2 tipe user (*Simple Mode* vs *Power User Mode*), mendukung 4 bahasa utama (`id-ID`, `zh-CN`, `zh-TW`, `en-US`), serta keunggulan utama **Dedicated TV Mode 75"+** (Dual-Screen & Single-Screen, High-Contrast 3-warna, Clean View).
  - Seluruh dokumen konteks agen (`AGENTS.md`, `docs/ARCHITECTURE.md`, `docs/ROADMAP.md`, `docs/VERIFICATION_GATES.md`, `docs/PROGRESS.md`) telah dibuat, plugin global **`ponytail`** (`DietrichGebert/ponytail` v5.3.3) telah dipasang, dan arsitektur telah dirampingkan agar 100% comply dengan aturan Ponytail (tanpa boilerplate wrapper ViewModel atau dependency baru).
  - **Langkah Berikutnya**: Menunggu konfirmasi *Proceed* dari pengguna untuk memulai **Milestone 1 (M1)**.

- **2026-12-11 (Milestone 1 Selesai & Terverifikasi — `VERIFIED_DONE`)**:
  - `.NET 8 SDK` (`8.0.428`) terpasang; seluruh perubahan M1 dikompilasi dan diuji.
  - Perbaikan core: `Thread.Sleep(25)` saat `fullText` kosong di `Translator.SyncLoop` (Idle CPU terukur **0.234%** pada single-file `.exe`), penghapusan `client.DefaultRequestHeaders.Clear()` di `TranslateAPI.cs` menggunakan helper `PostAsync` per-request (+ `response.Dispose()` pada retry loop OpenAI).
  - Lokalisasi & Bahasa: `"id-ID"` ditambahkan di seluruh 6 dictionary `SupportedLanguages` (uji live `Google` `tl=id-ID` lulus); 4 kamus bahasa (`en-US`, `id-ID`, `zh-CN`, `zh-TW`) berbasis Pack URI `/LiveCaptionsTranslator;component/...` serta `LocalizationManager` lulus uji runtime STA & Single-File Publish (`8.93 MB`).
  - Konfigurasi: `TvWindowState`, enum baru, dan properti `Setting` baru lulus uji backward-compatibility terhadap `setting.json` lama maupun nilai eksplisit `null`.
  - **Langkah Berikutnya**: **Milestone 2 (M2 — Engine "Stay-Active" & Multi-Mode UI Ala Microsoft Translator)** kini berstatus `NEXT_UP`.

- **2026-12-11 (Milestone 2 Selesai & Terverifikasi — `VERIFIED_DONE`)**:
  - Git commit checkpoint M1 tercatat di `613c401`.
  - Engine *Stay-Active*: `ConversationEntry`, `Caption.SessionFeed` (`Dispatcher`-safe, maks 200 item), `CurrentStatus`, `LatestSessionTranslation`, dan `OperatorAlertMessage` telah diimplementasikan. Kalimat di layar tetap utuh saat hening (`Standby`) maupun saat `ClearContexts()` / `LiveCaptions.exe` restart, dan pesan `[ERROR]` / `[WARNING]` serta prefix `[xxx ms]` diisolasi dari `SessionFeed`.
  - UI Fleksibel & 3 Mode: `MainWindow` mendukung resize bebas (min `420x160`) & Maximize; `CaptionPage` kini menjadi host status bar + Mode Switcher untuk [ConversationFeedView.xaml](file:///d:/realtime%20translator/src/views/modes/ConversationFeedView.xaml), [SplitConversationView.xaml](file:///d:/realtime%20translator/src/views/modes/SplitConversationView.xaml), dan [CompactBarView.xaml](file:///d:/realtime%20translator/src/views/modes/CompactBarView.xaml); `OverlayWindow` terverifikasi bebas regresi.
  - **Langkah Berikutnya**: **Milestone 3 (M3 — Dedicated TV Presentation Mode 75"+)** kini berstatus `NEXT_UP`.

- **2026-12-11 (Milestone 3 Selesai & Terverifikasi — `VERIFIED_DONE`)**:
  - Git commit checkpoint M2 tercatat di `6e0c579`.
  - Multi-Monitor & DPI: P/Invoke `EnumDisplayMonitors`, `GetMonitorInfoW`, dan `GetDpiForMonitor` ditambahkan di [WindowsAPI.cs](file:///d:/realtime%20translator/src/apis/WindowsAPI.cs) + [MonitorManager.cs](file:///d:/realtime%20translator/src/utils/MonitorManager.cs) (penempatan fullscreen tepat `1728x1084` sesuai bounds layar Win32).
  - Dedicated TV Mode: [PresentationWindow.xaml](file:///d:/realtime%20translator/src/windows/PresentationWindow.xaml) (+ `.cs`) mendukung Clean View (tanpa border/titlebar/error), skala font `32pt`–`140pt` + `AutoScale4K`, 3 tema High-Contrast 3-warna (`PureBlack`, `DeepNavy`, `HighContrastGold`), toggle teks sumber, auto-hide toolbar/kursor 2.5 detik, `Esc`/`F11`, dan listener `DisplaySettingsChanged`.
  - Integrasi Operator: Tombol TV Mode & indikator *LIVE ON TV* terpasang di [MainWindow.xaml](file:///d:/realtime%20translator/src/windows/MainWindow.xaml) & [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml).
  - **Langkah Berikutnya**: **Milestone 4 (M4 — Dual-Persona Settings & Manajemen Log/Ekspor)** kini berstatus `NEXT_UP`.

- **2026-12-11 (Milestone 4 Selesai & Terverifikasi — `VERIFIED_DONE`, Rilis Utama M1–M4 Tuntas)**:
  - Git commit checkpoint M3 tercatat di `f87ecac`.
  - Dual-Persona Settings: [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`) ditata ulang menjadi kartu vertikal bersih (Simple Mode untuk Bahasa UI, Bahasa Tujuan, Mode Percakapan, dan Kontrol TV 75"+; Toggle `Power User Mode` membuka pengaturan API, System Prompt, Interval, Context, `LiveCaptions.exe`, dan Lokasi Database). Mematikan mode Power User mempertahankan konfigurasi API/Prompt sebelumnya.
  - Dynamic SQLite & Ekspor Multi-Format: [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs) mendukung pemindahan folder `translation_history.db` dengan `ClearPool`/`ClearAllPools` bebas lock, serta ekspor `CSV`, `TXT`, dan `SRT` ber-UTF-8 BOM di [HistoryPage.xaml.cs](file:///d:/realtime%20translator/src/pages/HistoryPage.xaml.cs).
  - Lokalisasi Menyeluruh: Seluruh 4 bahasa (`en-US`, `id-ID`, `zh-CN`, `zh-TW`) memiliki 78 key identik (`diff=0`) di seluruh halaman.
  - Build & Publish CI: `dotnet format --verify-no-changes` dan single-file publish `win-x64` (`8.99 MB`) + `win-arm64` (`8.78 MB`) lulus dengan 0 Error.
  - **Langkah Berikutnya**: Seluruh Milestone utama (**M1–M4**) selesai dan terverifikasi; **M5 (Quick Profile Presets & PIN Lock)** siap dikerjakan jika pengguna menginstruksikan Fase 2.

- **2026-12-11 (Milestone 5 Selesai & Terverifikasi — `VERIFIED_DONE`, Fase 2 Tuntas)**:
  - Git commit checkpoint M4 tercatat di `2beabc1`.
  - Preset Profil Cepat: [QuickProfile.cs](file:///d:/realtime%20translator/src/models/QuickProfile.cs) menyediakan 3 preset 1-klik (`"Seminar / TV 75+"`, `"Meeting Harian"`, `"Nonton / Overlay"`) + fitur simpan profil kustom di [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) dan orkestrasi jendela TV/Overlay di [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs).
  - PIN Lock Power User: [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs) memvalidasi PIN 4 digit, menyimpannya dalam bentuk hash SHA-256 (tanpa plaintext di `setting.json`), serta memverifikasi PIN lewat dialog di [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs) sebelum membuka Power User Mode.
  - Verifikasi & Publish: 87 key di 4 kamus bahasa sinkron (`diff=0`), 9 skenario uji `VerifyM5` lulus, `dotnet format --verify-no-changes` lulus, dan single-file publish `win-x64` (`9.00 MB`) + `win-arm64` (`8.79 MB`) lulus dengan 0 Error.
  - **Status Akhir**: Seluruh roadmap **M1–M5** tuntas dan terverifikasi 100%.

- **2026-12-14 (Penyederhanaan UI/UX & Penghapusan Quick Profiles)**:
  - `CaptionPage` & `MainWindow`: Menghapus tombol redundant `TvLaunchButton` di toolbar [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (peluncuran TV dipusatkan di `TvModeButton` TitleBar [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs) dengan indikator tooltip `LIVE ON TV` & ikon hijau saat aktif), serta mengganti 3 tombol mode (`Feed`/`Split`/`Compact`) menjadi `ui:DropDownButton` (`ViewModeButton`) + `ContextMenu`.
  - `SettingPage` Redesign: Merombak [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`) menjadi kartu terpadu 2-kolom yang ringkas (*Umum* 1 kartu tanpa `Conversation Mode`; *Layar TV 75"+* 1 kartu terpadu tanpa tombol `TV Mode`; *Power User* 3 kartu terkelompok tanpa `System Prompt` duplikat).
  - Penghapusan Quick Profiles: Menghapus `src/models/QuickProfile.cs`, properti/method profil di [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs), `ApplyQuickProfileWindows()` di `MainWindow.xaml.cs`, serta 3 key `Loc.Profile.*` dari 4 kamus bahasa (90 key identik di seluruh 4 kamus).
  - Verifikasi & Publish: `dotnet format --verify-no-changes` lulus dan single-file publish `win-x64` (`9,012,537` bytes) selesai dengan `0 Error`.

- **2026-12-14 (Pengalih Bahasa Sumber Windows LiveCaptions di Halaman Settings)**:
  - [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs): Menambahkan `GetInstalledCaptionLanguages()` (scan registry paket suara `MicrosoftWindows.Speech.<tag>.*`), `GetCurrentCaptionLanguage()`, `SetCaptionLanguage()` (validasi tag BCP-47 + tulis `HKCU\Software\Microsoft\LiveCaptions\UI\CaptionLanguage`), `TryDismissContinuePrompt()` untuk auto-klik `ContinueButton` saat restart, serta memperbaiki `LaunchLiveCaptions()` agar mencari jendela `LiveCaptionsDesktopWindow` tanpa terhenti dini saat broker/stub PID awal langsung exit.
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Menambahkan `SwitchCaptionLanguage()`, memanggil `TryDismissContinuePrompt()` sebelum menyembunyikan LiveCaptions, dan mengamankan `SyncLoop` dengan `Interlocked.CompareExchange` saat restart paralel.
  - [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`) & 4 kamus bahasa: Menambahkan baris *Bahasa Sumber (Windows LiveCaptions)* (dropdown + tombol Refresh + tombol Tambah yang membuka pengaturan LiveCaptions) di kartu *General* (Simple Mode); seluruh 4 kamus sinkron (`94` key, `diff=0`).
  - Verifikasi: `dotnet format --verify-no-changes` lulus, single-file publish `win-x64` (`9,024,825` bytes) `0 Error`, dan uji live end-to-end `SwitchCaptionLanguage` (`en-US` → `zh-CN` dalam `459ms`, kembali ke `en-US` dalam `442ms`) terverifikasi langsung pada `ReadyToCaptionTextBlock` Windows LiveCaptions.

- **2026-12-14 (Mode Terang & Mode Gelap / App Theme Switcher)**:
  - [StyleEnums.cs](file:///d:/realtime%20translator/src/utils/StyleEnums.cs) & [ThemeManager.cs](file:///d:/realtime%20translator/src/utils/ThemeManager.cs): Menambahkan enum `AppThemeMode` (`System`, `Light`, `Dark`) serta `ThemeManager` terpusat untuk `ApplicationThemeManager.Apply` & `SystemThemeWatcher` (menggantikan seluruh panggilan `ApplySystemTheme()` yang sebelumnya menimpa tema saat berpindah halaman).
  - [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs) & [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs): Menambahkan properti `AppTheme` yang *backward-compatible* (default `System`) dan otomatis tersimpan ke `setting.json`.
  - [MainWindow.xaml](file:///d:/realtime%20translator/src/windows/MainWindow.xaml) (+ `.cs`) & [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`): Menambahkan tombol cepat ikon Matahari/Bulan di TitleBar untuk toggle langsung Mode Terang ↔ Mode Gelap, plus dropdown *Tema Tampilan* (`Ikuti Sistem`, `Mode Terang`, `Mode Gelap`) di kartu *General*, serta penyesuaian brush kontras di [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) & [SplitConversationView.xaml](file:///d:/realtime%20translator/src/views/modes/SplitConversationView.xaml).
  - Lokalisasi: 5 key tema ditambahkan sinkron di 4 kamus bahasa (`99` key, `diff=0`).

- **2026-12-15 (Impeccable Critique & Colorize — Palet Studio Teal Non-AI)**:
  - [ThemeManager.cs](file:///d:/realtime%20translator/src/utils/ThemeManager.cs): Menambahkan pilihan `UseSystemAccent` (default `true` — *Ikuti Warna Aksen Windows* secara dinamis, termasuk tint `ActiveCardBg`/`ActiveCardBorder`, atau matikan toggle di [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) untuk memakai aksen merek **Studio Teal** `#0F766E` Light / `#1F9D91` Dark) beserta 12 token semantik beku `App.*` terkalibrasi WCAG AA untuk Light & Dark Mode (`100` key di 4 kamus bahasa, `diff=0`).
  - [ConversationFeedView.xaml](file:///d:/realtime%20translator/src/views/modes/ConversationFeedView.xaml) & [SplitConversationView.xaml](file:///d:/realtime%20translator/src/views/modes/SplitConversationView.xaml): Menghapus aksen neon cyan `#38BDF8` dan garis satu sisi `BorderThickness="3,1,1,1"`, diganti bingkai penuh `1.5px` + tint Studio Teal berbasis `{DynamicResource App.*}`.
  - [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`), [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs), [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml), [HistoryPage.xaml](file:///d:/realtime%20translator/src/pages/HistoryPage.xaml), dan [CompactBarView.xaml](file:///d:/realtime%20translator/src/views/modes/CompactBarView.xaml): Seluruh warna status, alert, dan garis pemisah dipindahkan ke `{DynamicResource App.*}` agar adaptif penuh pada Light & Dark Mode.

- **2026-12-15 (Rilis `v0.5.1 Beta` & Penyesuaian Kredit Apache-2.0)**:
  - Versi aplikasi diperbarui ke **`0.5.1 Beta`** (`AssemblyVersion`/`AssemblyFileVersion` `0.5.1.0`, `AssemblyInformationalVersion` `0.5.1 Beta`) di [AssemblyInfo.cs](file:///d:/realtime%20translator/Properties/AssemblyInfo.cs), [AssemblyInfo.tt](file:///d:/realtime%20translator/Properties/AssemblyInfo.tt), dan [InfoPage.xaml.cs](file:///d:/realtime%20translator/src/pages/InfoPage.xaml.cs).
  - Kredit & link repositori diperbarui secara etis sesuai Apache-2.0 (`@sepuhMazda` sebagai pengelola edisi modifikasi + atribusi penuh proyek asli `SakiRinn/LiveCaptions-Translator` oleh `@SakiRinn` & `@A-nony-mous`) di [InfoPage.xaml](file:///d:/realtime%20translator/src/pages/InfoPage.xaml), [WelcomeWindow.xaml](file:///d:/realtime%20translator/src/windows/WelcomeWindow.xaml), [LiveCaptionsTranslator.csproj](file:///d:/realtime%20translator/LiveCaptionsTranslator.csproj), [LICENSE](file:///d:/realtime%20translator/LICENSE), [README.md](file:///d:/realtime%20translator/README.md), [README_zh-CN.md](file:///d:/realtime%20translator/README_zh-CN.md), dan `.github/ISSUE_TEMPLATE/`.
  - [UpdateUtil.cs](file:///d:/realtime%20translator/src/utils/UpdateUtil.cs): Diarahkan ke `sepuhMazda/LiveCaptions-Translator-Private` dan menangani HTTP `404`/`403` secara senyap agar tidak memunculkan pop-up update milik SakiRinn maupun snackbar error saat startup.

- **2026-12-15 (Tahap 0 Kontrak `v0.9.0` & Milestone 6 Selesai — `VERIFIED_DONE`)**:
  - Kontrak proyek diperbarui di [AGENTS.md](file:///d:/realtime%20translator/AGENTS.md) (Pilar ke-6 Dual-Speaker, amandemen NuGet khusus `NAudio.Wasapi`, dan Invariant #9 *Zero Hardcoded Configuration & Isolasi Ketat Power User*), [ARCHITECTURE.md](file:///d:/realtime%20translator/docs/ARCHITECTURE.md), [ROADMAP.md](file:///d:/realtime%20translator/docs/ROADMAP.md), dan [VERIFICATION_GATES.md](file:///d:/realtime%20translator/docs/VERIFICATION_GATES.md).
  - Fondasi 2-Arah: Menambahkan enum 2-arah di [StyleEnums.cs](file:///d:/realtime%20translator/src/utils/StyleEnums.cs), membuat [TwoWaySetting.cs](file:///d:/realtime%20translator/src/models/TwoWaySetting.cs) (seluruh URL, model, prompt, VAD, konteks, pasangan bahasa, dan folder Whisper tersimpan di `setting.json`), serta integrasi *backward-compatible* di [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs) & [WindowState.cs](file:///d:/realtime%20translator/src/models/WindowState.cs).
  - Model & Migrasi Data: Menambahkan `SpeakerSide`, `SourceLanguage`, `TargetLanguage`, dan `DirectionBadge` di [ConversationEntry.cs](file:///d:/realtime%20translator/src/models/ConversationEntry.cs), ring buffer dialog thread-safe (`GetBidirectionalContextSummary` & `GetRecentSourcePrompt`) di [Caption.cs](file:///d:/realtime%20translator/src/models/Caption.cs), serta migrasi SQLite non-destruktif (`SourceLanguage`, `SpeakerSide`) di [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs) & [TranslationHistoryEntry.cs](file:///d:/realtime%20translator/src/models/TranslationHistoryEntry.cs).
  - Routing Dinamis: Menambahkan `TranslateAPI.TranslateWithTargetAsync(...)` berbasis `AsyncLocal` di [TranslateAPI.cs](file:///d:/realtime%20translator/src/apis/TranslateAPI.cs) untuk seluruh 11 provider + perbaikan parser JSON Google untuk `sl` eksplisit dan pencegahan double-context injection (`ShouldUseLegacyContexts`).
  - Verifikasi Gate M6 (G6.1–G6.4): `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, single-file publish `win-x64` (`9,053,497` bytes) lulus, dan seluruh uji `VerifyM6` (kompatibilitas `setting.json` lama, roundtrip custom config, migrasi DB lama, serta uji live konkuren `zh-CN → id-ID` & `id-ID → zh-CN`) lulus 100%.
  - **Langkah Berikutnya**: **Milestone 7 (M7 — Pipa Audio WASAPI & Segmenter VAD)** kini berstatus `NEXT_UP`.

- **2026-12-15 (Milestone 7 Selesai & Terverifikasi — `VERIFIED_DONE`)**:
  - NuGet minimal: Menambahkan satu-satunya paket baru sesuai amandemen (`NAudio.Wasapi` `2.2.1`) di [LiveCaptionsTranslator.csproj](file:///d:/realtime%20translator/LiveCaptionsTranslator.csproj).
  - Pipa Audio & VAD: Membuat [AudioDeviceManager.cs](file:///d:/realtime%20translator/src/audio/AudioDeviceManager.cs) (enumerasi Mic/Playback + fallback aman), [VadUtteranceSegmenter.cs](file:///d:/realtime%20translator/src/audio/VadUtteranceSegmenter.cs) (resampling 16kHz mono PCM/WAV kanonik, pre-roll ring buffer, filter noise singkat, hysteresis, jeda hening, dan batas durasi maks — 100% dibaca dari `TwoWaySetting`), serta [TwoWayAudioPipeline.cs](file:///d:/realtime%20translator/src/audio/TwoWayAudioPipeline.cs) (`SingleMicAutoDetect` & `OnlineLoopbackAndMic` dengan bounded channel & throttle level meter).
  - Integrasi Lifecycle: Menghubungkan `SyncTwoWayPipeline()` / `ShutdownTwoWayPipeline()` di [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) & [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs), menambah `AudioInputLevel` di [Caption.cs](file:///d:/realtime%20translator/src/models/Caption.cs), serta menambah status `Loc.Status.Speaking` sinkron di 4 kamus bahasa & [CaptionPage.xaml.cs](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml.cs).
  - Verifikasi Gate M7 (G7.1–G7.3): `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, single-file publish `win-x64` (`9,447,941` bytes — tetap ramping), dan seluruh 15+ asersi `VerifyM7` lulus 100%.
  - **Langkah Berikutnya**: **Milestone 8 (M8 — Engine Auto-Switch Bahasa, Local Whisper On-Demand & BYOK Cloud)** kini berstatus `NEXT_UP`.

- **2026-12-15 (Milestone 8 Selesai & Terverifikasi — `VERIFIED_DONE`)**:
  - Git commit checkpoint M6+M7 tercatat di `0abca9e`.
  - Router & Engine 2-Arah (Zero Hardcode): Membuat [LanguagePairRouter.cs](file:///d:/realtime%20translator/src/apis/LanguagePairRouter.cs) (kunci kanal `Loopback`/`Mic`, skrip Hanzi/Latin + afinitas `ms`→`id`, tie-breaker bergantian untuk nama diri singkat, serta filter artefak `[BLANK_AUDIO]`/`(music)`), [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) (unduh/hapus on-demand dari URL terkonfigurasi dengan proteksi Zip-Slip & file `.part` atomik, manajemen proses `whisper-server.exe` hangat di `127.0.0.1` + `/health`), dan [TwoWayCloudClient.cs](file:///d:/realtime%20translator/src/apis/TwoWayCloudClient.cs) (Gemini Multimodal Audio + *fetch models*, serta OpenAI-Compatible STT dengan fallback otomatis `verbose_json`→`json` + *fetch models*).
  - Integrasi & Bug Fix: Menghubungkan loop pemrosesan 2-arah di [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) (`ProcessTwoWayUtteranceAsync`, `IsTwoWayEngineReady`, stop server saat shutdown), menambah `LastSpeakerSide` di [Caption.cs](file:///d:/realtime%20translator/src/models/Caption.cs), dan mengganti `string.Format` prompt menjadi substitusi token `{0}`/`{1}`/`{2}` agar kurung kurawal JSON pada prompt kustom Power User tidak memicu `FormatException`.
  - Verifikasi Gate M8 (G8.1–G8.3): `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, single-file publish `win-x64` (`9,492,997` bytes) lulus, dan seluruh 22 asersi `VerifyM8` lulus 100%.
  - **Langkah Berikutnya**: **Milestone 9 (M9 — UI Multi-Layout 2-Arah MainWindow & TV 75"+, Isolasi Power User & Rilis `0.9.0`)** kini berstatus `NEXT_UP`.

- **2026-12-15 (Milestone 9 Selesai & Rilis `v0.9.0` Terverifikasi — `VERIFIED_DONE`)**:
  - Git commit checkpoint M8 tercatat di `815e17f`.
  - Tema & Multi-Layout MainWindow: Menambahkan token warna Speaker A/B terkalibrasi Light & Dark di [ThemeManager.cs](file:///d:/realtime%20translator/src/utils/ThemeManager.cs), mendukung `ChatBubbles` & `FeedWithBadges` di [ConversationFeedView.xaml](file:///d:/realtime%20translator/src/views/modes/ConversationFeedView.xaml) (+ `.cs`), membuat [TwoWayDualColumnView.xaml](file:///d:/realtime%20translator/src/views/modes/TwoWayDualColumnView.xaml) (+ `.cs`), serta menambahkan pill toggle kompak 2-Arah, level meter mikro, dan dropdown semua layout di [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`) tanpa menggeser tampilan default `v0.5.1`.
  - TV Mode 75"+ Dwibahasa: Memperbarui [PresentationWindow.xaml](file:///d:/realtime%20translator/src/windows/PresentationWindow.xaml) (+ `.cs`) dengan 2 layout 2-arah (`UnifiedTwoColor` & `SplitBilingual5050` 50/50 Bahasa B | Bahasa A) + tombol ganti layout di `MiniToolbar`.
  - Isolasi Ketat Dual-Persona: Memperbarui [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`) — Simple Mode hanya menampilkan Toggle, Bahasa A/B, Skenario Audio, Mikrofon, dan Layout TV 2-Arah; seluruh konfigurasi teknis (Engine, API Key, URL, Model ID + *Fetch Models*, Unduh/Hapus Local Whisper, Loopback, dan tuning VAD) terisolasi 100% di dalam `PowerUserSection`.
  - Lokalisasi, Ekspor & Versi `0.9.0`: 146 key identik di 4 kamus bahasa (`diff=0`), ekspor `CSV`/`TXT`/`SRT` berlabel pembicara & arah bahasa di [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs), serta pembaruan versi **`0.9.0`** di [AssemblyInfo.cs](file:///d:/realtime%20translator/Properties/AssemblyInfo.cs), [AssemblyInfo.tt](file:///d:/realtime%20translator/Properties/AssemblyInfo.tt), dan [InfoPage.xaml.cs](file:///d:/realtime%20translator/src/pages/InfoPage.xaml.cs).
  - Verifikasi Gate M9 (G9.1–G9.4): `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, single-file publish `win-x64` (`9,542,149` bytes) & `win-arm64` (`9,331,211` bytes) lulus, dan seluruh 35+ asersi `VerifyM9` lulus 100%.
  - **Status Akhir**: Seluruh roadmap **`v0.9.0` (M1–M9)** tuntas dan terverifikasi 100%.

- **2026-12-15 (Audit Hardening #1–#12 & Suite Unit Test xUnit Permanen)**:
  - Concurrency, Atomicity & Resource Safety (#1–#5): Mengganti `Queue<string>` ke `ConcurrentQueue<string>` di [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs), menjaga stale completion + dispose `CTS` tunggal di [TranslationTaskQueue.cs](file:///d:/realtime%20translator/src/models/TranslationTaskQueue.cs), menambahkan `SemaphoreSlim _dbGate` untuk serialisasi seluruh operasi SQLite di [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs), menerapkan *atomic temp-file write* + path absolut `AppContext.BaseDirectory` di [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs), serta menambahkan `using` disposal `HttpResponseMessage` dan `MD5.HashData` di [TranslateAPI.cs](file:///d:/realtime%20translator/src/apis/TranslateAPI.cs) & [ModelsApiService.cs](file:///d:/realtime%20translator/src/apis/ModelsApiService.cs).
  - Security, Zero-Hardcode & Hygiene (#7–#12): Menambahkan enkripsi Windows DPAPI transparan (`dpapi:`) pada seluruh API key/secret via [SecretProtector.cs](file:///d:/realtime%20translator/src/utils/SecretProtector.cs), memindahkan URL/key `OpenRouter` & `Google2` ke konfigurasi di [TranslateAPIConfig.cs](file:///d:/realtime%20translator/src/models/TranslateAPIConfig.cs), melokalisasi + mengamankan null-guard dialog hapus di [HistoryPage.xaml.cs](file:///d:/realtime%20translator/src/pages/HistoryPage.xaml.cs), memperbaiki `AutoHeightAdjust` untuk `TwoWayLayoutMode.Compact` di [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs), menghapus NuGet legacy `System.Net.Http 4.3.4`, serta menyaring ekstraksi zip Local Whisper hanya ke `whisper-server.exe` + DLL wajib di [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs).
  - Suite Test CI Permanen (#6): Menambahkan proyek xUnit [LiveCaptionsTranslator.Tests.csproj](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/LiveCaptionsTranslator.Tests.csproj) ke `LiveCaptionsTranslator.sln` dengan **25 unit test offline** (DPAPI, kompatibilitas `setting.json`, VAD 48kHz→16kHz, router bahasa, Zip-Slip & filter Whisper, migrasi + konkurensi SQLite, `TranslationTaskQueue`, sinkronisasi 4 kamus bahasa `diff=0`, dan isolasi `PowerUserSection`).
  - Verifikasi: `dotnet test` **25/25 lulus (`0.68s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, dan single-file publish `win-x64` (`9,522,320` bytes) terbarui di kedua folder publish.

- **2026-12-16 (Optimasi Performa Local Whisper ~5,5× & Perbaikan UX 2-Arah)**:
  - Akselerasi Whisper CPU: Menambahkan `LocalWhisperThreads` (`0 = Auto` → `4..12` thread, configurable di Power User `Advanced Options`) di [TwoWaySetting.cs](file:///d:/realtime%20translator/src/models/TwoWaySetting.cs) & [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml), serta menjalankan `whisper-server.exe` dengan `--threads`, `--best-of 1`, `--no-fallback`, `--no-timestamps`, `--suppress-nst` di [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) (benchmark CPU turun dari `15.321 ms` → `2.806 ms`).
  - VAD *Soft-Split* & *Progressive Preview*: Menambahkan *soft-split* jeda napas `>=180ms` setelah 55% durasi maks serta potong pada titik energi terendah + *tail carry-over* (anti potong tengah kata) di [VadUtteranceSegmenter.cs](file:///d:/realtime%20translator/src/audio/VadUtteranceSegmenter.cs), plus *progressive preview* di [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) & [Caption.cs](file:///d:/realtime%20translator/src/models/Caption.cs).
  - Akurasi & Kontras UI: Menonaktifkan `recentPrompt` lintas bahasa pada `SingleMicAutoDetect`, merapikan `\r\n` & membuang segmen `no_speech_prob >= 0.75`, menambahkan `IsOutOfPairHallucination` di [LanguagePairRouter.cs](file:///d:/realtime%20translator/src/apis/LanguagePairRouter.cs), mencerahkan `App.SpeakerABadgeFg`/`Border` di Dark Mode pada [ThemeManager.cs](file:///d:/realtime%20translator/src/utils/ThemeManager.cs), dan memperbaiki panah ganda `⇄ ID ⇄ EN` → `ID ⇄ EN` di [CaptionPage.xaml.cs](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml.cs).
  - Verifikasi: `dotnet test` **28/28 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, dan single-file publish `win-x64` (`9,526,416` bytes) terbarui di kedua folder publish.

- **2026-12-16 (Guard Halusinasi Bahasa Asing & Re-Decode Terkunci Pasangan)**:
  - [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs): Memperluas `SttTranscriptionResult` untuk membawa `language_probabilities`, `avg_logprob`, dan `no_speech_prob`, memprioritaskan `detected_language`, serta memperketat pembuangan noise (`no_speech_prob >= 0.60` atau `avg_logprob < -1.05`).
  - [LanguagePairRouter.cs](file:///d:/realtime%20translator/src/apis/LanguagePairRouter.cs): Memetakan nama bahasa penuh Whisper (`"english"`, `"italian"`, `"spanish"`, `"tagalog"`, dll.) ke kode ISO, mengeluarkan Tagalog (`tl`/`fil`) dari `IndonesianAffinity`, menambahkan `IsLanguageInPair` & `SelectBestPairLanguage`, serta menolak bahasa Latin di luar pasangan aktif.
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Saat `SingleMicAutoDetect` Local Whisper meleset ke bahasa ke-3, membuang sinyal lemah (`pairProbSum < 0.08`) atau melakukan 1× *re-decode* otomatis dengan bahasa pemenang dari `language_probabilities` di dalam `{LanguageA, LanguageB}`.
  - Verifikasi: `dotnet test` **29/29 lulus (`0.90s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, dan single-file publish `win-x64` (`9,530,512` bytes) terbarui di kedua folder publish.

- **2026-12-16 (Circuit Breaker Restart LiveCaptions & Isolasi Proses di Mode 2-Arah)**:
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) & [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs): Menambahkan `LiveCaptionsRestartGuard` (backoff progresif `2s → 5s → 10s` lalu *circuit breaker* otomatis setelah 3× crash dalam 60 detik untuk menghentikan infinite restart/warning loop saat `LiveCaptions.exe` OS crash), serta `StopLiveCaptions()` + `KillAllLiveCaptions()` untuk mematikan Windows `LiveCaptions.exe` saat Mode 2-Arah aktif dan menyalakannya kembali saat kembali ke Mode 1-Arah.
  - [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs) & [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs): Melewati peluncuran `LiveCaptions.exe` saat startup bila Mode 2-Arah aktif, dan mereset circuit breaker saat user klik manual *Restart LiveCaptions* / tambah bahasa.
  - Verifikasi: Menambahkan [LiveCaptionsRestartGuardTests.cs](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/LiveCaptionsRestartGuardTests.cs); `dotnet test` **31/31 lulus (`0.84s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`, dan single-file publish `win-x64` (`9,534,608` bytes) terbarui di kedua folder publish.

- **2026-12-16 (Hardening Error Handling End-to-End)**:
  - Pemulihan Startup, Config & SQLite: [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs) otomatis mem-backup `setting.json.corrupt.<ts>.bak` dan fallback aman saat JSON rusak; [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs) tetap membuka `MainWindow` (dan memicu `TripLiveCaptionsRestartGuard()`) bila Windows `LiveCaptions.exe` gagal saat startup agar Mode 2-Arah/Setting tetap bisa dipakai; [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs) menunda inisialisasi skema secara malas (*lazy self-healing*) agar static constructor tidak pernah meracuni proses.
  - Whisper, Audio & UI Handlers: [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) menangkap tail `stderr` saat `whisper-server.exe` gagal start, otomatis *restart+retry* 1× bila server mati di tengah sesi, dan memberi pesan jelas pada respons non-JSON; [TwoWayAudioPipeline.cs](file:///d:/realtime%20translator/src/audio/TwoWayAudioPipeline.cs) mereset `_isRunning` & level audio saat perangkat audio terputus (`0x88890004`); [AppError.cs](file:///d:/realtime%20translator/src/utils/AppError.cs) menerjemahkan error WASAPI/HTTP/timeout/JSON menjadi pesan ramah; [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`), [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs), [SettingWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/SettingWindow.xaml.cs), & [HistoryPage.xaml.cs](file:///d:/realtime%20translator/src/pages/HistoryPage.xaml.cs) mengamankan seluruh handler async/dialog dan membuat `AlertBadge` bisa diklik untuk melihat pesan penuh & menutupnya.
  - Verifikasi: `dotnet test` **33/33 lulus (`2.26s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Indikator Suara Mic Real-Time — Ikon Mic + 4 Bar Equalizer)**:
  - [AudioDeviceManager.cs](file:///d:/realtime%20translator/src/audio/AudioDeviceManager.cs): Menambahkan `PassiveMicMeter` (*read-only* WASAPI `AudioMeterInformation.MasterPeakValue` + deteksi mute/missing mic, tanpa mengunci stream mic) dan `ComputeEqualizerBars(...)` (4 bar bergelombang alami).
  - [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`) & 4 kamus bahasa (`diff=0`): Mengganti `ProgressBar` tipis menjadi `MicActivityBadge` (ikon `Mic`/`MicOff` + 4 bar equalizer halus 80ms) aktif di **Mode 1-Arah & Mode 2-Arah**, lengkap dengan tooltip nama perangkat mic & level suara.
  - Verifikasi: `dotnet test` **34/34 lulus (`0.91s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Perbaikan Race Condition Transisi Mode 1-Arah ⇄ 2-Arah)**:
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Menambahkan `liveCaptionsLifecycleLock`, counter atomik `liveCaptionsTransitioning`, dan titik masuk tunggal `SetTwoWayEnabled(bool)` agar perpindahan 1-Arah ⇄ 2-Arah tidak lagi dibaca sebagai crash oleh `TranslateLoop`/`SyncLoop`, tidak memicu dua `InitializeLiveCaptions()` yang saling membunuh, serta otomatis membersihkan alert `[WARNING] LiveCaptions...` lama saat berpindah mode.
  - [CaptionPage.xaml.cs](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml.cs), [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs), & [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs): Mengarahkan seluruh toggle mode 2-Arah ke `Translator.SetTwoWayEnabled(...)`.
  - Verifikasi: `dotnet test` **35/35 lulus (`0.82s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Akar Masalah Crash Windows 11 24H2/25H2 `LiveCaptions.exe` — Hapus `SW_MINIMIZE`)**:
  - Diagnosis eksperimental (E1 vs E2 vs E3): Terbukti 100% bahwa `ShowWindow(SW_MINIMIZE)` pada `HideLiveCaptions()` memicu crash `CoreMessaging.dll (0xc000027b)` setiap kali suara masuk ke jendela WinUI 3 `LiveCaptionsDesktopWindow` yang diminimalkan (`0×0`).
  - [WindowsAPI.cs](file:///d:/realtime%20translator/src/apis/WindowsAPI.cs), [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs), & [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs): Mengganti `SW_MINIMIZE` dengan teknik *layered click-through* (`WS_EX_LAYERED` + `SetLayeredWindowAttributes(alpha=0)` + `WS_EX_TRANSPARENT` + `WS_EX_TOOLWINDOW` + `WS_EX_NOACTIVATE`) serta menambahkan `IsLiveCaptionsHidden(...)` agar jendela 100% tak terlihat & tembus klik tanpa pernah meminimalkan permukaan XAML Island.
  - Verifikasi Live E2E + CI: Uji ucapan nyata 3 putaran + 4× switch bolak-balik (`1-Way → 2-Way → 1-Way → 2-Way → 1-Way`) menghasilkan **0 crash**, **0 warning**, `alert=''`, dan transkrip penuh; `dotnet test` **35/35 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Penyatuan UX Setting 1-Arah ⇄ 2-Arah & Sinkronisasi Bahasa Otomatis)**:
  - [SettingPage.xaml](file:///d:/realtime%20translator/src/pages/SettingPage.xaml) (+ `.cs`): Menyatukan pengaturan 1-Arah dan 2-Arah ke dalam 1 kartu teratas *Mode & Bahasa Terjemahan* dengan *Segmented Switch* (`1-Arah (Dengar)` | `2-Arah (Percakapan)`), menyembunyikan kontrol yang tidak relevan di mode aktif (termasuk baris *Layout TV 2-Arah* pada kartu TV), menambahkan tombol tukar cepat `⇄` Pembicara A/B, dan memisahkan kartu *Tampilan & Aplikasi* (*Bahasa UI*, *Tema*, *Warna Aksen*) tanpa mengubah isolasi ketat `PowerUserSection`.
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Menambahkan `SyncTwoWayLanguagesFromOneWay(...)` agar saat pindah 1-Arah → 2-Arah pasangan bahasa 2-Arah otomatis mengikuti bahasa Sumber → Target 1-Arah (dengan proteksi agar A ≠ B), plus event `CaptionLanguageChanged`.
  - [CaptionPage.xaml.cs](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml.cs) & 4 kamus bahasa (`diff=0`): Tombol pill ringkas di halaman utama kini konsisten menampilkan arah bahasa di kedua mode (`EN → ID` di 1-Arah, `EN ⇄ ID` di 2-Arah).
  - Verifikasi: `dotnet test` **36/36 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Sinkronisasi Bahasa Simetris 2-Arah → 1-Arah)**:
  - [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Menambahkan `ResolveOneWayLanguagesFromTwoWay(...)` di `SetTwoWayEnabled(false)` agar beralih dari 2-Arah → 1-Arah otomatis menyelaraskan bahasa Sumber (Windows LiveCaptions) & Target 1-Arah sesuai paket bahasa Windows LiveCaptions yang terpasang (otomatis membalik bila `LanguageA` belum terpasang seperti `id-ID` sementara `LanguageB` terpasang seperti `zh-CN`/`en-US`, serta menjaga Sumber OS saat keduanya belum terpasang).
  - [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs): Berlangganan `Translator.CaptionLanguageChanged` & `Setting.TargetLanguage` serta memanggil `SyncTargetLanguageBox()` di `RefreshControlsState()` agar dropdown Sumber & Target 1-Arah langsung terbarui baik saat switch dari Setting maupun dari tombol pill Home.
  - Verifikasi: Menambahkan test di [SettingAndSecretTests.cs](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/SettingAndSecretTests.cs); `dotnet test` **37/37 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Penutupan Celah Sinkronisasi UI Live & Penghapusan Tombol Pause Ganda)**:
  - [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs): Berlangganan `TvWindow.PropertyChanged` (`Theme`, `TwoWayLayout`) dan menangani `TwoWaySetting.EngineProvider` agar perubahan dari MiniToolbar `PresentationWindow` maupun *auto-fallback* Simple Mode langsung memperbarui dropdown di `SettingPage` secara live.
  - [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`) & [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs): Menghapus tombol `PauseToggleButton` yang redundant di toolbar Home dan meningkatkan `LogOnlyButton` di TitleBar agar ikon berubah jelas antara `Pause16` ↔ `Play16` terisi (*single button, single source of truth* di seluruh halaman).

- **2026-12-16 (Tombol Cepat Ganti Bahasa Tujuan 1-Arah di Home)**:
  - [TranslateAPIConfig.cs](file:///d:/realtime%20translator/src/models/TranslateAPIConfig.cs) & [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs): Mengekstrak helper bersama `TranslateAPIConfig.GetSupportedLanguages(...)` agar daftar bahasa Target selalu berasal dari satu sumber yang sama antara Setting dan Home.
  - [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`): Menambahkan dropdown ringkas `OneWayTargetLangButton` (`Translate16`) tepat di sebelah pill `EN → ID` khusus saat Mode 1-Arah aktif (otomatis tersembunyi di Mode 2-Arah), menampilkan 4 bahasa prioritas di bagian atas diikuti bahasa API lain, dan langsung memperbarui `Setting.TargetLanguage` (SSoT) + membersihkan konteks terjemahan.

- **2026-12-16 (Pill Bahasa & Arah 3-Bagian `[ A ▾ | → / ← / ⇄ | B ▾ ]` + Auto-Fallback Whisper 1-Arah)**:
  - [StyleEnums.cs](file:///d:/realtime%20translator/src/utils/StyleEnums.cs), [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs), [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs), & [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs): Menambahkan `TranslationDirectionMode` (`OneWayForward`, `OneWayReversed`, `TwoWay`), `OneWaySourceLanguage`, `OneWayReversed`, titik kontrol tunggal `ApplyTranslationMode(...)` & `SetLanguageSlot(...)` (termasuk *auto-swap* bila memilih bahasa sama di kiri/kanan), serta **1-Way STT Fallback** (otomatis memakai WASAPI + Whisper dengan `forcedLang` terkunci ke bahasa pembicara bila Windows Speech Pack belum terpasang, tanpa me-restart server saat beralih dari `A ← B` ke `A ⇄ B`).
  - [CaptionPage.xaml](file:///d:/realtime%20translator/src/pages/CaptionPage.xaml) (+ `.cs`), [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs), [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs), & 4 kamus bahasa (`diff=0`): Mengganti tombol terpisah dengan pill 3-bagian terpadu `[ EN ▾ | → / ← / ⇄ | ID ▾ ]` (klik panah tengah langsung berputar `→` → `←` → `⇄` → `→`), menampilkan badge `(Whisper)` pada bahasa sumber yang belum punya Speech Pack Windows, memunculkan Snackbar peringatan (`NotifySpeechPackFallback`) agar user *aware*, dan menjaga sinkronisasi penuh dengan `SettingPage`.
  - Verifikasi: Menambahkan test di [SettingAndSecretTests.cs](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/SettingAndSecretTests.cs); `dotnet test` **38/38 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Perbaikan Celah `HideLiveCaptions` — Off-Screen + Alpha Guard)**:
  - Diagnosis Live Win32: Windows 11 `LiveCaptions.exe` secara asinkron menimpa `LWA_ALPHA` dari `0` kembali ke `234` setelah inisialisasi WinUI, sementara `IsLiveCaptionsHidden()` sebelumnya hanya mengecek bit `ExStyle` sehingga jendela tampak muncul kembali di layar dan tombol Setting menampilkan *Show* alih-alih *Hide*.
  - [WindowsAPI.cs](file:///d:/realtime%20translator/src/apis/WindowsAPI.cs), [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs), & [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Memindahkan jendela LiveCaptions ke luar layar (`-32000, -32000`, ukuran penuh tetap dipertahankan tanpa `SW_MINIMIZE` sehingga bebas crash `CoreMessaging.dll`) bersamaan dengan `Alpha = 0`, memulihkan posisi layar saat `RestoreLiveCaptions`, memperbaiki deteksi `IsLiveCaptionsHidden()`, serta menambahkan `EnsureHiddenIfRequested` di `SyncLoop` untuk otomatis menyembunyikan ulang bila Windows mencoba memunculkannya kembali.

- **2026-12-16 (Ponytail Audit — Perbaikan Must Fix #1–#7 & Penguatan Diagnostic Logging)**:
  - **#1 (`Caption.Contexts` Lock)**: [Caption.cs](file:///d:/realtime%20translator/src/models/Caption.cs) & [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) membungkus seluruh baca/tulis/clear `Contexts` dengan `_contextsLock` + snapshot list aman.
  - **#2 (`TranslationTaskQueue` Fault Guard)**: [TranslationTaskQueue.cs](file:///d:/realtime%20translator/src/models/TranslationTaskQueue.cs) memakai `.Unwrap()` + `try/catch` penuh pada `OnTaskCompleted` dan mencatat `task.Exception` ke `AppError.NotifyOperator`.
  - **#3 & #6 (Diagnostic Logging & Rotasi 2 MB)**: [AppError.cs](file:///d:/realtime%20translator/src/utils/AppError.cs), [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs), & [App.xaml.cs](file:///d:/realtime%20translator/src/App.xaml.cs) menambahkan rotasi otomatis `error.log` → `error.prev.log` (batas 2 MB), 1-baris *runtime snapshot* (versi, mode, pasangan bahasa, API, STT — tanpa API key), `LogInfo`/`LogWarn`/`LogThrottled` (cooldown 10s), serta pencatatan seluruh error `TranslateAPI`/`Log`/`LogOnly` + jejak event startup & switch mode.
  - **#4 (`LocalWhisperManager.StopServer` Race)**: [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) membatalkan `_startupCts` sebelum menunggu `ServerGate` (5s) sehingga startup model langsung batal bersih tanpa proses yatim `whisper-server.exe`.
  - **#5 (`TwoWayAudioPipeline` Auto-Reconnect)**: [TwoWayAudioPipeline.cs](file:///d:/realtime%20translator/src/audio/TwoWayAudioPipeline.cs) & [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) menduplikasi-guard `RecordingStopped` dan menambahkan auto-reconnect terbatas 3× (`2s → 4s → 6s`) lalu degrade bersih ke `Standby` bila tetap gagal.
  - **#7 (`HistoryPage` Event Leak)**: [HistoryPage.xaml.cs](file:///d:/realtime%20translator/src/pages/HistoryPage.xaml.cs) mendaftarkan `-=`/`+=` `TranslationLogged` sebelum `await LoadHistory()` + guard `if (!IsLoaded) return;`.
  - Verifikasi: Menambahkan 2 test di [SettingAndSecretTests.cs](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/SettingAndSecretTests.cs); `dotnet test` **40/40 lulus**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Ponytail Audit — Perbaikan Should Fix & Nice to Have #8–#13)**:
  - **#8 (Startup 2-Arah Degrade Aman)**: [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) memeriksa `IsTwoWayEngineReady` saat startup `TwoWay.Enabled == true`; bila engine tidak siap (mis. folder `whisper/` terhapus / pindah PC), otomatis degrade ke Mode 1-Arah OS + mencatat `LogWarn`.
  - **#9 (Logging pada `catch` Kritis)**: [SecretProtector.cs](file:///d:/realtime%20translator/src/utils/SecretProtector.cs), [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs), & [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) mencatat kegagalan DPAPI, Win32/UIA LiveCaptions (di-throttle 15s), dan sisa hapus folder Whisper lama ke `error.log`.
  - **#10 (Async Delay Non-Blocking)**: [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs) mengganti `Thread.Sleep` di `TranslateLoop` & `DisplayLoop` dengan `await Task.Delay(...)` (menghapus warning `CS1998`).
  - **#11 (Optimasi Hot Path)**: [TwoWayDualColumnView.xaml.cs](file:///d:/realtime%20translator/src/views/modes/TwoWayDualColumnView.xaml.cs) memproses delta `Add`/`Remove` tanpa rebuild seluruh koleksi; [LocalWhisperManager.cs](file:///d:/realtime%20translator/src/apis/LocalWhisperManager.cs) menambahkan `includeTotalBytes: false` pada jalur inferensi & cek kesiapan.
  - **#12 & #13 (Unit Test & Pembersihan Kode Mati)**: Menambahkan test `ParseGeminiTurnResponse` & lifecycle `Caption.SessionFeed` di [SettingAndSecretTests.cs](file:///d:/realtime%20translator/tests/LiveCaptionsTranslator.Tests/SettingAndSecretTests.cs); menghapus `SwitchCaptionLanguage`, `ResolveOneWayLanguagesFromTwoWay`, `catch (JsonException)` tak terjangkau di [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs), `using System.Reflection;` di [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs), 4 key lokalisasi mati di semua 4 `Strings.*.xaml`, dan duplikat `ValidateHttpUrl` di [TwoWayCloudClient.cs](file:///d:/realtime%20translator/src/apis/TwoWayCloudClient.cs).
  - Verifikasi: `dotnet test` **41/41 lulus (`0.78s`)**, `dotnet format --verify-no-changes` lulus, `dotnet build -c Release` `0 Error`.

- **2026-12-16 (Hide LiveCaptions Sejak Frame Pertama Startup & Default Tersembunyi pada First Use)**:
  - [WindowsAPI.cs](file:///d:/realtime%20translator/src/apis/WindowsAPI.cs), [LiveCaptionsHandler.cs](file:///d:/realtime%20translator/src/utils/LiveCaptionsHandler.cs), & [Translator.cs](file:///d:/realtime%20translator/src/Translator.cs): Mencegat `LiveCaptionsDesktopWindow` via `EnumWindows` (polling 10ms, tertangkap ~120ms sebelum `IsWindowVisible` menjadi `true`), langsung menerapkan `ExStyle` + `Alpha = 0` + `-32000, -32000`, memindahkan `HideLiveCaptions` ke sebelum `TryDismissContinuePrompt`, dan menghapus `FixLiveCaptions` yang sebelumnya menggeser jendela ke layar saat startup.
  - [MainWindow.xaml.cs](file:///d:/realtime%20translator/src/windows/MainWindow.xaml.cs): Menghapus `RestoreLiveCaptions` dari `CheckForFirstUse()` agar pada instalasi baru / folder tanpa `setting.json`, Windows LiveCaptions tetap tersembunyi *by default*.
  - **Perbaikan Kritis `PublishSingleFile` Path** ([AppError.cs](file:///d:/realtime%20translator/src/utils/AppError.cs), [Setting.cs](file:///d:/realtime%20translator/src/models/Setting.cs), [TwoWaySetting.cs](file:///d:/realtime%20translator/src/models/TwoWaySetting.cs), [HistoryLogger.cs](file:///d:/realtime%20translator/src/utils/HistoryLogger.cs), [SettingPage.xaml.cs](file:///d:/realtime%20translator/src/pages/SettingPage.xaml.cs)): Mengganti `AppContext.BaseDirectory` (yang pada single-file self-extract mengarah ke folder hash acak `%TEMP%\.net\...` tiap build baru) dengan `AppError.GetAppDirectory()` berbasis `Environment.ProcessPath` agar `setting.json`, `translation_history.db`, `error.log`, dan folder portable `whisper/` selalu persisten tepat di sebelah `.exe`.
