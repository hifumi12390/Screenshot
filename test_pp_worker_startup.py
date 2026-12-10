"""Launch with the embedded OCR python, not the host's Python."""
import struct
import subprocess
import zlib
import sys
from pathlib import Path

root = Path(__file__).resolve().parent
runtime = Path(sys.argv[1]).resolve()
worker = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else root / 'pp_ocr_worker.py'
def chunk(kind, body):
    return struct.pack('>I', len(body)) + kind + body + struct.pack('>I', zlib.crc32(kind + body))

blank = (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 160, 80, 8, 2, 0, 0, 0))
         + chunk(b'IDAT', zlib.compress((b'\0' + b'\xff' * 480) * 80)) + chunk(b'IEND', b''))
# Exercise the actual main/exit path, not a separate validation helper.
probe = '''
from pathlib import Path
import runpy, sys
worker, models = sys.argv[1:3]
sys.path.append(str(Path(models).parent / 'site'))
from rapidocr import RapidOCR
def broken(self):
    raise RuntimeError('test recognizer constructor failure')
RapidOCR._load_rec_model = broken
sys.argv = [worker, models]
runpy.run_path(worker, run_name='__main__')
'''
result = subprocess.run([sys.executable, '-I', '-B', '-c', probe, str(worker), str(runtime / 'models')],
                        input=blank, capture_output=True, timeout=30)
if (result.returncode != 1 or result.stdout or b'Screenshot OCR worker: RuntimeError' not in result.stderr):
    raise SystemExit(f'recognizer startup fault not surfaced: exit={result.returncode}, stdout={result.stdout!r}')
print('PASS blank OCR rejects a recognizer initialization failure')
