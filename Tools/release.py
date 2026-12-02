#!/usr/bin/env python3
"""One command for a release: zip -> git commit + tag + push -> GitHub release -> SpaceDock update.

    python Tools/release.py                    # DRY RUN: checks everything, prints the plan, publishes NOTHING
    python Tools/release.py --yes              # does it all
    python Tools/release.py --yes --no-spacedock   # GitHub only (or --no-github for SpaceDock only)

What it needs:
  - Tools/make_release.py passes (version in csproj = .version = DLL; the DLL and the bundle in GameData are the built ones)
  - Docs/changelog_<version>.md (the text of the release, also the SpaceDock changelog)
  - gh logged in (gh auth login); commits are made with the identity set in this repo's git config, with no AI trailer (see .git/hooks/commit-msg)
  - SpaceDock: SPACEDOCK_USER and SPACEDOCK_PASSWORD in the environment, or Tools/spacedock.ini (gitignored):
        [spacedock]
        user = ...
        password = ...
        mod_id = 4618
README.md is NOT staged unless you pass --readme (it is edited on GitHub too: do not overwrite it by accident).
Standard library only. The SpaceDock call follows its public API (login, then POST /api/mod/<id>/update); it has not been run against the live
site yet: look at the dry run, and check the first release on the mod page.
"""
import argparse, configparser, json, mimetypes, os, re, subprocess, sys, urllib.parse, urllib.request, uuid
import http.cookiejar

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
MOD = os.path.join(ROOT, "GameData", "RaymarchedPlumeTrails")
REPO = "deltaspacesystems-ksp/raymarched-plume-trails"
SD = "https://spacedock.info"


def run(cmd, check=True, capture=False):
    print("  $ " + " ".join(cmd))
    r = subprocess.run(cmd, cwd=ROOT, text=True, capture_output=capture)
    if check and r.returncode != 0:
        sys.exit("FAILED (%d): %s\n%s" % (r.returncode, " ".join(cmd), (r.stdout or "") + (r.stderr or "")))
    return r.stdout if capture else None


def version():
    m = re.search(r"<Version>([^<]+)</Version>", open(os.path.join(ROOT, "RaymarchedPlumeTrails.csproj"), encoding="utf-8").read())
    return m.group(1)


def ksp_version():
    v = json.load(open(os.path.join(MOD, "RaymarchedPlumeTrails.version"), encoding="utf-8"))["KSP_VERSION"]
    return "%d.%d.%d" % (v["MAJOR"], v["MINOR"], v["PATCH"])


def spacedock_login():
    user, pw, mod = os.environ.get("SPACEDOCK_USER"), os.environ.get("SPACEDOCK_PASSWORD"), os.environ.get("SPACEDOCK_MOD_ID")
    ini = os.path.join(ROOT, "Tools", "spacedock.ini")
    if os.path.exists(ini):
        cp = configparser.ConfigParser(); cp.read(ini, encoding="utf-8-sig")      # Notepad / PowerShell add a BOM
        s = cp["spacedock"] if cp.has_section("spacedock") else {}
        user, pw, mod = user or s.get("user"), pw or s.get("password"), mod or s.get("mod_id")
    return user, pw, mod or "4618"


def spacedock_update(user, pw, mod, ver, changelog, kspv, zip_path):
    jar = http.cookiejar.CookieJar()
    op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    op.addheaders = [("User-Agent", "RaymarchedPlumeTrails-release/1.0")]
    r = op.open(SD + "/api/login", urllib.parse.urlencode({"username": user, "password": pw}).encode())
    print("  login:", json.loads(r.read().decode()).get("error", False) is False and "ok" or "FAILED")
    b = uuid.uuid4().hex
    parts = []
    for k, v in (("version", ver), ("changelog", changelog), ("game-version", kspv), ("notify-followers", "true")):
        parts.append(('--%s\r\nContent-Disposition: form-data; name="%s"\r\n\r\n%s\r\n' % (b, k, v)).encode("utf-8"))
    parts.append(('--%s\r\nContent-Disposition: form-data; name="zipball"; filename="%s"\r\nContent-Type: application/zip\r\n\r\n'
                  % (b, os.path.basename(zip_path))).encode() + open(zip_path, "rb").read() + b"\r\n")
    parts.append(("--%s--\r\n" % b).encode())
    req = urllib.request.Request("%s/api/mod/%s/update" % (SD, mod), b"".join(parts), {"Content-Type": "multipart/form-data; boundary=" + b})
    try:
        out = json.loads(op.open(req).read().decode())
    except urllib.error.HTTPError as e:
        sys.exit("SpaceDock refused: %d %s" % (e.code, e.read().decode("utf-8", "replace")[:400]))
    print("  SpaceDock answer:", out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--yes", action="store_true", help="really publish (default: dry run)")
    ap.add_argument("--no-github", action="store_true")
    ap.add_argument("--no-spacedock", action="store_true")
    ap.add_argument("--readme", action="store_true", help="also stage README.md")
    ap.add_argument("--no-notify", action="store_true", help="do not notify SpaceDock followers")
    a = ap.parse_args()

    ver = version(); tag = "v" + ver
    cl_path = os.path.join(ROOT, "Docs", "changelog_%s.md" % ver)
    if not os.path.exists(cl_path):
        sys.exit("missing " + cl_path)
    changelog = open(cl_path, encoding="utf-8").read().strip()
    print("release %s (KSP %s)\n--- changelog ---\n%s\n-----------------" % (ver, ksp_version(), changelog))

    print("1. checks and zip (Tools/make_release.py)")
    run([sys.executable, os.path.join(ROOT, "Tools", "make_release.py")])
    zip_path = os.path.join(ROOT, "Releases", "RaymarchedPlumeTrails-%s.zip" % ver)
    if not os.path.exists(zip_path):
        sys.exit("the zip was not made: " + zip_path)
    print("   zip: %s (%.1f MB)" % (zip_path, os.path.getsize(zip_path) / 1048576))

    user, pw, mod = spacedock_login()
    print("2. GitHub: commit + tag %s + push to %s, release with the zip%s" % (tag, REPO, " [skipped]" if a.no_github else ""))
    print("3. SpaceDock mod %s: new version %s%s%s" % (mod, ver, " [skipped]" if a.no_spacedock else "", "" if (user and pw) or a.no_spacedock else "   (NO CREDENTIALS: set them first)"))
    if not a.yes:
        print("\nDRY RUN - nothing was published. Add --yes to do it.")
        return

    if not a.no_github:
        rep = os.path.join(ROOT, "graphify-out", "GRAPH_REPORT.md")      # the code map: only the text report goes to the repo (refresh the graph with /graphify --update before a release)
        if os.path.exists(rep):
            import shutil
            shutil.copyfile(rep, os.path.join(ROOT, "Docs", "GRAPH_REPORT.md"))
        run(["git", "add", "-A"])
        if not a.readme:
            run(["git", "reset", "-q", "--", "README.md"], check=False)
        if run(["git", "status", "--porcelain"], capture=True).strip():
            if run(["git", "diff", "--cached", "--name-only"], capture=True).strip():
                run(["git", "commit", "-m", "Release %s" % tag, "-m", changelog])
        run(["git", "tag", "-a", tag, "-m", "Release %s" % tag])
        run(["git", "push", "origin", "main"])
        run(["git", "push", "origin", tag])
        run(["gh", "release", "create", tag, zip_path, "--repo", REPO, "--title", "Raymarched Plume Trails %s" % ver, "--notes-file", cl_path])
    if not a.no_spacedock:
        if not (user and pw):
            sys.exit("SpaceDock credentials missing (SPACEDOCK_USER / SPACEDOCK_PASSWORD or Tools/spacedock.ini)")
        spacedock_update(user, pw, mod, ver, changelog, ksp_version(), zip_path)
    print("done")


if __name__ == "__main__":
    main()
