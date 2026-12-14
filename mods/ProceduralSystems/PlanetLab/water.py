"""
Data/WaterConfig.xml for a world PlanetLab just made.

WHAT THIS IS FOR

Water Mod (workshop 2200451495) floods a planet if, and only if, some mod in
the world carries a Data/WaterConfig.xml with a PlanetConfig whose SubtypeId
matches the planet's generator. Procedural Systems ships one covering its own
four wet archetypes. A world PlanetLab writes has a NEW generator subtype --
named after the world -- so it matches nothing in that file and gets no water,
however wet the archetype it was made from is.

So a PlanetLab world with a sea got a sea-shaped basin and nothing in it, and
the "Preview sea level" slider drew a shoreline the game would never produce.
This closes that.

IT CREATES NO DEPENDENCY, WHICH IS THE WHOLE REASON IT IS SAFE

Water Mod finds the file by scanning every mod in the world for it:

    foreach (var mod in MyAPIGateway.Session.Mods)
        if (MyAPIGateway.Utilities.FileExistsInModLocation("Data\\WaterConfig.xml", mod))

No pointer file, no registration, no API call, no <DependencyIds>. A player
without Water Mod has an unread XML file in a mod folder, which costs them
nothing at all. metadata.mod is untouched and nobody is force-subscribed. The
game itself never parses it either: Space Engineers reads *.sbc out of Data/
and this is .xml, so it cannot collide with a definition.

THE RADIUS NUMBER, WHICH IS NOT WHAT ANYONE EXPECTS

<Radius> is neither metres nor a fraction of planet radius. WaterComponent.cs:

    Radius = Planet.MinimumRadius * Settings.Radius

and MinimumRadius = R * (1 + HillParams.Min). So it is a ratio against the
MINIMUM VOXEL RADIUS. PlanetLab's sea slider is a normalised height in the
heightmap's own 0..1 range, and a heightmap value h sits at radius fraction

    1 + hill_min + h * (hill_max - hill_min)

so

    Radius = (1 + hill_min + sea * span) / (1 + hill_min)

R cancels, so ONE NUMBER SERVES EVERY PLANET SIZE -- a 19 km moon and a 120 km
world share a line. Do not try to scale it. Checked against the shipped
Continental entry, which is 0.99132 / 0.97 = 1.02198.

EVERY MaterialId HERE IS "Water", INCLUDING THE LAVA, AND THAT IS DELIBERATE

A mod cannot bind a water to a material it defines in its own config.
WaterSettings.MaterialId resolves in its SETTER, and that setter runs during
SerializeFromXML, which parses the whole document before LoadConfig registers a
single MaterialConfig out of it. So the lookup misses and the water silently
gets a default MaterialConfig. Naming Water Mod's own "Lava" is worse, not
better: whether it binds depends on the world's arbitrary mod order, so it
would work for some players and not others, invisibly.

"Water" is the one name that is safe either way -- Water Mod's Water and a
default MaterialConfig have the same density (1024) and viscosity (0.05). The
physics is then carried by <Buoyancy>, which is not a fudge:

    BuoyancyForce = -gravity * Material.Density * displacement * Settings.Buoyancy

Density and Buoyancy only ever appear as a product, so Buoyancy is
(intended density / 1024) exactly.

TEXTURES ARE WATER MOD'S OWN. WE SHIP NONE

Every <Texture> is a TransparentMaterial Water Mod itself defines: JWater,
JWaterDark, JLava. A typo is not an error -- an EMPTY string is silently
replaced with JWater, but a wrong non-empty name renders nothing at all. Only
those three names appear below and check_texture is the guard.

THE PROFILES BELOW ARE THE SHIPPED ONES, COPIED, NOT INVENTED

Ordinary water is Continental's; the shallow-world variant is Archipelago's;
methane is Methane's, including the 0.517 buoyancy derived from Cassini
bathymetry; lava is Volcanic's. Those four were measured and tuned against
real heightmaps. Making up a fifth profile for a world PlanetLab invented
would be guessing with a straight face.
"""

# Texture names that are known to exist. A name outside this list renders as
# nothing, silently, so it is checked rather than trusted.
#
# THIS COMMENT USED TO SAY "the only TransparentMaterial subtypes Water Mod
# ships", AND THAT WAS FALSE. Water Mod ships twenty-two of them: JWater,
# JWater2, JWaterOld, JWaterDark, JWaterLight, JWaterFull, JWaterFullLight,
# JLava, JFoam, JFoamLight, JGodRay, JBubble, JBubbles, JSplash,
# JPhysicalSplash, JPhysicalSplashSmall, JSeagull, JHotTub, JCheese, JBeans,
# JDebug and XboxWater_cm. Three was the list this mod had chosen to use, and
# writing it down as the list that EXISTS is how a guard comes to enforce
# somebody's old shortlist instead of the truth -- it would have rejected a
# correct name.
#
# ProcSysMethane is OURS, defined in Data/ProcSys_TransparentMaterials.sbc,
# because every water-shaped texture Water Mod ships is blue and a methane sea
# should not be. See that file.
TEXTURES = ("JWater", "JWater2", "JWaterOld", "JWaterDark", "JWaterLight",
            "JWaterFull", "JWaterFullLight", "JLava", "ProcSysMethane")


# Each profile is everything below <Radius>, which is the only per-world value.
# Copied from work/ProceduralSystems/Data/WaterConfig.xml.
PROFILES = {
    "water": {
        "WaveHeight": 0.6, "WaveSpeed": 0.04, "WaveScale": 3,
        "Buoyancy": 1, "EnableFish": True, "EnableSeagulls": True,
        "Texture": "JWater", "Transparent": True, "Lit": True,
        "FogColor": (0.05, 0.18, 0.25),
        "CollectionRate": 1, "TideHeight": 2, "TideSpeed": 0.05,
        "EnableFoam": True, "CrushDamage": 0.5, "PlayerDrag": True,
        "CurrentSpeed": 0.5, "CurrentScale": 0.005, "Volumetric": False,
        "ColorIntensity": 3, "Specularity": 8, "SpecularIntensity": 2,
        "AmbientColorIntensity": 0.1, "DistantRadiusOffset": 0.01,
    },
    # A shallower world's total relief makes identical waves read as rougher
    # water against the land, so these are pulled back and the current raised.
    "shallow": {
        "WaveHeight": 0.45, "WaveSpeed": 0.05, "WaveScale": 2.5,
        "Buoyancy": 1, "EnableFish": True, "EnableSeagulls": True,
        "Texture": "JWater", "Transparent": True, "Lit": True,
        "FogColor": (0.04, 0.20, 0.26),
        "CollectionRate": 1, "TideHeight": 3, "TideSpeed": 0.05,
        "EnableFoam": True, "CrushDamage": 0.5, "PlayerDrag": True,
        "CurrentSpeed": 0.7, "CurrentScale": 0.006, "Volumetric": False,
        "ColorIntensity": 3, "Specularity": 8, "SpecularIntensity": 2,
        "AmbientColorIntensity": 0.1, "DistantRadiusOffset": 0.01,
    },
    # THE TEXTURE IS OURS AND THE REASON IS MEASURED. JWaterDark, which this
    # used, has mean RGB (40.5, 87.1, 107.9) -- blue sits 67 above red, and
    # the texture is the whole of the surface colour because every billboard
    # colour in Water Mod's renderer is white. ProcSysMethane is the same kind
    # of object in amber: mean (91.3, 56.7, 24.2), red 67 above blue, the same
    # figure mirrored.
    "methane": {
        "WaveHeight": 0.05, "WaveSpeed": 0.03, "WaveScale": 6,
        "Buoyancy": 0.517, "EnableFish": False, "EnableSeagulls": False,
        "Texture": "ProcSysMethane", "Transparent": True, "Lit": True,
        "FogColor": (0.08, 0.05, 0.02),
        "CollectionRate": 1, "TideHeight": 1, "TideSpeed": 0.03,
        "EnableFoam": False, "CrushDamage": 0.5, "PlayerDrag": True,
        "CurrentSpeed": 0.2, "CurrentScale": 0.004, "Volumetric": False,
        "ColorIntensity": 3, "Specularity": 8, "SpecularIntensity": 2,
        "AmbientColorIntensity": 0.1, "DistantRadiusOffset": 0.01,
    },
    "lava": {
        "WaveHeight": 0.15, "WaveSpeed": 0.02, "WaveScale": 8,
        "Buoyancy": 2.539, "EnableFish": False, "EnableSeagulls": False,
        "Texture": "JLava", "Transparent": False, "Lit": False,
        "FogColor": (0.35, 0.06, 0.01),
        "CollectionRate": 1, "TideHeight": 0.5, "TideSpeed": 0.02,
        "EnableFoam": False, "CrushDamage": 15, "PlayerDrag": True,
        "CurrentSpeed": 0.1, "CurrentScale": 0.004, "Volumetric": False,
        "ColorIntensity": 6, "Specularity": 2, "SpecularIntensity": 0.4,
        "AmbientColorIntensity": 1, "DistantRadiusOffset": 0.005,
    },
}

# Which profile an archetype's sea should use. The three named worlds are the
# ones the mod itself gives a non-water sea to; everything else is water,
# which is the right default for ground that was drawn with a coastline.
BY_ARCHETYPE = {
    "Methane": "methane",
    "Volcanic": "lava",
    "Archipelago": "shallow",
    "Floe": "shallow",
}


def profile_for(archetype):
    """The profile name for an archetype. Water unless it is one of the three."""
    return BY_ARCHETYPE.get(archetype, "water")


def radius(sea, hill_min, hill_max):
    """
    <Radius>, from a normalised sea level and the world's hill params.

    Returns None when there is no sea to describe, which is the signal not to
    write the file at all -- an empty WaterConfig is a file that says a world
    has water at radius 1.0, which is water at the bottom of every valley.
    """
    span = hill_max - hill_min
    if sea is None or sea <= 0.0 or span <= 0.0:
        return None
    base = 1.0 + hill_min
    if base <= 0.0:
        return None
    return (base + sea * span) / base


def check_texture(name):
    """A texture Water Mod does not ship renders as nothing, silently."""
    if name not in TEXTURES:
        raise ValueError(
            "%r is not a texture Water Mod ships. Only %s exist, and a wrong "
            "name renders as nothing with no error." % (name, ", ".join(TEXTURES)))


def _bool(v):
    return "true" if v else "false"


def _num(v):
    """Invariant, and short. 1.02198 rather than 1.0219800000000001."""
    if isinstance(v, bool):
        return _bool(v)
    if isinstance(v, float):
        s = ("%.5f" % v).rstrip("0").rstrip(".")
        return s or "0"
    return str(v)


ORDER = ("WaveHeight", "WaveSpeed", "WaveScale", "Buoyancy",
         "EnableFish", "EnableSeagulls")
TAIL = ("Transparent", "Lit")
AFTER_FOG = ("CollectionRate", "TideHeight", "TideSpeed", "EnableFoam",
             "CrushDamage", "PlayerDrag", "CurrentSpeed", "CurrentScale",
             "Volumetric")
OUTER = ("ColorIntensity", "Specularity", "SpecularIntensity",
         "AmbientColorIntensity", "DistantRadiusOffset")


def build(subtype, sea, hill_min, hill_max, archetype, profile=None):
    """
    The whole file, or None if this world has no sea.

    `subtype` is the generator's SubtypeId, which for a PlanetLab world is the
    world's own name -- the same string that is the folder name and the
    <Id> in the definition. If those three ever stop matching, the water goes
    looking for a planet that does not exist and nothing appears.
    """
    r = radius(sea, hill_min, hill_max)
    if r is None:
        return None
    p = dict(PROFILES[profile or profile_for(archetype)])
    check_texture(p["Texture"])

    out = []

    def a(line=""):
        # NO DOUBLE HYPHEN INSIDE THE COMMENT. "--" is illegal there, and this
        # file's prose is full of dashes, which is how the first version
        # produced a config that would not parse. The delimiters are exempt
        # for the obvious reason -- sanitising "<!--" into "<!-" was the
        # SECOND version, and it broke the same file a different way.
        out.append(line if line in ("<!--", "-->")
                   else line.replace("--", "-"))

    a('<?xml version="1.0"?>')
    a("<!--")
    a("    WaterConfig.xml for %s, written by PlanetLab." % subtype)
    a("")
    a("    THIS CREATES NO DEPENDENCY AND IS INERT WITHOUT WATER MOD.")
    a("    Water Mod (workshop 2200451495) finds this file by scanning every")
    a("    mod in the world for Data/WaterConfig.xml. There is no pointer")
    a("    file, no registration and no DependencyIds. Without Water Mod it is")
    a("    an unread XML file, and the game itself only parses *.sbc out of")
    a("    Data/, so it cannot collide with a definition either.")
    a("")
    a("    WHY THE WATER APPEARS AT ALL. Water Mod only floods planets that")
    a("    are ADDED after its BeforeStart -- planets already in a save are")
    a("    skipped and keep whatever water Water Mod itself saved. So this")
    a("    does its job on the load that first spawns the planet, and Water")
    a("    Mod then persists the result into the save.")
    a("")
    a("    THE RADIUS. Not metres, and not a fraction of planet radius:")
    a("    WaterComponent does Radius = Planet.MinimumRadius * Settings.Radius,")
    a("    and MinimumRadius = R * (1 + HillParams.Min). So")
    a("")
    a("        Radius = (1 + hill_min + sea * span) / (1 + hill_min)")
    a("               = (1 %+.5f + %.4f * %.5f) / (1 %+.5f)"
      % (hill_min, sea, hill_max - hill_min, hill_min))
    a("               = %.5f" % r)
    a("")
    a("    R cancels, so this one number is right at any planet size.")
    a("    Sea level %.4f is a normalised heightmap value: %.1f per cent of the"
      % (sea, sea * 100.0))
    a("    way from hill min to hill max. Move it in PlanetLab and regenerate;")
    a("    editing this number alone moves the sea away from the shoreline the")
    a("    heightmaps were written for.")
    a("")
    a("    MaterialId IS \"Water\" EVEN FOR LAVA, on purpose. A mod cannot bind")
    a("    a water to a material it defines itself: the MaterialId setter")
    a("    resolves during deserialization, before any MaterialConfig in this")
    a("    file is registered, so the lookup misses and the water silently")
    a("    falls back to a default. \"Water\" is the one name that behaves the")
    a("    same either way. The density is carried by Buoyancy instead, which")
    a("    is (intended density / 1024) exactly.")
    a("")
    a("    The <Texture> is one of Water Mod's own: JWater, JWaterDark, JLava.")
    a("    We ship no TransparentMaterials, and a name Water Mod does not")
    a("    define renders as nothing with no error.")
    a("-->")
    a('<WaterConfig xmlns:xsd="http://www.w3.org/2001/XMLSchema" '
      'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">')
    a("\t<PlanetConfigs>")
    a('\t\t<PlanetConfig TypeId="MyObjectBuilder_PlanetGeneratorDefinition" '
      'SubtypeId="%s">' % subtype)
    a("\t\t\t<WaterSettings>")
    a("\t\t\t\t<Radius>%.5f</Radius>" % r)
    for k in ORDER:
        a("\t\t\t\t<%s>%s</%s>" % (k, _num(p[k]), k))
    a("\t\t\t\t<Texture>")
    a("\t\t\t\t\t<String>%s</String>" % p["Texture"])
    a("\t\t\t\t</Texture>")
    for k in TAIL:
        a("\t\t\t\t<%s>%s</%s>" % (k, _num(p[k]), k))
    fog = p["FogColor"]
    a("\t\t\t\t<FogColor>")
    a("\t\t\t\t\t<X>%s</X>" % _num(fog[0]))
    a("\t\t\t\t\t<Y>%s</Y>" % _num(fog[1]))
    a("\t\t\t\t\t<Z>%s</Z>" % _num(fog[2]))
    a("\t\t\t\t</FogColor>")
    for k in AFTER_FOG:
        a("\t\t\t\t<%s>%s</%s>" % (k, _num(p[k]), k))
    a("\t\t\t\t<MaterialId>Water</MaterialId>")
    a("\t\t\t</WaterSettings>")
    for k in OUTER:
        a("\t\t\t<%s>%s</%s>" % (k, _num(p[k]), k))
    a("\t\t\t<DistantRadiusScaler>1</DistantRadiusScaler>")
    a("\t\t\t<DistantSoftnessOffset>0.06</DistantSoftnessOffset>")
    a("\t\t\t<DistantSoftnessScaler>2</DistantSoftnessScaler>")
    a("\t\t\t<DistantSoftnessMultiplier>10</DistantSoftnessMultiplier>")
    a("\t\t</PlanetConfig>")
    a("\t</PlanetConfigs>")
    a("</WaterConfig>")
    return "\n".join(out) + "\n"


def write(mod_root, subtype, sea, hill_min, hill_max, archetype):
    """
    Write Data/WaterConfig.xml under a mod folder. Returns the path, or None.

    None means there was no sea to describe, not that anything failed. The
    caller reports which it was; this does not guess.
    """
    import os
    text = build(subtype, sea, hill_min, hill_max, archetype)
    if text is None:
        return None
    # PARSE IT BEFORE WRITING IT. A malformed WaterConfig does not fail
    # loudly: Water Mod catches the deserialization error and the planet gets
    # no water, which looks exactly like not having Water Mod installed.
    import xml.etree.ElementTree as ET
    ET.fromstring(text)
    d = os.path.join(mod_root, "Data")
    os.makedirs(d, exist_ok=True)
    path = os.path.join(d, "WaterConfig.xml")
    data = text.encode("utf-8")
    with open(path, "wb") as fh:
        fh.write(data)
    return path
