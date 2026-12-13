"""Summarize MIPS instructions in executed hot AOT blocks, excluding the probes."""
import argparse
from collections import defaultdict
import csv
import json
from pathlib import Path
import re

STACK_OPS = {"lw", "sw", "lh", "lhu", "sh", "lb", "lbu", "sb"}


def summarize(directory, engine):
    manifest = json.loads((directory / "aot.json").read_text())
    blocks = manifest["ProfileBlocks"]
    with (directory / f"{engine}.csv").open(newline="") as stream:
        rows = list(csv.reader(stream))
    if not rows or rows[0][0] != "frames":
        raise ValueError("missing profile frame count")
    frames = int(rows[0][1])
    counts = {int(index): int(count) for index, count in rows[1:]}
    if frames < 1 or len(rows) != len(blocks) + 1 or set(counts) != set(range(len(blocks))):
        raise ValueError("profile counts do not cover the block manifest")

    listing = (directory / "mixed-objdump.txt").read_text()
    addresses = {int(index): int(address, 16) for address, index in
                 re.findall(r"^([0-9a-f]+) <aot_profile_body_(\d+)>:$", listing, re.M)}
    functions = {symbol: int(address, 16) + int(size, 16) for address, size, symbol in
                 re.findall(r"^([0-9a-f]+) ([0-9a-f]+) [tT] (\S+)$",
                            (directory / "sizes.txt").read_text(), re.M)}
    expected = {block["Id"] for block in blocks if block["Method"] in functions}
    if set(addresses) != expected or any(counts[index] for index in counts.keys() - expected):
        raise ValueError("profile markers do not match the executable")
    machine = {int(addr, 16): (op, args) for addr, op, args in
               re.findall(r"^[ \t]*([0-9a-f]+):[ \t]+[0-9a-f]{8}[ \t]+([a-z0-9.]+)[ \t]*([^\n]*)", listing, re.M)}

    summary = defaultdict(lambda: [0, 0, 0])
    details = []
    for i, block in enumerate(blocks):
        method = block["Method"]
        if method not in functions:
            continue  # Linker garbage collection removed this entire body.
        begin = addresses[i]
        # The next marker follows its four probe words. The last block ends
        # at the ELF function boundary.
        end = (addresses[i + 1] - 16
               if i + 1 < len(blocks) and blocks[i + 1]["Method"] == method
               else functions[method])
        instructions = (end - begin) // 4
        if instructions <= 0:
            raise ValueError(f"empty profile block {i}")
        stack = sum(op in STACK_OPS and "(sp)" in args
                    for op, args in (machine[address] for address in range(begin, end, 4)))
        executions = counts[i]
        instructions *= executions
        stack *= executions
        totals = summary[method]
        totals[0] += executions if block["Entry"] else 0
        totals[1] += instructions
        totals[2] += stack
        if executions:
            details.append((instructions, stack, executions, method, i, block["IlLabel"]))

    print(f"{engine}: {frames} frames, {len(addresses)} linked native blocks in {len(summary)} functions")
    calls, instructions, stack = (sum(column) for column in zip(*summary.values()))
    print(f"Profiled hot AOT per frame: {calls / frames:,.1f} calls, "
          f"{instructions / frames:,.1f} native instructions, {stack / frames:,.1f} direct stack accesses")
    print("\nFunctions by dynamic native instructions (call, instruction, stack rates per frame)")
    for method, (calls, instructions, stack) in sorted(summary.items(), key=lambda item: -item[1][1])[:12]:
        print(f"{method:32} {calls / frames:>11,.1f} {instructions / frames:>13,.1f} {stack / frames:>11,.1f}")
    print("\nBlocks by dynamic native instructions (execution, instruction, stack rates per frame)")
    for instruction, stack, count, method, block, label in sorted(details, reverse=True)[:12]:
        print(f"{method:32} {block:4} {label:40} "
              f"{count / frames:>11,.1f} {instruction / frames:>13,.1f} {stack / frames:>11,.1f}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("engine", choices=("jit", "interpreter"))
    args = parser.parse_args()
    summarize(args.directory, args.engine)
