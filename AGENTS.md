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

## 6. Standar UI/UX Desktop (Layout `UniDevUI-Portable` + Tema GitHub Dark)

Struktur layout desktop **wajib mengikuti arsitektur Zed Dock 3-Kolom milik `aozora-kenzu/UniDevUI-Portable`**, dipadukan dengan palet warna ketat **GitHub Dark**:

- **Kerangka Utama Window (`RowDefinitions="38,*,26"`):**
  1. **Slim 38px Frameless Custom Titlebar (`Grid.Row="0"`):**
     - `ExtendClientAreaToDecorationsHint="True"`, `ExtendClientAreaChromeHints="NoChrome"`, tanpa header bawaan OS.
     - **Kiri:** Badge ikon aplikasi (`22x22`), nama aplikasi (`DomaiNation v1`), separator `>`, breadcrumb halaman aktif (`ActiveBreadcrumb`), serta **Active Account Switcher** (dropdown/pill untuk berpindah akun Cloudflare secara instan).
     - **Kanan:** Tombol toggle panel kanan (`Inspector` / `Hide Inspector`), badge notifikasi update (jika versi baru tersedia di GitHub Releases), dan tombol kontrol window kustom (`─`, glyph Maximize/Restore, `✕`).
  2. **3-Column Zed Dock Workspace (`Grid.Row="1" ColumnDefinitions="74,*,Auto"`):**
     - **Kolom 0 — Left 74px Activity Rail (`Width="74"`):**
       - Navigasi vertikal berisi ikon Hugeicons Stroke Rounded (`16x16`) + label kecil (`FontSize="10"`), dengan item utama di atas dan `Settings` menempel di bagian paling bawah (`RowDefinitions="*,Auto"`):
         1. `Home` — Dashboard Overview (4-column KPI strip: Active Accounts, Total Zones, DNS Records, Active Tunnels + tombol Quick Sync / Check Update).
         2. `Domains` — Daftar Zones/Domain, status (`Active`, `Pending`, `Moved`), paket, Nameservers, filter & pencarian.
         3. `DNS` — Tabel master DNS Records (`A`, `AAAA`, `CNAME`, `TXT`, `MX`, `NS`, `SRV`, `CAA`, `PTR`), toggle Proxied/DNS Only, TTL, import/export JSON & BIND.
         4. `Tunnels` — Cloudflare Zero Trust Tunnels (`cfd_tunnel`), status connector, Public Hostname / Ingress Routes, serta kontrol jalankan/hentikan `cloudflared.exe` lokal.
         5. `SSL & Sec` — Mode SSL/TLS (`Off`, `Flexible`, `Full`, `Full (Strict)`), `Always Use HTTPS`, `Automatic HTTPS Rewrites`, `Development Mode`, `Under Attack Mode`, dan **Purge Cache**.
         6. `Rules` — Single Redirects / Page Rules & utilitas cek propagasi DNS (`DoH` / `nslookup`).
         7. `Accounts` — Manajemen multi-akun Cloudflare API Token (tambah token, auto-verify, masking `cf_••••••••xxxx`, detail izin/scope, hapus akun).
         8. `Logs` — Halaman penuh Activity & API/Tunnel Logs yang bisa dicari & difilter berdasarkan level (`INFO`, `OK`, `WARN`, `ERROR`, `CMD`).
         9. *(Bottom-anchored)* `Settings` — Pengaturan portabel (`data/`), path `cloudflared.exe`, interval auto-refresh, cek update aplikasi, dan informasi *About* (`AKZ Team`).
     - **Kolom 1 — Center Master Workspace Pane (`RowDefinitions="*,Auto,Auto"`):**
       - **Row 0 (Main View Host):** Header halaman (judul `FontSize="16"` + subtitle + tombol aksi utama), KPI strip 4 kolom pada `Home`, serta tabel/list master dengan pemotongan teks rapi (`TextTrimming="CharacterEllipsis"`) dan seleksi baris yang terhubung ke panel Inspector kanan.
       - **Row 1 (Progress Strip — Opsional):** Bar progres tipis saat melakukan bulk sync, import DNS, atau update aplikasi.
       - **Row 2 (Collapsible Bottom Terminal / Live Log Drawer — `RowDefinitions="30,168"`):** Panel log ringkas yang bisa dibuka/tutup dari statusbar bawah; header `30px` (`LIVE LOGS` + tombol Clear + tombol Collapse) dan area log `168px` (`[Timestamp] [LEVEL] Message`) untuk memantau request Cloudflare API (token ter-masking) dan output `cloudflared`.
     - **Kolom 2 — Right 372px Docked Inspector Panel (`Width="372"`, collapsible):**
       - Header `38px` (`INSPECTOR` + tombol `✕` untuk menutup panel).
       - Menampilkan detail & form aksi kontekstual sesuai item yang dipilih di panel tengah:
         - Saat memilih **Zone**: ringkasan Zone ID, Account, Plan, Nameservers, dan tombol cepat Purge Cache / buka DNS.
         - Saat memilih **DNS Record** (atau klik `+ Add Record`): form edit inline Type, Name, Content, TTL, Priority, toggle Proxied (Orange/Grey Cloud), Comment, tombol `Save` & `Delete`.
         - Saat memilih **Tunnel**: Tunnel ID, Connector status, tombol copy `cloudflared` run token, Start/Stop local `cloudflared`, dan editor Ingress / Public Hostname.
         - Saat memilih **Account**: status verifikasi token, daftar akun/zone yang terdeteksi, tombol `Set Active`, `Verify Token`, dan `Remove`.
  3. **Full-Width 26px Bottom Zed Statusbar (`Grid.Row="2"`):**
     - **Kiri:** Indikator titik status koneksi (hijau/kuning/merah) + nama akun aktif & status token (`Connected · <AccountName>`), domain/zone terpilih, dan indikator mode portabel (`Portable · ./data`).
     - **Kanan:** Tombol toggle Terminal/Live Log Drawer (`>_ Logs ▲/▼`), info stack (`.NET 10 · Avalonia 12`), dan versi aplikasi (`v1.0.0`).
- **Persistensi Window State (Wajib):**
  - Simpan posisi, ukuran, visibilitas Inspector, visibilitas Bottom Log Drawer, dan status window (`Normal` vs `Maximized`) ke `data/window-state.json` saat window berubah/ditutup.
  - Saat aplikasi dibuka kembali setelah ditutup dalam kondisi `Maximized`, aplikasi **wajib langsung terbuka kembali dalam keadaan `Maximized`**.
- **Tema GitHub Dark Ketat (Dilarang One Dark / tema lain):**
  - Background utama aplikasi (`BgAppBrush`): `#0d1117`
  - Background titlebar / rail / statusbar (`BgChromeBrush`): `#161b22`
  - Background surface / inspector header (`BgSurfaceBrush`): `#161b22`
  - Background card / elevated (`BgCardBrush` / `BgElevatedBrush`): `#1c2128` / `#21262d`
  - Background terminal log / input (`BgTerminalBrush` / `BgInputBrush`): `#010409`
  - Border utama (`BorderStrongBrush`): `#30363d`, border redup (`BorderSubtleBrush`): `#21262d`
  - Teks utama (`TextPrimaryBrush`): `#e6edf3`, teks sekunder (`TextSecondaryBrush`): `#8b949e`, teks redup (`TextMutedBrush`): `#7d8590`
  - Aksen: biru `#58a6ff` / `#2f81f7`, hijau `#3fb950` (Active / Proxied / Healthy), merah `#f85149` (Error / Delete), oranye `#d29922` (Warning / Cloudflare Proxy), ungu `#bc8cff`, kuning `#e3b341`.
- **Font Tunggal (`IoskeleyMono`):**
  - Gunakan **hanya 1 font yaitu `IoskeleyMono`** untuk seluruh UI, tabel, badge, inspector, dan log.
  - Salin file font dari `D:\Fonts\IoskeleyMono\IoskeleyMono` ke `src/DomaiNation/Assets/Fonts/` dan embed sebagai `AvaloniaResource` agar 100% offline-portable.
- **Ikon UI & Ikon Aplikasi:**
  - Gunakan ikon SVG Hugeicons (free Stroke Rounded, 1.5px) dari `D:\icons\hugeicons` (embed lokal, hindari CDN). Nama file di `Assets/Icons/` tetap dipertahankan supaya binding `IconName` di XAML stabil, sedangkan kontrol vektornya menggunakan class `HugeIcon` (`Controls/HugeIcon.cs`).
  - **Buatkan ikon aplikasi sendiri** (`src/DomaiNation/Assets/Icons/app.ico` multi-size 16/24/32/48/64/128/256px dan `app.png`) menggunakan script generator (`scripts/generate-icon.ps1`): simbol globe/network/shield bergaya Tabler di atas kotak rounded warna GitHub Dark (`#161b22` + border `#30363d` + aksen `#58a6ff` / `#f0883e`), lalu pasang ke `ApplicationIcon` di `.csproj` dan ikon `Window`. **Jangan gunakan logo dari `D:\img`.**
- **Notifikasi & Modal:**
  - **Dilarang keras** menggunakan `MessageBox` atau dialog bawaan OS/Avalonia.
  - Gunakan **in-app toast** untuk info/sukses/error, dan **custom modal overlay** (`Grid.Row="0" Grid.RowSpan="3"`, backdrop `#A6080A0E`) bergaya GitHub Dark + `IoskeleyMono` untuk konfirmasi destruktif (hapus DNS record, hapus tunnel, purge cache, hapus akun).
- **Self-Updater Terverifikasi SHA-256:**
  - Cek rilis terbaru dari GitHub Releases (`aozora-kenzu/DomaiNation`), tampilkan badge update di custom titlebar, unduh `.exe` atau `.zip` portable, verifikasi hash `.sha256` sebelum mengganti binary, dan lakukan restart aplikasi otomatis.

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
