# Adding Raymarched Plume Trails to CKAN

CKAN lists a mod from a small metadata file (`.netkan`) kept in the **KSP-CKAN/NetKAN** repository. A bot reads it, looks at the mod's SpaceDock page and turns every new SpaceDock release into a CKAN entry by itself. So the work is done ONCE (a pull request); after that each release you put on SpaceDock appears in CKAN without anything else.

Our file is already in this repo: `RaymarchedPlumeTrails.netkan`.

## 0. Before you start (checks)

1. The mod must already be on SpaceDock (it is: the `$kref` in our file points at SpaceDock mod 4618 - open `https://spacedock.info/mod/4618` and make sure that really is Raymarched Plume Trails; if the number is wrong, fix `$kref`).
2. The SpaceDock zip must contain `GameData/RaymarchedPlumeTrails/...` (that is what CKAN installs by default: the folder named like the `identifier`). The zip made by the release step does.
3. Check `RaymarchedPlumeTrails.netkan`:
   - `identifier` is `RaymarchedPlumeTrails` (case-sensitive, never changes later).
   - `license` is `CC-BY-NC-SA-4.0` (it must be a license CKAN knows; this is the one the LICENSE file uses).
   - `resources.x_screenshot` points at `README_screenshot.png`, which is NOT in the repo at the moment: add the image or delete that line (a dead link is flagged).
   - `recommends` / `depends`: CKAN only accepts identifiers of mods that exist in CKAN. Check each name (ModuleManager, Waterfall, Avalanche, SmokeScreen) on https://github.com/KSP-CKAN/CKAN-meta or the CKAN client search, and remove the ones that do not exist.
4. The `.version` file (`GameData/RaymarchedPlumeTrails/RaymarchedPlumeTrails.version`) must be reachable at its `URL` (raw GitHub, `main` branch). The repo has to be public and the file pushed.

## 1. Submit the .netkan

1. Make a GitHub account (if you have none) and **fork** https://github.com/KSP-CKAN/NetKAN .
2. In your fork put our file at `NetKAN/RaymarchedPlumeTrails.netkan` (same content as the repo's `RaymarchedPlumeTrails.netkan`).
3. Open a **pull request** to KSP-CKAN/NetKAN. Title like "Add Raymarched Plume Trails"; in the text give the SpaceDock link and the repository link.
4. The pull request runs automatic checks (the file is parsed and the mod is inflated from SpaceDock). If a check fails, the message says what: usually a wrong identifier, an unknown license, a missing dependency, or a bad link. Fix it in the same PR.
5. A CKAN maintainer reviews and merges it.

## 2. After it is merged

- The bot adds the mod to CKAN within a few hours and keeps up with SpaceDock: every new release becomes a CKAN version automatically. Nothing else to do per release, but make sure each SpaceDock release has the right "KSP version" (1.12.x) and a changelog.
- Users find it in the CKAN client (search "Plume").
- If the metadata needs to change later (new dependency, new link): open another PR editing the same `.netkan`.

## 3. Things that commonly go wrong

- **Wrong zip layout:** if the SpaceDock zip has no `GameData/RaymarchedPlumeTrails/` folder, CKAN installs nothing. Check the zip after the release step.
- **Identifier or `$kref` typo:** the check says "mod not found on SpaceDock".
- **`recommends` of a mod that is not in CKAN:** the check fails; remove it.
- **Mod on SpaceDock is unpublished or private:** the bot cannot read it.
- **Conflict with another mod:** if it should not be installed together with something, CKAN has `conflicts`. GroundBlastFx is not a hard conflict (both mods only draw pad steam, one switch turns one of them off), so leave it out; a note in the README is enough.

## What this guide is based on / not checked

Based on the CKAN specification page (`Spec.md`): `.netkan` is a superset of `.ckan`, `spec_version`, `identifier`, `$kref`, `license`, `resources` are the basics, the bot inflates from SpaceDock, the `install` default is the folder named like the identifier, and mods are submitted as pull requests to NetKAN. NOT checked: the exact wording of NetKAN's own contributing page (the page address I tried did not exist), whether CKAN asks the SpaceDock author for consent, how long the bot takes (I wrote "a few hours" from experience, not from a source), and whether Avalanche / SmokeScreen are CKAN identifiers - verify those in the client before the PR.
