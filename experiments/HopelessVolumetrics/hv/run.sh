#!/bin/bash
# The whole simulation, built and checked with no game assemblies at all.
set -e
cd "$(dirname "$0")"
for t in Physics Dynamics Profile Bridge Weather Night Plume Field Radiative Upper Humid Storm Electric Cyclone Bridge2 Moist Shadow Day Years Face Precip Ground Snow Flake Pack Handshake Soil Zonal Presence Tops StormDraw WindPowerTest VisibilityTest Regress042; do
  mcs -target:exe -out:test/$(echo $t | tr A-Z a-z).exe -langversion:6 src/*.cs test/$t.cs
done
mono test/physics.exe;  echo
mono test/dynamics.exe; echo
mono test/profile.exe; echo
mono test/bridge.exe; echo
mono test/weather.exe; echo
mono test/night.exe;    echo
mono test/plume.exe;    echo
mono test/field.exe;    echo
mono test/radiative.exe;echo
mono test/upper.exe;   echo
mono test/humid.exe; echo
mono test/storm.exe; echo
mono test/electric.exe; echo
mono test/cyclone.exe; echo
mono test/bridge2.exe; echo
mono test/moist.exe; echo
mono test/shadow.exe; echo
mono test/day.exe; echo
mono test/years.exe; echo
mono test/face.exe; echo
mono test/precip.exe; echo
mono test/ground.exe; echo
mono test/snow.exe
mono test/flake.exe
mono test/pack.exe
mono test/handshake.exe
mono test/soil.exe
mono test/zonal.exe
mono test/presence.exe
mono test/tops.exe
mono test/stormdraw.exe
mono test/windpowertest.exe
mono test/visibilitytest.exe
mono test/regress042.exe; echo
