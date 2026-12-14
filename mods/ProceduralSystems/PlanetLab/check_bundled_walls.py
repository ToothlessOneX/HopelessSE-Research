"""Validate final bundled PNGs against their actual planet definitions.

Copyright (c) 2026 David Mulkey, Hopeless Engineering.
Run: python check_bundled_walls.py <mod-folder> [--report report.json]
Requires numpy; Pillow is optional but substantially speeds up older PNGs.
"""
import argparse
import json
from pathlib import Path
import xml.etree.ElementTree as ET
import numpy as np
from terrain import gen_planet_maps as G, gen_mat as M, wall_guard as W

__author__ = 'David Mulkey, Hopeless Engineering'


def read(path):
    try:
        from PIL import Image
    except ImportError:
        return M.read_png16(str(path))
    with Image.open(path) as img:
        # PNG header, rather than Pillow's decoded mode, is the format authority.
        header = path.read_bytes()[:26]
        if header[:8] != b'\x89PNG\r\n\x1a\n' or header[24:26] != bytes((16, 0)):
            raise ValueError('Expected 16-bit grayscale PNG: ' + str(path))
        return np.array(img, dtype=np.uint16)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('mod', type=Path)
    p.add_argument('--report', type=Path)
    a = p.parse_args()
    records, failed = {}, False
    definitions = ET.parse(a.mod / 'Data/ProcSys_PlanetGenerators.sbc')
    for d in definitions.getroot().findall('Definition'):
        name, hp = d.findtext('FolderName'), d.find('HillParams')
        if name is None or hp is None:
            raise ValueError('Planet definition missing FolderName or HillParams')
        if name in records:
            raise ValueError('Duplicate planet folder: ' + name)
        cube = {f: read(a.mod / 'Data/PlanetDataFiles' / name / (f + '.png'))
                   .astype(np.float64) / 65535 for f in G.FACES}
        if cube['front'].shape[0] not in G.VALID_RES:
            raise ValueError('Unsupported map resolution: ' + name)
        r = W.audit(cube, float(hp.get('Max')) - float(hp.get('Min')),
                    float(hp.get('Min')))
        records[name] = r
        bad = bool(r['bad_pixels'] or r['fin_pixels'])
        failed |= bad
        print('%s: %s, %d excessive-step pixels (%d at borders), %d narrow fins/slots' %
              (name, 'FAIL' if bad else 'PASS', r['bad_pixels'],
               r['seam_bad_pixels'], r['fin_pixels']), flush=True)
    if not records:
        raise ValueError('No planet definitions found')
    if a.report:
        a.report.write_text(json.dumps(records, indent=2), encoding='utf-8')
    return 1 if failed else 0


if __name__ == '__main__':
    raise SystemExit(main())
