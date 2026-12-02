#!/usr/bin/env python
"""The steps of the trail march must not step over thin smoke, however far the ray goes on behind it.

One straight thin capsule is crossed by rays of one screen pixel each (every dither value), 300 m from the camera. The two step expressions are
read from Shaders/TrailCapsules.shader. Every ray through the inner part of the tube must take samples inside it, and the length those samples
stand for must be close to the real chord: otherwise the thin trail turns into a grid of dots.
Run: python -I Tools/test_march_steps.py
"""
import math, os, re, sys

shader = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Shaders", "TrailCapsules.shader"), encoding="utf-8").read()
frag = shader[shader.index("float stepRadius ="):]
empty_block = frag[:frag.index("continue;")]
normal_expr = re.search(r"float normalStep = (.*);", empty_block).group(1)
empty_lines = [m.group(0) for m in re.finditer(r"^\s*(?:ds = .*;|if \(!jump\) ds = .*;)", empty_block, re.M)]
dense_expr = re.search(r"continue;\s*\}\s*(?://[^\n]*\s*)*ds = ([^\n]*);\n", frag).group(1)
advance_expr = re.search(r"float advance = (max\(step.*?);", shader).group(1)


def clamp(x, a, b):
    return min(max(x, a), b)


def ev(expr, names):
    return eval(expr,{"max": max, "min": min, "clamp": clamp, "float": float}, names)


def advance(step, k, carried):
    return ev(advance_expr, {"step": step, "k": k, "carried": carried})


def march(radius, offset, k_dither, tmax, max_steps):
    """returns the length the dense samples stand for"""
    centre = 300.0
    tt, carried, length = centre - 60.0 + 0.05 * k_dither, 0.0, 0.0
    for k in range(max_steps):
        if tt >= tmax or tt > centre + 3 * radius:
            break
        dist = math.hypot(tt - centre, offset)
        names = {"stepRadius": radius, "tt": tt, "stepDistanceScale": 0.004, "lowT": 1.0, "tmax": tmax, "maxSteps": max_steps, "k": k}
        if dist >= radius:
            gap = dist - radius
            names["gap"] = gap
            normal = ev(normal_expr, names)
            names.update(normalStep=normal, jump=gap * 0.85 > normal)
            ds = 0.0
            for line in empty_lines:
                line = line.strip().rstrip(";")
                if line.startswith("if (!jump) "):
                    if names["jump"]:
                        continue
                    line = line[len("if (!jump) "):]
                rhs = line[len("ds = "):]
                t = re.match(r"jump \? (.*) : (\w+)$", rhs)
                ds = ev(t.group(1) if names["jump"] else t.group(2), names) if t else ev(rhs, names)
                names["ds"] = ds
            if names["jump"]:
                carried = 0.0
                tt += ds
            else:
                tt += advance(ds, k_dither, carried)
                carried = ds
        else:
            ds = ev(dense_expr, names)
            step = advance(ds, k_dither, carried)
            carried = ds
            length += min(step, tmax - tt)
            tt += step
    return length


failed = 0
for radius in (1.0, 2.0, 5.0, 12.0):
    for tmax in (600.0, 4000.0, 20000.0):
        for max_steps in (175, 250, 750):
            missed, errors, n = 0, [], 0
            for part in (0.0, 0.3, 0.6):
                chord = 2 * radius * math.sqrt(1 - part * part)
                for i in range(97):
                    got = march(radius, part * radius, (i + 0.5) / 97, tmax, max_steps)
                    n += 1
                    missed += got == 0.0
                    errors.append(abs(got - chord) / chord)
            miss, err = missed / n, sum(errors) / n
            ok = miss < 0.01 and err < 0.35
            failed += not ok
            print("%s r=%5.1f m  ray ends at %6.0f m  steps %3d :  rays that miss the smoke %5.1f %%   mean error of the length %6.1f %%" % ("ok  " if ok else "FAIL", radius, tmax, max_steps, 100 * miss, 100 * err))
print("PASS" if not failed else "FAILED: %d cases" % failed)
sys.exit(1 if failed else 0)
