#!/usr/bin/env python3
"""Publish the current build to D:\\PlumeBot\\latest, where PlumeBot.exe picks it up and posts it to Discord.

Copies GameData/RaymarchedPlumeTrails (without PluginData), Tweaks/ and Docs/changelog_next.md (as changelog.md).
Run it right after a deploy; the bot waits until the folder stops changing before it posts.
"""
import os, shutil, sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
DEST = os.environ.get("PLUMEBOT_LATEST", r"Z:\PlumeBot\latest")      # the share \\Hp-z230\nvme (it was D: before October 2026)

if os.path.basename(os.path.normpath(DEST)).lower() != "latest":
    sys.exit("refusing to clear %r: the target folder must be named 'latest'" % DEST)

if os.path.isdir(DEST):
    shutil.rmtree(DEST)
os.makedirs(DEST)

shutil.copytree(os.path.join(ROOT, "GameData", "RaymarchedPlumeTrails"),
                os.path.join(DEST, "GameData", "RaymarchedPlumeTrails"),
                ignore=shutil.ignore_patterns("PluginData"))
tweaks = os.path.join(ROOT, "Tweaks")
if os.path.isdir(tweaks):
    shutil.copytree(tweaks, os.path.join(DEST, "Tweaks"))
chlog = os.path.join(ROOT, "Docs", "changelog_next.md")
if os.path.isfile(chlog):
    shutil.copyfile(chlog, os.path.join(DEST, "changelog.md"))
print("published to", DEST)
