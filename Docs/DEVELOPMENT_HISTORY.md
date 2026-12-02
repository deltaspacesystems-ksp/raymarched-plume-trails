# Raymarched Plume Trails — historia rozwoju (odzyskana częściowo)

Oryginał, `Docs/DEVELOPMENT_HISTORY.md`, ważył **62 572 bajty** i zginął 5 września 2026
razem z folderem projektu. Nie da się go odtworzyć: 23 sierpnia został przeniesiony
jedną komendą z notatek projektu do `Docs/`, bez wypisywania treści, więc
transkrypty jej nie zawierają, a plik źródłowy w pamięci skasowano przy przenosinach.

To, co poniżej i w `odzyskane/`, to wszystko, co przetrwało.

## Co przetrwało

**`odzyskane/reference_smoke_rendering_lessons.md`** — destylat wniosków technicznych:
naleśniki, dither, wypalany szum i pułapki Unity/KSP, które wracały raz za razem.
To jest najbliższe temu, po co historia rozwoju w ogóle istniała.

**`odzyskane/project_volumetric_contrails.md`** — architektura, lokalizacje, workflow
budowania i wgrywania.

**`odzyskane/project_hairyblob_particle_fork.md`** — dlaczego gałąź na cząsteczkach
została porzucona i dlaczego kule per kłąb nie mogły zadziałać.

**`odzyskane/project_mod_is_distributed.md`** — mod trafia do innych ludzi, więc błędy
pakowania są niewidoczne lokalnie.

**`odzyskane/feedback_headless_unity_bundle_build.md`** — bundle buduje się z CLI Unity;
najpierw zmirroruj shader, nie podawaj `-nographics`.

**`odzyskane/feedback_snapshot_every_build.md`** — snapshotuj każdy build. Powstało po
tym, jak dobre stany ginęły przez nadpisanie. Ironicznie: 91 snapshotów zginęło, bo
leżały w tym samym folderze, który przepadł. Od 7 września `Tools/snapshot.sh` kopiuje
je równolegle poza tę maszynę.

**`odzyskane/00_*`, `01_*`, `02_*`** — fragmenty samego oryginału wyłuskane z transkryptów,
w tym jego nagłówek i część wpisów. Około 12 tys. znaków z 62 tys.

## Nagłówek oryginału, zachowany w całości

> Archived from the project notes on 2026-08-23. This is a chronological log of
> root causes, fixes and dead ends from roughly three weeks of work. It was living in a
> memory file that had grown to 62KB and was being loaded into context every session;
> **most of what it records is now captured in code comments, TODO.md, and the READMEs in
> Snapshots/.** Kept here because the reasoning behind past decisions is worth having,
> even though it is not something to re-read on every session.

To zdanie jest istotne i pocieszające: sam plik deklarował, że jego treść żyje przede
wszystkim w komentarzach w kodzie. A komentarze odzyskaliśmy w całości — shader
zweryfikowany co do znaku, C# odtworzone z tych samych komend, którymi powstawało.
