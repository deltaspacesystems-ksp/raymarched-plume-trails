#!/usr/bin/env python3
"""Builds the release zip LOCALLY (Releases/RaymarchedPlumeTrails-<version>.zip). Publishes nothing.

Checks first, and refuses on any mismatch:
  - the version in the csproj, in GameData/.../RaymarchedPlumeTrails.version and in the built DLL are the same
  - the DLL and the bundle in GameData are the ones last built (same bytes as bin/ and the Unity AssetBundles/)
  - the shaders in the Unity project are the ones in Shaders/ (the bundle was built from the current sources)
The zip holds GameData/RaymarchedPlumeTrails (without PluginData), LICENSE and the changelog of the version.
"""
import hashlib, json, os, re, sys, zipfile

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
UNITY = os.environ.get("PLUME_UNITY", r"C:\claude-projects\PlumeUnity")
GD = os.path.join(ROOT, "GameData", "RaymarchedPlumeTrails")


def md5(p):
    with open(p, "rb") as f:
        return hashlib.md5(f.read()).hexdigest()


def dll_version(p):
    # the AssemblyVersion is in the metadata as four little-endian uint16 after the assembly name; simplest: look for the
    # version string the compiler also writes into the AssemblyFileVersion / InformationalVersion attributes
    data = open(p, "rb").read()
    m = re.findall(rb"[\x00-\x40](\d+\.\d+\.\d+(?:\.\d+)?)(?:\+[ -~]*)?\x00", data)       # FileVersion / InformationalVersion ("1.1.0+build ...") blobs
    return sorted(set(x.decode() for x in m))


errors = []
csproj = open(os.path.join(ROOT, "RaymarchedPlumeTrails.csproj"), encoding="utf-8").read()
ver = re.search(r"<Version>([^<]+)</Version>", csproj).group(1)
vf = json.load(open(os.path.join(GD, "RaymarchedPlumeTrails.version")))
vv = "%d.%d.%d" % (vf["VERSION"]["MAJOR"], vf["VERSION"]["MINOR"], vf["VERSION"]["PATCH"])
base = ver.split("-")[0]      # the .version file and the DLL file version carry no "-beta.N"
if vv != base:
    errors.append("version file says %s, csproj says %s" % (vv, ver))

dll = os.path.join(GD, "Plugins", "RaymarchedPlumeTrails.dll")
built = os.path.join(ROOT, "bin", "RaymarchedPlumeTrails.dll")
if md5(dll) != md5(built):
    errors.append("GameData DLL is not the last build (bin/): run the deploy")
dv = dll_version(dll)
if not any(x.startswith(base) for x in dv):
    errors.append("the DLL carries versions %s, not %s" % (dv, ver))

bundle = os.path.join(GD, "Bundles", "raymarchedplumetrails_bundle")
ubundle = os.path.join(UNITY, "AssetBundles", "raymarchedplumetrails_bundle")
if md5(bundle) != md5(ubundle):
    errors.append("GameData bundle is not the last Unity build")
for f in os.listdir(os.path.join(ROOT, "Shaders")):
    u = os.path.join(UNITY, "Assets", "RaymarchedPlumeTrails", f)
    if not os.path.isfile(u) or md5(u) != md5(os.path.join(ROOT, "Shaders", f)):
        errors.append("shader %s in Unity differs from Shaders/ (bundle built from old sources?)" % f)
if os.path.getmtime(ubundle) < max(os.path.getmtime(os.path.join(ROOT, "Shaders", f)) for f in os.listdir(os.path.join(ROOT, "Shaders"))):
    errors.append("a shader is newer than the bundle: rebuild the bundle")

if errors:
    print("NOT RELEASABLE:")
    for e in errors:
        print("  -", e)
    sys.exit(1)

out = os.path.join(ROOT, "Releases", "RaymarchedPlumeTrails-%s.zip" % ver)
os.makedirs(os.path.dirname(out), exist_ok=True)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for dp, dn, fn in os.walk(GD):
        dn[:] = [d for d in dn if d != "PluginData"]
        for f in fn:
            full = os.path.join(dp, f)
            z.write(full, os.path.relpath(full, ROOT))
    z.write(os.path.join(ROOT, "LICENSE"), "LICENSE")
    chl = os.path.join(ROOT, "Docs", "changelog_%s.md" % ver)
    if os.path.isfile(chl):
        z.write(chl, "changelog.md")
print("release zip:", out, "(%d KB)" % (os.path.getsize(out) // 1024))
print("DLL", md5(dll), " bundle", md5(bundle))
