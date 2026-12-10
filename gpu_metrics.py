"""Validate telemetry before a native harness records success. PID 0 is a no-app baseline."""
import re


def validate_gpu(g, pid):
    def counters(rows, label, expected_pid=None):
        instances = {}
        for row in rows:
            name, kind = row['instance'], row['kind'].lower()
            if (not isinstance(name, str) or not name or
                    (expected_pid and not name.lower().startswith(f'pid_{expected_pid}_')) or
                    type(row['status']) is not int or row['status'] not in (0, 1) or
                    type(row['bytes']) is not int or row['bytes'] < 0 or
                    kind in instances.setdefault(name, set())):
                raise ValueError(f'UNMEASURED: invalid {label} row')
            instances[name].add(kind)
        if not instances or any(k != {'dedicated usage', 'shared usage'} for k in instances.values()):
            raise ValueError(f'UNMEASURED: missing {label} memory counters')

    counters(g['adapter'], 'adapter')
    if pid:
        counters(g['process'], f'PID {pid}', pid)
    if not g['nvidia'] or not all(re.fullmatch(r'\s*\S.+,\s*\d+\s*', s) for s in g['nvidia']):
        raise ValueError('UNMEASURED: missing NVIDIA VRAM reading')