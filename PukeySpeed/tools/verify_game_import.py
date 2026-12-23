"""Static check of the real game executable's QueryPerformanceCounter import.

Run from the repository root:
    python tools/verify_game_import.py [path-to-game-exe]

Confirms, without running the game, that the executable is a 64-bit PE whose
main module imports QueryPerformanceCounter by name, and reports the IAT slot
the injector will rewrite. The runtime resolver (src/PeImportResolver.cs)
performs the same walk through ReadProcessMemory.
"""
import os
import struct
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_EXE = (
    r"D:\program\Steam\steamapps\common\PUKEY_GODDESS_SHOT_TRICK"
    r"\PUKEY_GODDESS_SHOT_TRICK\Binaries\Win64"
    r"\PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe"
)


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_EXE
    if not os.path.isfile(path):
        print("NOT_FOUND", path)
        return 2
    data = open(path, "rb").read()
    print("file", path)
    print("size", len(data))

    if data[:2] != b"MZ":
        print("NOT_PE")
        return 2
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        print("NOT_PE")
        return 2
    machine = struct.unpack_from("<H", data, pe + 4)[0]
    section_count = struct.unpack_from("<H", data, pe + 6)[0]
    optional_size = struct.unpack_from("<H", data, pe + 20)[0]
    optional = pe + 24
    magic = struct.unpack_from("<H", data, optional)[0]
    print("machine", hex(machine), "magic", hex(magic), "sections", section_count)
    if machine != 0x8664 or magic != 0x20B:
        print("NOT_X64_PE32PLUS")
        return 1

    sections = []
    for i in range(section_count):
        off = optional + optional_size + i * 40
        name = data[off:off + 8].rstrip(b"\0").decode(errors="replace")
        vsize, va, rsize, raw = struct.unpack_from("<IIII", data, off + 8)
        chars = struct.unpack_from("<I", data, off + 36)[0]
        sections.append((name, va, vsize, raw, rsize, chars))
        print("section %-8s va=%08x vsize=%08x flags=%08x%s" % (
            name, va, vsize, chars, " Writable" if chars & 0x80000000 else ""))

    def to_offset(rva):
        for _, va, vsize, raw, rsize, _ in sections:
            if va <= rva < va + max(vsize, rsize):
                return rva - va + raw
        raise ValueError("rva not mapped: %x" % rva)

    def cstring(rva):
        o = to_offset(rva)
        return data[o:data.index(b"\0", o)].decode(errors="replace")

    def import_name(rva):
        # Import name entries start with a 2-byte Hint/Ordinal.
        return cstring(rva + 2)

    import_rva, import_size = struct.unpack_from("<II", data, optional + 112 + 8)
    print("import directory rva=%x size=%x" % (import_rva, import_size))
    if not import_rva:
        print("NO_IMPORTS")
        return 1

    found = False
    i = 0
    while True:
        off = to_offset(import_rva + i * 20)
        ilt, _, _, name_rva, iat = struct.unpack_from("<IIIII", data, off)
        if not (ilt or name_rva or iat):
            break
        dll = cstring(name_rva) if name_rva else ""
        thunk_rva = ilt or iat
        j = 0
        while True:
            thunk = struct.unpack_from("<Q", data, to_offset(thunk_rva + j * 8))[0]
            if not thunk:
                break
            if not (thunk >> 63):
                fn = import_name(thunk & 0x7FFFFFFFFFFFFFFF)
                if fn == "QueryPerformanceCounter":
                    slot_rva = iat + j * 8
                    file_value = struct.unpack_from("<Q", data, to_offset(slot_rva))[0]
                    section = next(s for s in sections if s[1] <= slot_rva < s[1] + max(s[2], s[4]))
                    print("FOUND dll=%s hint/name rva=%x" % (dll, thunk & 0x7FFFFFFFFFFFFFFF))
                    print("IAT_SLOT_RVA 0x%X file_value=0x%X section=%s writable=%s" % (
                        slot_rva, file_value, section[0], bool(section[5] & 0x80000000)))
                    found = True
            j += 1
        i += 1

    print("RESULT", "PASS" if found else "FAIL")
    return 0 if found else 1


if __name__ == "__main__":
    sys.exit(main())
