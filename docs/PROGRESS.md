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
