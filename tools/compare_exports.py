"""Compare the export tables of our shim DLLs with the real SDK DLLs (names and ordinals must be identical).

usage (from the repository root, after shim\\build.ps1):
    python tools\\compare_exports.py "<folder with the SDK's PacDrive64.dll and PacDrive32.dll>"

One difference is known and intended: the compiled SDK DLLs carry an accidental C++-named export of Pac64UpdateFirmware
(the function is declared in the SDK's PacDrive.h but is not in its PacDrive.def, and the header has no extern "C").
No program can reach it by its plain name, and a firmware update means nothing for a virtual device, so the shim leaves it out.
"""
import sys, os
sys.path.insert(0, os.path.dirname(__file__))
from pe_exports import read_exports

# C++-mangled names that exist in the real DLLs only (x64: ...@@YAHH@Z, x86: ...@@YGHH@Z)
KNOWN_LEFT_OUT = ('?Pac64UpdateFirmware@@',)

if len(sys.argv) != 2:
    print(__doc__)
    sys.exit(2)

sdk = sys.argv[1]
pairs = [(r'shim\out\x64\PacDrive64.dll', os.path.join(sdk, 'PacDrive64.dll')),
         (r'shim\out\x86\PacDrive32.dll', os.path.join(sdk, 'PacDrive32.dll'))]
bad = 0
for ours, real in pairs:
    m1, e1 = read_exports(ours)
    m2, e2 = read_exports(real)
    print(f'{os.path.basename(ours)} machine 0x{m1:04x} | real machine 0x{m2:04x} | exports {len(e1)} vs {len(e2)}')
    differences = {k: v for k, v in e2.items() if e1.get(k) != v}
    known = {k: v for k, v in differences.items() if k.startswith(KNOWN_LEFT_OUT)}
    missing = {k: v for k, v in differences.items() if k not in known}
    extra = {k: v for k, v in e1.items() if k not in e2}
    print('  missing or different ordinal:', missing or 'none')
    print('  left out on purpose:         ', known or 'none')
    print('  extra exports (ours only):   ', extra or 'none')
    bad += len(missing)
    if machine_mismatch := (m1 != m2):
        print('  MACHINE TYPE DIFFERS')
        bad += 1
sys.exit(1 if bad else 0)
