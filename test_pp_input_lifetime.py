"""Run with the embedded interpreter: test_pp_input_lifetime.py <runtime>."""
import io
import sys
from pathlib import Path
from types import SimpleNamespace

runtime = Path(sys.argv[1]).resolve()
sys.path.extend([str(Path(__file__).resolve().parent), str(runtime / 'site')])
import pp_ocr_worker as worker
from PIL import Image

with io.BytesIO() as buf:
    Image.new('RGBA', (16, 9), (2, 8, 24, 0)).save(buf, 'PNG')
    payload = buf.getvalue()

class Input:
    def read(self, limit):
        assert limit == worker.MAX_PNG + 1
        return payload

class StopProbe(Exception):
    pass

refs = sys.getrefcount(payload)
def engine(root):
    assert sys.getrefcount(payload) == refs, 'encoded PNG still live at engine startup'
    return None

def collect(image, engine):
    assert image.mode == 'RGB' and image.size == (16, 9)
    assert image.getpixel((0, 0)) == (255, 255, 255)
    raise StopProbe

sys.stdin = SimpleNamespace(buffer=Input())
worker.engine_for, worker.collect = engine, collect
try:
    worker.main()
except StopProbe:
    print('PASS: bounded encoded input released before inference, transparent pixels remain white')
else:
    raise AssertionError('collect not reached')
