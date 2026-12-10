# Screenshot for Windows x64 — installer

**Prerequisite:** Microsoft Visual C++ 2015–2022 Redistributable **x64**, version **14.44.35229.0 or newer compatible v14**. If missing, install or repair it using [Microsoft's x64 download](https://aka.ms/vs/17/release/vc_redist.x64.exe) ([Microsoft's supported versions](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)). This separate system operation may require an administrator. On an offline PC, arrange the prerequisite first. Screenshot Setup checks the x64 installation and system DLL versions; it never downloads, installs or bundles the redistributable.

Double-click the latest `Screenshot-<version>-x64.msi`, then launch **Screenshot** from Start. With the prerequisite present, this is a per-user offline installation: no elevation, separate Python installation or OCR/model download. It creates no startup item or file association and does not change Windows keyboard settings. Quit any portable copy first; only one running copy can own the capture shortcuts. Portable use is unchanged.

For new installations and upgrades, Setup displays the [terms for bundled Microsoft Distributable Code](MICROSOFT-CODE-TERMS.txt) and requires agreement before installing. The terms apply only to the Microsoft code; the other components keep their own licenses. For unattended installation, review the same terms first, then explicitly pass `SCREENSHOT_ACCEPT_MS_CODE=1` with `msiexec /i <file.msi> /qn /norestart` only if you are authorized to agree. Uninstall does not require agreement.

The installed copy lives in `%LOCALAPPDATA%\Programs\Screenshot`. The application owns `settings.txt` and the default `Captures` folder beside its EXE. An absolute custom save folder stays in effect. Quit Screenshot before updating, repairing or removing it. Updates keep this location; repair restores packaged files, not preferences. Uninstall from **Settings → Apps → Installed apps**. Settings, saved images, custom folders and other untracked files are deliberately left behind. Reinstall to reuse them, or back up and manually remove what you no longer need. Do not place a separate portable distribution in the managed installation folder.

## Optional migration (before first launch)

Nothing is imported automatically. To copy from one specific portable installation, close both copies, install the MSI, then use PowerShell (change the **last path** to the portable folder containing `Screenshot.exe`):

```powershell
$app = Join-Path $env:LOCALAPPDATA 'Programs\Screenshot'
& "$app\ocr-runtime\python.exe" -I -B "$app\migrate-portable.py" 'C:\My portable Screenshot'
```

Copies missing `settings.txt` and supported image files immediately inside `Captures`. Does not search your PC, traverse linked folders, remove originals, copy nested albums or overwrite collisions. A custom save path in the settings is preserved verbatim; files there are not enumerated or duplicated. Existing installed settings win. If settings were already created, use the application's settings to select your previous custom folder. Run again safely after resolving a partial copy. Do not change either directory while importing.

## Build from source

Use Windows 11 x64 and Windows PowerShell. The app builds with the .NET Framework compiler included in Windows; no Visual Studio installation is needed. In the repository root:

```powershell
powershell.exe -NoProfile -File .\build.ps1 -RunCaptureWorkflow
```

The result is `bin/build/Screenshot.exe`. The build runs regression tests and the optional command above adds a headless synthetic four-mode workflow. Neither updates an installed app. Copy the EXE to a separate writable folder if you want a portable installation; its OCR uses local Windows OCR when there is no PP-OCRv5 runtime. `bin/build/OcrTests.exe` exercises Windows OCR with synthetic English and Japanese input and requires those Windows OCR language components. `-RunUiTests` is optional and exercises WinForms on the current desktop.

### Full offline MSI

The MSI builder uses 64-bit CPython 3.11 with `msilib`. `prepare_runtime.py` downloads the pinned upstream inputs into `bin/ocr-downloads`, verifies their SHA-256 values and creates `bin/release-ocr/ocr-runtime/` without running the downloaded programs. It refuses to overwrite an existing release staging tree. The portable runtime is separate and is not used by the MSI builder. The upstream audit is a reference; the current MSI swaps the OpenCV extension for the [reviewed dynamic-CRT build](opencv-md/README.md). The builder requires that binary as a separate input and checks its digest. See the [OCR audit and notices](third-party/ocr/README.md) and [system runtime notes](SYSTEM-CRT.md). Do not package an installed copy or local user data.

In a clean checkout with an already verified app build:

```powershell
$exe = (Resolve-Path .\bin\build\Screenshot.exe).Path
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
py -3.11 -B installer/test_release_guards.py
py -3.11 -B installer/prepare_runtime.py
# Set $opencv to the reviewed cv2.pyd from the dynamic-CRT build.
py -3.11 -B installer/build.py --candidate --exe $exe --exe-sha256 $hash --opencv $opencv
$msi = '.\bin\release-installer\Screenshot-1.0.3-x64.msi'
py -3.11 -B installer/test_crt_package.py $msi
py -3.11 -B installer/test_app_icon.py $exe $msi
Get-FileHash -LiteralPath $msi -Algorithm SHA256
```

A successful build is not permission to redistribute it. The official system VC++ Redistributable is a separate prerequisite; omitting its loose DLLs from the MSI does not by itself establish the rights for all linked code. Keep all applicable notices and corresponding source material with any authorized distribution. Never replace an already released MSI with different bytes under the same version number.
