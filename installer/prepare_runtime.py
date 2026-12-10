"""Reconstruct the audited OCR payload from pinned upstream archives; no installation."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import stat
import tempfile
from urllib.parse import unquote, urlsplit
from urllib.request import urlopen
from zipfile import ZipFile

from build import ROOT, guard, hashfile, stage_notices


def acquire(lock, cache):
    url = lock['url']
    name = lock.get('wheel') or unquote(PurePosixPath(urlsplit(url).path).name)
    if not name or name != Path(name).name or name in ('.', '..'):
        raise ValueError('Unsafe archive filename')
    file = guard(cache / name)
    if not file.exists():
        with tempfile.TemporaryDirectory(dir=cache) as temp:
            part = Path(temp)/'download'
            with urlopen(url, timeout=60) as response, part.open('xb') as output:
                if urlsplit(response.url).scheme != 'https':
                    raise ValueError('Non-HTTPS archive response')
                shutil.copyfileobj(response, output)
            if hashfile(part) != lock['sha256']:
                raise ValueError(f'Upstream SHA-256 mismatch: {name}')
            part.rename(file)
    if hashfile(file) != lock['sha256']:
        raise ValueError(f'Cached SHA-256 mismatch: {name}')
    return file


def members(path, wheel):
    with ZipFile(path) as archive:
        for info in archive.infolist():
            parts = info.filename.rstrip('/').split('/')
            if (any(p in ('', '.', '..') or ':' in p or '\\' in p for p in parts)
                    or stat.S_ISLNK(info.external_attr >> 16)):
                raise ValueError('Unsafe archive member')
            if info.is_dir():
                continue
            if wheel and parts[0].endswith('.data'):
                if len(parts) < 3 or parts[1] not in ('purelib', 'platlib', 'data'):
                    continue
                parts = parts[2:]
            yield '/'.join((['site'] if wheel else []) + parts), archive, info


def prepare(cache):
    build_dir = guard(ROOT/'bin')
    build_dir.mkdir(exist_ok=True)
    destination = guard(build_dir/'release-ocr'/'ocr-runtime')
    if destination.exists():
        raise FileExistsError('The release staging runtime already exists')
    destination.parent.mkdir(exist_ok=True)
    cache.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=build_dir) as temp:
        work = Path(temp)
        stage_notices(ROOT/'installer/third-party', work/'notices')
        packet = work/'notices/ocr'
        locks = json.loads((packet/'inputs.json').read_text(encoding='utf-8'))
        approved = dict(line.split('  ', 1)[::-1] for line in (packet/'distribution.sha256').read_text(encoding='utf-8').splitlines())
        output = work/'runtime'
        output.mkdir()
        archives = [locks['python'], *locks['packages']]
        models = locks['models']
        with ThreadPoolExecutor(max_workers=6) as pool:
            fetched = list(pool.map(lambda x: acquire(x, cache), archives + list(models.values())))
        written = set()

        def save(name, body):
            if name in written or hashlib.sha256(body).hexdigest() != approved[name]:
                raise ValueError(f'Conflicting or incorrect payload member: {name}')
            file = guard(output/name)
            file.parent.mkdir(parents=True, exist_ok=True)
            with file.open('xb') as stream:
                stream.write(body)
            written.add(name)

        for i, archive in enumerate(fetched[:len(archives)]):
            for name, origin, member in members(archive, i != 0):
                if name in approved:
                    save(name, origin.read(member))
        for name, file in zip(models, fetched[len(archives):]):
            save(name, file.read_bytes())
        if written != approved.keys():
            raise ValueError('Missing audited files: ' + ', '.join(sorted(approved.keys()-written)[:10]))
        output.rename(destination)
    print(f'Prepared {len(written)} verified OCR files in {destination}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--cache', type=Path, default=ROOT/'bin/ocr-downloads')
    args = parser.parse_args()
    prepare(guard(args.cache))
