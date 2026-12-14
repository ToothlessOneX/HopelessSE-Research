"""
The terrain half of PlanetLab.

These four modules are the SAME FILES the shipped worlds were generated from,
copied rather than reimplemented. That is deliberate: a second implementation
of a heightmap generator is a second set of bugs, and the whole point of
generating on your own machine is to get the worlds the mod actually has.

  gen_planet_maps   noise, the cube faces, fourteen archetypes, the PNG writer
  newarch           Terminator and Spire, the cellular towers, the cut profiles
  moonarch          Cinder, Seam, Fissure and Floe
  gen_mat           material maps: elevation bands, biomes, lakes and ore

Nothing on the path PlanetLab takes imports anything but numpy. repaint_ore's
own main() reaches for PIL and scipy, and gen_mat pulls in the standard
library, but neither is on that path.
"""
