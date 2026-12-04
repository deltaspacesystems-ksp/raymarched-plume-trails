#!/usr/bin/env python3
"""The mod's logo and banner, drawn as plain SVG (no fonts needed) and rendered to PNG with headless Chrome.

    python Icons/make_logo.py        # writes rpt_mark.*, rpt_logo.*, rpt_banner.* next to this file
"""
import pathlib, subprocess, tempfile

HERE = pathlib.Path(__file__).resolve().parent
CHROME = r"C:\Program Files\Google\Chrome\Application\chrome.exe"
BLUE, CREAM, INK, ORANGE = "#2563d6", "#fff7ec", "#15161d", "#e85a2c"
STROKE = 38

# letters as centre lines: baseline y = 0, x-height -194, capitals and ascenders -289; value = (width, path)
GLYPHS = {
    "P": (110, "M0 -19V-270H42a68 68 0 0 1 0 136H0"),
    "R": (114, "M0 -19V-270H44a68 68 0 0 1 0 136H0M52 -134L114 -19"),
    "T": (150, "M0 -270H150M75 -270V-19"),
    "b": (156, "M0 -97a78 78 0 1 0 156 0a78 78 0 1 0 -156 0M0 -270V-19"),
    "a": (156, "M0 -97a78 78 0 1 0 156 0a78 78 0 1 0 -156 0M156 -175V-19"),
    "c": (134, "M133 -152A78 78 0 1 0 133 -42"),
    "d": (156, "M0 -97a78 78 0 1 0 156 0a78 78 0 1 0 -156 0M156 -270V-19"),
    "e": (156, "M0 -97H156A78 78 0 1 0 133 -42"),
    "h": (130, "M0 -19V-270M0 -110a65 65 0 0 1 130 0V-19"),
    "i": (0, "M0 -175V-19"),
    "l": (0, "M0 -270V-19"),
    "m": (216, "M0 -19V-175M0 -121a54 54 0 0 1 108 0V-19M108 -121a54 54 0 0 1 108 0V-19"),
    "o": (156, "M0 -97a78 78 0 1 0 156 0a78 78 0 1 0 -156 0"),
    "t": (96, "M30 -245V-62q0 43 56 43M0 -175H84"),
    "r": (82, "M0 -19V-175M0 -102A74 74 0 0 1 82 -173"),
    "s": (112, "M106 -158C88 -180 16 -182 10 -140C5 -100 112 -100 112 -58C112 -12 24 -10 0 -40"),
    "u": (132, "M0 -175V-85a66 66 0 0 0 132 0M132 -175V-19"),
    "y": (140, "M0 -175L81 -22M140 -175L45 70"),
}


def word(text, colour, gap=34, space=96):
    """(svg, width) of a word set in GLYPHS, left edge of the ink at x = 0"""
    out, x = [], STROKE / 2
    for ch in text:
        if ch == " ":
            x += space
            continue
        width, d = GLYPHS[ch]
        out.append(f'<path transform="translate({x:.0f} 0)" d="{d}"/>')
        if ch == "i":
            out.append(f'<circle cx="{x:.0f}" cy="-248" r="24" fill="{ORANGE}" stroke="none"/>')
        x += width + STROKE + gap
    return (f'<g fill="none" stroke="{colour}" stroke-width="{STROKE}" stroke-linecap="round" stroke-linejoin="round">{"".join(out)}</g>',
            x - gap - STROKE / 2)


def mark():
    """a rocket and the trail it leaves, growing wider with age, in a disc of radius 353 around (0, 0)"""
    p0, p1, p2, p3 = (92, -128), (40, -10), (-20, 120), (-178, 168)      # from the nozzle to the oldest smoke
    puffs = []
    for k in range(61):
        t = k / 60
        x, y = ((1 - t) ** 3 * p0[i] + 3 * (1 - t) ** 2 * t * p1[i] + 3 * (1 - t) * t ** 2 * p2[i] + t ** 3 * p3[i] for i in (0, 1))
        puffs.append((x, y, 9 + 66 * t ** 1.35))
    puffs += [(-58, 42, 44), (-14, 122, 52), (-92, 76, 58), (-112, 196, 54), (-196, 108, 56), (-232, 182, 40), (-60, 176, 34)]
    smoke = "".join(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}"/>' for x, y, r in puffs)
    rocket = ('<g transform="translate(138 -204) rotate(32)">'
              f'<path d="M0 -92C34 -62 40 -24 34 40H-34C-40 -24 -34 -62 0 -92Z" fill="{CREAM}"/>'
              f'<path d="M-34 -2L-64 46V62L-30 44ZM34 -2L64 46V62L30 44Z" fill="{CREAM}" stroke="{CREAM}" stroke-width="6" stroke-linejoin="round"/>'
              f'<circle cx="0" cy="-26" r="15" fill="{BLUE}"/>'
              f'<circle cx="0" cy="76" r="22" fill="{ORANGE}"/></g>')
    return f'<circle r="353" fill="{BLUE}"/><g transform="scale(0.92)"><g fill="{CREAM}">{smoke}</g>{rocket}</g>'


def signature(x, y, scale):
    """(svg, width) of "by deltaaero"; (x, y) is the left end of the baseline"""
    text, w = word("by deltaaero", INK)
    return f'<g transform="translate({x:.0f} {y}) scale({scale})">{text}</g>', w * scale


def svg(width, height, body, background=None):
    bg = f'<rect width="{width}" height="{height}" fill="{background}"/>' if background else ""
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">{bg}{body}</svg>\n'


def build():
    big, big_w = word("Plume Trails", INK)
    small, small_w = word("Raymarched", BLUE, gap=62)
    out = {"rpt_mark": (720, 720, svg(720, 720, f'<g transform="translate(360 360)">{mark()}</g>'))}

    # stacked, like the port's logo: the disc, then the name
    w, h = 2000, 1590
    body = (f'<g transform="translate({w / 2} 420)">{mark()}</g>'
            f'<g transform="translate({(w - small_w * 0.5) / 2:.0f} 965) scale(0.5)">{small}</g>'
            f'<g transform="translate({(w - big_w * 0.9) / 2:.0f} 1310) scale(0.9)">{big}</g>'
            + signature((w - signature(0, 0, 0.27)[1]) / 2, 1480, 0.27)[0])
    out["rpt_logo"] = (w, h, svg(w, h, body, "#ffffff"))

    # side by side, for the top of the README and the social preview (GitHub shows 1280 x 640)
    left = 505
    name = (f'<g transform="translate(0 240) scale(0.29)">{small}</g>'
            f'<g transform="translate(0 375) scale({690 / big_w:.4f})">{big}</g>'
            f'<text x="4" y="450" font-family="Segoe UI, Arial, sans-serif" font-size="30" fill="#5b6070">Volumetric rocket smoke for KSP</text>'
            + signature(6, 540, 0.15)[0])
    body = f'<g transform="translate(262 320) scale(0.55)">{mark()}</g><g transform="translate({left} 0)">{name}</g>'
    out["rpt_banner"] = (1280, 640, svg(1280, 640, body, CREAM))

    # SpaceDock header: 400 high, cropped from the right on narrow screens, so everything sits on the left
    body = f'<g transform="translate(230 200) scale(0.45)">{mark()}</g><g transform="translate(450 -75) scale(0.78)">{name}</g>'
    out["rpt_header"] = (1920, 400, svg(1920, 400, body, CREAM))
    return out


def main():
    for name, (w, h, text) in build().items():
        path = HERE / (name + ".svg")
        path.write_text(text, encoding="utf-8")
        with tempfile.TemporaryDirectory() as profile:      # a profile of its own: never attaches to the open browser
            subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--no-first-run", "--hide-scrollbars", "--user-data-dir=" + profile,
                            "--force-device-scale-factor=1", "--default-background-color=00000000", f"--window-size={w},{h}",
                            "--screenshot=" + str(HERE / (name + ".png")), path.as_uri()], check=True, capture_output=True, timeout=120)
        assert (HERE / (name + ".png")).stat().st_size > 5000, name + " did not render"
        print(name, w, h)


if __name__ == "__main__":
    main()
