"""Build the self-contained per-user Windows MSI (64-bit CPython 3.11 stdlib)."""
import argparse
import collections
import hashlib
import os
import shutil
from pathlib import Path
import tempfile
import uuid
import msilib as m
from msilib import schema, sequence
import system_crt

ROOT = Path(os.path.abspath(__file__)).parent.parent
FAMILY = uuid.UUID('a618c9e3-0635-47fe-a2bf-ce8831b2ce59')
VERSION = '1.0.3'
WORKER = '08d569663fbdb02f0d474f8a420c7e2742a3eee786a6385b5a17df859213f067'
OPENCV_MD = 'd883316721eee3d565f188806f4b09b0608dac6d5220ab7f75f8dc99ecd7270b'
OPENCV_NOTICES = ('README.md', 'OpenCV-LICENSE', 'zlib-LICENSE', 'libpng-LICENSE',
                  'libjpeg-turbo-LICENSE.md', 'README.ijg')



def guard(path):
    path = Path(os.path.abspath(path))
    if path.drive.upper() != 'C:' and not path.is_relative_to(ROOT):
        raise ValueError('Build inputs/outputs must be on C: or in this repository')
    for part in (*reversed(path.parents), path):
        try:
            if part.lstat().st_file_attributes & 1024:
                raise ValueError('Linked path: ' + str(part))
        except FileNotFoundError:
            break
    return path


def leaves(root):
    for p in sorted(guard(root).iterdir()):
        guard(p)
        if p.is_dir():
            yield from leaves(p)
        elif p.is_file():
            yield p


def hashfile(p):
    with guard(p).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def guid(key):
    return '{' + str(uuid.uuid5(FAMILY, key)).upper() + '}'


def ident(prefix, path):
    return prefix + hashlib.sha256(str(path).lower().encode()).hexdigest()[:24]


ACCEPT = 'SCREENSHOT_ACCEPT_MS_CODE'
TERMS = 'MICROSOFT-CODE-TERMS.txt'


def add_consent(add, text):
    def rtf(s):
        escaped = s.replace('\\', r'\\').replace('{', r'\{').replace('}', r'\}')
        return r'{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs19 ' + r'\par '.join(escaped.splitlines()) + '}'
    add('TextStyle', [('Body', 'Segoe UI', 9, None, 0)])
    add('Property', [('DefaultUIFont', 'Body')])
    add('Dialog', [('MicrosoftCode', 50, 50, 370, 270, 3, 'Screenshot Setup', 'Accept', 'Cancel', 'Cancel')])
    add('CheckBox', [(ACCEPT, '1')])
    add('Control', [
        ('MicrosoftCode', 'Terms', 'ScrollableText', 15, 10, 340, 191, 3, None, rtf(text), None, None),
        ('MicrosoftCode', 'Accept', 'CheckBox', 15, 207, 340, 16, 3, ACCEPT, 'I agree to the terms above.', 'Install', None),
        ('MicrosoftCode', 'Install', 'PushButton', 225, 242, 60, 18, 1, None, 'Install', 'Cancel', None),
        ('MicrosoftCode', 'Cancel', 'PushButton', 295, 242, 60, 18, 3, None, 'Cancel', 'Accept', None),
    ])
    add('ControlCondition', [('MicrosoftCode', 'Install', 'Enable', ACCEPT+'="1"'),
                             ('MicrosoftCode', 'Install', 'Disable', ACCEPT+'<>"1"')])
    add('ControlEvent', [('MicrosoftCode', 'Install', 'EndDialog', 'Return', ACCEPT+'="1"', 1),
                         ('MicrosoftCode', 'Cancel', 'EndDialog', 'Exit', '1', 1)])


# Exact 91-file v1.0.1 packet (MSI bytes; Git checkout with normalized EOLs).
PACKET_DIGESTS = {
    '5d7e2976a115bf32e2e307bd2a5121e6c9158eb532f79245386d9aab1c5620c4',
    '3b4794ff9dd0f4468fa936c485fa291c3958675e366a00134a9e7120cd97bead',
}


def stage_notices(source, target):
    source, target = guard(source), guard(target)
    if target.is_relative_to(source):
        raise ValueError('Packet snapshot cannot be inside the selected notices directory')
    entries = []
    files = []
    for p in leaves(source):
        relative = p.relative_to(source)
        dst = target/relative
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, dst)
        entries.append((relative.as_posix(), hashfile(dst)))
        files.append(dst)
    manifest = ''.join(f'{digest}  {name}\n' for name, digest in sorted(entries))
    if hashlib.sha256(manifest.encode()).hexdigest() not in PACKET_DIGESTS:
        raise ValueError('Third-party packet paths or contents differ from approved baseline')
    return files


def build(notices, dest, work, exe_path, exe_sha256, opencv_path):
    # Only read and package the private snapshot after checking the whole packet.
    packet = work/'notices'
    notices_files = stage_notices(notices, packet)
    notices = packet
    # Package the separately verified build without overwriting the live portable EXE.
    if hashfile(exe_path) != exe_sha256:
        raise ValueError('Screenshot.exe does not match the verified SHA-256')
    worker = ROOT/'pp_ocr_worker.py'
    if hashfile(worker) != WORKER:
        raise ValueError('Unexpected input: pp_ocr_worker.py')
    files = {Path('Screenshot.exe'): exe_path, Path('pp_ocr_worker.py'): worker}
    icon_path = guard(ROOT/'assets/Screenshot.ico')
    runtime = ROOT/'bin/release-ocr/ocr-runtime'
    for p in leaves(runtime):
        rel = Path('ocr-runtime') / p.relative_to(runtime)
        staged = guard(work/rel)
        staged.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(p, staged)
        files[rel] = staged
    approved = dict(line.split('  ', 1)[::-1] for line in guard(notices/'ocr/distribution.sha256').read_text(encoding='utf-8').splitlines())
    actual = {p.relative_to('ocr-runtime').as_posix(): hashfile(src) for p, src in files.items() if p.parts[0] == 'ocr-runtime'}
    if actual != approved:
        raise ValueError('Runtime subset does not match the reviewed distribution manifest')
    system_crt.prepare(files, work)
    # Replace only the verified upstream OpenCV extension; leave its Python wrapper
    # and other runtime inputs untouched. Never bundle the host CRT or upstream FFmpeg.
    cv_path = Path('ocr-runtime/site/cv2/cv2.pyd')
    patched_cv = work/'cv2-md.pyd'
    shutil.copyfile(guard(opencv_path), patched_cv)
    if cv_path not in files or hashfile(patched_cv) != OPENCV_MD:
        raise ValueError('OpenCV extension differs from the reviewed dynamic-CRT release build')
    files[cv_path] = patched_cv
    # Preserve the upstream audit and supply a separate exact installed-byte manifest.
    verified = {p.relative_to('ocr-runtime').as_posix(): hashfile(src) for p, src in files.items() if p.parts[0] == 'ocr-runtime'}
    if set(verified) != set(approved) - system_crt.EXCLUDE:
        raise ValueError('Unexpected installed runtime membership')
    manifest = work/'installed-runtime.sha256'
    manifest.write_text(''.join(f'{h}  {name}\n' for name,h in sorted(verified.items())), encoding='utf-8', newline='\n')
    files[Path('third-party/system-crt/installed-runtime.sha256')] = manifest
    for name in ('system_crt.py','SYSTEM-CRT.md'):
        files[Path('third-party/system-crt')/name] = guard(ROOT/'installer'/name)

    for p in notices_files:
        files[Path('third-party')/p.relative_to(notices)] = p
    for name in OPENCV_NOTICES:
        files[Path('third-party/opencv-md')/name] = guard(ROOT/'installer/opencv-md'/name)
    terms = guard(ROOT/'installer'/TERMS).read_text(encoding='ascii')
    term_file = work/TERMS
    term_file.write_text(terms, encoding='ascii', newline='\n')
    files[Path('third-party')/TERMS] = term_file
    files[Path('migrate-portable.py')] = guard(ROOT/'installer/migrate-portable.py')
    stage = work/'package.msi'
    db = m.init_database(str(stage), schema, 'Screenshot', guid('product:'+VERSION), VERSION, 'hifumi12390')
    def add(table, rows):
        m.add_data(db, table, rows)
    family = '{' + str(FAMILY).upper() + '}'
    add('Icon', [('Screenshot.ico', m.Binary(str(icon_path)))])
    add('Property', [('UpgradeCode', family), ('SecureCustomProperties','OLDER;NEWER;'+ACCEPT), ('ARPNOMODIFY','1'), ('ARPPRODUCTICON','Screenshot.ico')])
    add_consent(add, terms)
    si = db.GetSummaryInformation(20)
    si.SetProperty(m.PID_WORDCOUNT, 10)  # compressed + UAC/LUA package
    si.SetProperty(m.PID_PAGECOUNT, 405)
    si.Persist()
    add('Upgrade', [(family,None,VERSION,None,0,None,'OLDER'), (family,VERSION,None,None,2,None,'NEWER')])
    min_version = '14.44.35229.0'
    add('RegLocator',[('CrtRegistration',2,r'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64','Installed',18)])
    checks = [('CRT_INSTALLED','CrtRegistration')]
    for key, name in [('CRT_CXX','msvcp140.dll'),('CRT_CXX1','msvcp140_1.dll'),('CRT_VC','vcruntime140.dll'),('CRT_VC1','vcruntime140_1.dll'),('CRT_CONCRT','concrt140.dll')]:
        sig = key+'File'
        add('Signature',[(sig,name,min_version,None,None,None,None,None,None)])
        add('DrLocator',[(sig,None,'[System64Folder]',0)])
        checks.append((key,sig))
    add('AppSearch',checks)
    add('LaunchCondition', [('NOT ALLUSERS','Install for the current user only.'), ('NOT NEWER','A newer version is already installed.'), ('VersionNT64','64-bit Windows is required.'),
        ('(Installed AND REMOVE="ALL") OR (CRT_INSTALLED="#1" AND CRT_CXX AND CRT_CXX1 AND CRT_VC AND CRT_VC1 AND CRT_CONCRT)',
         'Install or repair Microsoft Visual C++ 2015-2022 Redistributable (x64), version '+min_version+' or newer, then run Screenshot Setup again: https://aka.ms/vs/17/release/vc_redist.x64.exe')])
    execute = {'FindRelatedProducts','LaunchConditions','CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','ProcessComponents','UnpublishFeatures','RemoveShortcuts','RemoveFiles','InstallFiles','CreateShortcuts','RegisterUser','RegisterProduct','PublishFeatures','PublishProduct','InstallFinalize'}
    # Costing sees the old files, but RemoveExistingProducts later removes them.
    # A higher/equal file version must not make a managed payload file disappear
    # on major upgrade. Force copying the new package's managed files only; the
    # settings and captures aren't in the File table and stay outside servicing.
    add('CustomAction', [('CopyManagedUpgradeFiles',51,'REINSTALLMODE','amus'),
                        ('RequireMsCodeConsent',19,None,'Read the Microsoft Distributable Code terms and accept them before installing Screenshot.'),
                        ('BlockAdminImage',19,None,'This package does not support administrative images.')])
    upgrade_costing = [('CopyManagedUpgradeFiles','OLDER AND NOT Installed',750)]
    add('InstallExecuteSequence', [(a,b,450 if a=='LaunchConditions' else c) for a,b,c in sequence.InstallExecuteSequence if a in execute|{'AppSearch'}] + upgrade_costing + [('RequireMsCodeConsent','NOT Installed AND '+ACCEPT+'<>"1"', 500), ('RemoveExistingProducts','OLDER',1501)])
    add('InstallUISequence', [(a,b,450 if a=='LaunchConditions' else c) for a,b,c in sequence.InstallUISequence if a in {'AppSearch','FindRelatedProducts','LaunchConditions','CostInitialize','FileCost','CostFinalize','ExecuteAction'}] + upgrade_costing + [('MicrosoftCode','NOT Installed', 1250)])
    add('AdminExecuteSequence', [('BlockAdminImage','1',1)])
    dirs = [('TARGETDIR',None,'SourceDir'), ('LocalAppDataFolder','TARGETDIR','.'), ('ProgramsDir','LocalAppDataFolder','Programs'), ('INSTALLDIR','ProgramsDir','SCRNSHOT|Screenshot'), ('ProgramMenuFolder','TARGETDIR','.')]
    did = {Path('.'): 'INSTALLDIR'}
    comp, fil, feat = [], [], []
    aliases = collections.defaultdict(set)
    def filename(path):
        short = hashlib.sha256(str(path).encode()).hexdigest()[:8].upper()
        if short in aliases[path.parent]:
            raise ValueError('Short name conflict: '+str(path))
        aliases[path.parent].add(short)
        return short+'|'+path.name
    for d in sorted({a for p in files for a in p.parents if a!=Path('.')}, key=lambda x:(len(x.parts),str(x))):
        did[d]=ident('D',d)
        dirs.append((did[d],did[d.parent],filename(d)))
    cab = m.CAB('payload.cab')
    for p, source in sorted(files.items()):
        c, f = ident('C',p), ident('F',p)
        seq, _ = cab.append(str(source),p.name,f)
        comp.append((c,guid('file:'+str(p).lower()),did[p.parent],256,None,f))
        fil.append((f,c,filename(p),source.stat().st_size,None,None,512,seq))
        feat.append(('Complete',c))
    add('Directory', dirs)
    add('Feature',[('Complete',None,'Screenshot','App and offline OCR',1,1,'INSTALLDIR',0)])
    add('Component', comp); add('File',fil); add('FeatureComponents',feat)
    exe = Path('Screenshot.exe')
    add('Shortcut',[('AppMenu','ProgramMenuFolder','SCRNSHOT|Screenshot',ident('C',exe),'[#'+ident('F',exe)+']',None,'Screenshot',None,None,None,1,'INSTALLDIR')])
    print('Compressing',len(files),'files;',len(notices_files),'notices',flush=True)
    tempfile.tempdir = str(work)
    cab.commit(db)
    del db, si
    os.replace(stage, guard(dest))
    print(str(dest),hashfile(dest),flush=True)


if __name__ == '__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--exe', type=Path, required=True, help='Verified Screenshot.exe from build.ps1')
    ap.add_argument('--exe-sha256', required=True, help='SHA-256 of the verified executable')
    ap.add_argument('--opencv', type=Path, required=True, help='Reviewed OpenCV extension from the dynamic-CRT build')
    ap.add_argument('--notices', type=Path, default=ROOT/'installer/third-party')
    ap.add_argument('--candidate', action='store_true', help='Write to the dedicated test area instead of dist/release')
    args = ap.parse_args()
    area = guard(ROOT/'bin/release-installer'); area.mkdir(parents=True, exist_ok=True)
    out = area if args.candidate else guard(ROOT/'dist/release'); out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=area) as scratch:
        build(guard(args.notices.absolute()), out/f'Screenshot-{VERSION}-x64.msi', Path(scratch),
              guard(args.exe.absolute()), args.exe_sha256.lower(), guard(args.opencv.absolute()))
