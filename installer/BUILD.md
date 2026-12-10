# Build Screenshot

Use Windows 11 x64 and Windows PowerShell. From the repository root, build the app with the .NET Framework compiler included with Windows:

```powershell
powershell.exe -NoProfile -File .\build.ps1
```

The executable is `bin/build/Screenshot.exe`. Without the bundled OCR runtime, the executable uses Windows OCR.

## Build the offline MSI

Use x64 CPython 3.11 with `msilib` and the [dynamic-CRT OpenCV build](opencv-md/README.md). Prepare the OCR runtime in `bin/release-ocr/ocr-runtime`, then set `$opencv` to the reviewed `cv2.pyd`:

```powershell
py -3.11 -B installer/prepare_runtime.py
$exe = (Resolve-Path .\bin\build\Screenshot.exe).Path
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
py -3.11 -B installer/build.py --candidate --exe $exe --exe-sha256 $hash --opencv $opencv
```

The MSI is written to `bin/release-installer/`. See the [runtime packaging notes](SYSTEM-CRT.md) for the shipped components and their notices.
