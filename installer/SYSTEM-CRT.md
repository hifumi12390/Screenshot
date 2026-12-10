# Windows runtime and packaging

Screenshot uses the [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe), version 14.44.35229.0 or later in the v14 series. The installer does not include the redistributable or its DLLs.

`installed-runtime.sha256` lists the OCR runtime files in the installer. The [OpenCV build](opencv-md/README.md) links to the system runtime. Its notices and build instructions are installed in `third-party/opencv-md/`.

Two NumPy modules and two GEOS libraries use `msvcp140.dll` in place of the wheel-specific import name. The change is limited to the import name; [system_crt.py](system_crt.py) records the files, hashes and transformation. The GEOS DLLs remain separately replaceable under their installed filenames. Their LGPL terms and corresponding sources are in `third-party/ocr/`.
