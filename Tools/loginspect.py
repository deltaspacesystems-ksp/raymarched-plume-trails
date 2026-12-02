#!/usr/bin/env python3
"""Look into a KSP.log zip sent by a player WITHOUT extracting it (a zip from the internet may be a bomb or hold odd paths).

    python Tools/loginspect.py "D:\\Downloads\\KSP(3).zip"

Checks the archive (entry count, sizes, ratio, paths), then reads the log in memory (capped at 64 MB) and prints what matters for this mod:
version, the mods around it, every "[PlumeTrails]" line kind, the "emit:" lines, and exceptions whose stack mentions the mod.
"""
import collections, re, sys, zipfile

LIMIT = 64 * 1024 * 1024
z = zipfile.ZipFile(sys.argv[1])
inf = z.infolist()
tot = sum(i.file_size for i in inf)
comp = sum(i.compress_size for i in inf)
bad = [i.filename for i in inf if i.filename.replace(chr(92), "/").startswith("/") or ".." in i.filename.replace(chr(92), "/").split("/") or ":" in i.filename]
print("%d entries, %d KB -> %d KB (ratio %.1f), suspicious paths: %s" % (len(inf), tot // 1024, comp // 1024, tot / max(comp, 1), bad[:3]))
if len(inf) > 20 or tot > LIMIT * 2 or tot / max(comp, 1) > 200 or bad:
    sys.exit("REFUSED: the archive looks wrong (many entries, huge or too well compressed, or odd paths)")
name = next((i.filename for i in inf if i.filename.lower().endswith(".log")), None)
if not name:
    sys.exit("no .log inside: " + str([i.filename for i in inf][:5]))
lines = z.open(name).read(LIMIT).decode("utf-8", "replace").splitlines()
print("%s: %d lines" % (name, len(lines)))

def grep(pat, n=8, width=240):
    rx = re.compile(pat, re.I)
    hits = [(i, l) for i, l in enumerate(lines) if rx.search(l)]
    return hits

for title, pat in (("KSP / mod versions", r"^(Kerbal Space Program|OS:|RaymarchedPlumeTrails v|Waterfall v|SmokeScreen v|ModuleManager v|Scatterer|EVE|Avalanche|RestockPlus)"),):
    print("\n== " + title)
    for i, l in grep(pat)[:14]:
        print("%7d %s" % (i, l[:200]))

pt = [(i, l) for i, l in enumerate(lines) if "[PlumeTrails]" in l]
kinds = collections.Counter(re.sub(r"[\d.]+", "#", l.split("[PlumeTrails]")[1])[:70] for _, l in pt)
print("\n== [PlumeTrails] line kinds")
for k, v in kinds.most_common(25):
    print("%5d  %s" % (v, k))

em = [(i, l) for i, l in pt if "] emit:" in l or "[PlumeTrails] emit:" in l]
print("\n== emit lines: %d" % len(em))
for i, l in em[:6] + em[-10:]:
    print("%7d %s" % (i, l[:260]))

print("\n== exceptions whose stack mentions the mod")
n = 0
for i, l in enumerate(lines):
    if "Exception" in l and any("PlumeTrails" in x or "RaymarchedPlume" in x for x in lines[i:i + 12]):
        print("%7d %s" % (i, l[:220]))
        for x in lines[i + 1:i + 5]:
            print("        " + x[:200])
        n += 1
        if n >= 6:
            break
if n == 0:
    print("none")
