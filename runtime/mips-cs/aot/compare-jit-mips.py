"""Check PSP JIT dumps using the relocation sites in Portable.dll --jit-golden --words."""
import argparse
from collections import Counter
from pathlib import Path
import re
import struct


HELPERS = {
    1: "pvm_enter", 2: "pvm_leave", 3: "pvm_slow", 4: "pvm_trap",
    5: "pvm_array_element", 6: "pvm_field_element", 7: "Objects_ArrayLength",
}
LUI_T9 = 0x3C190000
LOW_T9 = {0x37390000, 0x27390000}  # ori and addiu $t9,$t9,imm


def load_capture(directory):
    log = (directory / "runtime.log").read_text(encoding="utf-8")
    methods = [(int(mid), name, int(size)) for mid, name, size in
               re.findall(r"^METHOD (\d+) (.+) code_bytes=(\d+)$", log, re.M)]
    blob = (directory / "jit-mips.bin").read_bytes()
    total = re.findall(r"^JIT total_code_bytes=(\d+)$", log, re.M)
    if (not methods or len({m[0] for m in methods}) != len(methods)
            or any(size == 0 or size % 4 for _, _, size in methods)
            or sum(size for _, _, size in methods) != len(blob) or total != [str(len(blob))]):
        raise ValueError(f"{directory}: METHOD order, sizes, or JIT total do not cover the binary")
    words = struct.unpack(f"<{len(blob) // 4}I", blob)
    symbols = {name: int(address, 16) for address, name in re.findall(
        r"^([0-9a-fA-F]+) \S (\S+)$", (directory / "symbols.txt").read_text(), re.M)}
    return methods, words, symbols


def golden_methods(path):
    result = {}
    current = []
    size = 0
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        header = re.fullmatch(r"METHOD (\d+) words=(\d+) fnv=[0-9a-f]{8}", line)
        if header:
            if len(current) != size:
                raise ValueError("desktop golden word count mismatch")
            mid, size = map(int, header.groups())
            if mid in result:
                raise ValueError(f"duplicate desktop method {mid}")
            current = result[mid] = []
        elif line.startswith("  "):
            offset, word = (int(part, 16) for part in line.split())
            if offset != len(current):
                raise ValueError("desktop golden word order mismatch")
            current.append(word)
    if len(current) != size:
        raise ValueError("desktop golden word count mismatch")
    return result


def address_at(words, offset):
    first = words[offset]
    if first & 0xFFFF0000 != LUI_T9:
        return None, 1
    value = (first & 0xFFFF) << 16
    if offset + 1 < len(words):
        second = words[offset + 1]
        opcode = second & 0xFFFF0000
        if opcode in LOW_T9:
            low = second & 0xFFFF
            if opcode == 0x27390000 and low >= 0x8000:
                low -= 0x10000
            return (value + low) & 0xFFFFFFFF, 2
    return value, 1


def marker(value):
    if value is None:
        return None
    if value == 0x08C00000:
        return "counter", 0
    helper, remainder = divmod(value - 0x08900000, 256)
    if remainder == 0 and helper in HELPERS:
        return "helper", helper
    if 0x08A00000 <= value < 0x08A40000 and value % 4 == 0:
        return "method slot", (value - 0x08A00000) // 4
    if 0x08B00000 <= value < 0x08C00000 and value % 8 == 0:
        return "global slot", (value - 0x08B00000) // 8
    return None


def check_addresses(addresses, symbols):
    counter = addresses["counter", 0]
    load_base = counter - symbols["Interpreter_Steps"]
    if not 0x08000000 <= load_base < 0x0A000000 or load_base % 4:
        raise ValueError(f"invalid PRX load base {load_base:#x}")
    globals_bases = set()
    for (kind, index), value in addresses.items():
        if not 0x08000000 <= value < 0x0A000000 or value % 4:
            raise ValueError(f"invalid {kind} {index} address {value:#x}")
        if kind == "helper" and value != load_base + symbols[HELPERS[index]]:
            raise ValueError(f"helper {index} does not match {HELPERS[index]} in the ELF")
        if kind == "method slot" and value != load_base + symbols["pvm_methods"] + index * 4:
            raise ValueError(f"method slot {index} does not match pvm_methods in the ELF")
        if kind == "global slot":
            globals_bases.add(value - index * 8)
    if len(globals_bases) > 1:
        raise ValueError("global addresses do not share one heap base and eight-byte slot stride")
    return load_base, next(iter(globals_bases), None)


def compare_method(expected, a, b, addresses, changes):
    pos = actual = 0
    while pos < len(expected):
        value, count = address_at(expected, pos)
        relocation = marker(value)
        if relocation:
            left, width = address_at(a, actual)
            right, right_width = address_at(b, actual)
            if left is None or right is None or width != right_width:
                raise ValueError(f"word {actual:#x}: different address instruction shape")
            for old, new in zip(a[actual:actual + width], b[actual:actual + width]):
                if old >> 16 != new >> 16:
                    raise ValueError(f"word {actual:#x}: address opcode or registers changed")
                if old != new:
                    changes[relocation[0]] += 1
            for mapping, address in zip(addresses, (left, right)):
                if mapping.setdefault(relocation, address) != address:
                    raise ValueError(f"word {actual:#x}: inconsistent address for {relocation}")
            actual += width
            pos += count
        else:
            word = expected[pos]
            if a[actual] != b[actual]:
                raise ValueError(f"word {actual:#x}: {a[actual]:08x} != {b[actual]:08x} outside an address load")
            # Desktop fake addresses can shorten instruction streams. Branch distances can
            # therefore differ from desktop, but the two PSP branch words must match exactly.
            relative_branch = word >> 26 in {1, 4, 5, 6, 7}
            if a[actual] != word and not (relative_branch and a[actual] >> 16 == word >> 16):
                raise ValueError(f"word {actual:#x}: PSP instruction {a[actual]:08x} disagrees with desktop {word:08x}")
            actual += 1
            pos += 1
    if actual != len(a):
        raise ValueError(f"did not consume all {len(a)} method words, stopped at {actual}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("all_c", type=Path, help="directory with runtime.log, jit-mips.bin and psp-nm -an symbols.txt")
    parser.add_argument("mixed", type=Path, help="same files from the mixed build")
    parser.add_argument("desktop_words", type=Path, help="Portable.dll --jit-golden program.dll --words output")
    args = parser.parse_args()
    try:
        methods, baseline, base_symbols = load_capture(args.all_c)
        other, mixed, mixed_symbols = load_capture(args.mixed)
        if methods != other:
            raise ValueError("PSP METHOD order, names or byte sizes differ")
        golden = golden_methods(args.desktop_words)
        if set(golden) != {mid for mid, _, _ in methods}:
            raise ValueError("desktop and PSP method ID sets differ")
        changes, addresses = Counter(), ({}, {})
        offset = 0
        for mid, name, size in methods:
            end = offset + size // 4
            try:
                compare_method(golden[mid], baseline[offset:end], mixed[offset:end], addresses, changes)
            except (IndexError, ValueError) as exc:
                raise ValueError(f"method {mid} {name}: {exc}") from exc
            offset = end
        for label, mapping, symbols in zip(("all-C", "mixed"), addresses, (base_symbols, mixed_symbols)):
            base, heap = check_addresses(mapping, symbols)
            print(f"{label}: PRX base {base:#010x}, VM heap base {heap and hex(heap)}")
        print(f"PASS {len(methods)} methods, {len(baseline)} words, "
              f"{sum(changes.values())} address-only word differences {dict(sorted(changes.items()))}")
    except (OSError, struct.error, KeyError, ValueError) as exc:
        parser.exit(1, f"JIT comparison failed: {exc}\n")


if __name__ == "__main__":
    main()
