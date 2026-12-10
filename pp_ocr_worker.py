"""CPU OCR for Screenshot. stdin is one PNG; stdout is a bounded UTF-8 TSV frame."""
import base64
import hashlib
import io
import math
from pathlib import Path
import sys

MAX_PNG = 164 * 1024 * 1024
EDGE, MARGIN = 2560, 384
MODELS = {
    'ch_PP-OCRv5_det_mobile.onnx': '4d97c44a20d30a81aad087d6a396b08f786c4635742afc391f6621f5c6ae78ae',
    'ch_PP-OCRv5_rec_mobile.onnx': '5825fc7ebf84ae7a412be049820b4d86d77620f204a041697b0494669b1742c5',
}


def engine_for(root):
    from rapidocr import EngineType, LangDet, LangRec, ModelType, OCRVersion, RapidOCR
    paths = []
    for name, digest in MODELS.items():
        p = root / name
        with p.open('rb') as model:
            if hashlib.file_digest(model, 'sha256').hexdigest() != digest:
                raise ValueError('OCR model checksum mismatch')
        paths.append(str(p))
    params = {'Det.lang_type': LangDet.CH, 'Rec.lang_type': LangRec.CH,
              'Global.use_cls': False, 'EngineConfig.onnxruntime.use_cuda': False,
              'EngineConfig.onnxruntime.use_dml': False,
              'EngineConfig.onnxruntime.intra_op_num_threads': 2,
              'EngineConfig.onnxruntime.inter_op_num_threads': 1}
    for task, path in zip(('Det', 'Rec'), paths):
        params.update({f'{task}.model_path': path, f'{task}.engine_type': EngineType.ONNXRUNTIME,
                       f'{task}.ocr_version': OCRVersion.PPOCRV5, f'{task}.model_type': ModelType.MOBILE})
    engine = RapidOCR(params=params)
    # With the pinned RapidOCR 3.10.0, a blank image would not load the recognizer.
    engine._load_det_model()
    engine._load_rec_model()
    return engine


def tiles(width, height):
    step = EDGE - 2 * MARGIN
    dx, dy = (width if width <= EDGE else step), (height if height <= EDGE else step)
    for y in range(0, height, dy):
        for x in range(0, width, dx):
            r, b = min(width, x + dx), min(height, y + dy)
            yield (x, y, r, b), (max(0,x-MARGIN),max(0,y-MARGIN),min(width,r+MARGIN),min(height,b+MARGIN))


def box(points, area):
    x,y,r,b = area
    if len(points) != 4 or not all(math.isfinite(float(c)) for v in points for c in v):
        return None
    l,t = max(x, x+math.floor(min(p[0] for p in points))), max(y, y+math.floor(min(p[1] for p in points)))
    rr,bb = min(r,x+math.ceil(max(p[0] for p in points))),min(b,y+math.ceil(max(p[1] for p in points)))
    return (l,t,rr,bb) if l < rr and t < bb else None


def normal(text):
    return ''.join(text.split())


def collect(image, engine):
    import numpy as np
    segments = []
    for core, area in tiles(*image.size):
        x,y,r,b = core
        patch = np.asarray(image.crop(area))[:, :, ::-1].copy()  # RapidOCR ndarray is BGR
        result = engine(patch, use_cls=False, return_word_box=True)
        if not result.txts:
            continue
        if len(result.txts) != len(result.boxes):
            raise ValueError('OCR text / polygon count mismatch')
        word_lines = result.word_results or ()
        for i, (text, polygon) in enumerate(zip(result.txts, result.boxes)):
            coarse = box(polygon,area)
            if not coarse or not text.strip():
                continue
            fine = []
            for token, _, quad in (word_lines[i] if i < len(word_lines) else ()):
                bounds = box(quad,area)
                if bounds and token.strip():
                    fine.append((token,bounds))
            # Never silently drop characters when the optional per-word output cannot align.
            if not fine or normal(''.join(t for t,_ in fine)) != normal(text):
                fine = [(text,coarse)]
            accepted=[]
            source=' '.join(text.split())
            cursor=0
            for token,rect in fine:
                space=cursor==0 or source[cursor:cursor+1]==' '
                if cursor!=0 and space:
                    cursor+=1
                cursor+=len(' '.join(token.split()))
                cx,cy=(rect[0]+rect[2])/2,(rect[1]+rect[3])/2
                if x <= cx < r and y <= cy < b:
                    accepted.append((' '.join(token.split()),rect,int(space)))
            if accepted:
                segments.append((coarse,accepted))
    # Cluster horizontal rows by vertical overlap, sort by source x. Retain token order
    # inside a recognizer segment, including mixed scripts; no text is synthesized.
    rows=[]
    for rect, words in sorted(segments,key=lambda s: (s[0][1]+s[0][3],s[0][0])):
        match = None
        if rows:
            anchor=rows[-1][0]
            if min(rect[3],anchor[3])-max(rect[1],anchor[1]) > min(rect[3]-rect[1],anchor[3]-anchor[1])/2:
                match=rows[-1][1]
        if match is None:
            match=[]
            rows.append((rect,match))
        match.append((rect[0],words))
    words=[]
    for line,(_,group) in enumerate(rows):
        for _,seq in sorted(group,key=lambda chunk:chunk[0]):
            for text,rect,space in seq:
                words.append((line,*rect,space,text))
    if len(words)>100000 or sum(len(w[-1]) for w in words)>1000000:
        raise ValueError('OCR output exceeded bounds')
    return words


def read_image():
    # Only the composited RGB image is needed during model loading and inference.
    from PIL import Image
    data=sys.stdin.buffer.read(MAX_PNG+1)
    if not data or len(data)>MAX_PNG:
        raise ValueError('Invalid input size')
    with Image.open(io.BytesIO(data), formats=['PNG']) as source:
        w,h=source.size
        if max(w,h)>16384 or w*h>40_000_000:
            raise ValueError('Image exceeds OCR dimensions')
        # Keep the same alpha semantics as the Windows recognizer.
        rgba=source.convert('RGBA')
        image=Image.new('RGB',(w,h),'white')
        image.paste(rgba,mask=rgba.getchannel('A'))
        rgba.close()
    return image


def main():
    root = Path(sys.argv[1])
    sys.path.append(str(root.parent / 'site'))
    with read_image() as image:
        engine=engine_for(root)
        words=collect(image,engine)
    out=sys.stdout.buffer
    out.write(b'SCREENSHOT-PP-OCR-2\n')
    for *fields,text in words:
        prefix='\t'.join(map(str,fields)).encode('ascii')
        out.write(prefix+b'\t'+base64.b64encode(text.encode('utf-8'))+b'\n')
    out.write(b'END\n')
    out.flush()


if __name__=='__main__':
    try:
        main()
    except Exception as exc:
        # Do not surface screenshot text, raw worker output or local paths to the UI/logs.
        print('Screenshot OCR worker: '+type(exc).__name__, file=sys.stderr)
        sys.exit(1)
