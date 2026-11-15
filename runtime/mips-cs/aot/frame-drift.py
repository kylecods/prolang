import collections, pathlib, re, sys
root = pathlib.Path(__file__).resolve().parents[3]
rx = re.compile(r'^FRAME (\d+) lines=(\d+) rects=(\d+) texts=(\d+) geometry=(\w+) time_ms=(\d+) work_us=(\d+) instructions=(\d+) calls=(\d+)')
def frames(p):
    result = {}
    for line in p.read_text().splitlines():
        m = rx.match(line)
        if m:
            n = int(m[1])
            if n <= 600:
                result[n] = (tuple(m.group(i) for i in range(2,6)), *(int(m[i]) for i in range(6,10)))
    return result
a = frames(root / 'artifacts/mips-cs/refactor-baseline-v2/interpreter/cube/runtime.log')
b = frames(pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'artifacts/mips-cs/psp-tests/interpreter/cube/runtime.log')
assert set(a) == set(b) == set(range(1,601))
assert all(a[i][0] == b[i][0] for i in a)
deltas = [(i, b[i][4]-a[i][4], b[i][3]-a[i][3]) for i in a if (a[i][3],a[i][4]) != (b[i][3],b[i][4])]
print('Matching geometry/draw count frames:',len(a))
print('Drifting frames:',len(deltas))
print('Call delta histogram:',dict(sorted(collections.Counter(d[1] for d in deltas).items())))
print('Instruction delta histogram:',dict(sorted(collections.Counter(d[2] for d in deltas).items())))
print('First 50 (frame, call delta, instruction delta):',deltas[:50])
print('Per-50-frame drift counts:',[sum(1 for d in deltas if start<=d[0]<start+50) for start in range(1,601,50)])
print('Both frame times ms 1..20:',[(i,a[i][1],b[i][1]) for i in range(1,21)])

