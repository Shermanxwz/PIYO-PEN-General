[简体中文](README.md) | **English**

# PIYO-PEN-General · Book converter for PIYO PEN

Convert compatible `.bnl` books to `.bxl` for a PIYO PEN reading pen. The Windows app checks existing `.bxl` files and copies them as they are. **Conversion can run automatically on your PC. Writing to the pen always requires a manual import.**

| What you want to do | Where to start |
| --- | --- |
| Convert a batch and import it from Windows | [Download the source ZIP](https://github.com/Shermanxwz/PIYO-PEN-General/archive/refs/heads/main.zip), extract it and run `Install.cmd`. The installer builds the tray app with the system .NET Framework. Python is optional. |
| Convert one book or check a known output | Use the [standalone Python 3 converter](tools/convert_one.py). Add `--reference` to compare the result with a reference file or `--report` to write a JSON report. |

**Source version 1.0.0** supports Ver03, Ver04 and Ver09 headers. Conversion touches only the four bytes at offsets 184 through 187, preserves the original and checks the output with a SHA-256 readback. See the [Windows acceptance record](docs/acceptance-1.0.0.md).

---

## Architecture & Tech Stack

| Component | Implementation & Details |
| --- | --- |
| **Windows Tray Application** | C# (`src/PiyoConverter.cs`) on built-in .NET Framework + WinForms; supports silent login autostart, tray residency, and drag-and-drop / button resource import |
| **Local Installer & Compiler** | `Install.cmd` + `Install.ps1`; compiles `PiyoConverter.exe` locally, runs 16 built-in self-tests, and creates desktop & startup shortcuts |
| **Streaming Conversion Engine** | Identifies header version & parameters per file, patches only BNL bytes `184–187` (mode field) via streaming I/O, preserves originals, and verifies SHA-256 by reading back output |
| **Safe USB Drive Importer** | Auto-detects removable `PIYO PEN` drives containing the `点读课本` directory (no hardcoded drive letter), refuses import if multiple pens are connected, and enforces a ≥ 64 MiB free-space reserve |
| **Self-Tests & CLI Reference** | `src/SelfTests.cs` (16 built-in tests) + `vectors.json` (768 encoding vectors) + `tools/convert_one.py` (standalone Python 3 single-file converter) |

---

## Installation & Usage

1. Download and extract this repository ZIP to a local folder.
2. Double-click **`Install.cmd`** under your regular Windows desktop user account. It compiles the app, runs all 16 self-tests, and creates desktop and startup shortcuts.
3. Open the desktop folder **"点读资源-待转换"** and drop `.bnl` or `.bxl` files inside (extract archives first).
4. Once files finish writing (typically ~10–20 seconds), converted outputs appear in **"已转换"**; existing `.bxl` files are verified and copied without re-conversion.
5. Connect your PIYO PEN via USB, open **"小猴点读转换"**, and click **"导入点读笔"** (Import to Pen). Safely eject the USB device when complete.

> You can also drag files directly into the window or click "Add Resources". Closing the window keeps the tool running silently in the system tray (right-click the tray icon to exit). Exit any running instance before upgrading.

---

## Safety Rules

- **Minimal Byte-Level Patch**: Patches only BNL header bytes `184–187` based on verified header version markers; original source files are never modified or deleted.
- **Integrity & Conflict Guard**: Streaming read/write with SHA-256 read-back verification. Identical existing outputs are skipped; same-name files with different content fail explicitly without overwriting.
- **Bounded Folder Scanning**: Scans only the drop folder and one subfolder level (up to 3,000 files), ignoring network shares, directory junctions, and cloud placeholder files; locked files are retried automatically.
- **Explicit Hardware Write Protection**: Connecting a pen **never** triggers automatic writes; import only adds `.bxl` files into `点读课本` on a single detected `PIYO PEN` removable drive while preserving ≥ 64 MiB free space and never touching firmware, recordings, or existing books.
- **Persistent State & Bounded Logs**: Tracks processed state across restarts so unchanged files are not re-converted; rotates/caps log size.

---

## Supported Headers & Verification

| Header Marker | Handling |
| --- | --- |
| `20210926Ver03` | Parse parameters & convert BNL / verify BXL |
| `20220913Ver04` | Parse parameters & convert BNL / verify BXL |
| `20251224Ver09` | Parse parameters & convert BNL / verify BXL |

> BNL parameter `81` is explicitly excluded. Unknown versions are never guessed; reverse BXL→BNL conversion and firmware modifications are intentionally out of scope.

Verified with **18 Windows acceptance checks** including **768 independent Python encoding vectors**:
- **A381**: Byte-for-byte identical to the official `.bxl` file.
- **S100**: SHA-256 identical to a hardware-verified package.
- Full coverage of duplicates, name conflicts, locked files, unknown versions, state recovery, and missing-output recovery. See [docs/acceptance-1.0.0.md](docs/acceptance-1.0.0.md).

---

## File Locations

| Item | Default Path |
| --- | --- |
| Application binary | `%LOCALAPPDATA%\PiyoConverter` |
| Drop folder, outputs & state | `%USERPROFILE%\小猴点读转换` |
| Login autostart | Current user's Windows Startup folder shortcut |

---

## Self-Tests & Standalone Python CLI

Run the 16 built-in Windows self-tests manually in PowerShell:

```powershell
$app = Join-Path $env:LOCALAPPDATA 'PiyoConverter'
$report = Join-Path $env:TEMP 'piyo-self-test.json'
$p = Start-Process (Join-Path $app 'PiyoConverter.exe') `
  -ArgumentList ('--self-test --report "' + $report + '"') -Wait -PassThru
Get-Content -LiteralPath $report -Encoding UTF8
if ($p.ExitCode -ne 0) { throw 'Self-test failed' }
```

Standalone Python 3 single-file converter (never overwrites an existing output file):

```bash
python3 tools/convert_one.py input.bnl output.bxl --report result.json
```

---

## Uninstall & Attribution

- **Disable Autostart**: Exit from the tray icon and remove the "小猴点读转换" shortcut from your Windows Startup folder.
- **Uninstall**: Delete `%LOCALAPPDATA%\PiyoConverter` and the two desktop shortcuts; `%USERPROFILE%\小猴点读转换` is preserved so you keep full control of your source and converted files.
- **Attribution**: Conversion rules reference the publicly documented [xiaodiandu.com](https://xiaodiandu.com/) converter with an independent implementation. Official sample books are used strictly for local verification and are not distributed in this repository. Not affiliated with or endorsed by the pen manufacturer.
