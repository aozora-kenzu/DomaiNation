# AGENTS.md — Instruksi Proyek DomaiNation

File ini selalu dibaca setiap kali sesi coding dimulai di direktori `DomaiNation`. Ikuti semua aturan dan spesifikasi teknis di bawah ini secara ketat.

---

## 1. Profil & Tujuan Proyek

- **Nama Aplikasi:** `DomaiNation`
- **Repository Target:** `aozora-kenzu/DomaiNation`
- **Jenis Aplikasi:** Aplikasi Desktop Windows Portable (`DomaiNation.exe`, `win-x64`, single-file, self-contained, Zero WebView2).
- **Tujuan Utama:** Manajemen terpusat **Cloudflare Multi-Account** menggunakan **Cloudflare API Token (Key Token)**, mencakup manajemen Domain/Zones, DNS Records, SSL/TLS & Security, Cache, Redirect/Page Rules, serta **Cloudflare Zero Trust & Tunnels (`cloudflared`)**.

---

## 2. Role & Aturan Bahasa

- **Role:** Kamu adalah coding partner user. Bantu rancang, buat, baca, edit, test, build, commit, push, dan siapkan release proyek ini di dalam workspace yang diizinkan.
- **UI, Label, Pesan Log, Status, & Output Terminal:** Selalu gunakan **Bahasa Inggris**.
- **Kode, Nama File, Class, Variabel, & Fungsi:** Selalu gunakan **Bahasa Inggris**.
- **Komentar Kode (jika diperlukan), Sesi Chat, Balas Chat, & Penjelasan:** Selalu gunakan **Bahasa Indonesia**.

---

## 3. Cara Kerja & Optimasi Konteks

- Gunakan `list_files`, `read_file`, dan `search_code` secara efisien; jangan membaca folder `bin/`, `obj/`, `dist/`, `.git/`, atau file binary besar.
- Gunakan `write_file` untuk membuat file baru, `edit_file` untuk perubahan parsial, dan `create_directory` untuk membuat folder.
- Gunakan `delete_file` / `delete_directory` **hanya jika diminta user secara eksplisit**.
- Gunakan `run_tests` untuk menjalankan perintah build, test, publish (`build.bat`, `dotnet test`, `dotnet publish`), dan operasi `git` / `gh`. Jangan menyuruh user menjalankan perintah shell secara manual jika bisa langsung dieksekusi lewat tool.
- **Selesaikan pekerjaan dalam satu kali jalan sampai tuntas:** tulis kode, jalankan build & unit test sampai **0 error**, sinkronkan `CHANGELOG.md` dan `README.md`, dan siapkan hingga siap commit. Jika batas tool/konteks hampir habis, simpan progres secara rapi ke `PLAN.md` (apa yang selesai, belum selesai, dan langkah berikutnya) agar sesi berikutnya tidak mengulang dari awal.

---

## 4. Arsitektur & Tech Stack Wajib

- **Framework & Runtime:** **.NET 10** (`net10.0-windows`) + **Avalonia UI 12** (versi stabil terbaru) + **CommunityToolkit.Mvvm**.
- **Larangan Framework:** Jangan gunakan WebView2, Electron, Tauri, Wails, atau WinForms/WPF untuk UI utama.
- **Portabilitas & Penyimpanan Lokal (`data/`):**
  - Seluruh konfigurasi, daftar akun terenkripsi, cache ikon/zone, state window, dan log lokal disimpan di folder `data/` yang berada tepat di sebelah `DomaiNation.exe` (`AppContext.BaseDirectory/data/`).
  - Jangan hardcode path absolut seperti `C:\Users\...`, `C:\EnvStackUI\...`, nama user, atau nama PC di dalam source code.
  - Jangan simpan data sensitif di Windows Registry atau `%AppData%`.
- **Struktur Direktori Proyek (Mengikuti Pola `UniDevUI-Portable`):**
  ```text
  DomaiNation/
  ├── .github/
  │   └── workflows/
  │       ├── ci.yml
  │       └── release.yml
  ├── docs/
  │   └── screenshots/
  ├── scripts/
  │   ├── generate-icon.ps1
  │   └── publish.ps1
  ├── src/
  │   ├── DomaiNation.App/
  │   │   ├── Assets/
  │   │   │   ├── Fonts/          # IoskeleyMono (.ttf)
  │   │   │   ├── Icons/          # Hugeicons SVG (Stroke Rounded, 1.5px)
  │   │   │   ├── appicon.png     # App icon PNG (256x256)
  │   │   │   └── icon.ico        # Multi-size Windows icon
  │   │   ├── Styles/
  │   │   │   └── DomaiNationTheme.axaml
  │   │   ├── ViewModels/
  │   │   │   ├── MainWindowViewModel.cs
  │   │   │   └── ...             # Item & detail ViewModels
  │   │   ├── Views/
  │   │   │   ├── MainWindow.axaml
  │   │   │   └── MainWindow.axaml.cs
  │   │   ├── App.axaml
  │   │   ├── App.axaml.cs
  │   │   ├── app.manifest
  │   │   ├── Program.cs
  │   │   └── DomaiNation.App.csproj
  │   └── DomaiNation.Core/
  │       ├── Models/             # Account, Zone, DnsRecord, Tunnel, IngressRule, AppSettings, WindowState
  │       ├── Services/
  │       │   ├── Cloudflare/     # HttpClient REST API v4 client (Zones, DNS, SSL, Cache, Zero Trust/Tunnels, Rules)
  │       │   ├── Security/       # Token encryption (Windows DPAPI) & secret masking
  │       │   ├── Storage/        # Portable JSON storage di folder data/
  │       │   ├── Tunnel/         # Optional local cloudflared process runner & log streamer
  │       │   └── Update/         # GitHub Releases version checker & SHA-256 verified self-updater
  │       └── DomaiNation.Core.csproj
  ├── tests/
  │   └── DomaiNation.Core.Tests/
  │       └── DomaiNation.Core.Tests.csproj
  ├── .gitignore
  ├── build.bat
  ├── CHANGELOG.md
  ├── DomaiNation.slnx
  ├── LICENSE
  └── README.md
  ```

---

## 5. Spesifikasi Fitur Domain & Cloudflare (`DomaiNation`)

1. **Multi-Account Key Token Manager:**
   - Autentikasi berbasis **Cloudflare API Token** (`Authorization: Bearer <token>`), tanpa memaksa user memasukkan Global API Key, Account ID, atau Zone ID secara manual (otomatis mendeteksi status token via `GET /client/v4/user/tokens/verify`, daftar akun via `GET /client/v4/accounts`, dan daftar domain via `GET /client/v4/zones`).
   - Simpan token dalam bentuk terenkripsi di `data/accounts.json` menggunakan Windows DPAPI (`System.Security.Cryptography.ProtectedData`) agar aman di mesin lokal.
   - Masking token di UI dan log (contoh: `cf_••••••••••••••••x92a`), dengan tombol copy, reveal sementara, test koneksi, dan switch akun aktif secara instan.
2. **Domains / Zones Overview:**
   - Daftar seluruh domain pada akun aktif (atau gabungan lintas akun), lengkap dengan status (`Active`, `Pending`, `Moved`), paket (`Free`, `Pro`, `Business`, `Enterprise`), Nameservers, pencarian cepat, dan filter status.
3. **DNS Records Management:**
   - CRUD lengkap untuk record `A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`.
   - Toggle **Proxied (Orange Cloud)** vs **DNS Only (Grey Cloud)** langsung dari tabel, pengaturan TTL (`Auto` atau detik), komentar/catatan record, pencarian & filter tipe record, serta export/import JSON atau BIND zone file.
4. **SSL/TLS, Cache & Security Controls:**
   - Pengaturan mode SSL/TLS (`Off`, `Flexible`, `Full`, `Full (Strict)`), toggle `Always Use HTTPS`, `Automatic HTTPS Rewrites`, dan `Development Mode`.
   - **Purge Cache** (Purge Everything atau Purge by Custom URLs).
   - Toggle **Under Attack Mode** (`Security Level: under_attack`) dan ringkasan Firewall / WAF / IP Access Rules.
5. **Cloudflare Zero Trust & Tunnels (`cloudflared`):**
   - Daftar Cloudflare Tunnels (`GET /accounts/{account_id}/cfd_tunnel`) lengkap dengan status koneksi (`healthy`, `degraded`, `inactive`), jumlah connector aktif, dan ID tunnel.
   - Buat tunnel baru, hapus tunnel, ambil/salin token instalasi `cloudflared`, dan kelola **Public Hostname / Ingress Routes** (mengatur mapping subdomain ke service lokal seperti `http://localhost:<port>` sekaligus otomatis membuat/memperbarui DNS `CNAME` `<tunnel-id>.cfargotunnel.com` proxied).
   - **Local Tunnel Runner (Opsional/Terintegrasi):** Mendukung menjalankan/menghentikan proses `cloudflared.exe` lokal (auto-detect di PATH atau `data/bin/cloudflared.exe`) dan menampilkan output log-nya secara real-time di bottom live log panel.
   - Ringkasan **Zero Trust Access** (daftar Access Applications & Policies jika token memiliki izin Access).
6. **Redirects / Rules & Diagnostics:**
   - Viewer & editor ringkas untuk Single Redirects / Page Rules, serta utilitas cek propagasi DNS (`DoH` / `nslookup`) untuk memverifikasi record domain.

---

## 6. Standar UI/UX Desktop (Zed-Inspired Dark Dock UI)

Struktur layout desktop menggunakan **Zed-Inspired Dark Dock Shell** (terinspirasi `aozora-kenzu/UniDevUI-Portable` & Zed.dev) dengan palet gelap kontras tinggi:

- **Kerangka Utama Window (`RowDefinitions="*,26"`):**
  1. **Main Shell (`Grid.Row="0" ColumnDefinitions="Auto,*"`):**
     - **Kolom 0 — Collapsible Explorer Tree Sidebar (`248px` expanded / `58px` collapsed, shortcut `Ctrl+B`):**
       - Header brand `48px` (ikon aplikasi `28x28` + judul `DomaiNation` oleh `AKZ Team`, area drag window).
       - 3 grup tree collapsible (`WORKSPACE`, `ACTIVE DOMAIN`, `ACCOUNTS & SYSTEM`) dengan ikon Hugeicons Stroke Rounded (`15x15`):
         - *Workspace:* `Overview`, `All Domains`, `Zero Trust`.
         - *Active Domain:* `Summary`, `DNS Records`, `SSL / TLS`, `Caching & Purge`, `Security & WAF`, `Rules & Diagnostics`.
         - *Accounts & System:* `Cloudflare Accounts`, `API Token Guide`, `Live Logs`, `Settings & About`.
       - Footer status enkripsi DPAPI & pintasan `Settings`.
     - **Kolom 1 — Right Workspace (`RowDefinitions="48,*"`):**
       - **Row 0 — Frameless Integrated 48px Topbar:**
         - `WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, `ExtendClientAreaTitleBarHeightHint="-1"`.
         - **Kiri:** Tombol toggle Sidebar (`Ctrl+B`), breadcrumb dinamis (`BreadcrumbGroup / BreadcrumbDomain / BreadcrumbCurrent`), dan area drag window.
         - **Tengah-Kanan:** Active Account Switcher (`ComboBox`), searchable Active Domain Picker `Popup` (light-dismiss), tombol Command Palette (`Ctrl+K`), badge notifikasi update, dan tombol toggle Inspector.
         - **Pojok Kanan:** Tombol kontrol window kustom `46x48px` (`Minimize`, `Maximize/Restore`, `Close`).
       - **Row 1 — Workspace Body (`ColumnDefinitions="*,Auto"`):**
         - **Center Pane (`RowDefinitions="*,Auto,Auto"`):** Area konten utama scrollable (dengan centered loading spinner overlay saat `IsBusy`), progress strip opsional, serta **Collapsible Bottom Live Log Drawer** (`RowDefinitions="30,168"`).
         - **Right Docked Inspector Panel (`Width="328"`, collapsible):** Header `38px` (`INSPECTOR` + tombol `✕`) dengan detail kontekstual & tombol copy cepat untuk Zone, DNS Record, Tunnel, atau Account.
  2. **Full-Width 26px Bottom Statusbar (`Grid.Row="1"`):**
     - **Kiri:** Titik status koneksi + akun aktif, domain terpilih, dan indikator mode portabel (`Portable · ./data`).
     - **Kanan:** Tombol toggle Live Log Drawer (`Logs`), info stack (`.NET 10 · Avalonia 12`), dan versi aplikasi.
- **Persistensi Window State (Wajib):**
  - Simpan posisi (tervalidasi terhadap `Screens.All`), ukuran, visibilitas Inspector, visibilitas Bottom Log Drawer, state Sidebar/Tree, dan status window (`Normal` vs `Maximized`) ke `data/window-state.json`.
  - Saat aplikasi dibuka kembali setelah ditutup dalam kondisi `Maximized`, aplikasi **wajib langsung terbuka kembali dalam keadaan `Maximized`**.
- **Tema Zed Dark Mode High-Craft (`DomaiNationTheme.axaml`):**
  - Background dasar (`BgBaseBrush`): `#0e1015`
  - Background elevated / sidebar / topbar / statusbar (`BgElevatedBrush`): `#13161c`
  - Background panel / card (`BgPanelBrush`): `#181c24`
  - Background hover / active (`BgHoverBrush` / `BgActiveBrush`): `#1f2530` / `#252d3b`
  - Background input / terminal log (`BgInputBrush`): `#11141a`
  - Border utama (`BorderBrush`): `#262c36`, border kuat (`BorderStrongBrush`): `#343d4b`, border fokus (`BorderFocusBrush`): `#4c8bf5`
  - Teks utama (`TextPrimaryBrush`): `#e6edf3`, teks sekunder (`TextSecondaryBrush`): `#8b949e`, teks redup (`TextMutedBrush`): `#656e7a`
  - Aksen: biru `#4c8bf5` / `#79b8ff`, hijau `#3fb950`, merah `#f85149` / `#ef4444`, kuning/warning `#d29922` / `#e3b341`, oranye Cloudflare `#f38020`, ungu `#bc8cff`.
- **Font Tunggal (`Ioskeley Mono`):**
  - Gunakan **hanya 1 font yaitu `Ioskeley Mono`** untuk seluruh UI, tabel, badge, inspector, dan log.
  - Embed file `.ttf` di `src/DomaiNation.App/Assets/Fonts/` sebagai `AvaloniaResource` agar 100% offline-portable.
- **Ikon UI & Ikon Aplikasi:**
  - Gunakan ikon SVG Hugeicons (free Stroke Rounded, 1.5px) yang di-embed lokal di `src/DomaiNation.App/Assets/Icons/` dan di-render melalui class `HugeIcon` (`Controls/HugeIcon.cs`).
  - Ikon aplikasi (`src/DomaiNation.App/Assets/icon.ico` multi-size 16/24/32/48/64/128/256px dan `appicon.png`) dibuat secara programatik lewat `scripts/generate-icon.ps1`. **Jangan gunakan logo dari `D:\img`.**
- **Notifikasi & Modal:**
  - **Dilarang keras** menggunakan `MessageBox` atau dialog bawaan OS/Avalonia.
  - Gunakan **in-app toast** (tanpa pernah membocorkan plaintext token) untuk info/sukses/error, dan **custom modal overlay** (`ModalOverlaysView`, `Grid.Row="0" Grid.RowSpan="2"`, backdrop `#B806080C`) untuk form & konfirmasi destruktif.
- **Self-Updater Terverifikasi SHA-256:**
  - Cek rilis terbaru dari GitHub Releases (`aozora-kenzu/DomaiNation`), tampilkan badge update di topbar, unduh `.exe` atau `.zip` portable (dengan `HttpClient` ber-timeout panjang), verifikasi hash `.sha256` sebelum mengganti binary via retry-safe updater script, dan restart otomatis.

---

## 7. Build Script, Keamanan & File Wajib

- **`build.bat` (Root Project — Wajib):**
  - Format **ASCII-only + CRLF** (kompatibel PowerShell 5.1 dan PowerShell 7).
  - Urutan eksekusi:
    1. Jalankan `dotnet test` (gagal jika ada test error).
    2. Publish single-file self-contained `win-x64` ke `dist\win-x64\DomaiNation.exe`.
    3. Generate file checksum `dist\win-x64\DomaiNation.exe.sha256`.
    4. Tampilkan pesan ringkasan dan akhiri dengan `pause` (baik saat sukses maupun saat error agar terlihat jika di-double-click).
  - Jika memakai helper `scripts\publish.ps1`, pastikan juga ASCII-only + CRLF.
- **Keamanan & `.gitignore`:**
  - **Jangan pernah commit secret**, token Cloudflare asli, file `data/`, `*.db`, `.env`, atau `settings.json` asli.
  - `.gitignore` wajib mengecualikan: `bin/`, `obj/`, `dist/`, `data/`, `*.user`, `*.suo`, `.vs/`, `.env`, `RELEASE_NOTES.md`.
- **File Wajib di Root:**
  - `README.md`, `CHANGELOG.md`, `LICENSE` (MIT), `.gitignore`, `build.bat`, `.github/workflows/ci.yml`, `.github/workflows/release.yml`.

---

## 8. Identitas Developer & Metadata Default

Gunakan metadata permanen berikut untuk bagian *About*, `.csproj` (`Authors`, `Company`, `Copyright`, `PackageProjectUrl`), `LICENSE`, dan `README.md`:

- **Developer:** `Aozora Kenzu`
- **Organization:** `AKZ Team`
- **Email:** `aozora@botsec.dev`
- **Website:** `https://botsec.dev`
- **Telegram:** `https://t.me/AozoraKZ`
- **GitHub:** `https://github.com/aozora-kenzu`
- **License:** `MIT License (Copyright © 2026 Aozora Kenzu / AKZ Team)`

---

## 9. Dokumentasi (`CHANGELOG.md` & `README.md`) & GitHub Workflows

- **Bahasa Dokumentasi:** `CHANGELOG.md` dan `README.md` wajib ditulis dalam **Bahasa Inggris**.
- **Aturan `CHANGELOG.md` (Keep a Changelog + SemVer):**
  - Bagian `[Unreleased]` selalu berada di paling atas di bawah judul.
  - Setiap rilis memakai format `## [X.Y.Z] - YYYY-MM-DD` diikuti satu baris headline singkat (maksimal 80 karakter), lalu sub-heading `Added`, `Changed`, `Fixed`, `Removed`, `Security` seperlunya.
  - Saat rilis, pindahkan entri `[Unreleased]` ke section versi baru dan buat juga file snapshot per versi `CHANGELOG_vX.Y.Z.md` (jangan hapus file snapshot versi sebelumnya).
  - Nomor versi harus sinkron di `.csproj` (`Version`), `CHANGELOG.md`, dan `README.md`.
- **Aturan `README.md` (Standar `UniDevUI-Portable`):**
  - H1: `DomaiNation v1 (vX.Y.Z)` + tagline bold 1 baris + baris stack (`.NET 10 + Avalonia UI 12, Zero WebView2, Zed-style layout with GitHub Dark theme & IoskeleyMono font`).
  - Shields.io badges: Latest Release, Platform (`Windows 10/11 x64`), Stack (`.NET 10 | Avalonia 12`), License (`MIT`), Downloads.
  - Screenshots table 2 kolom (`docs/screenshots/`), Overview, Highlights, Feature Matrix (Multi-Account Tokens, DNS, SSL/Security, Zero Trust & Tunnels, Rules), Portable Setup & `data/` Directory Layout, Build & Test (`build.bat`), Solution Architecture tree, Support & Links, dan License.
- **GitHub Actions Workflows:**
  - `.github/workflows/ci.yml`: Trigger pada `push` dan `pull_request` ke `main`. Jalankan `dotnet restore`, `dotnet build -c Release`, dan `dotnet test -c Release`.
  - `.github/workflows/release.yml`: Trigger **hanya** pada tag `v*.*.*`. Jalankan build + test, publish `DomaiNation.exe` + archive `.zip` + `.sha256`, ekstrak release notes dari `CHANGELOG.md` ke `RELEASE_NOTES.md` (gagalkan jika section tidak ada atau headline > 80 karakter), lalu rilis via `softprops/action-gh-release@v2` (`body_path: RELEASE_NOTES.md`, `generate_release_notes: false`). Jangan lampirkan file `.md` ke release assets.
- **Git & Release:**
  - Identitas Git: `user.name = "Aozora Kenzu / AKZ Team"`, `user.email = "aozora@botsec.dev"`.
  - Lakukan `git push`, `git tag`, atau pembuatan release **hanya jika user meminta secara eksplisit**.
