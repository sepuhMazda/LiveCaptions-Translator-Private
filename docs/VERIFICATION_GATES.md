# VERIFICATION_GATES.md — Standar Pengujian & Exit Criteria

Sebuah Milestone **DILARANG** ditandai selesai (`VERIFIED_DONE`) sebelum **Gate Umum** dan **Gate Spesifik Milestone** terkait dijalankan serta lulus tanpa pengecualian.

---

## Gate Umum (Wajib Lulus di Akhir SETIAP Milestone M1, M2, M3, M4)

Jalankan perintah berikut secara berurutan di PowerShell dari root repositori (`d:\realtime translator`):

1. **Format Kode Sesuai Standar CI**:
   ```powershell
   dotnet format ./LiveCaptionsTranslator.csproj
   dotnet format ./LiveCaptionsTranslator.csproj --verify-no-changes --verbosity diagnostic
   ```
   *Syarat Lulus*: Exit code `0` (tidak ada pelanggaran whitespace/format yang akan menggagalkan GitHub Actions).

2. **Kompilasi Debug & Release**:
   ```powershell
   dotnet build ./LiveCaptionsTranslator.csproj -c Release
   ```
   *Syarat Lulus*: **0 Error**.

3. **Verifikasi Single-File Publish (Mencegah Regresi Pack URI / Resource)**:
   ```powershell
   dotnet publish ./LiveCaptionsTranslator.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish/verify-x64
   ```
   *Syarat Lulus*: Exit code `0` dan file `./publish/verify-x64/LiveCaptionsTranslator.exe` terbentuk tanpa error (hapus folder `./publish` setelah selesai uji agar workspace tetap bersih).

4. **Audit Kepatuhan Ponytail (`ponytail-review`)**:
   - Tinjau seluruh `git diff` pada Milestone terkait menggunakan aturan skill **`ponytail-review`** (*correct, safe, holds under load, tested, fast, lean*).
   - *Syarat Lulus*: Tidak ada temuan kategori **Must fix** maupun bloat/abstraksi wrapper/paket NuGet baru yang melanggar prinsip Ponytail.

---

## Gate Verifikasi M1 — Fondasi, Lokalisasi 4 Bahasa & Stabilitas Core

- [x] **G1.1 — Gate Umum Lulus**: Format CI, Build Release, dan Single-File Publish sukses (`0 Error`).
- [x] **G1.2 — Kompatibilitas `setting.json`**:
  - Uji memuat `setting.json` format lama (tanpa properti baru) → aplikasi menyala tanpa `NullReferenceException` / `JsonException` dan mengisi nilai default dengan benar.
  - Uji menyala tanpa `setting.json` → file baru terbentuk otomatis dengan skema lengkap.
- [x] **G1.3 — Lokalisasi Live 4 Bahasa**:
  - Panggil `LocalizationManager.ApplyLanguage` untuk `"en-US"`, `"id-ID"`, `"zh-CN"`, dan `"zh-TW"` saat runtime → seluruh resource key ter-resolve tanpa string kosong atau crash Pack URI (termasuk saat dijalankan dari hasil *Single-File Publish*).
- [x] **G1.4 — Pemetaan Bahasa Target `id-ID`**:
  - Verifikasi melalui inspeksi/uji bahwa `"id-ID"` tersedia di seluruh 6 dictionary `SupportedLanguages` (`TranslateAPIConfig`, `DeepLConfig`, `YoudaoConfig`, `MTranServerConfig`, `BaiduConfig`, `LibreTranslateConfig`) dan terjemahan uji ke `id-ID` berhasil berjalan.
- [x] **G1.5 — Verifikasi Thread-Safety & Idle CPU**:
  - Tidak ada lagi pemanggilan `client.DefaultRequestHeaders.Clear()` di `src/apis/TranslateAPI.cs`.
  - Saat aplikasi menyala dalam keadaan hening (belum ada teks di `LiveCaptions`), pemakaian CPU proses berada pada kondisi idle normal (< 2%).

---

## Gate Verifikasi M2 — Engine "Stay-Active" & Multi-Mode UI

- [x] **G2.1 — Gate Umum Lulus**: Format CI, Build Release, dan Single-File Publish sukses (`0 Error`).
- [x] **G2.2 — Uji Ketahanan Stay-Active Saat Hening**:
  - Terjemahkan minimal 3–5 kalimat sehingga tampil di `SessionFeed`, lalu biarkan hening tanpa suara → status berpindah ke `Standby`, dan **seluruh kalimat beserta terjemahan terakhir tetap tampil utuh di layar** (tidak terhapus atau blank), lalu otomatis lanjut menerjemahkan kalimat berikutnya ketika suara kembali muncul.
- [x] **G2.3 — Uji Pemulihan Restart `LiveCaptions.exe`**:
  - Hentikan proses `LiveCaptions.exe` saat aplikasi berjalan → aplikasi otomatis menyalakan ulang `LiveCaptions.exe`, tidak crash, dan **daftar percakapan di `SessionFeed` tidak hilang**.
- [x] **G2.4 — Isolasi Pesan Error Teknis**:
  - Simulasikan kegagalan jaringan/API → pesan error hanya muncul pada indikator/notifikasi operator (`OperatorAlertMessage` / `Snackbar`), tidak mengotori item percakapan di `SessionFeed`.
- [x] **G2.5 — Fungsi 3 Mode Percakapan & Resize Bebas**:
  - Berpindah antara `Conversation Feed`, `Split View`, dan `Compact Bar` berjalan mulus tanpa kehilangan data percakapan sesi aktif.
  - Pada mode `Feed` dan `Split`, jendela bebas di-*resize* ke ukuran portrait (lebar `420px+`), landscape, maupun *Maximized*.
  - *Smart Auto-Scroll* bekerja: menggulir otomatis saat berada di bawah, dan menahan posisi ketika user menggulir ke atas membaca kalimat lama.
  - `OverlayWindow` tetap tampil dan memperbarui subtitle secara normal.

---

## Gate Verifikasi M3 — Dedicated TV Presentation Mode (75"+)

- [x] **G3.1 — Gate Umum Lulus**: Format CI, Build Release, dan Single-File Publish sukses (`0 Error`).
- [x] **G3.2 — Akurasi Multi-Monitor & Skala DPI 4K**:
  - `MonitorManager` berhasil mendeteksi monitor yang terpasang melalui Win32 API (tanpa WinForms).
  - Saat `PresentationWindow` dibuka pada monitor target, jendela tepat memenuhi 100% layar penuh (`1728x1084` vs `1728x1084`) tanpa offset atau terpotong *(catatan: diuji pada 1 monitor terpasang di PC ini; jalur multi-monitor Win32 `EnumDisplayMonitors` + `MoveWindow` siap untuk 2+ layar)*.
- [x] **G3.3 — Clean View & Isolasi Audiens TV**:
  - Layar `PresentationWindow` sama sekali tidak menampilkan titlebar, border jendela, menu navigasi, prefix latensi `[xxx ms]`, ataupun pesan `[ERROR]` / `[WARNING]` saat koneksi API terputus.
- [x] **G3.4 — Keterbacaan Jarak Jauh & Hierarki 3-Warna**:
  - Ukuran font TV dapat diatur secara *live* dari `32pt` hingga `140pt` (beserta mode `AutoScale4K`).
  - Ketiga preset tema High-Contrast (`PureBlack`, `DeepNavy`, `HighContrastGold`) menampilkan perbedaan warna yang tegas antara **Kalimat Aktif**, **Kalimat Riwayat (redup)**, dan **Teks Bahasa Asli**, serta opsi sembunyikan teks asli bekerja instan.
- [x] **G3.5 — Auto-Hide Single-Screen & Fallback HDMI**:
  - Kursor mouse dan mini-toolbar pada `PresentationWindow` dilengkapi timer auto-hide 2.5 detik tanpa gerakan mouse + listener `DisplaySettingsChanged`, dan tombol `Esc` / `F11` terverifikasi menutup mode fullscreen dengan aman.

---

## Gate Verifikasi M4 — Dual-Persona Settings & Manajemen Log/Ekspor (Final Release Gate)

- [x] **G4.1 — Gate Umum Lulus**: Format CI, Build Release, dan Single-File Publish untuk `win-x64` dan `win-arm64` sukses (`0 Error`).
- [x] **G4.2 — Alur Kerja Power User → Simple Mode ("Tinggal Pakai")**:
  - Pada keadaan default (`IsPowerUserMode = false`), halaman Setting hanya menampilkan kontrol dasar yang bersih (Bahasa UI, Bahasa Target, Mode Tampilan, Pengaturan TV).
  - Saat `IsPowerUserMode = true`, seluruh pengaturan API, Prompt, Interval, Context, kontrol `LiveCaptions`, dan Lokasi Database muncul.
  - Saat Power User mengatur API khusus lalu mengembalikan `IsPowerUserMode = false` dan me-*restart* aplikasi, konfigurasi API tersebut **tetap aktif bekerja** sementara tampilan Setting tetap berada pada mode bersih (Simple Mode).
- [x] **G4.3 — Pemindahan Lokasi Database SQLite Tanpa File Lock**:
  - Ubah `DatabaseDirectory` ke folder baru → koneksi lama tertutup bersih (`ClearPool`), file `translation_history.db` terbentuk/tersalin di folder baru tanpa `IOException` (*file in use*), terjemahan baru tercatat di lokasi baru, dan lokasi tetap bertahan setelah *restart* aplikasi.
- [x] **G4.4 — Ekspor Multi-Format UTF-8 (`CSV`, `TXT`, `SRT`)**:
  - Ekspor data percakapan yang memuat karakter Bahasa Indonesia dan Mandarin (`zh-CN` / `zh-TW`) ke `.csv`, `.txt`, dan `.srt` → ketiga file terbentuk valid, ber-encoding UTF-8 bersih tanpa karakter rusak, dan format timestamp `.srt` valid.
- [x] **G4.5 — Audit UI 4 Bahasa Menyeluruh**:
  - Ganti bahasa UI secara berurutan ke `en-US`, `id-ID`, `zh-CN`, dan `zh-TW`, lalu buka `CaptionPage`, `PresentationWindow`, `SettingPage`, `HistoryPage`, dan `InfoPage` → seluruh 90 key di 4 kamus sinkron (`diff=0`) tanpa crash atau resource hilang.

---

## Gate Verifikasi M5 — PIN Lock Opsional (Fase 2)

- [x] **G5.1 — Gate Umum Lulus**: Format CI (`--verify-no-changes`), Build Release (`0 Error`), dan Single-File Publish `win-x64` sukses.
- [x] ~~**G5.2 — Preset Profil Cepat (*Quick Profiles*)**~~: *(Dihapus pada `2026-12-14` atas permintaan pengguna)*.
- [x] **G5.3 — Proteksi PIN 4 Digit Power User**:
  - PIN non-4-digit ditolak (`ArgumentException`), PIN disimpan dalam bentuk hash SHA-256 (tanpa plaintext di `setting.json`), verifikasi benar/salah akurat, dan opsi hapus PIN bekerja bersih.

---

## Gate Verifikasi M6 (`v0.6.0`) — Fondasi 2-Arah, Zero-Hardcode Config & Migrasi Data

- [x] **G6.1 — Gate Umum Lulus**: Format CI (`--verify-no-changes`), Build Release (`0 Error`), Single-File Publish `win-x64` (`9,053,497` bytes) sukses, dan `ponytail-review` bersih (termasuk perbaikan `ShouldUseLegacyContexts()` agar tidak double-inject konteks 1-arah).
- [x] **G6.2 — Zero Hardcoded Config & Backward Compatibility `setting.json`**:
  - Muat `setting.json` versi `0.5.1` (tanpa properti `TwoWay`) maupun field null/invalid → sukses tanpa error dan seluruh field `TwoWaySetting` terisi/ter-clamp aman dengan `Enabled = false`.
  - Seluruh parameter (bahasa, endpoint, model, URL unduh, prompt, VAD, konteks, layout) terserialisasi penuh ke/dari `setting.json`.
- [x] **G6.3 — Migrasi Aman SQLite**:
  - Membuka `translation_history.db` skema lama (5 kolom) otomatis menambahkan `SourceLanguage` dan `SpeakerSide` tanpa kehilangan data lama, dan menulis/membaca entri baru berjalan normal.
- [x] **G6.4 — Target Bahasa Dinamis & Konteks Dialog 2-Arah**:
  - `TranslateAPI.TranslateWithTargetAsync` menerjemahkan `zh-CN → id-ID` dan `id-ID → zh-CN` secara konkuren (uji live Google lulus) tanpa mengubah `Setting.TargetLanguage`.
  - `Caption.GetBidirectionalContextSummary` & `GetRecentSourcePrompt` merangkum giliran `SpeakerA`/`SpeakerB` secara kronologis dan bebas error/warning.

---

## Gate Verifikasi M7 (`v0.7.0`) — Pipa Audio WASAPI & VAD

- [x] **G7.1 — Gate Umum Lulus**: Format CI (`--verify-no-changes`), Build Release (`0 Error`), Single-File Publish `win-x64` (`9,447,941` bytes — tetap ramping), dan `ponytail-review` bersih (termasuk perbaikan local snapshot `pipeline` di `Translator.SyncLoop` & kunci `Loc.Status.Speaking` di 4 kamus).
- [x] **G7.2 — Uji Segmenter VAD & WAV 16kHz**: Konversi 48kHz stereo float → WAV 16kHz mono kanonik, pre-roll terjaga (`4788/4800` sampel), noise 200ms (<350ms) terfilter, potongan jeda `SilencePauseMs` & batas maks `MaxUtteranceSeconds` (`3.00s`) akurat, `FlushPending` & enumerasi device COM lulus tanpa kebocoran handle.
- [x] **G7.3 — Zero Overhead Saat 1-Arah**: Saat `TwoWay.Enabled == false`, `Translator.TwoWayPipeline` tetap `null` (0 capture WASAPI aktif) dan mode LiveCaptions berjalan tanpa regresi.

---

## Gate Verifikasi M8 (`v0.8.0`) — Engine Pengenal Bahasa Otomatis, Local Whisper & BYOK Cloud

- [x] **G8.1 — Gate Umum Lulus**: Format CI (`--verify-no-changes`), Build Release (`0 Error`), Single-File Publish `win-x64` (`9,492,997` bytes — tetap ramping), dan `ponytail-review` bersih (termasuk perbaikan substitusi token `{0}`/`{1}`/`{2}` aman terhadap kurung kurawal JSON & probe `/health` + bounded `ServerGate.Wait`).
- [x] **G8.2 — Uji Deteksi Bahasa & Konteks 2-Arah**: Skenario `zh-CN` (*"你好，你叫什么名字？"*) diikuti `id-ID` (*"Namaku Hanif"*) terdeteksi tepat ke pasangan bahasa aktif (`SpeakerA`/`SpeakerB`), konteks giliran 1 terkirim ke giliran 2 (Gemini Audio mock), serta retry otomatis `verbose_json` → `json` + terjemahan live Google lulus 100%.
- [x] **G8.3 — On-Demand Local Whisper & Isolasi Error**: Unduh/hapus Local Whisper bekerja dari URL terkonfigurasi (`setting.json`), proteksi Zip-Slip menolak path traversal, proses `whisper-server` tertutup bersih saat keluar, dan error HTTP 500 terisolasi di `OperatorAlertMessage` (0 entri error di `SessionFeed`).

---

## Gate Verifikasi M9 (`v0.9.0`) — UI Multi-Layout 2-Arah, Isolasi Power User & Rilis `0.9.0`

- [x] **G9.1 — Gate Umum Lulus**: Format CI (`--verify-no-changes`), Build Release (`0 Error`), Single-File Publish `win-x64` (`9,542,149` bytes) & `win-arm64` (`9,331,211` bytes) sukses, dan `ponytail-review` bersih (termasuk sinkronisasi live `OnTwoWayPropertyChanged` di `SettingPage`).
- [x] **G9.2 — Zero-Disruption UI `v0.5.1` & Dropdown Semua Layout**: Startup default tetap 1-Arah; dropdown `MainWindow` (`ChatBubbles` / `FeedWithBadges` / `DualColumn` / `Compact`) dan `TV 75"+` (`UnifiedTwoColor` / `SplitBilingual5050`) berpindah mulus tanpa menghapus `SessionFeed`.
- [x] **G9.3 — Audit Isolasi Ketat Simple vs Power User**: Uji XML terotomasi `VerifyM9` memastikan seluruh 14 kontrol teknis (`TwoWayPowerCard`, API Key, URL, Model ID, tombol Unduh/Hapus Whisper, Loopback, VAD) berada 100% di dalam `PowerUserSection` tanpa kebocoran ke Simple Mode.
- [x] **G9.4 — Lokalisasi 4 Bahasa (`diff=0`), Ekspor 2-Arah & Versi `0.9.0`**: Seluruh 146 key di 4 kamus sinkron (`missing=0, extra=0`), semua referensi XAML valid, ekspor `CSV`/`TXT`/`SRT` menyertakan label pembicara & arah bahasa, dan versi aplikasi `0.9.0` terverifikasi.
