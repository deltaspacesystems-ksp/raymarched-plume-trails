"""Checks DitheredAdvance of Shaders/TrailCapsules.shader. The expression is READ from the shader, so the test follows the code.
Run:  python Tools/test_ray_dither.py
"""
import os
import re

SHADER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Shaders", "TrailCapsules.shader")
source = open(SHADER, encoding="utf-8").read()
match = re.search(r"float DitheredAdvance\([^)]*\)\s*\{\s*float advance = ([^;]+);\s*carried = step;", source)
assert match, "DitheredAdvance not found or changed shape"
expression = compile(match.group(1).strip(), "shader", "eval")


def march(steps, k):
    """positions of the samples after the first one (at 0), for the plain steps given"""
    t, carried, out = 0.0, 0.0, []
    for step in steps:
        advance = eval(expression, {"max": max}, {"step": step, "k": k, "carried": carried})
        assert advance >= 0.25 * step - 1e-9, "the ray must always move on"
        carried = step
        t += advance
        out.append(t)
    return out


# 1. a constant step: an even ladder shifted by k of a step
for k in (0.0, 0.3, 0.999):
    for n, t in enumerate(march([2.0] * 20, k), 1):
        assert abs(t - (n * 2.0 + k * 2.0)) < 1e-9, (k, n, t)

# 2. a changing step (never shrinking below the safety floor): position - k * step stays on the ladder of the plain steps
steps = [1.0, 1.0, 1.4, 2.5, 2.5, 2.0, 1.7, 4.0, 3.5, 6.0]
for k in (0.0, 0.5, 0.97):
    ladder = 0.0
    for step, t in zip(steps, march(steps, k)):
        ladder += step
        assert abs((t - k * step) - ladder) < 1e-9, (k, step, t)

# 3. over many pixels (k uniform) the samples cover the whole step evenly, also right after the step has changed
count = 1000
phases = [(march(steps, (i + 0.5) / count)[7] - sum(steps[:8])) / steps[7] for i in range(count)]
histogram = [0] * 10
for phase in phases:
    histogram[min(int(phase * 10), 9)] += 1
assert min(histogram) == max(histogram) == count // 10, histogram

# 4. a sudden drop of the step (a thin root next to a wide column): the floor holds, nothing goes backwards
for k in (0.0, 0.5, 0.999):
    positions = march([20.0, 20.0, 0.2, 0.2, 0.2], k)
    assert all(b > a for a, b in zip(positions, positions[1:])), positions

print("ray dither OK:", match.group(1).strip())
