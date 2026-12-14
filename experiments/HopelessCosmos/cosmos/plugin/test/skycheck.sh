#!/bin/sh
# skycheck.sh: builds and runs SkyCheck (the plugin's own Sky.cs and Bodies.cs, outside the game).  G=<game Bin64 copy>
G=${G:-/home/claude/gamebin}; A=${A:-/usr/lib/mono/4.8-api}; cd "$(dirname "$0")/.." && mkdir -p out
mcs -nologo -nostdlib -noconfig -r:$A/mscorlib.dll -r:$A/System.dll -r:$A/System.Core.dll -r:$A/System.Xml.dll -r:$A/Facades/netstandard.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -out:out/SkyCheck.exe src/Sky.cs src/Bodies.cs test/SkyCheck.cs || exit 1
MONO_PATH=$G mono out/SkyCheck.exe
