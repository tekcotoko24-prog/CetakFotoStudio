# CetakFoto Studio (Windows Desktop)

Aplikasi cetak foto presisi untuk Windows (WPF .NET) yang mendukung ganti latar foto, susun manual & otomatis, ukuran pas foto/R-size/custom, margin per canvas, ekstensi template terpisah (Polaroid, Instax, Vintage, dll.), outline/tanpa outline, dan cetak langsung ke printer.

## Fitur Utama

1. **Ganti Latar Foto**
   - Warna siap pakai: Merah pas foto (`#D92B2B`), Biru pas foto (`#0E4D92`), Merah terang, Biru terang, Putih, Abu studio, Hijau, **Transparan (PNG)**, atau warna custom.
   - **Mesin Cepat Studio (Offline)**: bekerja langsung tanpa unduhan menggunakan sampling tepi adaptif, flood-fill, pelindung area wajah tengah, feather, dan pengurang halo warna.
   - **Mesin AI Portrait (ONNX U2-Netp — opsional)**: dapat diunduh sekali (~4.5 MB) langsung dari dialog **Ganti Latar** atau impor file `.onnx` lokal untuk foto dengan latar kompleks.
2. **Ukuran Custom**
   - Input ukuran foto bebas dalam satuan **cm**, **mm**, atau **in** dan dapat disimpan ke daftar preset.
3. **Susun Manual Foto**
   - Drag & drop di atas canvas, garis bantu **Snap** otomatis ke margin dan foto lain.
   - Tarik sudut kotak untuk ubah ukuran (**Shift** untuk kunci rasio).
   - Tombol panah keyboard untuk geser presisi 1 mm (**Shift+Panah** = 5 mm), `Delete` hapus, `Ctrl+D` duplikat.
   - Putar 90°, Flip horizontal, Bawa ke Depan / Kirim ke Belakang, dan pengaturan framing (Cover/Contain, Zoom, Geser X/Y).
4. **Susun Foto Otomatis**
   - **Pas Foto (cm)**: `2×3` (2.0×3.0 cm), `3×4` (3.0×4.0 cm), `4×6` (4.0×6.0 cm).
   - **Ukuran R** *(menggunakan nilai metrik terbulat dari [Austin Gallery Photo Print Sizes Chart](https://www.austingallery.org/blog/photo-print-sizes-chart) untuk ukuran yang tercantum di chart tersebut, dan standar lab R-size untuk ukuran lainnya)*:
     - `2R (Wallet)` — 2.5×3.5" (`6.4 × 8.9 cm`) — Austin Gallery
     - `3R` — 3.5×5" (`8.9 × 12.7 cm`) — Austin Gallery
     - `4R` — 4×6" (`10.2 × 15.2 cm`) — Austin Gallery
     - `5R` — 5×7" (`12.7 × 17.8 cm`) — Austin Gallery
     - `6R` — 6×8" (`15.2 × 20.3 cm`) — Standar R-size
     - `8R` — 8×10" (`20.3 × 25.4 cm`) — Austin Gallery
     - `8RW / A4` — 8×12" (`20.3 × 30.5 cm`) — Austin Gallery *(kertas A4 = 21.0×29.7 cm)*
     - `10R` — 10×12" (`25.4 × 30.5 cm`) — Standar R-size
     - `10RW` — 10×15" (`25.4 × 38.1 cm`) — Standar R-size
     - `12R` — 12×15" (`30.5 × 38.1 cm`) — Standar R-size
     - `12RW` — 12×18" (`30.5 × 45.7 cm`) — Austin Gallery
     - Bonus: `Square 5×5"` (`12.7 × 12.7 cm`), `11×14"` (`27.9 × 35.6 cm`) — Austin Gallery
   - Mode **Sesuai jumlah salinan tiap foto** atau **Isi penuh 1 halaman**, jarak antar foto (cm), rotasi otomatis agar muat lebih banyak, dan pembuatan multi-halaman otomatis.
   - Fitur **Rapikan Ulang Foto di Canvas** untuk menyusun ukuran campur.
5. **Margin Setiap Canvas**
   - Setiap halaman canvas memiliki pengaturan margin independen: **Atas, Bawah, Kiri, Kanan (cm)** dengan garis panduan margin di layar.
6. **Ekstensi Template Terpisah (Polaroid, dll.)**
   - Template disimpan terpisah sebagai file `*.template.json` di folder `Templates\` (bawaan) dan `%AppData%\CetakFotoStudio\Templates\` (ekstensi pengguna).
   - Bawaan: Polaroid Classic, Polaroid Mini (Instax), Polaroid Square, Polaroid Wide, Polaroid Hitam Elegan, Vintage Double Line, Mat Putih Minimalis.
   - Melalui **Ekstensi Template**, Anda bisa **Impor**, **Ekspor**, **Buat Baru**, **Edit langsung dengan pratinjau**, atau menambah overlay PNG.
7. **Cetak Langsung & Ekspor 300 DPI**
   - Tekan **Cetak Sekarang (`Ctrl+P`)** untuk cetak presisi skala fisik 1:1 ke printer Windows (bisa halaman aktif atau semua halaman), lengkap dengan opsi **Garis Potong (Crop Marks)**.
   - **Ekspor 300 DPI** menyimpan halaman canvas sebagai JPG atau PNG siap cetak lab.
8. **Outline & Tanpa Outline**
   - Pilih **Tanpa Outline** atau **Dengan Outline** (Solid, Dashed/Putus-putus, Dotted/Titik-titik), atur ketebalan (mm) dan warna, serta tombol **Terapkan Outline ke Semua Foto di Halaman**.
9. **Ukuran Canvas Fleksibel**
   - Pilihan kertas: **A4** (21×29.7 cm), **A5** (14.8×21 cm), **A3** (29.7×42 cm), **Folio / F4** (21.5×33 cm), dan **Custom** (simpan preset sendiri), plus **Portrait / Landscape**.
10. **Container / Frame — Clipping Mask (mirip PowerClip CorelDRAW)**
    - Klik **`▭ + Frame ▾`** di toolbar atas untuk menambahkan Container/Frame kosong berbentuk **Persegi, Membulat (Rounded), Lingkaran/Oval, Hati (Heart), Bintang (Star), Segi Enam (Hexagon), Belah Ketupat (Diamond), atau Lengkung (Arch)**.
    - Tarik foto langsung dari Windows Explorer ke atas Frame, atau klik **`→ Frame`** di Galeri Foto / **`Pasang dari Galeri`**.
    - **Edit Isi Frame (PowerClip Mode)**: klik **`✂ Edit Isi Frame (PowerClip)`**, klik kanan menu, atau **`Ctrl + Klik`** langsung pada foto/frame. Saat mode aktif, bagian foto di luar Frame tampil transparan sebagai panduan — seret foto untuk geser bebas, tarik sudut atau scroll mouse untuk zoom, gunakan panah keyboard untuk geser presisi, lalu tekan **`Enter`** / **`Esc`** (atau klik di luar) untuk selesai.
    - Mendukung **Putar Isi Foto** independen, **Keluarkan Foto dari Frame (Extract)**, **Kosongkan Frame**, **Reset Posisi Isi**, serta **Outline** yang mengikuti bentuk vektor Frame (juga berfungsi di dalam jendela foto template Polaroid).
11. **Full Size Windows + Minimize, Maximize/Restore, Close**
    - Aplikasi langsung terbuka dalam mode **Full Size (Maximized)** dan dilengkapi tombol **Minimize (`─`)**, **Maximize/Restore (`□ / ❐`)**, dan **Close (`✕`)** pada title bar kustom yang tetap aman terhadap taskbar Windows.
12. **Undo & Redo (`Ctrl+Z` / `Ctrl+Y`)**
    - Mendukung riwayat hingga 50 langkah untuk semua aksi canvas & halaman (geser, resize, putar, hapus, duplikat, susun otomatis, ganti latar, outline, margin, ukuran canvas, template Polaroid, dan edit isi Frame/PowerClip).

## Menjalankan Aplikasi

```powershell
dotnet run --project CetakFotoStudio.csproj -c Release
```
Atau jalankan langsung hasil build:
`bin\Release\net11.0-windows\CetakFotoStudio.exe`
