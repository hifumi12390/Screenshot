"""No installation: exercise package guard failures with private fixture trees."""
import shutil
import tempfile
import unittest
from pathlib import Path

from build import ROOT, guard, stage_notices
from test_crt_package import check_user_data, managed_paths


class ReleaseGuards(unittest.TestCase):
    def test_packet(self):
        with tempfile.TemporaryDirectory(dir=guard(ROOT/'bin')) as tmp:
            work = Path(tmp)
            source = work/'source'
            stage_notices(ROOT/'installer/third-party', source)
            notice = source/'ocr/notices/supplement/Intel/ippicv_win/EULA.txt'
            archive = source/'ocr/sources/geos-3.14.1.tar.bz2'
            original = notice.read_bytes()
            def reject():
                target = work/'snapshot'
                try:
                    with self.assertRaisesRegex(ValueError, 'approved baseline'):
                        stage_notices(source, target)
                finally:
                    shutil.rmtree(target)
            notice.write_bytes(original + b'!')
            reject()
            notice.unlink()
            reject()
            notice.write_bytes(original)
            archive.rename(archive.with_suffix('.renamed'))
            reject()
            archive.with_suffix('.renamed').rename(archive)
            (source/'unreviewed.txt').touch()
            reject()

    def test_msi_target_paths(self):
        dirs = [('album', 'capture', 'ALB|Album'), ('capture', 'INSTALLDIR', 'CAP|CaPtUrEs:Source'),
                ('alias', 'INSTALLDIR', '.:src'), ('lib', 'INSTALLDIR', 'Library')]
        def check(folder, filename):
            paths = dict(managed_paths(dirs, [('component', folder)], [('file', 'component', filename)]))
            check_user_data(paths.values())
        for directory, filename in [('album', 'SHOT|one.png'), ('capture', 'two.png'), ('alias', 'SET|Settings.TXT')]:
            with self.subTest(directory=directory), self.assertRaisesRegex(AssertionError, 'MSI manages user data'):
                check(directory, filename)
        check('lib', 'settings.txt')


if __name__ == '__main__':
    unittest.main()
