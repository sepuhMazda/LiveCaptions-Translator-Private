# ARCHITECTURE.md — Dokumentasi Arsitektur & Desain Teknis

Dokumen ini menjelaskan arsitektur saat ini pada **LiveCaptions Translator** serta rancangan arsitektur target agar seluruh pengembang dan AI Agent bekerja dengan pemahaman sistem yang identik.

---

## 1. Gambaran Sistem Saat Ini (Baseline)

### Tech Stack
- **Runtime & UI**: `.NET 8.0-windows`, WPF (`UseWPF=true`), `WPF-UI` v4.0.1 (Fluent Design, Mica backdrop).
- **Sumber Speech-to-Text**: Proses bawaan Windows 11 `LiveCaptions.exe` yang dibaca melalui `Interop.UIAutomationClient` (`AutomationId = "CaptionsTextBlock"`).
- **Database & Ekspor**: `Microsoft.Data.Sqlite` v9.0.1 (`translation_history.db`) dan `CsvHelper` v33.0.1.
- **Distribusi CI/CD**: Single-file executable (`PublishSingleFile=true`) untuk `win-x64` dan `win-arm64` (lihat `.github/workflows/dotnet-build.yml`).

### Tiga Background Loop Eksisting (`src/App.xaml.cs` & `src/Translator.cs`)
1. **`SyncLoop()`**: Berjalan di background thread, membaca teks `CaptionsTextBlock` setiap ~25 ms, menormalkan tanda baca/akronim (`RegexPatterns`, `TextUtil`), memecah kalimat berdasarkan `TextUtil.PUNC_EOS`, dan mendorong teks yang siap diterjemahkan ke `pendingTextQueue`.
2. **`TranslateLoop()`**: Mengambil snapshot teks dari `pendingTextQueue`, menangani mode `LogOnlyFlag`, atau menjadwalkan tugas paralel ke `TranslationTaskQueue` (yang otomatis membatalkan task lama jika task yang lebih baru selesai lebih dulu, lalu mencatat ke `SQLiteHistoryLogger`).
3. **`DisplayLoop()`**: Membaca hasil terbaru dari `translationTaskQueue.Output` dan memperbarui properti tampilan pada singleton `Caption`.

### Titik Lemah Arsitektur Eksisting yang Diperbaiki
1. **Busy-Loop Saat Hening**: Di `Translator.SyncLoop()`, ketika `fullText` kosong, `continue` langsung melompati `Thread.Sleep(25)`.
2. **Penghapusan Riwayat Saat Buffer Reset**: `SyncLoop` memanggil `ClearContexts()` ketika teks baru belum memiliki tanda baca akhir kalimat, yang menghapus kartu riwayat di layar.
3. **Ukuran Jendela Terkunci**: `MainWindow` mengunci ukuran minimum `750x170` dan `AutoHeightAdjust` memaksa tinggi jendela menciut sehingga tidak bisa dipakai sebagai tampilan feed percakapan ala Microsoft Translator.
4. **Header HTTP Tidak Thread-Safe**: `TranslateAPI` memodifikasi `client.DefaultRequestHeaders.Clear()` pada satu instance `HttpClient` statis bersama.
5. **Batas Font & Single-Overlay**: `StyleConsts.MAX_FONT_SIZE = 40` terlalu kecil untuk layar TV 75"+ 4K, dan belum ada jendela presentasi khusus layar kedua yang bebas elemen kontrol/error.
6. **Path SQLite Statis**: `SQLiteHistoryLogger.CONNECTION_STRING` dikunci permanen ke `translation_history.db` di working directory.

---

## 2. Struktur Direktori & Namespace Target

Seluruh penambahan kode wajib mengikuti peta direktori berikut:

```text
d:\realtime translator\
├── AGENTS.md                           # Aturan otomatis untuk semua AI Agent
├── docs\
│   ├── ARCHITECTURE.md                 # Dokumen arsitektur ini
│   ├── ROADMAP.md                      # Spesifikasi implementasi M1–M5
│   ├── VERIFICATION_GATES.md           # Prosedur uji & kriteria kelulusan tiap tahap
│   └── PROGRESS.md                     # Pelacak status live & catatan handover agen
└── src\
    ├── App.xaml / App.xaml.cs
    ├── Translator.cs                   # Engine loop (Sync, Translate, Display) + Stay-Active state
    ├── apis\
    │   ├── LLMRequestDataFactory.cs
    │   ├── ModelsApiService.cs
    │   ├── TranslateAPI.cs             # Thread-safe HttpRequestMessage per panggilan
    │   └── WindowsAPI.cs               # Win32 Window + Multi-Monitor & Per-Monitor DPI P/Invoke
    ├── controls\
    │   ├── SnackbarHost.cs
    │   └── StrokeDecorator.cs
    ├── models\
    │   ├── Caption.cs                  # Menyimpan SessionFeed, ActiveUtterance, CurrentStatus
    │   ├── ConversationEntry.cs        # [BARU - M2] Model item percakapan di layar
    │   ├── RequestData.cs
    │   ├── Setting.cs                  # Menyimpan UILanguage, IsPowerUserMode, ViewMode, DatabaseDirectory, TvWindow
    │   ├── TranslateAPIConfig.cs       # Pemetaan bahasa (termasuk id-ID di 6 class)
    │   ├── TranslationHistoryEntry.cs
    │   ├── TranslationTaskQueue.cs
    │   └── WindowState.cs              # MainWindowState, OverlayWindowState, TvWindowState [BARU - M1]
    ├── resources\
    │   └── localization\               # [BARU - M1] ResourceDictionary Pack URI
    │       ├── Strings.en-US.xaml
    │       ├── Strings.id-ID.xaml
    │       ├── Strings.zh-CN.xaml
    │       └── Strings.zh-TW.xaml
    ├── utils\
    │   ├── HistoryLogger.cs            # Dynamic SQLite path + ClearPool + Export CSV/TXT/SRT
    │   ├── LiveCaptionsHandler.cs
    │   ├── LocalizationManager.cs      # [BARU - M1] Runtime dictionary switcher
    │   ├── MonitorManager.cs           # [BARU - M3] Enumerasi layar & konversi koordinat DPI 4K
    │   ├── RegexPatterns.cs
    │   ├── StyleEnums.cs               # Enum mode tampilan, status, tema TV, konstanta font 140pt
    │   ├── TextUtil.cs
    │   ├── UpdateUtil.cs
    │   └── WindowHandler.cs
    ├── views\
    │   └── modes\                      # [BARU - M2] Modular UserControl XAML per mode percakapan
    │       ├── ConversationFeedView.xaml (+ .cs)
    │       ├── SplitConversationView.xaml (+ .cs)
    │       └── CompactBarView.xaml (+ .cs)
    ├── pages\
    │   ├── CaptionPage.xaml (+ .cs)    # Host mode switcher + status bar Stay-Active
    │   ├── SettingPage.xaml (+ .cs)    # Dual-Persona UI (Simple Mode vs Power User Mode)
    │   ├── HistoryPage.xaml (+ .cs)    # Riwayat + Ekspor CSV / TXT / SRT
    │   └── InfoPage.xaml (+ .cs)
    └── windows\
        ├── MainWindow.xaml (+ .cs)     # Jendela utama operator (bebas resize di Feed/Split)
        ├── OverlayWindow.xaml (+ .cs)  # Subtitle overlay transparan (dipertahankan penuh)
        ├── PresentationWindow.xaml (+.cs) # [BARU - M3] Layar khusus TV 75"+ Clean View
        ├── SettingWindow.xaml (+ .cs)  # Konfigurasi detail per provider API
        └── WelcomeWindow.xaml (+ .cs)
```

> **Prinsip Ponytail — Pertahankan Pola Codebase Eksisting (Tanpa Boilerplate ViewModel)**:
> Codebase asli mengikat XAML langsung ke objek `INotifyPropertyChanged` (`Translator.Caption`, `Translator.Setting`, dan `WindowState`) dengan event handler UI tipis di `.xaml.cs`. Sesuai aturan **Ponytail**, jangan menambahkan lapisan wrapper `ViewModelBase` / `RelayCommand` / `SettingViewModel` atau paket NuGet baru. Modularitas front-end dicapai melalui pemisahan komponen XAML (`src/views/modes/` dan `PresentationWindow`) yang langsung berikatan ke `Translator.Caption` dan `Translator.Setting`.
> Untuk namespace kode baru, gunakan huruf kecil konsisten mengikuti mayoritas proyek: `LiveCaptionsTranslator.views.modes`, `LiveCaptionsTranslator.utils`, `LiveCaptionsTranslator.models`.

---

## 3. Alur Data "Stay-Active" & Isolasi Error (M2 & M3)

```mermaid
flowchart TD
    LC["Windows LiveCaptions.exe"] -->|"UI Automation (25ms)"| SL["Translator.SyncLoop"]
    SL -->|"Update Interim Source & Status"| CAP["Caption State (Singleton)"]
    SL -->|"Kalimat siap terjemah"| PQ["pendingTextQueue"]
    PQ --> TL["Translator.TranslateLoop"]
    TL --> TQ["TranslationTaskQueue"]
    TQ --> API["TranslateAPI (HttpRequestMessage)"]
    API -->|"Sukses"| FEED["Caption.SessionFeed (Dispatcher UI Thread)"]
    API -->|"Sukses"| DB["SQLiteHistoryLogger (Dynamic Path)"]
    API -->|"Gagal / Timeout"| ERR["Caption.OperatorAlertMessage"]
    FEED --> MW["MainWindow (Feed / Split / Compact)"]
    FEED --> TV["PresentationWindow (TV 75+ Clean View)"]
    ERR -->|"Hanya tampil di layar Operator"| MW
```

### Prinsip Mesin Stay-Active
1. **Pemisahan `Contexts` vs `SessionFeed`**:
   - `Caption.Contexts` (maks 10 entri) hanya berfungsi sebagai memori konteks terjemahan LLM/API.
   - `Caption.SessionFeed` (`ObservableCollection<ConversationEntry>`, maks 200 entri bergulir di RAM) adalah sumber tampilan layar utama dan layar TV.
2. **Perilaku Saat Hening (Tidak Ada Pembicara)**:
   - Ketika teks dari `LiveCaptions` tidak berubah melebihi `MaxIdleInterval`, status berubah dari `Listening` menjadi `Standby`.
   - Entri terakhir pada `SessionFeed` maupun teks terjemahan aktif **tetap tampil statis di layar** (tidak pernah di-set ke `string.Empty`).
   - Jika `LiveCaptions.exe` tertutup/restart atau mereset buffer internalnya, `SessionFeed` tetap utuh; kalimat baru cukup ditambahkan sebagai entri baru di bawahnya.
3. **Siklus Hidup Entri Percakapan (`ConversationEntry`)**:
   - Saat kalimat sedang diucapkan dan diterjemahkan sebagian (*partial/interim*), item paling bawah bertanda `IsInterim = true` dan `IsActive = true` diperbarui di tempat (*in-place update* berdasarkan kesamaan teks `IsOverwrite` atau status kalimat belum mencapai `PUNC_EOS`).
   - Saat kalimat selesai (`PUNC_EOS` tercapai atau pembicara mulai kalimat baru), entri sebelumnya dikunci (`IsInterim = false`, `IsActive = false` ketika kalimat baru muncul) sehingga warnanya di layar TV otomatis meredup menjadi warna riwayat, dan kalimat baru mendapatkan warna sorotan aktif (`IsActive = true`).

---

## 4. Arsitektur Dedicated TV Mode 75"+ (`PresentationWindow`)

### Penempatan Multi-Monitor & Konversi DPI
Karena TV 75"+ (3840×2160) biasanya memakai skala DPI Windows 150%–300% sedangkan laptop operator bisa memakai 100%–125%:
1. `MonitorManager` memanggil `EnumDisplayMonitors` + `GetMonitorInfoW` untuk mendapatkan `rcMonitor` (piksel fisik) dan `GetDpiForMonitor` (`MDT_EFFECTIVE_DPI`) untuk mendapatkan `dpiX`, `dpiY`.
2. Saat menampilkan `PresentationWindow` ke monitor target:
   - Set `WindowStartupLocation = WindowStartupLocation.Manual` dan `WindowState = WindowState.Normal`.
   - Hitung posisi awal dalam DIP menggunakan DPI layar utama/konteks saat ini atau pindahkan langsung menggunakan Win32 `MoveWindow(hWnd, rcMonitor.Left, rcMonitor.Top, widthPx, heightPx, true)` pada event `SourceInitialized`, lalu set `WindowState = WindowState.Maximized`. Cara Win32 `MoveWindow` menggunakan `NativeWindowHandle` menjamin 100% akurasi lintas-DPI di Windows 11!

### Hierarki Visual 3-Warna untuk Audiens Jarak Jauh
- **Warna 1 — Terjemahan Kalimat Aktif (`IsActive == true`)**: Kontras tertinggi (mis. Putih `#FFFFFF` atau Kuning `#FFE600`), ukuran font penuh (`FontSize`, mis. `64pt`–`120pt`), dengan garis aksen vertikal di kiri.
- **Warna 2 — Terjemahan Riwayat Sebelumnya (`IsActive == false`)**: Kontras menengah-redup (mis. `#6B7280` / `#64748B`), ukuran font ~80% dari kalimat aktif agar audiens yang terlambat membaca tetap bisa menyusul tanpa terdistraksi dari kalimat utama.
- **Warna 3 — Teks Bahasa Sumber (Opsional via `ShowSourceText`)**: Warna aksen berbeda (mis. Biru Cerah `#38BDF8` atau Amber `#FBBF24`), ukuran font ~60% dari terjemahan aktif.

---

## 5. Arsitektur Dual-Persona Settings

- **Penyimpanan Tunggal (`setting.json`)**: Tidak ada pemisahan dua file konfigurasi yang membingungkan. Properti `IsPowerUserMode` (`bool`) hanya mengatur visibilitas panel konfigurasi tingkat lanjut di `SettingPage`.
- **Alur Kerja Admin/Power User → Operator**:
  1. Power User menyalakan switch `IsPowerUserMode = true`.
  2. Power User memilih engine (mis. `OpenAI` / `Ollama`), mengisi API Key & Prompt, serta mengatur `DatabaseDirectory` ke folder khusus.
  3. Power User mematikan kembali `IsPowerUserMode = false`.
  4. Seluruh konfigurasi engine dan path database **tetap aktif dan tersimpan**, namun panel teknis tersembunyi sehingga operator harian hanya melihat pengaturan bahasa, mode percakapan, dan layar TV.

---

## 6. Arsitektur Dual-Engine Input & Penerjemahan 2-Arah (`M6–M9`, `v0.9.0`)

Untuk mempertahankan zero-disruption pada mode 1-arah (`v0.5.1`) sekaligus mendukung percakapan 2 pembicara (`Bahasa A ⇄ Bahasa B`):

1. **Dual-Engine Input**:
   - **Mode 1-Arah (Default)**: Tetap memakai `Windows LiveCaptions.exe` via UI Automation (`Translator.SyncLoop`). Tidak ada objek audio WASAPI yang dibuat saat Mode 2-Arah tidak aktif.
   - **Mode 2-Arah (`TwoWay.Enabled == true`)**: Memakai pipa audio `WASAPI` (`NAudio.Wasapi`, satu-satunya tambahan NuGet resmi) untuk **1 Mic (Tatap Muka Auto-Detect)** maupun **System Loopback + Mic (Rapat Online)** → `VadUtteranceSegmenter` (16kHz mono WAV + *pre-roll* + deteksi jeda) → Engine STT/Audio-LLM.
2. **Engine 2-Arah (Zero Hardcoded Config, Konfigurasi Khusus Power User)**:
   - **Local Whisper (Gratis / On-Demand)**: Mengunduh `whisper-server.exe` + model GGML ke folder terkonfigurasi (`%LocalAppData%\LiveCaptionsTranslator\whisper\` secara default) hanya bila Power User/admin menekan tombol Unduh, dijalankan lokal pada `127.0.0.1` agar model tetap *warm* di RAM.
   - **BYOK Cloud (Gemini Multimodal Audio & OpenAI-Compatible STT)**: Seluruh URL endpoint, API Key, nama model (bebas diedit + *fetch models*), dan prompt disimpan di `setting.json` (`TwoWaySetting`).
3. **Target Bahasa Dinamis & Konteks Dialog**:
   - `TranslateAPI.TranslateWithTargetAsync(...)` memakai `AsyncLocal` override per-request sehingga semua 11 provider eksisting aman menerima target bahasa dinamis (`LanguageA` atau `LanguageB`), bahasa sumber eksplisit, dan ringkasan konteks dialog 2-arah tanpa memutasi `Setting.TargetLanguage`.
4. **Migrasi SQLite Aman**:
   - `SQLiteHistoryLogger` memeriksa kolom via `PRAGMA table_info(TranslationHistory)` dan menambahkan `SourceLanguage` serta `SpeakerSide` secara otomatis pada database lama tanpa menghapus riwayat.
