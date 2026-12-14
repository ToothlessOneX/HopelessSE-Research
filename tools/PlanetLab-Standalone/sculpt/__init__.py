"""PlanetSculpt's engine: brush shapes, dabs, strokes, layers, erosion.

WHY THIS FOLDER LIVES INSIDE PlanetLab AND NOT BESIDE IT. PlanetSculpt ships to
subscribers as part of the mod, and a mod folder is published wholesale. A
sculpting engine one directory up would be a program that runs here and nowhere
else -- which is the same failure as a test that only passes on the machine
that wrote it.

THE IMPORT RULE, WHICH IS THE WHOLE REASON THIS DOCSTRING EXISTS. Everything
under PlanetLab/ is imported FLAT: `from terrain.erode import ...`, exactly the
way planetlab.py does it, with the PlanetLab folder itself on sys.path. Do not
reach these modules as `PlanetLab.sculpt` from the repository root. It would
appear to work, and it would quietly load `terrain` a second time under a
second name, leaving two copies of the cube mapping in one process. That is the
precise shape of the bug the note on _sample_cube in planetlab.py warns about:
"a second hand-written copy of a mapping this fiddly is exactly how two halves
of a program end up drawing different worlds". Here it would not even be
hand-written -- it would be the same source, loaded twice, and therefore
impossible to spot by reading either copy.

Scripts outside the mod folder that use this engine put BOTH the repository
root and the PlanetLab folder on sys.path and then import `sculpt` and
`terrain` flat. regress/sculpt_check.py is the example to copy.
"""
