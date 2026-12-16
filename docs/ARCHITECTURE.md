# ARCHITECTURE.md — Arsitektur Sistem & Desain Teknis (`v0.9.0`)

Dokumen ini memetakan arsitektur produksi **LiveCaptions Translator `v0.9.0`** secara menyeluruh berdasarkan implementasi kode aktual di `src/` dan `tests/`. Seluruh pengembang dan AI Agent wajib menjadikan dokumen ini sebagai acuan desain agar perubahan tetap selaras dengan prinsip **Ponytail (*Smallest Complete Change*)** dan 9 aturan teknis mutlak di `AGENTS.md`.

---

## 1. Ringkasan Eksekutif & Filosofi Arsitektur

**LiveCaptions Translator** adalah aplikasi penerjemah ucapan *real-time* kelas produksi berbasis **.NET 8 + WPF (`WPF-UI` v4)** untuk kebutuhan operator harian, rapat lintas bahasa (tatap muka maupun online), serta layar presentasi audiens **TV 75"+ 4K**.

### Karakteristik Inti Arsitektur
1. **Lean Direct-Binding WPF (Tanpa Boilerplate MVVM Wrapper)**:
   - View XAML berikatan langsung (*direct data-binding*) ke model `INotifyPropertyChanged` (`Translator.Caption`, `Translator.Setting`, `TwoWaySetting`, `MainWindowState`, `OverlayWindowState`, `TvWindowState`, dan `ConversationEntry`).
   - File `.xaml.cs` berfungsi sebagai *thin UI controller*, sedangkan static class `Translator` bertindak sebagai **Central State Machine & Pipeline Orchestrator** (*Single Source of Truth* lintas halaman dan jendela).
2. **Hybrid Dual-Acquisition Pipeline**:
   - **Jalur A — Native OS UIA (`1-Way Native`)**: Membaca transkripsi `LiveCaptions.exe` bawaan Windows 11 melalui UI Automation tanpa beban model STT tambahan.
   - **Jalur B — In-App WASAPI + VAD + STT/Audio-LLM (`2-Way` & `1-Way Whisper Fallback`)**: Mengambil audio langsung dari mikrofon dan/atau *system loopback* (`NAudio.Wasapi`), memotong ucapan berbasis energi suara (`VadUtteranceSegmenter`), lalu memprosesnya melalui **Local Whisper** (*warm HTTP loopback daemon*) atau **BYOK Cloud** (Gemini Multimodal Audio / OpenAI-Compatible STT).
3. **Stay-Active & Audience-Safe Clean View**:
   - Riwayat percakapan aktif (`Caption.SessionFeed`) terpisah dari buffer transkripsi maupun memori konteks LLM sehingga **tidak pernah hilang saat hening atau saat `LiveCaptions.exe` me-reset buffer**.
   - Seluruh pesan teknis (`[ERROR]`, `[WARNING]`, `[xxx ms]`) disaring di lapisan model agar hanya tampil pada indikator operator di `MainWindow` dan **tidak pernah bocor ke layar audiens `PresentationWindow`**.
4. **Portable Single-File First (`PublishSingleFile=true`)**:
   - Seluruh kamus lokalisasi 4 bahasa dikompilasi ke dalam assembly dan dimuat via **Pack URI**.
   - Seluruh file runtime (`setting.json`, `translation_history.db`, `error.log`, serta deteksi folder `whisper/` portabel) diresolusi melalui `AppError.GetAppDirectory()` berbasis `Environment.ProcessPath` (bukan `AppContext.BaseDirectory` yang pada `.NET 8` *single-file self-extract* mengarah ke folder sementara `%TEMP%\.net\<hash>\`).

### Stack Teknologi & Dependensi
| Lapisan | Teknologi / Paket | Peran Arsitektural |
| :--- | :--- | :--- |
| **Runtime & Desktop UI** | `.NET 8.0-windows`, `WPF`, `WPF-UI 4.0.1` | Jendela Fluent/Mica, tema Light/Dark/System, kontrol modern, Pack URI resources |
| **OS Caption Bridge** | `Interop.UIAutomationClient 10.19041.0` + Win32 P/Invoke | Membaca `CaptionsTextBlock` & mengisolasi jendela `LiveCaptions.exe` |
| **Audio Capture & Meter** | `NAudio.Wasapi 2.2.1` | `WasapiCapture` (Mic), `WasapiLoopbackCapture` (Speaker), & `PassiveMicMeter` |
| **Local STT Daemon** | `whisper.cpp` (`whisper-server.exe`, *on-demand*) | Server HTTP lokal `127.0.0.1:<port>` agar model GGML tetap *warm* di RAM |
| **Persistensi & Ekspor** | `Microsoft.Data.Sqlite 9.0.1`, `CsvHelper 33.0.1`, `System.Text.Json 8.0.5` | Riwayat SQLite, ekspor `.csv`/`.txt`/`.srt`, serialisasi atomik `setting.json` |
| **Keamanan Lokal** | Windows DPAPI (`crypt32.dll`) & `SHA-256` | Enkripsi API Key per-user (`dpapi:`) di disk & PIN Lock Power User |
| **Verifikasi Otomatis** | `xUnit 2.8.2` (`tests/LiveCaptionsTranslator.Tests`) | 41 unit/integration test menjaga invarians konfigurasi, audio, STT, SQLite, & XAML |

---

## 2. Topologi Sistem End-to-End

```mermaid
flowchart TD
    subgraph INPUT["1. Lapisan Akuisisi Audio & Teks"]
        LC["Windows 11 LiveCaptions.exe<br/>(Off-Screen -32000,-32000 + Alpha 0)"]
        WASAPI["WASAPI Capture<br/>(Mic / Loopback + Mic)"]
        PMM["PassiveMicMeter<br/>(Read-Only MasterPeakValue)"]
    end

    subgraph ENGINE["2. Orkestrator & Pemrosesan (Translator)"]
        SL["SyncLoop (25ms UIA Poll)<br/>+ EnsureHiddenIfRequested"]
        VAD["VadUtteranceSegmenter<br/>(16kHz Mono WAV + Soft-Split)"]
        CH["BoundedChannel (Cap=8, DropOldest)"]
        TL["TranslateLoop + TranslationTaskQueue<br/>(Stale Task Cancellation)"]
        TW["ProcessTwoWayUtteranceAsync"]
    end

    subgraph AI["3. Lapisan STT, Routing & Terjemahan"]
        WHISPER["LocalWhisperManager<br/>(whisper-server.exe 127.0.0.1)"]
        CLOUDSTT["TwoWayCloudClient<br/>(OpenAI-Compat STT / Gemini Audio)"]
        ROUTER["LanguagePairRouter<br/>+ Anti-Hallucination & 1x Re-Decode"]
        TAPI["TranslateAPI (11 Providers)<br/>+ AsyncLocal Request Override"]
    end

    subgraph STATE["4. Single Source of Truth & Persistensi"]
        CAP["Caption Singleton<br/>(SessionFeed, Contexts, Dialogue, Status)"]
        SET["Setting Singleton<br/>(setting.json Atomik + DPAPI Secrets)"]
        DB["SQLiteHistoryLogger<br/>(translation_history.db)"]
        LOG["AppError Logger<br/>(error.log 2MB Rotation + Breadcrumbs)"]
    end

    subgraph UI["5. Lapisan Presentasi Multi-Jendela (WPF Dispatcher)"]
        MW["MainWindow Operator<br/>(CaptionPage / SettingPage / HistoryPage)"]
        TV["PresentationWindow TV 75+ 4K<br/>(Clean View: Unified / Split 50:50)"]
        OV["OverlayWindow<br/>(Floating Click-Through Subtitle)"]
    end

    LC -->|"UIA CaptionsTextBlock"| SL
    SL -->|"pendingTextQueue"| TL
    TL --> TAPI

    WASAPI -->|"PCM / Float Raw"| VAD
    VAD -->|"UtteranceChunk (WAV)"| CH
    CH --> TW
    TW --> WHISPER
    TW --> CLOUDSTT
    WHISPER --> ROUTER
    CLOUDSTT --> ROUTER
    ROUTER --> TAPI

    TAPI -->|"Sukses"| CAP
    TAPI -->|"Sukses"| DB
    TAPI -->|"Gagal / Timeout"| LOG
    TAPI -->|"OperatorAlertMessage"| CAP

    PMM -->|"80ms UI Timer"| MW
    SET <-->|"Direct TwoWay Binding"| MW
    SET -->|"Theme / Font / Monitor"| TV
    SET -->|"Style & Opacity"| OV
    CAP -->|"SessionFeed + AlertBadge"| MW
    CAP -->|"SessionFeed (Bebas Error Teknis)"| TV
    CAP -->|"Overlay Captions"| OV
    DB <-->|"Query & Export CSV/TXT/SRT"| MW
```

---

## 3. Peta Direktori & Tanggung Jawab Modul

```text
d:\realtime translator\
├── AGENTS.md                                   # Kontrak produk, aturan Ponytail, & 9 invarians teknis
├── LiveCaptionsTranslator.csproj               # Konfigurasi build .NET 8 WPF & PublishSingleFile
├── LiveCaptionsTranslator.sln                  # Solution utama (App + xUnit Test Project)
├── .github\workflows\dotnet-build.yml          # Pipeline CI format, test, & matriks rilis win-x64/arm64
├── docs\
│   ├── ARCHITECTURE.md                         # Dokumen arsitektur aktual v0.9.0 (file ini)
│   ├── PROGRESS.md                             # Log status milestone M1–M9 & riwayat handover
│   ├── ROADMAP.md                              # Spesifikasi historis tahapan milestone
│   └── VERIFICATION_GATES.md                   # Standar verifikasi CI & kriteria kelulusan fitur
├── src\
│   ├── App.xaml / App.xaml.cs                  # Single-instance Mutex, bootstrap tema/bahasa, global crash handler
│   ├── AssemblyInfo.cs                         # Resource info WPF + InternalsVisibleTo(Tests)
│   ├── Translator.cs                           # Orkestrator pusat: state mode, loop 1-Way, consumer 2-Way, auto-reconnect
│   ├── apis\
│   │   ├── LanguagePairRouter.cs               # Deteksi arah pembicara, skor skrip Unicode, & filter halusinasi
│   │   ├── LLMRequestDataFactory.cs            # Pembuat payload request LLM berbasis Chat Completions
│   │   ├── LocalWhisperManager.cs              # Unduh on-demand, ekstraksi aman, & lifecycle HTTP whisper-server.exe
│   │   ├── ModelsApiService.cs                 # Penarik daftar model dinamis untuk server lokal (LMStudio/Ollama)
│   │   ├── TranslateAPI.cs                     # 11 klien API terjemahan (per-request HttpRequestMessage + AsyncLocal)
│   │   ├── TwoWayCloudClient.cs                # Klien BYOK Gemini Multimodal Audio & OpenAI-Compatible STT
│   │   └── WindowsAPI.cs                       # Deklarasi P/Invoke Win32 (EnumWindows, Layered, Monitor, Per-Monitor DPI)
│   ├── audio\
│   │   ├── AudioDeviceManager.cs               # Enumerasi endpoint WASAPI + PassiveMicMeter (read-only peak & mute)
│   │   ├── TwoWayAudioPipeline.cs              # Orkestrasi stream Mic & Loopback + BoundedChannel + deteksi putus
│   │   └── VadUtteranceSegmenter.cs            # Resampler 16kHz mono, ring buffer pre-roll, RMS VAD, & soft-split
│   ├── controls\
│   │   ├── SnackbarHost.cs                     # Notifikasi toast non-blocking thread-safe (Dispatcher-aware)
│   │   └── StrokeDecorator.cs                  # Renderer outline teks kustom untuk keterbacaan OverlayWindow
│   ├── models\
│   │   ├── Caption.cs                          # Singleton state tampilan: SessionFeed, Contexts, _recentDialogue, Status
│   │   ├── ConversationEntry.cs                # Model per-kartu percakapan (SpeakerSide, DirectionBadge, IsActive/Interim)
│   │   ├── RequestData.cs                      # DTO serialisasi request API terjemahan
│   │   ├── Setting.cs                          # Konfigurasi utama, PIN SHA-256, pemulihan JSON rusak, & simpan atomik
│   │   ├── TranslateAPIConfig.cs               # Konfigurasi & pemetaan bahasa per provider (termasuk id-ID di 6 kamus)
│   │   ├── TranslationHistoryEntry.cs          # Entitas baris riwayat SQLite & ekspor CSV/TXT/SRT
│   │   ├── TranslationTaskQueue.cs             # Antrean terjemahan 1-Arah dengan pembatalan otomatis request usang
│   │   ├── TwoWaySetting.cs                    # Konfigurasi 2-Arah bebas hardcode (bahasa, VAD, Whisper, BYOK, prompt)
│   │   └── WindowState.cs                      # State visual MainWindowState, OverlayWindowState, & TvWindowState
│   ├── pages\
│   │   ├── CaptionPage.xaml (+ .cs)            # Halaman utama: status, 4-bar mic meter, pill 3-bagian, & host view mode
│   │   ├── SettingPage.xaml (+ .cs)            # Halaman pengaturan terpadu (Simple Mode vs PowerUserSection)
│   │   ├── HistoryPage.xaml (+ .cs)            # Tabel riwayat berhalaman, pencarian, & ekspor CSV/TXT/SRT
│   │   └── InfoPage.xaml (+ .cs)               # Informasi versi & atribusi proyek
│   ├── resources\localization\
│   │   └── Strings.{en-US,id-ID,zh-CN,zh-TW}.xaml # 4 kamus bahasa UI identik (Pack URI + DynamicResource)
│   ├── utils\
│   │   ├── AppError.cs                         # Resolusi direktori .exe, format pesan ramah, rotasi log 2MB, & throttling
│   │   ├── HistoryLogger.cs                    # Akses SQLite terproteksi SemaphoreSlim, migrasi kolom, & pindah folder
│   │   ├── LiveCaptionsHandler.cs              # Kontrol proses, Registry bahasa, UIA reader, & off-screen alpha guard
│   │   ├── LocalizationManager.cs              # Pengganti ResourceDictionary bahasa UI secara live tanpa restart
│   │   ├── MonitorManager.cs                   # Enumerasi monitor fisik, kalkulasi DIP 4K, & penempatan fullscreen TV
│   │   ├── RegexPatterns.cs                    # Source-generated regex pembersih akronim, spasi CJK, & tag thinking LLM
│   │   ├── SecretProtector.cs                  # Enkripsi Windows DPAPI + JsonConverter ProtectedSecretConverter
│   │   ├── StyleEnums.cs                       # Seluruh enum mode, arah, topologi audio, tema, status, & batas font
│   │   ├── TextUtil.cs                         # Pemotong kalimat, deteksi karakter CJK, & kemiripan teks (Levenshtein/LCS)
│   │   ├── ThemeManager.cs                     # Pengelola tema Fluent/Mica & palet kontras Speaker A / Speaker B
│   │   ├── UpdateUtil.cs                       # Pemeriksa rilis terbaru via GitHub API
│   │   └── WindowHandler.cs                    # Simpan & pulihkan koordinat batas jendela
│   ├── views\modes\
│   │   ├── ConversationFeedView.xaml (+ .cs)   # Tampilan daftar kartu vertikal & Chat Bubbles kiri-kanan + auto-scroll
│   │   ├── SplitConversationView.xaml (+ .cs)  # Tampilan panel belah atas/bawah (teks sumber vs hasil terjemahan)
│   │   ├── CompactBarView.xaml (+ .cs)         # Mode bilah ringkas klasik hemat ruang layar
│   │   └── TwoWayDualColumnView.xaml (+ .cs)   # Tampilan 2 kolom berdampingan (Pembicara A | Pembicara B) berbasis delta
│   └── windows\
│       ├── MainWindow.xaml (+ .cs)             # Shell utama operator, TitleBar global, & dialog auto-setup Whisper
│       ├── PresentationWindow.xaml (+ .cs)     # Jendela khusus TV 75"+ (3 tema kontras tinggi, auto-fit font 32–140pt)
│       ├── OverlayWindow.xaml (+ .cs)          # Jendela takarir melayang transparan & click-through
│       ├── SettingWindow.xaml (+ .cs)          # Jendela konfigurasi mendalam per provider API 1-Arah
│       └── WelcomeWindow.xaml (+ .cs)          # Panduan singkat penggunaan awal
└── tests\LiveCaptionsTranslator.Tests\         # Suite 41 pengujian otomatis xUnit (7 kelas uji)
```

---

## 4. Mesin State Mode & Sinkronisasi Bahasa (*Single Source of Truth*)

Seluruh pengaturan arah dan pasangan bahasa disatukan pada **dua slot bahasa kanonik** (`TwoWay.LanguageA` di sisi kiri dan `TwoWay.LanguageB` di sisi kanan) yang dikendalikan melalui pill 3-bagian **`[ A ▾ | → / ← / ⇄ | B ▾ ]`** di `CaptionPage` maupun *Segmented Switch* di `SettingPage`.

```mermaid
stateDiagram-v2
    [*] --> OneWayForward : Startup Default (A -> B)
    OneWayForward --> OneWayReversed : Klik Panah (-> ke <-)
    OneWayReversed --> TwoWay : Klik Panah (<- ke <->)
    TwoWay --> OneWayForward : Klik Panah (<-> ke ->)

    state OneWayForward {
        [*] --> CheckPackA
        CheckPackA --> NativeLC_A : Speech Pack A Terpasang
        CheckPackA --> WhisperFallback_A : Speech Pack A Tidak Ada (Snackbar Warn)
    }

    state OneWayReversed {
        [*] --> CheckPackB
        CheckPackB --> NativeLC_B : Speech Pack B Terpasang
        CheckPackB --> WhisperFallback_B : Speech Pack B Tidak Ada (Snackbar Warn)
    }

    state TwoWay {
        [*] --> WasapiDualSpeaker : LiveCaptions.exe Dimatikan, WASAPI + STT/Gemini Aktif
    }
```

### Aturan Transisi Atomik (`Translator.ApplyTranslationMode` & `SetLanguageSlot`)
1. **Satu Pintu Mutasi**: Semua perubahan mode maupun bahasa wajib melewati `Translator.ApplyTranslationMode(...)` atau `Translator.SetLanguageSlot(...)` di bawah penjaga atomik `Interlocked.Increment(ref liveCaptionsTransitioning)` agar `SyncLoop` dan `TranslateLoop` tidak salah mendeteksi penghentian `LiveCaptions.exe` sebagai crash.
2. **Pemilihan Engine Otomatis Berdasarkan Ketersediaan Speech Pack Windows**:
   - **`1-Way Native` (`IsAudioPipelineActive == false`)**: Aktif jika bahasa pembicara (`A` pada `→`, `B` pada `←`) ditemukan di Registry paket suara Windows (`MatchInstalledCaptionLanguage != null`). Pipa WASAPI & `whisper-server.exe` dihentikan; `LiveCaptions.exe` dijalankan di latar belakang.
   - **`1-Way Whisper Fallback` (`IsOneWaySttFallbackActive == true`)**: Aktif otomatis jika bahasa pembicara belum memiliki *Windows Speech Pack* (contoh: `EN ← ID` pada PC yang hanya memasang `en-US` & `zh-CN`). `LiveCaptions.exe` dihentikan, aplikasi menampilkan Snackbar peringatan agar operator *aware*, lalu menjalankan pipa WASAPI + Whisper dengan parameter `forcedLang` terkunci ke bahasa pembicara. Saat pengguna mengeklik panah lagi menuju `⇄` (`2-Way`), pipa WASAPI dan `whisper-server.exe` yang sudah *warm* langsung dipakai tanpa jeda restart (`0 ms`).
   - **`2-Way Conversation` (`IsTwoWayActive == true`)**: `LiveCaptions.exe` dimatikan sepenuhnya agar tidak berebut mikrofon atau memicu popup error OS; pipa WASAPI menangkap kedua pembicara secara *real-time*.
3. **Auto-Swap Anti-Duplikat**: Memilih bahasa di slot kiri yang sama dengan slot kanan otomatis menukar posisi keduanya (`ResolveSlotUpdate`), sehingga tidak pernah terbentuk pasangan kembar `X → X` atau `X ⇄ X`.
4. **Degradasi Aman Saat Startup (`InitializeLanguageSyncOnStartup`)**: Bila `setting.json` dipindahkan ke PC baru dengan status `TwoWay.Enabled == true` atau `1-Way Fallback` tetapi engine lokal/API Key belum tersedia, aplikasi mencatat `LogWarn` dan otomatis turun aman ke `1-Way Native` sesuai bahasa LiveCaptions OS.

---

## 5. Deep-Dive Subsistem Kunci

### 5.1 Isolasi Windows 11 `LiveCaptions.exe` Bebas Crash & Bebas Kedip (`LiveCaptionsHandler`)
Pada Windows 11 24H2/25H2, `LiveCaptionsDesktopWindow` berbasis WinUI 3 / XAML Islands memiliki dua perilaku kritis di level OS:
- Memanggil `ShowWindow(SW_MINIMIZE)` mengecilkan permukaan XAML Island menjadi `0×0`, yang memicu **crash deterministik `CoreMessaging.dll (0xc000027b)`** begitu teks ucapan diperbarui.
- Menyetel `SetLayeredWindowAttributes(LWA_ALPHA, 0)` saja di dalam area layar akan **ditimpa kembali ke `Alpha = 234`** oleh WinUI beberapa ratus milidetik setelah startup sehingga jendela hitam muncul kembali.

**Solusi Arsitektural 3-Lapis**:
1. **Early HWND Intercept (`EnumWindows` 10 ms)**: Saat `LaunchLiveCaptions()` memanggil `Process.Start("LiveCaptions")`, loop Win32 `EnumWindows` mencegat handle `LiveCaptionsDesktopWindow` dalam ~120 ms — **sebelum `IsWindowVisible` berubah menjadi `true`** (sebelum frame pertama digambar di layar).
2. **Full-Size Off-Screen + Zero-Alpha Click-Through**: Jendela dipindahkan ke koordinat `(-32000, -32000)` dengan **`SWP_NOSIZE` (ukuran penuh tetap dipertahankan, tanpa `SW_MINIMIZE`)** ditambah flag `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` dan `Alpha = 0`. Permukaan XAML Island tetap berukuran normal sehingga bebas crash, tidak muncul di Alt-Tab/Taskbar, dan 100% tak terlihat.
3. **Self-Healing Visibility & Crash Circuit Breaker**:
   - `EnsureHiddenIfRequested()` dipanggil dari `SyncLoop` setiap `80 ms` selama 4 detik masa transisi awal (lalu setiap `400 ms`) untuk langsung mengembalikan jendela ke luar layar bila Windows mencoba mereset posisi/opasitasnya, selama pengguna tidak menekan tombol *Show*.
   - `LiveCaptionsRestartGuard` menerapkan *progressive backoff* (`2s → 5s → 10s`) dalam jendela geser 3 menit dan memutus sirkuit (*circuit breaker*) setelah 2 kegagalan berturut-turut agar aplikasi tidak terjebak dalam *infinite restart loop*.

---

### 5.2 Pipa Audio WASAPI, Segmentasi VAD, & Passive Mic Meter (`src/audio/`)
1. **Topologi Input (`TwoWayAudioPipeline`)**:
   - `SingleMicAutoDetect`: Membuka 1 `WasapiCapture` (`ChannelHint = SpeakerSide.None`); arah bahasa ditentukan per ucapan oleh STT + `LanguagePairRouter`.
   - `OnlineLoopbackAndMic`: Membuka `WasapiLoopbackCapture` pada speaker aktif (`ChannelHint = SpeakerSide.SpeakerA`, lawan bicara rapat online) dan `WasapiCapture` pada mikrofon (`ChannelHint = SpeakerSide.SpeakerB`, operator lokal) secara paralel ke dalam satu `Channel<UtteranceChunk>` terbatas (kapasitas 8, `BoundedChannelFullMode.DropOldest`).
   - **Auto-Reconnect Terbatas**: Jika perangkat USB/Bluetooth terputus (`RecordingStopped` dengan `0x88890004`), pipa otomatis mencoba menyambung ulang hingga **3× (`2s → 4s → 6s`)** dan turun rapi ke status `Standby` bila perangkat belum kembali.
2. **Pemotongan Ucapan Cerdas (`VadUtteranceSegmenter`)**:
   - Mengonversi buffer mentah WASAPI (IEEE Float 32-bit / PCM 16/24/32-bit, mono maupun multi-channel) menjadi **16 kHz 16-bit Mono PCM** melalui *stateful linear resampler*.
   - Mengevaluasi energi RMS per frame `20 ms` (`320` sampel) dengan histeresis (`keepThreshold = 0.65 × Sensitivity`) dan menyertakan *ring buffer pre-roll* (default `300 ms`) agar konsonan awal kalimat tidak terpotong.
   - **Soft-Split & Lowest-Energy Tail Carry-Over**: Setelah durasi bicara melewati 55% `MaxUtteranceSeconds`, jeda napas singkat (`>= 180 ms`) sudah cukup untuk mengirim potongan kalimat lebih cepat. Jika pembicara berbicara tanpa henti hingga batas maksimum, segmenter mencari titik energi terendah dalam jendela `400 ms` terakhir dan membawa sisa ekornya (*carry-over*) ke segmen berikutnya agar tidak membelah kata di tengah suku kata.
3. **Indikator Mikrofon Pasif (`PassiveMicMeter`)**:
   - Berjalan independen di semua mode (`1-Way` maupun `2-Way`) dengan membaca `MMDevice.AudioMeterInformation.MasterPeakValue` dan status `AudioEndpointVolume.Mute` secara *read-only* (tanpa membuka stream rekaman, sehingga nol konflik dengan `LiveCaptions.exe`), lalu merender animasi 4-bar equalizer di `CaptionPage`.

---

### 5.3 Engine STT Lokal, BYOK Cloud, & Pertahanan Anti-Halusinasi 4-Lapis
1. **Daemon `whisper-server.exe` Lokal (`LocalWhisperManager`)**:
   - Binary dan model **tidak dibundel** ke dalam `.exe` utama agar distribusi tetap ~9.5 MB. Saat dibutuhkan, aplikasi mengunduh rilis resmi `whisper.cpp` sesuai arsitektur CPU (`x64` / `arm64`) dengan filter ekstraksi ketat anti-*Zip-Slip* (hanya `whisper-server.exe` dan `.dll` runtime esensial) serta model GGML (`ggml-small-q5_1.bin`) menggunakan file `.part` atomik.
   - Dijalankan sebagai proses latar `127.0.0.1:<port>` dengan flag latensi rendah CPU (~5.5× lebih cepat dibanding flag default): `--threads <auto 4..12>`, `--best-of 1`, `--no-fallback`, `--no-timestamps`, `--suppress-nst`.
   - Dilengkapi penangkapan 6 baris terakhir `stderr`, pembatalan instan pemuatan model via `_startupCts` saat `StopServer()` dipanggil (mencegah proses yatim), serta *auto-restart + retry* 1× bila server mati di tengah sesi.
2. **Pertahanan Anti-Halusinasi 4-Lapis (`LocalWhisperManager` + `LanguagePairRouter` + `Translator`)**:
   - **Lapis 1 — Metrik Akustik Segmen**: Membuang hasil transkripsi bila seluruh segmen memiliki `no_speech_prob >= 0.60` atau `avg_logprob < -1.05` (desis ruangan/napas).
   - **Lapis 2 — Filter Artefak Non-Ucapan**: Regex `HallucinationArtifactRegex` menolak token kosong, deretan tanda baca/not balok, `[BLANK_AUDIO]`, `(music)`, `(applause)`, dsb.
   - **Lapis 3 — Validasi Pasangan & Rasio Skrip Unicode**: Memetakan nama bahasa lengkap Whisper (`"english"`, `"indonesian"`, `"tagalog"`, `"italian"`, dll.) ke kode ISO dan memverifikasi kesesuaian skrip karakter (`CountScripts`: CJK, Kana, Hangul, Arab, Sirilik, Latin) terhadap pasangan `{LanguageA, LanguageB}`.
   - **Lapis 4 — 1× Pair-Constrained Re-Decode**: Bila auto-detect Whisper meleset ke bahasa ke-3 (mis. suara Inggris/Indonesia beraksen terdeteksi sebagai Tagalog/Spanyol/Italia), sistem membaca peta `language_probabilities`. Jika total probabilitas `{LanguageA + LanguageB} < 0.08`, segmen dibuang sebagai noise; jika `>= 0.08`, audio otomatis di-*decode* ulang 1× dengan bahasa dikunci ke pemenang antara `LanguageA` atau `LanguageB`.
3. **Penentuan Arah Pembicara (`LanguagePairRouter.Resolve`)**:
   - Prioritas 1: `ChannelHint` fisik (deterministik pada mode `OnlineLoopbackAndMic`).
   - Prioritas 2: Skor gabungan kecocokan `detectedLanguage` (termasuk afinitas rumpun `ms`/`jv`/`su` → `id` dan `cmn`/`yue` → `zh`) + dominasi aksara Unicode pada teks.
   - Prioritas 3: *Conversational Turn-Alternation Tie-Breaker* — untuk jawaban pendek yang netral secara bahasa (mis. menyebut nama diri *"Hanif"*), sistem otomatis memilih lawan bicara dari giliran sebelumnya (`LastSpeakerSide`) agar alur tanya-jawab alami.

---

### 5.4 Mesin Terjemahan Multi-Provider & Konteks (`TranslateAPI` & `TranslationTaskQueue`)
- **Thread-Safe Per-Request HTTP**: Seluruh 11 provider (`Google`, `Google2`, `OpenAI`, `Ollama`, `LMStudio`, `OpenRouter`, `DeepL`, `Youdao`, `Baidu`, `MTranServer`, `LibreTranslate`) mengirim request menggunakan `HttpRequestMessage` tersendiri di atas `HttpClient` bersama tanpa pernah menyentuh `DefaultRequestHeaders`.
- **Injeksi Konteks & Bahasa Tanpa Mutasi Global (`AsyncLocal`)**: `TranslateAPI.TranslateWithTargetAsync(...)` menyimpan `TranslateOverride(TargetLanguage, SourceLanguage, DialogueContext)` di dalam `AsyncLocal<TranslateOverride?>`. Dengan pola ini, mode 2-Arah dan 1-Arah Fallback dapat memakai seluruh 11 provider yang ada secara *thread-safe*, sekaligus menyuntikkan `BidirectionalPrompt` berisi ringkasan percakapan terbaru (`Caption.GetBidirectionalContextSummary`) pada provider LLM tanpa mengubah `Setting.TargetLanguage`.
- **Antrean Anti-Stale (`TranslationTaskQueue`)**: Pada mode `1-Way Native` yang mengirim pembaruan kalimat parsial setiap ~75–100 ms, jika request terjemahan yang lebih baru selesai lebih dulu, seluruh request lama yang masih berjalan langsung di-`Cancel()` dan dibuang agar teks lama tidak pernah menimpa teks baru di layar.

---

### 5.5 Mesin "Stay-Active", Progressive Preview, & Layar Audiens TV 75"+
```mermaid
sequenceDiagram
    participant Audio as WASAPI / LiveCaptions
    participant Orch as Translator
    participant Cap as Caption.SessionFeed (UI Thread)
    participant API as TranslateAPI
    participant TV as PresentationWindow (TV 75"+)

    Audio->>Orch: Transkrip Sumber ("你好，欢迎大家")
    Orch->>Cap: UpsertSessionEntry(source, "…", isInterim=true)
    Cap-->>TV: Tampilkan Sumber + Placeholder "…" (Sorotan Aktif)
    Orch->>API: TranslateWithTargetAsync(...)
    alt Terjemahan Berhasil
        API-->>Orch: "Halo, selamat datang semuanya"
        Orch->>Cap: UpsertSessionEntry(source, translated, isOverwrite=true, isFinal=true)
        Cap-->>TV: Timpa Placeholder dengan Terjemahan Final (Font 64-140pt)
    else Gagal / HTTP Error
        API-->>Orch: "[ERROR] Network/API error..."
        Orch->>Cap: DiscardLastInterimEntry() + Set OperatorAlertMessage
        Note over Cap,TV: Error HANYA muncul di AlertBadge MainWindow.<br/>Layar TV bersih & kembali menyorot kalimat valid sebelumnya.
    end
```

- **Multi-Monitor & Skala DPI 4K Murni Win32 + WPF (`MonitorManager`)**:
  - Mengenumerasi monitor via `EnumDisplayMonitors` + `GetMonitorInfoW` + `GetDpiForMonitor(MDT_EFFECTIVE_DPI)` (tanpa ketergantungan `System.Windows.Forms`).
  - `MoveWindowToMonitorFullscreen` memindahkan `HWND` `PresentationWindow` menggunakan koordinat piksel fisik target (`MoveWindow`) dalam kondisi `Normal`, lalu menguncinya ke `WindowState.Maximized` — menjamin akurasi 100% meski laptop operator berskala 125% dan TV 4K berskala 200%–300%.
- **Auto-Fit Viewport TV (`PresentationWindow.FitToViewport`)**:
  - Pada mode `UnifiedTwoColor`, bila teks aktif terlalu panjang hingga melebihi tinggi viewport TV, jendela otomatis memangkas item riwayat terlama terlebih dahulu, lalu menurunkan ukuran font secara bertahap (`×0.86` per langkah hingga batas aman) sehingga kalimat aktif **tidak pernah terpotong di bawah layar TV**.

---

## 6. Peta Konkurensi, Threading, & Hierarki Lock

Aplikasi menjalankan beberapa alur kerja asinkron secara bersamaan. Untuk mencegah `NotSupportedException` WPF, *race condition*, maupun *deadlock*, setiap state bersama dilindungi oleh primitif tunggal dengan aturan **tidak pernah memanggil UI Dispatcher secara sinkron (`Invoke`) dari dalam lock**.

| Thread / Pekerja | Siklus Hidup | Tugas Utama |
| :--- | :--- | :--- |
| **WPF UI Dispatcher** | Sepanjang aplikasi hidup | Rendering semua jendela, mutasi `SessionFeed`, timer `PassiveMicMeter` (80 ms), input pengguna |
| **`Translator.SyncLoop`** | Background thread tetap | Polling UIA `LiveCaptions.exe` (25 ms dengan *unchanged-buffer fast path*; tidur 200 ms saat WASAPI aktif), normalisasi teks, `EnsureHiddenIfRequested` |
| **`Translator.TranslateLoop`** | Background async loop | Mengambil `pendingTextQueue`, menjaga kesehatan `LiveCaptions.exe` via `LiveCaptionsRestartGuard` |
| **`Translator.DisplayLoop`** | Background async loop | Memperbarui properti teks `Caption` & `OverlayWindow` dari `TranslationTaskQueue.Output` khusus mode 1-Arah Native (tidur 200 ms saat `IsAudioPipelineActive`) |
| **WASAPI Capture Threads** | Aktif saat `IsAudioPipelineActive` | Callback real-time driver audio → `VadUtteranceSegmenter` → tulis non-blocking ke `BoundedChannel` |
| **`RunTwoWayConsumerLoopAsync`** | Aktif saat `IsAudioPipelineActive` | Membaca `UtteranceChunk` secara berurutan → STT → Routing → Terjemahan → UI & SQLite |

### Daftar Primitif Sinkronisasi
| Lock / Gate | Lokasi | State yang Dilindungi |
| :--- | :--- | :--- |
| `liveCaptionsLifecycleLock` + `liveCaptionsTransitioning` | `Translator.cs` | Serialisasi start/stop `LiveCaptions.exe` & peredam false-crash warning saat transisi mode |
| `twoWayPipelineLock` + `audioReconnectRunning` | `Translator.cs` | Start/stop `TwoWayAudioPipeline` & penjaga tunggal loop auto-reconnect 3× |
| `ServerGate` (`SemaphoreSlim`) + `_startupCts` | `LocalWhisperManager.cs` | Eksklusivitas spawn/kill `whisper-server.exe` + pembatalan instan saat loading model |
| `_dbGate` (`SemaphoreSlim`) + `_connectionLock` | `HistoryLogger.cs` | Serialisasi seluruh query/ekspor/migrasi SQLite & pelepasan pool saat pindah folder DB |
| `_saveLock` + `_autoSaveTimer` | `Setting.cs` | Penulisan atomik `setting.json.tmp` → `File.Move` + *debounced* auto-save (250 ms) dengan flush sinkron saat keluar |
| `_contextsLock` & `_dialogueLock` | `Caption.cs` | Snapshot aman `Queue<TranslationHistoryEntry>` (1-Arah) & `_recentDialogue` (2-Arah) |
| `_lock`, `_generation`, & `_completionLock` (`SemaphoreSlim`) | `TranslationTaskQueue.cs` | Daftar task aktif, pembatalan `CTS` & generasi usang saat `Reset()`, serta urutan `IsOverwrite` → `Upsert` → `SQLite` |
| `_logLock` | `AppError.cs` | Rotasi `error.log` (2 MB) & tabel cooldown `LogThrottled` |

---

## 7. Keamanan, Persistensi, Lokalisasi, & Observabilitas

1. **Perlindungan Kredensial BYOK & PIN (`SecretProtector` & `Setting`)**:
   - Seluruh properti API Key (`OpenAI`, `OpenRouter`, `DeepL`, `Google2`, `Youdao`, `Baidu`, `MTranServer`, `LibreTranslate`, `GeminiApiKey`, `SttApiKey`) diberi atribut `[JsonConverter(typeof(ProtectedSecretConverter))]`.
   - Saat disimpan ke `setting.json`, nilai dienkripsi dengan **Windows DPAPI (`CryptProtectData`, cakupan akun Windows saat ini)** berawalan `dpapi:`. File plaintext versi lama otomatis dibaca apa adanya dan terenkripsi pada penyimpanan berikutnya. Jika file disalin ke akun/PC lain, kegagalan dekripsi DPAPI didegradasi aman menjadi string kosong tanpa melempar crash.
   - Mode Power User dapat dikunci dengan PIN 4 digit yang disimpan sebagai hash **SHA-256** (`PowerUserPinHash`).
2. **Isolasi Ketat Dual-Persona (`Simple Mode` vs `Power User Mode`)**:
   - Semua kontrol sensitif (API Key, URL endpoint, nama model, folder penyimpanan SQLite & Whisper, unduh/hapus engine lokal, prompt sistem, parameter VAD, dan pintasan diagnostik) berada di dalam container `PowerUserSection` pada `SettingPage.xaml`.
   - Invarians ini dikunci secara otomatis oleh unit test pemindai AST XML (`LocalizationAndIsolationTests`) sehingga setiap penambahan kontrol teknis di luar `PowerUserSection` akan menggagalkan build CI.
3. **Ketahanan File Konfigurasi & Database**:
   - `Setting.Save()` menulis ke `setting.json.tmp` dengan `Flush(flushToDisk: true)` sebelum `File.Move(..., overwrite: true)` sehingga mati listrik atau crash mendadak tidak pernah menghasilkan `setting.json` kosong/terpotong.
   - Jika `setting.json` rusak akibat edit manual, `Setting.Load()` mencadangkan file rusak ke `setting.json.corrupt.<yyyyMMdd_HHmmss>.bak` dan memulihkan aplikasi dengan konfigurasi default aman.
   - `SQLiteHistoryLogger` menginisialisasi skema secara *lazy self-healing*, bermigrasi otomatis menambahkan kolom `SourceLanguage` & `SpeakerSide` pada DB lama, serta memanggil `SqliteConnection.ClearPool` + `ClearAllPools` sebelum memindahkan lokasi folder database.
4. **Lokalisasi Live 4 Bahasa Prioritas (`LocalizationManager`)**:
   - Mendukung penuh **`id-ID`**, **`en-US`**, **`zh-CN`**, dan **`zh-TW`** baik di seluruh antarmuka XAML (`{DynamicResource Loc.*}` via Pack URI) maupun pada keenam kamus `SupportedLanguages` provider API. Pergantian bahasa UI langsung memperbarui seluruh halaman yang ter-*cache* tanpa me-restart aplikasi.
5. **Observabilitas & Diagnostik Lapangan (`AppError`)**:
   - Mencatat log terstruktur ke `error.log` di folder `.exe` (otomatis jatuh ke `%LocalAppData%\LiveCaptionsTranslator\error.log` bila folder instalasi *read-only*) dengan **rotasi ukuran otomatis 2 MB** (`error.prev.log`).
   - Setiap entri error menyertakan **1-baris Runtime Snapshot** (`versi | mode & arah bahasa | API aktif | engine STT`) tanpa menyertakan rahasia/kunci API, dilengkapi jejak *breadcrumb* (`App.Startup`, `ModeSwitch`, `TwoWayAudioPipeline`, `LocalWhisperManager`) serta `LogThrottled` (cooldown 10–15 detik) untuk mencegah banjir log saat jaringan terputus.

---

## 8. Arsitektur Verifikasi Otomatis & Pipeline CI/CD

### Suite Pengujian (`tests/LiveCaptionsTranslator.Tests/`)
Proyek pengujian terpisah dari binary rilis (`<DefaultItemExcludes>tests\**</DefaultItemExcludes>`) dan mengakses anggota internal melalui `InternalsVisibleTo`:
1. **`LocalizationAndIsolationTests`**: Memverifikasi kesamaan 100% key di keempat kamus `Strings.*.xaml` (`diff = 0`), memastikan setiap referensi `{DynamicResource Loc.*}` di seluruh file `.xaml` memiliki definisi, dan mengaudit bahwa seluruh kontrol/binding sensitif berada di dalam `PowerUserSection`.
2. **`SettingAndSecretTests`**: Menguji round-trip DPAPI `SecretProtector`, migrasi & enkripsi `setting.json`, backup pemulihan JSON rusak, siklus arah 3-mode (`→ / ← / ⇄`), *auto-swap* bahasa, `SetPaused` & sinkronisasi konteks 1-Arah/2-Arah, urutan kronologis `TranslateAPI.BuildChatMessages`, `TextUtil.ReplaceNewlines`/`ShortenDisplaySentence`, rotasi 2 MB `AppError`, thread-safety `Caption.Contexts`, lifecycle preview-ke-final `Caption.SessionFeed`, serta parser `ParseGeminiTurnResponse`.
3. **`HistoryLoggerAndQueueTests`**: Menguji migrasi skema SQLite lama, penulisan konkuren multi-task, pindah direktori database tanpa lock file tertinggal, ekspor `.csv`/`.txt`/`.srt`, pembatalan task usang, serta isolasi generasi `TranslationTaskQueue.Reset()`.
4. **`VadSegmenterTests`**: Menguji konversi & resampling 48 kHz stereo float → 16 kHz mono WAV, penolakan noise pendek, *soft-split* jeda napas, *force-flush* batas durasi, dan perhitungan bar `PassiveMicMeter`.
5. **`LocalWhisperTests`**: Menguji parser `verbose_json` Whisper, penolakan noise `no_speech_prob`, ekstraksi arsip anti-*Zip-Slip*, dan pemindahan folder penyimpanan Whisper.
6. **`LanguagePairRouterTests`**: Menguji skor deteksi pasangan bahasa (termasuk afinitas Melayu → Indonesia), penolakan halusinasi bahasa/aksara asing, seleksi `language_probabilities`, `ChannelHint` rapat online, dan *tie-breaker* pergantian pembicara.
7. **`LiveCaptionsRestartGuardTests`**: Menguji *progressive backoff*, pembersihan kegagalan di luar jendela 3 menit, pemutusan sirkuit (*circuit breaker*), dan identifikasi alert `LiveCaptions`.

### Pipeline CI/CD (`.github/workflows/dotnet-build.yml`)
Setiap *push* dan *pull request* melewati gerbang otomatis di runner `windows-latest`:
1. `dotnet format ./LiveCaptionsTranslator.csproj --verify-no-changes --verbosity diagnostic`
2. Publikasi 4 varian *Single-File Executable*:
   - `LiveCaptionsTranslator-win-x64.exe` & `LiveCaptionsTranslator-win-arm64.exe` (*framework-dependent*, ramping ~9.5 MB)
   - `LiveCaptionsTranslator-win-x64-withruntime.exe` & `LiveCaptionsTranslator-win-arm64-withruntime.exe` (*self-contained* + kompresi single-file)
3. `dotnet test --verbosity normal` (seluruh 45 pengujian wajib lulus 100%)
4. Publikasi otomatis ke **GitHub Releases** saat *push* tag bertanda `v*`.
