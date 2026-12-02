#!/usr/bin/env python3
"""Build the update .zip and post it, with a micro changelog, to a private Discord channel.

Uses a Discord WEBHOOK (channel settings -> Integrations -> Webhooks -> New webhook -> copy URL), so no
always-running bot is needed. Standard library only.

    python Tools/discord_release.py              # dry run: builds the zip, prints the message, sends NOTHING
    python Tools/discord_release.py --send       # builds and posts to Discord

Webhook URL: environment variable DISCORD_WEBHOOK_URL, or the first line of Tools/discord_webhook.txt
(keep that file out of any repo - it is a secret).
Changelog:  Docs/changelog_next.md (override with --changelog). It is written per update and posted as-is.
Zip:        GameData/RaymarchedPlumeTrails (without PluginData/) + Tweaks/ (any presets, e.g. tuning.cfg).
"""
import argparse, datetime, hashlib, io, json, os, sys, urllib.request, uuid, zipfile

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
MOD = os.path.join(ROOT, "GameData", "RaymarchedPlumeTrails")
DISCORD_LIMIT = 24 * 1024 * 1024      # webhook upload limit is 25 MB on a normal server (more when boosted)
MSG_LIMIT = 1900                      # Discord message content limit is 2000


def md5(path):
    h = hashlib.md5()
    with open(path, "rb") as f:
        h.update(f.read())
    return h.hexdigest()


def version():
    with open(os.path.join(MOD, "RaymarchedPlumeTrails.version"), encoding="utf-8") as f:
        v = json.load(f)["VERSION"]
    return "%d.%d.%d" % (v["MAJOR"], v["MINOR"], v["PATCH"])


def build_zip(label):
    stamp = datetime.datetime.now().strftime("%Y-%m-%d_%H%M")
    name = "RaymarchedPlumeTrails_%s_%s%s.zip" % (version(), stamp, ("_" + label) if label else "")
    out = os.path.join(ROOT, "Snapshots", "discord", name)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        for base, dirs, files in os.walk(MOD):
            dirs[:] = [d for d in dirs if d != "PluginData"]       # never ship a local tuning.cfg
            for fn in files:
                full = os.path.join(base, fn)
                z.write(full, os.path.join("GameData", "RaymarchedPlumeTrails", os.path.relpath(full, MOD)))
        tweaks = os.path.join(ROOT, "Tweaks")
        if os.path.isdir(tweaks):
            for fn in sorted(os.listdir(tweaks)):
                z.write(os.path.join(tweaks, fn), os.path.join("Tweaks", fn))
    return out


def webhook_url():
    url = os.environ.get("DISCORD_WEBHOOK_URL", "").strip()
    if not url:
        p = os.path.join(ROOT, "Tools", "discord_webhook.txt")
        if os.path.isfile(p):
            with open(p, encoding="utf-8") as f:
                url = f.readline().strip()
    return url


def post(url, content, zip_path):
    boundary = uuid.uuid4().hex
    body = io.BytesIO()

    def part(headers, data):
        body.write(("--%s\r\n%s\r\n\r\n" % (boundary, headers)).encode("utf-8"))
        body.write(data if isinstance(data, bytes) else data.encode("utf-8"))
        body.write(b"\r\n")

    part('Content-Disposition: form-data; name="payload_json"\r\nContent-Type: application/json',
         json.dumps({"content": content}))
    with open(zip_path, "rb") as f:
        part('Content-Disposition: form-data; name="files[0]"; filename="%s"\r\n'
             'Content-Type: application/zip' % os.path.basename(zip_path), f.read())
    body.write(("--%s--\r\n" % boundary).encode("utf-8"))
    req = urllib.request.Request(url + ("&" if "?" in url else "?") + "wait=true", data=body.getvalue(), method="POST",
                                 headers={"Content-Type": "multipart/form-data; boundary=" + boundary,
                                          "User-Agent": "RaymarchedPlumeTrails-release/1.0"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.status


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--send", action="store_true", help="actually post to Discord (default: dry run)")
    ap.add_argument("--changelog", default=os.path.join(ROOT, "Docs", "changelog_next.md"))
    ap.add_argument("--label", default="", help="short label appended to the zip name")
    a = ap.parse_args()

    if not os.path.isfile(a.changelog):
        sys.exit("No changelog at %s - write it first (a few short lines)." % a.changelog)
    with open(a.changelog, encoding="utf-8") as f:
        changelog = f.read().strip()

    zip_path = build_zip(a.label)
    size = os.path.getsize(zip_path)
    dll = md5(os.path.join(MOD, "Plugins", "RaymarchedPlumeTrails.dll"))
    bundle = md5(os.path.join(MOD, "Bundles", "raymarchedplumetrails_bundle"))
    head = "**Raymarched Plume Trails %s - update**\n" % version()
    tail = "\n`dll %s` `bundle %s`\nInstall: unpack into the KSP folder (GameData/...). Tweaks/ = optional presets." % (dll[:8], bundle[:8])
    room = MSG_LIMIT - len(head) - len(tail)
    content = head + (changelog if len(changelog) <= room else changelog[:room - 3] + "...") + tail

    print("zip:      %s (%.2f MB)" % (zip_path, size / 1048576.0))
    print("--- message (%d chars) ---\n%s\n---" % (len(content), content))
    if size > DISCORD_LIMIT:
        sys.exit("Zip is over the Discord upload limit (%.0f MB); not sending." % (DISCORD_LIMIT / 1048576.0))
    if not a.send:
        print("Dry run - nothing sent. Re-run with --send to post.")
        return
    url = webhook_url()
    if not url:
        sys.exit("No webhook: set DISCORD_WEBHOOK_URL or put the URL in Tools/discord_webhook.txt")
    print("Discord replied HTTP", post(url, content, zip_path))


if __name__ == "__main__":
    main()
