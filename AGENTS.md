---
description: Master context, product invariants, sequential milestone rules, and WPF/.NET 8 technical constraints for all agents working on LiveCaptions Translator.
---

# AGENTS.md — Kontrak & Konteks Wajib Agen Pengembang

File ini dimuat secara otomatis untuk seluruh AI Agent / Subagent di repositori ini. Setiap agen **WAJIB** mematuhi visi produk, urutan milestone, dan batasan teknis di bawah ini tanpa pengecualian.

---

## 1. Visi Produk & 6 Pilar Modifikasi

Proyek ini memodifikasi **LiveCaptions Translator** (.NET 8 + WPF + WPF-UI v4, berbasis Windows 11 LiveCaptions) menjadi aplikasi penerjemah *real-time* kelas produksi dengan 6 pilar utama:

1. **UI/UX Bergaya Microsoft Translator + Fleksibel**: Bebas *resize* (portrait/landscape/maximized) dengan 3 mode percakapan pilihan pengguna (`Conversation Feed`, `Split View`, `Compact Bar`) plus `OverlayWindow` transparan yang tetap dipertahankan.
2. **Stay-Active Saat Hening**: Mengatasi kelemahan utama Microsoft Translator — ketika tidak ada pembicara (hening) atau `LiveCaptions.exe` me-reset buffer, **teks terjemahan terakhir dan riwayat sesi di layar DILARANG hilang atau berhenti**. Aplikasi berpindah halus ke status pasif (`Standby`) dan langsung lanjut saat ada suara.
3. **Dedicated TV Presentation Mode (75"+) *(Keunggulan Utama)***: Jendela presentasi khusus audiens (`PresentationWindow`) untuk acara/seminar/konferensi baik dalam mode **Dual-Screen (Laptop Operator + TV 75"+ Extended)** maupun **Single-Screen Fullscreen** — dilengkapi ukuran font ekstra besar (`32pt`–`140pt` + skala 4K), tema *High-Contrast*, hierarki 3 warna (teks asli vs terjemahan aktif vs riwayat redup), dan *Clean View* (tanpa titlebar/menu/pesan error teknis).
4. **Dual-Persona UX ("Tinggal Pakai" vs "Power User")**:
   - **Simple Mode (Default)**: Antarmuka bersih untuk operator harian; instalasi baru langsung berjalan dengan engine gratis (`Google`), atau memakai preset API/LLM yang telah disiapkan Power User sebelumnya.
   - **Power User Mode**: Diaktifkan lewat *Toggle Switch* di halaman Setting untuk membuka konfigurasi API, System Prompt, Interval, Context-Aware, kontrol `LiveCaptions.exe`, dan lokasi folder penyimpanan database SQLite (`translation_history.db`).
5. **Multinasional (4 Bahasa Prioritas)**: Dukungan penuh untuk **Bahasa Indonesia (`id-ID`)**, **English US (`en-US`)**, **Mandarin Sederhana (`zh-CN`)**, dan **Mandarin Tradisional (`zh-TW`)** baik pada bahasa antarmuka UI maupun target terjemahan di seluruh API.
6. **Penerjemahan Dua Arah Kontekstual (*Dual-Speaker*, `v0.9.0`)**: Mendukung 2 pembicara beda bahasa (mis. `zh-CN ⇄ id-ID`) secara otomatis baik pada **Tatap Muka (1 Mic, Auto-Detect)** maupun **Rapat Online (System Loopback + Mic)**, mempertahankan tampilan default `v0.5.1` tanpa pergeseran UI/UX, menjaga binary default tetap ramping (Local Whisper opsional *on-demand download*), serta mengisolasi seluruh konfigurasi teknis/BYOK secara ketat di dalam **Power User Mode**.

---

## 2. Peta Dokumen Konteks (Wajib Dibaca Sesuai Tugas)

Jangan menebak arsitektur atau ruang lingkup tahap. Gunakan dokumen referensi resmi berikut di folder `docs/`:

- `docs/PROGRESS.md` — **BACA PERTAMA KALI** di setiap awal tugas/sesi untuk mengetahui Milestone aktif, daftar item yang sudah/belum dikerjakan, dan catatan *handover*.
- `docs/ARCHITECTURE.md` — Peta arsitektur kode saat ini vs target, struktur folder/namespace, alur data *Stay-Active*, dan desain multi-monitor DPI 4K (mengikuti pola eksisting tanpa lapisan abstraksi berlebih).
- `docs/ROADMAP.md` — Spesifikasi detail file, model, properti, dan komponen UI untuk setiap Milestone (**M1, M2, M3, M4, dan M5 Backlog**).
- `docs/VERIFICATION_GATES.md` — Perintah verifikasi build/format CI, audit `ponytail-review`, dan daftar uji fungsional wajib (*Exit Criteria*) sebelum sebuah Milestone boleh dinyatakan selesai.

---

## 2B. Kepatuhan Wajib Ponytail ("Lazy Senior Dev Mode")

Seluruh pekerjaan coding agent di repositori ini **WAJIB patuh 100% pada aturan [Ponytail](https://github.com/DietrichGebert/ponytail)** (plugin `ponytail` terpasang global dan berlaku penuh di proyek ini):

1. **The Smallest Complete Change**: Selesaikan seluruh kebutuhan tugas dengan kode baru seminimal mungkin (*"The best code is the code never written"*). Jangan menambah fitur, opsi, atau fleksibilitas spekulatif ("untuk nanti") yang tidak diminta.
2. **Ikuti Pola & Struktur Codebase Eksisting (Zero Wrapper Boilerplate)**:
   - Codebase ini mengikat XAML langsung ke model `INotifyPropertyChanged` (`Translator.Caption`, `Translator.Setting`, `WindowState`) dengan event handler tipis di `.xaml.cs` serta komponen `WPF-UI` v4 yang sudah terpasang.
   - **DILARANG** membuat lapisan wrapper/abstraksi baru yang tidak perlu (seperti `ViewModelBase`, `RelayCommand`, atau wrapper `ViewModel` yang hanya menyalin properti `Setting`/`Caption`).
   - **Batasan Paket NuGet (Amandemen `v0.9.0`)**: Dilarang menambah paket NuGet baru kecuali **`NAudio.Wasapi`** (satu-satunya penambahan resmi di M7 untuk WASAPI Mic/Loopback). Runtime & model Local Whisper **wajib** *on-demand download* (tidak dibundel ke dalam `.exe` default).
3. **Sebelum Mengedit**: Baca kode terkait dan *grep* seluruh pemanggil (*callers*) dari fungsi/properti yang disentuh agar tidak merusak bagian lain (seperti `OverlayWindow` atau deserialisasi `setting.json`). Perbaiki akar masalah sekali di kode bersama.
4. **Komentar, Shortcut & Self-Check**:
   - Tulis komentar hanya untuk menjelaskan *mengapa* (*why*) dalam 1 baris jika kode tidak bisa menjelaskannya sendiri.
   - Jika memakai jalan pintas yang punya batas tertentu, wajib tandai dengan format: `// shortcut: <the limit>, <when to upgrade>`.
   - Logika baru yang non-trivial wajib menyertakan pemeriksaan (*self-check* / pengujian terverifikasi pada Gate). Jangan pernah memangkas validasi batas keamanan, penanganan error pencegah kehilangan data, aksesibilitas/keterbacaan TV, atau fitur yang diminta pengguna.
5. **Format Akhir Balasan Coding & Review Gate**:
   - Sebelum menandai Milestone selesai, wajib meninjau seluruh perubahan menggunakan prinsip/skill **`ponytail-review`** (*correct, safe, holds under load, tested, fast, lean*).
   - Akhiri setiap laporan pengerjaan kode dengan 1–2 baris sesuai standar Ponytail: apa yang dilewati/tidak dicek (*skipped/not checked*), dan risiko yang perlu diketahui pengguna.

---

## 3. Protokol Eksekusi Sekuensial (Strict Gate Protocol)

1. **Urutan Mutlak (`M1 → M2 → M3 → M4 → M5 → M6 → M7 → M8 → M9`)**: Tahapan harus diselesaikan secara berurutan. **DILARANG** menyentuh atau mencicil fitur Milestone $N+1$ sebelum Milestone $N$ berstatus `VERIFIED_DONE` di `docs/PROGRESS.md`.
2. **Syarat Selesai Tahap**: Sebuah Milestone hanya sah selesai apabila **seluruh** kriteria pada `docs/VERIFICATION_GATES.md` untuk tahap tersebut telah dijalankan dan terverifikasi lulus 100%.
3. **Disiplin Update State**: Setiap kali menyelesaikan sub-tugas atau lulus Gate Verifikasi, agen **WAJIB** memperbarui checklist dan *Handover Notes* di `docs/PROGRESS.md`.
4. **Fase 2 Terjadwal (`M5`)**: Fitur *PIN Lock Power User* berada di **M5 (Fase 2)**; fitur *Quick Profiles* telah dihapus sesuai permintaan pengguna pada penyederhanaan UI/UX (`2026-12-14`).

---

## 4. Sembilan Aturan Teknis Mutlak (Technical Invariants)

1. **Thread-Safety WPF `Dispatcher`**:
   - `Translator.SyncLoop()`, `TranslateLoop()`, dan `DisplayLoop()` berjalan di *background thread* (`Task.Run`).
   - Setiap mutasi pada `ObservableCollection<T>` (seperti `SessionFeed`) **wajib** melalui `Application.Current.Dispatcher.InvokeAsync(...)` atau `BindingOperations.EnableCollectionSynchronization(...)` agar tidak terjadi crash `NotSupportedException`.
2. **Kompatibilitas `PublishSingleFile=true` & Lokalisasi Live**:
   - Pipeline CI menerbitkan aplikasi sebagai *Single-File Executable* (`-p:PublishSingleFile=true`).
   - Semua kamus bahasa XAML di `src/resources/localization/` wajib dikompilasi sebagai resource WPF (`Page`) dan dimuat via **Pack URI** (`pack://application:,,,/src/resources/localization/Strings.<lang>.xaml`), **dilarang** membaca file `.xaml` lepas dari disk via `FileStream`.
   - Seluruh teks UI di XAML wajib memakai `{DynamicResource Loc.*}` (bukan `{StaticResource}`) agar pergantian bahasa langsung memperbarui halaman yang ter-*cache* (`NavigationCacheMode`).
3. **Pemetaan `id-ID` di Seluruh 6 Dictionary API**:
   - `SettingPage.LoadAPISetting()` membaca `SupportedLanguages` via Reflection pada masing-masing subclass di `src/models/TranslateAPIConfig.cs`.
   - Setiap perubahan daftar bahasa wajib diterapkan ke **semua** class yang mendeklarasikan `SupportedLanguages`: `TranslateAPIConfig` (`id-ID`), `DeepLConfig` (`ID`), `YoudaoConfig` (`id`), `MTranServerConfig` (`id`), `BaiduConfig` (`id`), dan `LibreTranslateConfig` (`id`).
4. **Multi-Monitor & Skala DPI 4K TV (Murni WPF + Win32)**:
   - Proyek tidak memakai `UseWindowsForms`; **dilarang** menggunakan `System.Windows.Forms.Screen`.
   - Gunakan Win32 P/Invoke (`EnumDisplayMonitors`, `GetMonitorInfoW`, `GetDpiForMonitor`) di `src/apis/WindowsAPI.cs` dan konversikan piksel fisik layar 4K ke *Device-Independent Pixels (DIP)* WPF (`px / (dpi / 96.0)`) saat memosisikan `PresentationWindow`.
5. **Isolasi Error Teknis dari Layar Audiens TV**:
   - Pesan `[ERROR]`, `[WARNING]`, maupun prefix latensi `[xxx ms]` **dilarang** masuk ke `SessionFeed` atau tampil di `PresentationWindow` (TV 75"+). Tampilkan alert teknis hanya pada UI operator di `MainWindow`.
6. **Keamanan Concurrency HTTP & Pencegahan Idle CPU Spike**:
   - Di `src/apis/TranslateAPI.cs`, **dilarang** memanggil `client.DefaultRequestHeaders.Clear()` pada static `HttpClient`. Gunakan `HttpRequestMessage` per-request dengan `client.SendAsync(request, token)`.
   - Di `src/Translator.cs` (`SyncLoop`), setiap cabang `continue` ketika teks kosong wajib didahului `Thread.Sleep(25)` untuk mencegah *100% CPU busy-loop* saat hening.
7. **Pelepasan Lock File SQLite Saat Pindah Folder Log**:
   - Saat mengubah lokasi `translation_history.db` di `SQLiteHistoryLogger`, wajib menutup & `Dispose()` koneksi di dalam `lock (_connectionLock)` lalu memanggil `SqliteConnection.ClearPool(...)` sebelum membuka atau memindahkan file database.
8. **Backward Compatibility `setting.json` & Standar Format CI**:
   - Semua properti baru di `Setting.cs` / `WindowState.cs` wajib memiliki nilai default aman saat membaca `setting.json` versi lama.
   - Sebelum menandai Milestone selesai, wajib menjalankan:
     - `dotnet format ./LiveCaptionsTranslator.csproj --verify-no-changes` (atau jalankan `dotnet format` terlebih dahulu hingga bersih, sesuai aturan `.github/workflows/dotnet-build.yml`)
     - `dotnet build -c Release` dengan **0 Error**.
9. **Zero Hardcoded Configuration & Isolasi Ketat Power User (`v0.9.0`)**:
   - **DILARANG** meng-hardcode konfigurasi operasional yang seharusnya bisa diubah pengguna (URL endpoint API, nama model LLM/STT/Gemini, URL unduh/folder Local Whisper, prompt 2-arah, threshold VAD, durasi jeda hening, pasangan bahasa, atau pilihan layout). Seluruh konfigurasi wajib disimpan dalam `setting.json` (dengan nilai default awal yang aman hanya saat field belum ada/null) dan dapat diubah oleh Power User.
   - Seluruh pengaturan API Key, endpoint URL, nama model, unduh/hapus Local Whisper, dan parameter VAD **dilarang** ditampilkan pada Simple Mode; semuanya wajib berada di dalam `PowerUserSection` (`IsPowerUserMode == true`).
