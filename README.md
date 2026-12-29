# PBAnimInspect-Studio

> **Standalone .NET 8 WPF 3D Viewer, Binary `.pbanim` (`PANM v2`) Editor, Retarget Inspector & M4A1 Azure Dragon Showcase for Point Blank (3.123 / 3.126)**

**Stack:** `.NET 8.0 Windows (WPF)` • **NuGet Dependencies:** `0 (Pure C#)` • **License:** [PBAnimInspect-Studio Non-Commercial Source-Available License v1.0](LICENSE)

**PBAnimInspect-Studio** menyatukan dua alur kerja utama untuk modding animasi senjata **Point Blank** dalam satu aplikasi desktop Windows mandiri tanpa dependensi NuGet eksternal:

1. **Inspect Studio (`InspectStudioWindow` — Startup Default):** Showcase 3D bergaya dark teal-navy untuk **M4A1 Azure Dragon** (`LOD0`), dekripsi tekstur `I3IB` (chunk 64 KB), pemutaran audio WAV `WinMM`, kontrol hotkey (`V`, `B`, `N`, `H`, `R`), serta akses cepat ke editor penuh lewat tombol **Koleksi 66**.
2. **PBAnim Studio (`MainWindow` — Editor 3-Kolom):** Viewer dan editor biner **`.pbanim` (`PANM v2`)** dengan paritas penuh terhadap `PBInspect v5.6`, ditambah slider 10 jari dan 3 engsel Butterfly interaktif, multi-step Undo/Redo (`Ctrl+Z`/`Ctrl+Y`), editor `PBInspect.ini` + viewer `PBInspect.log`, validator klip + verifikasi SHA-256 round-trip, scanner tulang `Weapon_*.i3Pack`, serta jembatan live ke **Blender (`127.0.0.1:9876`)**.

---

## Fitur Utama

### 1. Inspect Studio (`M4A1 Azure Dragon` Showcase)
* **Native Pack Extraction & `I3IB` Decode (`Core/AzureDragonPackLoader.cs`, `Core/I3TextureDecoder.cs`):** Mengekstrak submesh `LOD0` dari `Weapon_M4_AzureDragon.i3Pack` (termasuk pemisahan `AzureDragon_Dragon_LOD0` dan `AzureDragon_Magazine_LOD0`), mendekripsi payload terenkripsi per chunk `64 KB` memakai `i3pack_keys.bin`, lalu mendekode `DXT1` ke `BitmapSource`.
* **Audio `WinMM` (`Core/WavAudioPlayer.cs`):** Memutar WAV `Change`, `Reload`, dan `Remove` (normalisasi 8/16/24-bit PCM ke 16-bit) dengan toggle **Suara aktif**, preset kecepatan (`0.25x`–`2.0x`), dan zoom kamera (`R` untuk reset).
* **Kontrol Cepat:** `V` (Inspeksi 360°), `B` (Cek Magazin), `N` (Dua sisi), `H` (Azure glow), `R` (Reset kamera).

### 2. Codec Biner `.pbanim` (`PANM v2`) & SHA-256 Round-Trip
* **Struktur Terverifikasi (`Core/PbAnimCodec.cs`):**
  * **Header (16 B):** `Magic = "PANM"`, `Version = 2`, `ClipCount` (1..1024), `TotalFrames` (1..500.000).
  * **TOC (88 B / klip):** nama 64 B, `Category` (`0..13`), `IsRare`, `TwoHanded`, `Flags` (`DualSync`, `ButterflyHinge`), `Duration`, `LoopStart`, `LoopEnd`, `FrameCount`, `StartFrame`.
  * **Frame (136 B / frame):** `RightQuat`/`RightPos`, `LeftQuat`/`LeftPos`, `GripWeight`, `SpinRightQuat`/`SpinRightPivot`, `SpinLeftQuat`/`SpinLeftPivot`, 10 finger curls (`sbyte[5]` kiri & kanan), serta 3 hinge Butterfly (`Blade`, `Rear`, `Latch` skala `0.1°`).
* **Round-Trip Byte-Exact:** `PbAnimFile.VerifyRoundTrip()` memverifikasi kecocokan SHA-256 antara file asli dan hasil serialisasi ulang (terverifikasi `1.435.232 B` pada `cs2_inspect.pbanim`).
* **Import / Export JSON:** Mendukung pertukaran klip dalam format `pbanim_clip_v2`.

### 3. Retarget `v5.6` & Tabel 14 Kategori
* **Profil Exact (`Core/PbInspectRetarget.cs`):** Memetakan 14 kategori (`AssaultRifle`, `SMG`, `SniperRifle`, `ShotGun`, `MachineGun`, `HandGun`, `DualHandGun`, `Karambit`, `Knife`, `KatanaLongBlade`, `DualMelee`, `ThrowableGadget`, `BowCrossbow`, `ShieldNovelty`) beserta skala rotasi/posisi, soft-clamp `tanh`, kompensasi `liftY`, dan status `LowerSupportArm`.
* **Editor Frame & DSP:** Transformasi `Rot Scale`, `Pos Scale`, `Finger Delta`, `Mirror X`, `Smooth Ease In/Out`, `Copy Pose` / `Paste Pose`, drag batas **Loop Window** langsung di grafik kurva, serta **30-step Undo/Redo**.

### 4. Audit Aset Klien, `INI/Log`, Validator & Blender Live
* **Scanner Tulang Senjata (`Core/PbClientAssetLoader.cs`):** Membaca skeleton 56-bone `BMA2` dari `Chara_SWAT_Male.i3Pack`, menelusuri klip `APF3` (`.i3AnimPack`), dan mendeteksi pola tulang magazin pada `Weapon_*.i3Pack` (termasuk typo asli `MagazineAnimatonDummy`).
* **Tab `INI/Log`:** Membaca/menyimpan `PBInspect.ini` (dengan backup `.bak` otomatis) dan menampilkan tail `PBInspect.log`.
* **Tab `Validator`:** Mendeteksi nama klip kosong/terlalu panjang, kategori di luar `0..13`, `LoopStart >= LoopEnd`, duplikasi nama lintas kategori, quaternion non-unit/NaN, serta flag `DualSync`/`ButterflyHinge` yang belum terisi.
* **Blender Live (`Core/BlenderBridge.cs`):** Koneksi TCP JSON ke `127.0.0.1:9876` (`Ping`, `Kirim Klip` untuk membangun armature `PBAnim_Rig`, dan `Tarik Hasil` untuk mengimpor keyframe kembali).

---

## Struktur Proyek

```text
PBAnimInspect-Studio/
├── App.xaml                              # Resource, tema gelap, dan StartupUri InspectStudioWindow
├── App.xaml.cs                           # Entry point WPF
├── PBAnimStudio.csproj                   # Proyek .NET 8.0 Windows WPF (0 NuGet eksternal)
├── .gitignore
├── LICENSE                               # Lisensi non-komersial v1.0
├── README.md
├── Core/
│   ├── AzureDragonPackLoader.cs          # Ekstraktor PFN3, dekripsi chunk 64 KB, parser LOD0 I3S & WAV
│   ├── BlenderBridge.cs                  # Klien TCP JSON Blender Live (:9876)
│   ├── I3TextureDecoder.cs               # Decoder I3IB (DXT1 -> WPF BitmapSource)
│   ├── PbAnimCodec.cs                    # Codec PANM v2, SHA-256 round-trip, DSP, validator, JSON
│   ├── PbClientAssetLoader.cs            # Loader skeleton 56-bone BMA2, katalog APF3, scanner weapon pack
│   └── PbInspectRetarget.cs              # 14 kategori retarget v5.6, Euler/Quat, codec PBInspect.ini
├── Rendering/
│   ├── InspectStudioWindow.xaml          # Layout showcase M4A1 Azure Dragon
│   ├── InspectStudioWindow.xaml.cs       # Kontrol viewport, audio, hotkey V/B/N/H/R
│   └── InspectViewport3D.cs              # Viewport 3D editor PANM v2, 10 jari, hinge Butterfly, Mag [J]
└── UI/
    ├── MainWindow.xaml                   # Layout editor 3-kolom (Clip Library, Viewport, 4 Tab)
    └── MainWindow.xaml.cs                # Playback, curve scrubbing, Undo/Redo, INI/Log, Validator, Bones
```

---

## Persyaratan & Cara Build

* **OS:** Windows 10 / Windows 11 (x64)
* **SDK:** [.NET 8.0 SDK](https://dotnet.microsoft.com/) (`net8.0-windows`)
* **Opsional (untuk aset & live bridge):**
  * Folder klien Point Blank berisi `Pack\Weapon_M4_AzureDragon.i3Pack`, `Pack\Sound_Weapon_AssaultRifle_M4_AzureDragon.i3Pack`, `Pack\Chara_SWAT_Male.i3Pack`, dan `Chara\SWAT_Male\*.i3AnimPack`.
  * File `i3pack_keys.bin` (12.288 byte) di `Resources\i3pack_keys.bin` atau `D:\PointBlank Lotus\Tools\I3PackStringTool\Resources\i3pack_keys.bin` untuk dekripsi `I3IB` terenkripsi.
  * Paket `cs2_inspect.pbanim` & `PBInspect.ini` untuk mode editor penuh.
  * Addon socket Blender aktif di `127.0.0.1:9876` untuk fitur `Ping` / `Kirim Klip` / `Tarik Hasil`.

```bash
git clone <url-repo-PBAnimInspect-Studio>
cd PBAnimInspect-Studio
dotnet build -c Release
```

Output executable:

```text
bin/Release/net8.0-windows/PBAnimStudio.exe
```

---

## Catatan Teknis & Batasan

* **Backup Otomatis:** Penyimpanan `.pbanim` (termasuk `Sync File final`) dan `PBInspect.ini` membuat salinan `.bak` jika file target sudah ada.
* **Pack Varian Lama:** Sebagian pack varian senjata tidak menyimpan blok `BMA2` mentah sehingga scanner menandainya sebagai tanpa `BMA2` mentah.
* **Konversi Euler Tampilan:** Nilai `R EUL` pada mode retarget difokuskan untuk keterbacaan visual; penyimpanan biner tetap mempertahankan quaternion asli yang terverifikasi SHA-256.

---

## Kredit & Disclaimer

* **Repository:** `PBAnimInspect-Studio`
* **Atribusi Codec:** Mengacu pada fondasi dan riset `PBEmote-CustomTools` (`0xdeadcodes`).
* **Disclaimer:** *Point Blank* dan *i3Engine* adalah merek dagang milik Zepetto Co. Repository ini tidak menyertakan aset berhak cipta milik game.
