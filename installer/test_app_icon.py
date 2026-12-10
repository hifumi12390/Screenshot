"""Verify exact ICO frames in the compiled PE and Windows Installer product icon."""
import ctypes as c
from ctypes import wintypes as w
from pathlib import Path
import struct
import sys

ROOT = Path(__file__).resolve().parent.parent
SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)


def bind(dll, name, result, *args):
    fn = getattr(dll, name)
    fn.restype, fn.argtypes = result, args
    return fn


def ico_frames(data):
    reserved, kind, count = struct.unpack_from('<HHH', data)
    assert (reserved, kind, count) == (0, 1, len(SIZES))
    frames = {}
    for i in range(count):
        x, y, colors, reserved, planes, bits, length, offset = struct.unpack_from('<BBBBHHII', data, 6 + 16*i)
        assert x == y and (colors, reserved, planes, bits) == (0, 0, 1, 32)
        assert offset >= 6 + 16*count and offset+length <= len(data)
        frames[x or 256] = data[offset:offset+length]
    assert tuple(sorted(frames)) == SIZES
    return frames


def pe_frames(exe):
    k = c.WinDLL('kernel32', use_last_error=True)
    ptr = c.c_void_p
    load = bind(k, 'LoadLibraryExW', ptr, w.LPCWSTR, ptr, w.DWORD)
    find = bind(k, 'FindResourceW', ptr, ptr, ptr, ptr)
    size = bind(k, 'SizeofResource', w.DWORD, ptr, ptr)
    take = bind(k, 'LoadResource', ptr, ptr, ptr)
    lock = bind(k, 'LockResource', ptr, ptr)
    free = bind(k, 'FreeLibrary', w.BOOL, ptr)
    callback_type = c.WINFUNCTYPE(w.BOOL, ptr, ptr, ptr, ptr)
    enum = bind(k, 'EnumResourceNamesW', w.BOOL, ptr, ptr, callback_type, ptr)
    module = load(str(exe.resolve()), None, 2)  # data file only; does not execute the EXE
    if not module:
        raise c.WinError(c.get_last_error())
    groups = []

    def resource(kind, name):
        h = find(module, name, kind)
        return c.string_at(lock(take(module, h)), size(module, h)) if h else b''

    @callback_type
    def collect(_module, _kind, name, _param):
        groups.append(resource(14, name))
        return True

    try:
        assert enum(module, 14, collect, None) and len(groups) == 1
        group = groups[0]
        assert struct.unpack_from('<HHH', group) == (0, 1, len(SIZES))
        frames = {}
        for x, y, colors, reserved, planes, bits, length, image_id in struct.iter_unpack('<BBBBHHIH', group[6:]):
            assert x == y and (colors, reserved, planes, bits) == (0, 0, 1, 32)
            data = resource(3, image_id)
            assert len(data) == length
            frames[x or 256] = data
        return frames
    finally:
        free(module)


def msi_read_stream(msi, query, output=None):
    api = c.WinDLL('msi')
    u = w.UINT
    pu = c.POINTER(u)
    open_db = bind(api, 'MsiOpenDatabaseW', u, w.LPCWSTR, c.c_void_p, pu)
    open_view = bind(api, 'MsiDatabaseOpenViewW', u, u, w.LPCWSTR, pu)
    execute = bind(api, 'MsiViewExecute', u, u, u)
    fetch = bind(api, 'MsiViewFetch', u, u, pu)
    read = bind(api, 'MsiRecordReadStream', u, u, u, c.c_void_p, pu)
    close = bind(api, 'MsiCloseHandle', u, u)
    db, view, record = u(), u(), u()

    def check(code):
        if code:
            raise c.WinError(code)

    chunks = []
    buf = c.create_string_buffer(1024 * 1024)
    try:
        check(open_db(str(msi.resolve()), None, c.byref(db)))
        check(open_view(db, query, c.byref(view)))
        check(execute(view, 0))
        check(fetch(view, c.byref(record)))
        while True:
            actual = u(len(buf))
            check(read(record, 1, buf, c.byref(actual)))
            if not actual.value:
                return b''.join(chunks)
            block = buf.raw[:actual.value]
            if output is None:
                chunks.append(block)
            else:
                output.write(block)
    finally:
        for handle in (record, view, db):
            if handle.value:
                close(handle)


if __name__ == '__main__':
    from test_crt_package import rows
    import msilib

    exe, msi = map(Path, sys.argv[1:])
    ico = (ROOT / 'assets/Screenshot.ico').read_bytes()
    assert ico_frames(ico) == pe_frames(exe), 'EXE icon differs from the canonical ICO'
    db = msilib.OpenDatabase(str(msi.resolve()), msilib.MSIDBOPEN_READONLY)
    assert list(rows(db, "SELECT `Value` FROM `Property` WHERE `Property`='ARPPRODUCTICON'")) == [['Screenshot.ico']]
    assert msi_read_stream(msi, "SELECT `Data` FROM `Icon` WHERE `Name`='Screenshot.ico'") == ico
    file_key, = next(r for r in rows(db, 'SELECT `File`, `FileName` FROM `File`') if r[1].endswith('|Screenshot.exe'))[:1]
    target, icon, = next(rows(db, "SELECT `Target`, `Icon_` FROM `Shortcut` WHERE `Shortcut`='AppMenu'"))
    assert target == f'[#{file_key}]' and icon == '', 'Start shortcut must inherit the EXE icon'
    print('PASS: all ICO sizes embedded byte-for-byte in PE; MSI product icon and Start shortcut match.')
