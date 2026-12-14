#!/bin/sh
# check_water_api.sh - every Hopeless Water member HopelessBiosphere reads by reflection must still exist in Water's source (saved tool).
# usage: sh check_water_api.sh <HopelessWater repo>/projects/water/src
S=$1; f=0
c() { if grep -qE "$2" "$S/$1"; then echo "PASS $1: $3"; else echo "FAIL $1: $3"; f=1; fi; }
c PlanetWater.cs 'namespace HopelessWater' 'namespace HopelessWater'
c PlanetWater.cs 'static class PlanetWater' 'class PlanetWater'
c PlanetWater.cs 'static Func<Vector3D, WaterSample> For\(Vector3D p\)' 'For(Vector3D)'
c PlanetWater.cs 'static double Shift\(MyPlanet planet, Entry e\)' 'Shift(MyPlanet, Entry)'
c PlanetWater.cs 'static readonly Dictionary<long, Entry> _by' '_by: Dictionary<long, Entry>'
c PlanetWater.cs 'public Manifest M; public double K' 'Entry.M, Entry.K'
c PlanetWater.cs 'level = m.SeaRadius \* k \+ shift' 'sea level = SeaRadius * k + shift'
c PlanetWater.cs 'Lakes\[L\].Level \* k \+ shift' 'lake level = Level * k + shift'
c worlds/Manifest.cs 'public bool Ocean\(Vector3D d\)' 'Manifest.Ocean(Vector3D)'
c worlds/Manifest.cs 'public int LakeAt\(Vector3D d\)' 'Manifest.LakeAt(Vector3D)'
c worlds/Manifest.cs 'public double R, MinRadius, SeaRadius' 'Manifest.SeaRadius'
c worlds/Manifest.cs 'public byte\[\] LakeKind; public byte SeaKind, SeaSalt' 'LakeKind, SeaKind, SeaSalt'
c worlds/Manifest.cs 'public Lake\[\] Lakes' 'Manifest.Lakes'
c worlds/Manifest.cs 'struct Lake \{ public Vector3D Dir; public double Level' 'Lake.Level'
c worlds/Manifest.cs 'public bool ClimateAt\(Vector3D d, double surfM, out double meanC, out double dayRangeC\)' 'Manifest.ClimateAt'
c worlds/Manifest.cs 'public float\[\] ClimMean' 'Manifest.ClimMean'
[ $f = 0 ] && echo "ALL PASS" || echo "SOME FAIL"; exit $f
