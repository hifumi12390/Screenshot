"""Stage the optional Windows x64 OCR runtime. Run from the Screenshot repo.
Usage: python stage_ocr_runtime.py PY311 EMBED_ZIP MODEL_DIR NEW_OUTPUT
Use official Python 3.11.9 embeddable x64 ZIP and the pinned RapidOCR ONNX models.
This prepares assets, does not replace the app or change user preferences.
"""
import hashlib
from pathlib import Path
import shutil
import subprocess
import sys
import zipfile

from pp_ocr_worker import MODELS

ARCHIVE = '009d6bf7e3b2ddca3d784fa09f90fe54336d5b60f0e0f305c37f400bf83cfd3b'


def require_local(raw, *, missing=False):
    path = Path(raw).absolute()
    if path.drive.upper() != 'C:' or '..' in path.parts:
        raise ValueError('Staging requires non-linked C: paths')
    for parent in reversed((path, *path.parents)):
        if missing and parent == path:
            continue
        if parent.lstat().st_file_attributes & 0x400:
            raise ValueError('Linked paths are not supported')
    return path


def verify(path, digest):
    with path.open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != digest:
            raise ValueError('Runtime input checksum mismatch: '+path.name)


def main():
    py, archive, models = map(require_local, sys.argv[1:4])
    out = require_local(sys.argv[4], missing=True)
    verify(archive, ARCHIVE)
    for name, digest in MODELS.items():
        verify(require_local(models/name), digest)
    subprocess.run([str(py), '-I', '-c', 'import struct,sys; assert sys.version_info[:3]==(3,11,9) and struct.calcsize("P")==8'], check=True)
    out.mkdir(exist_ok=False)
    with zipfile.ZipFile(archive) as z:
        z.extractall(out)  # byte-identical pinned upstream archive
    (out/'models').mkdir()
    for name in MODELS:
        shutil.copyfile(models/name, out/'models'/name)
    subprocess.run(['uv','pip','install','--python',str(py),'--target',str(out/'site'), '--index-url', 'https://pypi.org/simple', '--only-binary', ':all:', '--link-mode', 'copy', '-r', str(Path(__file__).with_name('ocr-requirements.txt'))], check=True)
    print('Staged:',out)


if __name__=='__main__':
    main()
