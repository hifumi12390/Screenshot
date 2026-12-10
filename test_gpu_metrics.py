import unittest
from typing import Any
from gpu_metrics import validate_gpu


def rows(name):
    return [dict(instance=name, kind=kind, bytes=0, status=0)
            for kind in ('dedicated usage', 'shared usage')]


class TelemetryTests(unittest.TestCase):
    def test_zero_is_measured_but_missing_is_not(self):
        good: dict[str, Any] = dict(adapter=rows('device'), process=rows('pid_47_device'), nvidia=['NVIDIA fixture, 0'])
        validate_gpu(good, 47)
        validate_gpu(dict(good, process=[]), 0)
        for field, value in [('adapter', []), ('adapter', rows('device')[:1]),
                             ('process', []), ('process', rows('pid_471_device')),
                             ('process', rows('pid_47_device')[:1]),
                             ('process', [dict(r, bytes=None) for r in good['process']]),
                             ('adapter', [dict(r, status=2) for r in good['adapter']]),
                             ('nvidia', []), ('nvidia', ['NVIDIA fixture, [N/A]'])]:
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_gpu(dict(good, **{field: value}), 47)