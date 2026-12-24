#!/usr/bin/env python
"""The steps of the trail march must not step over thin smoke, however far the ray goes on behind it.

One straight thin capsule is crossed by rays of one screen pixel each (every dither value), 300 m from the camera. The two step expressions are
read from Shaders/TrailCapsules.shader. Every ray through the inner part of the tube must take samples inside it, and the length those samples
stand for must be close to the real chord: otherwise the thin trail turns into a grid of dots.
Run: python -I Tools/test_march_steps.py
"""
import math, os, random, re, sys

shader = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Shaders", "TrailCapsules.shader"), encoding="utf-8").read()
frag = shader[shader.index("float stepRadius ="):]
empty_block = frag[:frag.index("continue;")]
normal_expr = re.search(r"float normalStep = (.*);", empty_block).group(1)
near_expr = re.search(r"float nearStep = (.*);", empty_block).group(1)      # close to the camera no step is longer than this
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
        names = {"stepRadius": radius, "tt": tt, "stepDistanceScale": 0.004, "lowT": 1.0, "tmax": tmax, "maxSteps": max_steps, "k": k, "nearStep": ev(near_expr, {"tt": tt})}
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
            ds = min(ev(dense_expr, names), names["nearStep"])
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
# THE EMPTY SKIN of a capsule (EmptySkin): the view ray jumps over it, so the density there has to be 0 for (nearly) every value of the noise.
# The noise: its measured quantiles (the round lobes, finest mip); the density: the lines of Density().
skin_expr = re.search(r"return saturate\(float2\((0\.06.*?)\)\);", shader).group(1)
thin_expr, wide_expr = skin_expr.split(", ")
for line in ("(bn2 - 0.5) * _TrLook5.y * young * (1.0 - 0.6 * prof);", "if (lobe > 0.0) lobe *= saturate(3.0 * prof);", "float shape = saturate(prof + lobe - 0.06);", "lerp(0.3, 1.0, smoothstep(0.0, 11.0, radius))", "float hd = n * ero + (1.0 - ero);", "float eroded = hd - (1.0 - shape);"):
    assert line in shader, "Density() has changed, check EmptySkin(): " + line
QUANTILES = ((0.0, 0.0), (0.5, 0.429), (0.9, 0.602), (0.99, 0.742), (0.999, 0.831), (0.9999, 0.897), (1.0, 1.0))


def noise(rng):
    u = rng.random()
    for (u0, v0), (u1, v1) in zip(QUANTILES, QUANTILES[1:]):
        if u <= u1:
            return v0 + (v1 - v0) * (u - u0) / (u1 - u0)


def smooth(x):
    x = clamp(x, 0.0, 1.0)
    return x * x * (3 - 2 * x)


rng, worst = random.Random(1), 0.0
for erosion in (0.5, 0.8, 1.0):
    for billow, detail in ((0.0, 0.0), (0.0, 0.35), (0.5, 0.35), (0.0, 1.0)):
        thin, wide = (clamp(eval(e.replace("_TrLook.y", str(erosion)).replace("_TrLook3.y", str(billow)).replace("_TrLook5.y", str(detail))), 0.0, 1.0) for e in (thin_expr, wide_expr))
        for radius in (1.0, 5.0, 11.0, 18.0, 60.0):
            prof = thin + (wide - thin) * min(radius / 11.0, 1.0)
            if prof <= 0.0:
                continue
            young, ero, seen = smooth(radius / 18.0), erosion * (0.3 + 0.7 * smooth(radius / 11.0)), 0
            for i in range(8000):
                lobe = (noise(rng) - 0.5) * billow * young + (noise(rng) - 0.5) * detail * young * (1 - 0.6 * prof)
                shape = clamp(prof + (lobe * min(3 * prof, 1) if lobe > 0 else lobe) - 0.06, 0.0, 1.0)
                seen += shape > ero * (1 - noise(rng))
            worst = max(worst, seen / 8000)
            if seen / 8000 > 0.01:
                failed += 1
                print("FAIL erosion %.2f billow %.2f detail %.2f r=%.0f m: smoke at %.2f %% of the points on the edge of the empty skin (%.3f)" % (erosion, billow, detail, radius, 100 * seen / 8000, prof))
print("empty skin: at its inner edge there is smoke at %.2f %% of the points at most" % (100 * worst))
print("PASS" if not failed else "FAILED: %d cases" % failed)
sys.exit(1 if failed else 0)
