"""Four pinned wheel consumers must import the normal system MSVCP140 name.

The staging build modifies only the original unsigned NumPy / GEOS import-name
string. It does not modify or ship Microsoft or Intel binaries. This recipe is
also supplied beside the installed notices for reproducing the four changes.
"""
import hashlib
from pathlib import Path

NUMPY = 'msvcp140-a4c2229bdc2a2a630acdc095b4d86008.dll'
SHAPELY = 'msvcp140-0fa7eb792d3fbcf2233e4ea47e9144b9.dll'
EXCLUDE = {'vcruntime140.dll', 'vcruntime140_1.dll', 'site/numpy.libs/'+NUMPY, 'site/shapely.libs/'+SHAPELY}
# Input path: (original import, upstream SHA-256, adjusted SHA-256).
CHANGES = {
    'site/numpy/_core/_multiarray_umath.cp311-win_amd64.pyd': (NUMPY, '4fb4c5d62a6bd766eea716350eaf5396580e33cf7dc159e305488d1b7d72dad2', '9d7b45ac4cf25fd51af412ee6e8c86cd433aff6cbb17231b6d1e20c0e4a60783'),
    'site/numpy/fft/_pocketfft_umath.cp311-win_amd64.pyd': (NUMPY, 'e22ee51c9761e8cb2e153efc321d09cb656c5573488e55167f69d6e070d22466', '78545f7d1d5896cfc47f3a8e127d22e374b9ee3e28e15c5400b7d865f2e99a7e'),
    'site/shapely.libs/geos-bf067cd6ff74ee0ad5f3ff52c7ef08c9.dll': (SHAPELY, '0948bdb5c70b82e5055b55e9419b78d68372b1d0ec877277fa6e79276f6299b9', '2748d8d2993d574181aed7821af176af69dc349fed2539ab603d27e56731f0cd'),
    'site/shapely.libs/geos_c-6dd9fd915eef8a7928285416bef1e666.dll': (SHAPELY, '6e65985b30831761887de3217853a720147626b18cb41668cd2bdc43d1bcded1', '43dde94e729b05616bf25deac4fb77b87c257a794f52d36e27cac015d5f97dfb'),
}


def adjusted(name, data):
    original, before, after = CHANGES[name]
    old = original.encode('ascii') + b'\0'
    if hashlib.sha256(data).hexdigest() != before or data.count(old) != 1:
        raise ValueError('Unexpected vendor file: ' + name)
    result = data.replace(old, b'msvcp140.dll'.ljust(len(old), b'\0'))
    if hashlib.sha256(result).hexdigest() != after:
        raise ValueError('Modified file hash mismatch: ' + name)
    return result


def prepare(files, work):
    for name in EXCLUDE:
        files.pop(Path('ocr-runtime')/name, None)
    for name in CHANGES:
        key = Path('ocr-runtime')/name
        out = work/'system-crt'/name
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_bytes(adjusted(name, files[key].read_bytes()))
        files[key] = out
    for p in files:
        if p.suffix.lower() == '.dll' and p.name.lower().startswith(('vcruntime','msvcp','msvcr','concrt','ucrtbase','api-ms-win-crt')):
            raise ValueError('Unexpected CRT in package: ' + str(p))
