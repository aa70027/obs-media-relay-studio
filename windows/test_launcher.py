"""Check native PE compatibility and reject a damaged managed payload before CLR launch."""
from pathlib import Path
import os
import shutil
import struct
import subprocess
import sys
import tempfile


def test(installer, managed, build):
    installer, managed, build = (Path(value).resolve() for value in (installer, managed, build))
    data = installer.read_bytes()
    pe = struct.unpack_from('<I', data, 60)[0]
    assert data[pe:pe + 4] == b'PE\0\0'
    assert struct.unpack_from('<H', data, pe + 4)[0] == 0x14c, 'Native loader must run as x86 on x86/x64 Windows'
    optional = pe + 24
    assert struct.unpack_from('<H', data, optional)[0] == 0x10b
    assert struct.unpack_from('<H', data, optional + 68)[0] == 2, 'GUI subsystem required'
    assert struct.unpack_from('<II', data, optional + 96 + 14 * 8) == (0, 0), 'Launcher must not require CLR'
    count = struct.unpack_from('<H', data, pe + 6)[0]
    sections = pe + 24 + struct.unpack_from('<H', data, pe + 20)[0]

    def offset(rva):
        for i in range(count):
            size, va, raw_size, raw = struct.unpack_from('<IIII', data, sections + i * 40 + 8)
            if va <= rva < va + max(size, raw_size):
                return raw + rva - va
        raise AssertionError(f'Unmapped RVA {rva:x}')

    descriptor = offset(struct.unpack_from('<I', data, optional + 96 + 8)[0])
    imports = []
    while any(data[descriptor:descriptor + 20]):
        name_offset = offset(struct.unpack_from('<I', data, descriptor + 12)[0])
        imports.append(data[name_offset:data.index(b'\0', name_offset)].decode().lower())
        descriptor += 20
    assert all(name in {'kernel32.dll', 'user32.dll', 'shell32.dll', 'advapi32.dll',
                        'bcrypt.dll', 'shlwapi.dll', 'ntdll.dll'} for name in imports), imports
    print('PASS: native GUI PE32 with no CLR, VC runtime or Windows 11 DLL dependency:', ', '.join(imports))

    inner = managed.read_bytes()
    start = data.find(inner)
    assert start >= 0, 'Actual managed installer must be embedded unchanged'
    damaged = bytearray(data)
    damaged[start + len(inner) - 1] ^= 1
    folder = Path(tempfile.mkdtemp(prefix='launcher-integrity-', dir=build)).resolve()
    assert folder.parent == build
    try:
        broken = folder / 'damaged-setup.exe'
        broken.write_bytes(damaged)
        environment = dict(os.environ, TEMP=str(folder), TMP=str(folder))
        result = subprocess.run([str(broken), '--diagnose', '--quiet'], env=environment, timeout=30)
        assert result.returncode == 23, result.returncode
        trace = (folder / 'ZRMM-Studio-Setup.log').read_text(encoding='utf-8')
        assert 'started before .NET' in trace and 'integrity check failed' in trace
        assert 'Managed process started' not in trace
        print('PASS: damaged package rejected with native log and CRC exit code before managed execution')
    finally:
        # The absolute task-owned path is checked before recursive cleanup.
        assert folder.parent == build and folder.name.startswith('launcher-integrity-')
        shutil.rmtree(folder)


if __name__ == '__main__':
    test(*sys.argv[1:])
