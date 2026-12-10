# OpenCV 5.1.0 for the offline OCR installer

The MSI uses a Screenshot build of `cv2.pyd`, not the binary from the `opencv-python-headless` wheel. The original wheel's Python files and license notices remain in the payload. The pinned input manifests describe upstream inputs; `third-party/system-crt/installed-runtime.sha256` describes the actual output after packaging changes. The original OpenCV wheel's Intel IPP and FFmpeg terms describe upstream components that are **not shipped as part of this replacement**.

- OpenCV source: the `opencv/` tree in [opencv-python-headless 5.1.0.95 (source distribution)](https://pypi.org/project/opencv-python-headless/5.1.0.95/#files), SHA-256 `9002add14b121b9a0d64dcaff48e5cac69a7987efcf2847f7db075c2d3b9633b`. The wrapper release is [tag 95](https://github.com/opencv/opencv-python/tree/95), whose OpenCV submodule is `e4f78fbcf1a773fbed69e14500e8b734963eb585`. OpenCV contributors: Apache-2.0. The separate wheel wrapper terms remain with the wrapper.
- Included OpenCV codec libraries: zlib 1.3.2, libpng 1.6.57 and libjpeg-turbo 3.1.2. The full license texts from the source distribution are included here. This software is based in part on the work of the Independent JPEG Group.
- OpenCV modules are linked into the Python extension; the **Microsoft CRT is not statically linked** using the OpenCV static CRT mode. `BUILD_SHARED_LIBS=OFF` is independent of `BUILD_WITH_STATIC_CRT=OFF`. The release compiles C/C++ with `/MD`, explicitly excludes the standalone static CRT libraries from default linking, and imports the system runtime. `concrt140.dll` is also required by the Windows concurrency backend. No CRT DLL, debug runtime or VC++ redistributable installer is included. The separate CPython Microsoft notice and Setup consent remain applicable.
- The build is limited to the OpenCV modules needed by local OCR (including dependencies selected by OpenCV). IPP, OpenCL, FFmpeg, video and GUI modules are not required by Screenshot's OCR worker. The app opens images independently of OpenCV; edits, UI, model weights, OCR routing and output protocol are unchanged.

## Build recipe

Use the x64 VS 2022 developer prompt (MSVC 19.43.34809 for this candidate), Python x64 3.11.9, NumPy 2.4.6, CMake 3.31.10 and Ninja 1.13.0. Verify the source archive before extracting. In `opencv/modules/python/common.cmake`, immediately after the limited-API Windows `python311.lib` to `python3.lib` substitution, add the following path normalization for the native Windows Python import library:

```cmake
    string(REPLACE "\\" "/" ${PYTHON}_LIBRARIES "${${PYTHON}_LIBRARIES}")
```

Configure the `opencv/` tree with Ninja, Release, `CMAKE_MSVC_RUNTIME_LIBRARY=MultiThreadedDLL`, `CMAKE_EXPORT_COMPILE_COMMANDS=ON`, and these options:

```text
BUILD_SHARED_LIBS=OFF BUILD_WITH_STATIC_CRT=OFF
BUILD_LIST=core,imgproc,imgcodecs,python3
BUILD_opencv_python3=ON PYTHON3_LIMITED_API=ON
BUILD_TESTS=OFF BUILD_PERF_TESTS=OFF BUILD_opencv_apps=OFF BUILD_DOCS=OFF BUILD_JAVA=OFF
WITH_FFMPEG=OFF WITH_MSMF=OFF WITH_OBSENSOR=OFF WITH_WIN32UI=OFF WITH_QT=OFF WITH_GTK=OFF
WITH_IPP=OFF WITH_OPENCL=OFF WITH_ADE=OFF WITH_ITT=OFF WITH_EIGEN=OFF
WITH_OPENEXR=OFF WITH_OPENJPEG=OFF WITH_TIFF=OFF WITH_WEBP=OFF WITH_AVIF=OFF WITH_JPEGXL=OFF
WITH_GIF=OFF WITH_SPNG=OFF WITH_HARFBUZZ=OFF WITH_JASPER=OFF
WITH_JPEG=ON WITH_PNG=ON WITH_LAPACK=OFF WITH_PROTOBUF=OFF WITH_TBB=OFF WITH_OPENMP=OFF
OPENCV_ENABLE_NONFREE=OFF
```

Set `PYTHON3_EXECUTABLE`, `PYTHON_DEFAULT_EXECUTABLE`, `PYTHON3_INCLUDE_DIR`, `PYTHON3_LIBRARY` (Python 3.11's import library) and `PYTHON3_NUMPY_INCLUDE_DIRS` to the x64 Python/NumPy environment, using forward-slash paths. Set C and C++ flags to `/experimental:deterministic` plus `/pathmap` for the Windows and forward-slash forms of the scratch root, mapped to `C:/opencv-build`. Use these Release module/shared linker flags:

```text
/NODEFAULTLIB:libcmt.lib /NODEFAULTLIB:libcmtd.lib /NODEFAULTLIB:libcpmt.lib /NODEFAULTLIB:libcpmtd.lib /NODEFAULTLIB:libucrt.lib /NODEFAULTLIB:libvcruntime.lib /PDBALTPATH:%_PDB% /Brepro
```

Before compiling, omit user-specific paths from `modules/core/version_string.inc` and normalize `OPENCV_BUILD_DIR` and `OPENCV_INSTALL_PREFIX` in generated `opencv_data_config.hpp` to `C:/opencv-build` and `C:/opencv-build/install`. Build the `opencv_python3` target; the input for packaging is `lib/python3/cv2.pyd`. Verify `/MD` in `compile_commands.json`, the system-runtime dependency list (`dumpbin /dependents`), absence of private paths, and OCR output/latency against the previous runtime. `build.py` accepts the explicitly reviewed replacement digest only; another toolchain or rebuild must be reviewed before updating that pin. No modification to the user-installed or portable OCR runtime is needed.
