"""Print the machine type and export table (ordinal, name) of a PE file.  usage: pe_exports.py file.dll [file2.dll ...]"""
import struct
import sys


def read_exports(path):
    with open(path, 'rb') as f:
        data = f.read()
    pe = struct.unpack_from('<I', data, 0x3C)[0]
    if data[pe:pe + 4] != b'PE\0\0':
        raise ValueError('not a PE file')
    machine, nsec = struct.unpack_from('<HH', data, pe + 4)
    optsize = struct.unpack_from('<H', data, pe + 20)[0]
    opt = pe + 24
    magic = struct.unpack_from('<H', data, opt)[0]
    dd = opt + (112 if magic == 0x20B else 96)
    exp_rva, _ = struct.unpack_from('<II', data, dd)
    sec = opt + optsize
    sections = []
    for i in range(nsec):
        _, vsize, va, rsize, raw = struct.unpack_from('<8sIIII', data, sec + i * 40)
        sections.append((va, max(vsize, rsize), raw))

    def rva_to_off(rva):
        for va, size, raw in sections:
            if va <= rva < va + size:
                return rva - va + raw
        raise ValueError(hex(rva))

    def cstr(off):
        return data[off:data.index(b'\0', off)].decode('ascii')

    result = {}
    if exp_rva:
        e = rva_to_off(exp_rva)
        base, nfunc, nnames, aof, aon, aoo = struct.unpack_from('<6I', data, e + 16)
        for i in range(nnames):
            name = cstr(rva_to_off(struct.unpack_from('<I', data, rva_to_off(aon) + 4 * i)[0]))
            ordinal = struct.unpack_from('<H', data, rva_to_off(aoo) + 2 * i)[0] + base
            result[name] = ordinal
    return machine, result


if __name__ == '__main__':
    for p in sys.argv[1:]:
        machine, exports = read_exports(p)
        print(f'{p}: machine=0x{machine:04x} exports={len(exports)}')
        for name, ordinal in sorted(exports.items(), key=lambda kv: kv[1]):
            print(f'  {ordinal:4d} {name}')
