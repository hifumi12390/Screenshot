"""Compare the final MSI's actual cabinet member with the approved EXE; never install it."""
import argparse
import hashlib
import msilib
import os
from pathlib import Path
import re
import subprocess
import tempfile

from build import guard, ROOT
from test_crt_package import payload, rows


def verify(msi, exe, seven_zip):
    db = msilib.OpenDatabase(str(guard(msi)), msilib.MSIDBOPEN_READONLY)
    members = [key for key, path in payload(db).items() if path.casefold() == 'screenshot.exe']
    cabinets = list(rows(db, 'SELECT `Cabinet` FROM `Media`'))
    if len(members) != 1 or not re.fullmatch(r'F[0-9a-f]{24}', members[0]) or cabinets != [['#payload.cab']]:
        raise ValueError('Unexpected package layout')
    with tempfile.TemporaryDirectory(dir=guard(ROOT/'bin')) as work:
        cabinet = Path(work)/'payload.cab'
        with cabinet.open('xb') as f:
            subprocess.run([seven_zip, 'x', '-tcompound', '-so', str(guard(msi)), 'payload.cab'], stdout=f, check=True)
        body = subprocess.check_output([seven_zip, 'x', '-tcab', '-so', str(cabinet), members[0]])
    actual = hashlib.sha256(body).hexdigest()
    if not body or actual != hashlib.sha256(guard(exe).read_bytes()).hexdigest():
        raise ValueError('Packaged Screenshot.exe differs from approved binary: '+actual)
    print('PASS final MSI cabinet Screenshot.exe SHA-256:', actual)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('msi', type=Path); p.add_argument('exe', type=Path)
    p.add_argument('--seven-zip', type=Path, default=Path(os.environ['ProgramFiles'])/'7-Zip/7z.exe')
    a = p.parse_args(); verify(a.msi, a.exe, a.seven_zip)
