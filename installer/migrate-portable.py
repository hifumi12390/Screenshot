"""Copy missing portable settings and top-level captures. Never run automatically."""
from pathlib import Path
import ctypes
import os
import shutil
import sys
import uuid


def checked(path):
    path = Path(os.path.abspath(path))
    device = ctypes.create_unicode_buffer(2048)
    if (len(path.drive) != 2 or not ctypes.windll.kernel32.QueryDosDeviceW(path.drive, device, len(device))
            or not device.value.casefold().startswith('\\device\\harddiskvolume')):
        raise ValueError('Select a supported local folder.')
    for part in (*reversed(path.parents), path):
        try:
            attributes = part.lstat().st_file_attributes
        except FileNotFoundError:
            break
        if attributes & 0x400:
            raise ValueError('Linked paths are not supported: ' + str(part))
    return path


def migrate(source, destination):
    source, destination = map(checked, (source, destination))
    if source == destination or source in destination.parents or destination in source.parents:
        raise ValueError('Select a separate portable installation.')
    if not all(checked(p/'Screenshot.exe').is_file() for p in (source, destination)):
        raise ValueError('Both folders must contain Screenshot.exe.')
    pairs = [(source/'settings.txt', destination/'settings.txt')]
    images = checked(source/'Captures')
    if images.is_dir():
        pairs.extend((p, destination/'Captures'/p.name) for p in images.iterdir()
                     if p.suffix.lower() in {'.png', '.jpg', '.jpeg', '.gif', '.bmp', '.tif', '.tiff', '.webp'})
    copied = skipped = 0
    for src, dst in pairs:
        if not checked(src).is_file():
            continue
        if checked(dst).exists():
            skipped += 1
            continue
        dst.parent.mkdir(exist_ok=True)
        tmp = dst.parent/('migration-' + uuid.uuid4().hex + '.tmp')
        with tmp.open('xb') as out:
            try:
                with src.open('rb') as inp:
                    shutil.copyfileobj(inp, out)
            except BaseException:
                out.close()
                tmp.unlink()
                raise
        try:
            # Windows rename refuses an existing destination, including races.
            tmp.rename(dst)
            copied += 1
        except FileExistsError:
            skipped += 1
        finally:
            tmp.unlink(missing_ok=True)
    return copied, skipped


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit('Usage: migrate-portable.py "C:\\path to portable Screenshot"')
    copied, skipped = migrate(sys.argv[1], Path(__file__).absolute().parent)
    print(f'Copied {copied}; kept {skipped} existing file(s).')
