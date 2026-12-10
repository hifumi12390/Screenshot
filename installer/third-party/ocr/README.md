# OCR licenses and notices

This directory contains third-party license texts, attribution and corresponding source for Screenshot’s offline OCR package. See `notices/` for the full terms and `sources/` for source archives. `inputs.json` and `sources.json` identify upstream versions and downloads.

| Component | Licenses and attribution |
| --- | --- |
| CPython 3.11.9 | Python Software Foundation and contributors. The PSF license and incorporated-work notices are in [`notices/LICENSE.txt`](notices/LICENSE.txt). The [Windows binary terms](notices/supplement/CPython/crtlicense.txt) apply to the Microsoft code in that build. |
| RapidOCR and PaddleOCR models | RapidOCR is available under Apache-2.0. The PP-OCRv5 mobile detection and recognition models come from PaddleOCR and were converted to ONNX by RapidAI. The [PaddleOCR license](notices/supplement/PaddleOCR/LICENSE) and the wheel's [model notices](notices/site/rapidocr-3.10.0.dist-info/licenses/MODEL_LICENSES.md) cover the corresponding models. |
| ONNX Runtime | MIT and [third-party notices](notices/site/onnxruntime/ThirdPartyNotices.txt). Corresponding Eigen source is in `sources/`. |
| Shapely and GEOS | Shapely is BSD-3-Clause. GEOS is LGPL-2.1 and ships as separate, replaceable DLLs. The corresponding source, build instructions and licenses are included in `sources/` and `notices/`. The LGPL rights to replace those libraries and debug modifications are unaffected by the terms for Microsoft code. |
| OpenCV | The Python wrapper and the OpenCV library have separate notices. The installer’s OpenCV build and codec licenses are documented in [`installer/opencv-md`](https://github.com/hifumi12390/Screenshot/tree/main/installer/opencv-md) and installed under `third-party/opencv-md/`. The installer does not contain Intel IPP or FFmpeg. |
| NumPy and OpenBLAS | See the NumPy license tree in `notices/`, including the terms for OpenBLAS, LAPACK and the GCC Runtime Library Exception. |
| Pillow | See Pillow's license and third-party notices. This software uses the [FreeType](https://freetype.org/) project. |
| pyclipper and Clipper | pyclipper is MIT. Clipper is copyright Angus Johnson and is distributed under the Boost Software License 1.0. |
| Other Python packages | See each package’s notices in `notices/`. Corresponding source for MPL-covered files is included in `sources/` or supplied as source in the runtime. |

`distribution.sha256` and `native.tsv` describe the upstream inputs. The installer’s `third-party/system-crt/installed-runtime.sha256` lists the runtime files as shipped.
