#!/usr/bin/env bash
# Snapshot the current state of the mod: sources, shaders, and the built artifacts.
#
# Exists because several builds that were judged good during development were lost by
# being overwritten in GameData, with no commit behind them. A snapshot is cheap; losing
# a state you liked and cannot describe precisely is not.
#
# Usage:  Tools/snapshot.sh <label> ["one line describing what this state is"]
# Example: Tools/snapshot.sh cauliflower-good "user liked the silhouette, interior still flat"

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LABEL="${1:-unlabelled}"
NOTE="${2:-}"
STAMP="$(date +%Y-%m-%d_%H%M)"
DEST="$ROOT/Snapshots/${STAMP}-${LABEL}"

if [ -e "$DEST" ]; then
    echo "refusing to overwrite an existing snapshot: $DEST" >&2
    exit 1
fi

mkdir -p "$DEST"
cp -r "$ROOT/Source" "$ROOT/Shaders" "$DEST/"

DLL="$ROOT/GameData/RaymarchedPlumeTrails/Plugins/RaymarchedPlumeTrails.dll"
BUNDLE="$ROOT/GameData/RaymarchedPlumeTrails/Bundles/raymarchedplumetrails_bundle"
[ -f "$DLL" ] && cp "$DLL" "$DEST/"
[ -f "$BUNDLE" ] && cp "$BUNDLE" "$DEST/"

# The checksums are the point: they are what lets a state be identified later from a
# screenshot conversation ("which build was that?") rather than guessed at.
{
    echo "# Snapshot ${STAMP} - ${LABEL}"
    echo
    [ -n "$NOTE" ] && { echo "$NOTE"; echo; }
    echo "## Checksums"
    echo
    echo '```'
    [ -f "$DEST/RaymarchedPlumeTrails.dll" ] && (cd "$DEST" && md5sum RaymarchedPlumeTrails.dll)
    [ -f "$DEST/raymarchedplumetrails_bundle" ] && (cd "$DEST" && md5sum raymarchedplumetrails_bundle)
    echo '```'
    echo
    echo "## Restore"
    echo
    echo 'Copy Source/ and Shaders/ back over the project, then rebuild. The DLL and'
    echo 'bundle here are the exact artifacts this state produced, so they can also be'
    echo 'dropped straight into a GameData install without rebuilding anything.'
} > "$DEST/README.md"

# ---------------------------------------------------------------- off-machine copy
# Snapshots used to live only inside the project folder. That protects against a bad
# edit and not at all against losing the folder - on 2026-09-05 the folder went and
# took all 91 snapshots with it, while a month-old push to GitHub was the newest thing
# left. A copy on the same disk as the thing it protects is not a backup.
#
# The mirror lives on the \Hp-z230 server, so it also survives this machine dying.
#
# Addressed by SHARE NAME, never by drive letter. The server's mapped letters are not
# stable: after a disk was added on 2026-09-13, X: silently moved from the backup HDD
# to \Hp-z230\c-hp230 - the server's SYSTEM disk - and a letter-based mirror would have
# started writing snapshots onto it. The share name follows the disk, the letter does
# not. Override with SNAPSHOT_MIRROR if the share itself ever moves.
#
# An unreachable mirror is a WARNING, never a failure. The local snapshot is already
# written by this point, and aborting because a share is asleep would only teach us to
# stop running the script - which is how the folder came to be the only copy.
MIRROR="${SNAPSHOT_MIRROR:-//Hp-z230/x/ksp-mod-backup/snapshots}"
UNITY_PROJECT="${UNITY_PROJECT:-C:/claude-projects/PlumeUnity}"

if mkdir -p "$MIRROR" 2>/dev/null && cp -r "$DEST" "$MIRROR/" 2>/dev/null; then
    echo "mirror: $MIRROR/${STAMP}-${LABEL}"

    # The Unity project is not in the repo, and RenderPreview.cs - the harness that
    # renders the shader to a PNG without launching KSP - exists nowhere else at all.
    # The .meta files ride along on purpose: without them Unity reassigns asset GUIDs
    # on import and BuildBundle stops finding the shader by name.
    if [ -d "$UNITY_PROJECT/Assets" ]; then
        UDEST="$MIRROR/unity-assets"
        mkdir -p "$UDEST"
        cp -r "$UNITY_PROJECT/Assets/RaymarchedPlumeTrails" "$UDEST/" 2>/dev/null
        cp -r "$UNITY_PROJECT/Assets/Editor" "$UDEST/" 2>/dev/null
        echo "mirror: $UDEST"
    fi
else
    echo "WARNING: mirror unreachable ($MIRROR) - this snapshot is LOCAL ONLY" >&2
fi

echo "snapshot: $DEST"
[ -f "$DEST/RaymarchedPlumeTrails.dll" ] && md5sum "$DEST/RaymarchedPlumeTrails.dll"
[ -f "$DEST/raymarchedplumetrails_bundle" ] && md5sum "$DEST/raymarchedplumetrails_bundle"
