import importlib.util
from pathlib import Path
import tempfile
import unittest


class Migration(unittest.TestCase):
    def test_copy_only_new_files_and_leave_custom_folder_untouched(self):
        script = Path(__file__).with_name('migrate-portable.py')
        self.assertTrue(script.is_file(), 'migration helper not implemented')
        spec = importlib.util.spec_from_file_location('migration', script)
        mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(mod)
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            old, new = root/'old', root/'new'
            for directory in (old, new):
                (directory/'Captures').mkdir(parents=True)
                (directory/'Screenshot.exe').touch()
            prefs = b'SaveFolder=C:\\external captures\r\n'
            (old/'settings.txt').write_bytes(prefs)
            for name in ('existing.png', 'new.jpg', 'ignore.docx'):
                (old/'Captures'/name).write_bytes(b'old')
            (new/'Captures/existing.png').write_bytes(b'new')
            mod.migrate(old, new)
            self.assertEqual((new/'settings.txt').read_bytes(), prefs)
            self.assertEqual((new/'Captures/existing.png').read_bytes(), b'new')
            self.assertEqual((new/'Captures/new.jpg').read_bytes(), b'old')
            self.assertFalse((new/'Captures/ignore.docx').exists())
            (new/'settings.txt').write_bytes(b'changed')
            mod.migrate(old, new)
            self.assertEqual((new/'settings.txt').read_bytes(), b'changed')
            self.assertEqual((old/'settings.txt').read_bytes(), prefs)


if __name__ == '__main__':
    unittest.main()
