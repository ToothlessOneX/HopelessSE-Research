"""
Atmosphere, Sky Scattering, Gravity, and Temperature XML designer for Space Engineers.

Generates valid Keen-schema <SurfaceGravity>, <HasAtmosphere>,
<DefaultSurfaceTemperature>, <Atmosphere>, and <AtmosphereSettings> blocks and
injects them cleanly into cloned <Definition xsi:type="PlanetGeneratorDefinition">
XML without manual editing.
"""
import re

TEMPERATURES = ("Default", "Freeze", "Cozy", "Warm", "Hot")

# Curated Space Engineers sky & atmosphere presets.
# Non-default entries contain Keen-exact <AtmosphereSettings> Rayleigh/Mie scatter values.
ATMOSPHERE_PRESETS = {
    "Default (Archetype)": {
        "desc": "Keep the source archetype's native sky, atmosphere, and gravity unless overridden below.",
        "swatch": (72, 92, 122),
        "has_atmo": True,
        "breathable": True,
        "oxygen": 0.9,
        "density": 1.0,
        "wind": 60,
        "temp": "Default",
        "settings": None,
    },
    "Earth Azure": {
        "desc": "Clear blue Rayleigh sky, white clouds horizon, breathable O2 atmosphere.",
        "swatch": (74, 152, 232),
        "has_atmo": True,
        "breathable": True,
        "oxygen": 0.9,
        "density": 1.0,
        "wind": 80,
        "temp": "Cozy",
        "settings": {
            "rx": 100.0, "ry": 84.0, "rz": 63.0,
            "mie": 50.0, "mx": 44.0, "my": 62.0, "mz": 150.0,
            "rh": 36.0, "rhs": 15.0, "rtm": 0.4,
            "mh": 200.0, "mieg": 0.999832332,
            "intensity": 6.0, "fog": 1.0, "sea_mod": 1.0, "top_mod": 1.1,
        },
    },
    "Mars Ochre": {
        "desc": "Thin dusty rust-orange sky, unbreathable trace air, crisp sunsets.",
        "swatch": (212, 118, 72),
        "has_atmo": True,
        "breathable": False,
        "oxygen": 0.0,
        "density": 0.45,
        "wind": 55,
        "temp": "Freeze",
        "settings": {
            "rx": 14.0, "ry": 30.0, "rz": 58.0,
            "mie": 125.0, "mx": 165.0, "my": 102.0, "mz": 68.0,
            "rh": 12.0, "rhs": 8.0, "rtm": 0.5,
            "mh": 48.0, "mieg": 0.9997,
            "intensity": 4.2, "fog": 0.85, "sea_mod": 0.96, "top_mod": 0.95,
        },
    },
    "Titan Amber": {
        "desc": "Thick golden nitrogen-methane haze with glowing amber horizon.",
        "swatch": (224, 174, 82),
        "has_atmo": True,
        "breathable": False,
        "oxygen": 0.0,
        "density": 1.45,
        "wind": 45,
        "temp": "Freeze",
        "settings": {
            "rx": 26.0, "ry": 44.0, "rz": 96.0,
            "mie": 160.0, "mx": 170.0, "my": 135.0, "mz": 72.0,
            "rh": 18.0, "rhs": 12.0, "rtm": 0.5,
            "mh": 72.0, "mieg": 0.99985,
            "intensity": 5.4, "fog": 1.25, "sea_mod": 0.98, "top_mod": 1.08,
        },
    },
    "Alien Emerald": {
        "desc": "Lush teal-emerald exoworld haze with humid warm atmosphere.",
        "swatch": (64, 196, 152),
        "has_atmo": True,
        "breathable": False,
        "oxygen": 0.25,
        "density": 1.15,
        "wind": 70,
        "temp": "Warm",
        "settings": {
            "rx": 92.0, "ry": 54.0, "rz": 74.0,
            "mie": 85.0, "mx": 56.0, "my": 145.0, "mz": 118.0,
            "rh": 28.0, "rhs": 14.0, "rtm": 0.45,
            "mh": 140.0, "mieg": 0.999832,
            "intensity": 5.5, "fog": 1.1, "sea_mod": 1.0, "top_mod": 1.06,
        },
    },
    "Twilight Violet": {
        "desc": "Deep indigo-violet zenith and magenta dusk limb for exoplanets.",
        "swatch": (146, 98, 214),
        "has_atmo": True,
        "breathable": True,
        "oxygen": 0.75,
        "density": 0.88,
        "wind": 65,
        "temp": "Cozy",
        "settings": {
            "rx": 48.0, "ry": 92.0, "rz": 42.0,
            "mie": 72.0, "mx": 138.0, "my": 82.0, "mz": 168.0,
            "rh": 24.0, "rhs": 12.0, "rtm": 0.45,
            "mh": 125.0, "mieg": 0.9998,
            "intensity": 5.2, "fog": 0.95, "sea_mod": 0.99, "top_mod": 1.05,
        },
    },
    "Frozen Cyan": {
        "desc": "Crisp pale ice-blue polar atmosphere with razor-sharp horizon.",
        "swatch": (132, 220, 245),
        "has_atmo": True,
        "breathable": True,
        "oxygen": 0.85,
        "density": 0.92,
        "wind": 90,
        "temp": "Freeze",
        "settings": {
            "rx": 88.0, "ry": 64.0, "rz": 50.0,
            "mie": 42.0, "mx": 92.0, "my": 142.0, "mz": 175.0,
            "rh": 32.0, "rhs": 14.0, "rtm": 0.4,
            "mh": 165.0, "mieg": 0.99983,
            "intensity": 6.4, "fog": 0.85, "sea_mod": 1.0, "top_mod": 1.04,
        },
    },
    "Toxic Sulfur": {
        "desc": "Dense acidic chartreuse-gold smog, unbreathable high-pressure air.",
        "swatch": (190, 204, 62),
        "has_atmo": True,
        "breathable": False,
        "oxygen": 0.0,
        "density": 1.65,
        "wind": 95,
        "temp": "Hot",
        "settings": {
            "rx": 34.0, "ry": 30.0, "rz": 110.0,
            "mie": 168.0, "mx": 164.0, "my": 176.0, "mz": 52.0,
            "rh": 16.0, "rhs": 10.0, "rtm": 0.5,
            "mh": 58.0, "mieg": 0.99978,
            "intensity": 5.0, "fog": 1.45, "sea_mod": 0.97, "top_mod": 1.12,
        },
    },
    "Vacuum / Moon": {
        "desc": "Airless world with black starfield sky and zero drag or oxygen.",
        "swatch": (32, 38, 48),
        "has_atmo": False,
        "breathable": False,
        "oxygen": 0.0,
        "density": 0.0,
        "wind": 0,
        "temp": "Freeze",
        "settings": None,
    },
}

PRESET_ORDER = list(ATMOSPHERE_PRESETS.keys())


def _fmt(v):
    return ("%.6f" % float(v)).rstrip("0").rstrip(".") or "0"


def _replace_or_insert(block, tag, xml_snippet):
    pat = re.compile(r"<%s(?:\s[^>]*)?>[\s\S]*?</%s>|<%s(?:\s[^>]*)?/>" % (tag, tag, tag))
    if pat.search(block):
        return pat.sub(xml_snippet, block, count=1)
    idx = block.rfind("</Definition>")
    if idx < 0:
        return block
    return block[:idx] + "\t\t" + xml_snippet + "\n" + block[idx:]


def _remove_tag(block, tag):
    pat = re.compile(r"\s*<%s(?:\s[^>]*)?>[\s\S]*?</%s>|\s*<%s(?:\s[^>]*)?/>" % (tag, tag, tag))
    return pat.sub("", block)


def apply_atmosphere_xml(block, atmo_cfg):
    """Patch a cloned <Definition> block with SurfaceGravity, Atmosphere, and AtmosphereSettings.

    Returns `block` untouched if `atmo_cfg` is None or uses Default (Archetype)
    with override disabled.
    """
    if not atmo_cfg:
        return block

    preset_name = atmo_cfg.get("preset", "Default (Archetype)")
    override = bool(atmo_cfg.get("override", False))
    if preset_name == "Default (Archetype)" and not override:
        return block

    preset = ATMOSPHERE_PRESETS.get(preset_name) or ATMOSPHERE_PRESETS["Default (Archetype)"]

    gravity = max(0.05, min(5.0, float(atmo_cfg.get("gravity", 1.0))))
    block = _replace_or_insert(block, "SurfaceGravity", "<SurfaceGravity>%s</SurfaceGravity>" % _fmt(gravity))

    has_atmo = bool(atmo_cfg.get("has_atmo", preset["has_atmo"]))
    breathable = bool(atmo_cfg.get("breathable", preset["breathable"])) and has_atmo
    density = max(0.0, min(3.0, float(atmo_cfg.get("density", preset["density"])))) if has_atmo else 0.0
    oxygen = preset["oxygen"] if (breathable and preset["oxygen"] > 0.0) else (0.9 if breathable else 0.0)
    wind = preset["wind"] if has_atmo else 0

    block = _replace_or_insert(
        block, "HasAtmosphere",
        "<HasAtmosphere>%s</HasAtmosphere>" % ("true" if has_atmo else "false"),
    )

    temp = atmo_cfg.get("temperature", preset["temp"])
    if temp and temp != "Default":
        block = _replace_or_insert(
            block, "DefaultSurfaceTemperature",
            "<DefaultSurfaceTemperature>%s</DefaultSurfaceTemperature>" % temp,
        )

    atmo_xml = (
        "<Atmosphere>\n"
        "\t\t\t<Breathable>%s</Breathable>\n"
        "\t\t\t<OxygenDensity>%s</OxygenDensity>\n"
        "\t\t\t<Density>%s</Density>\n"
        "\t\t\t<LimitAltitude>2.0</LimitAltitude>\n"
        "\t\t\t<MaxWindSpeed>%d</MaxWindSpeed>\n"
        "\t\t</Atmosphere>"
        % ("true" if breathable else "false", _fmt(oxygen), _fmt(density), int(wind))
    )
    block = _replace_or_insert(block, "Atmosphere", atmo_xml)

    if not has_atmo:
        block = _remove_tag(block, "AtmosphereSettings")
    elif preset.get("settings") is not None:
        s = preset["settings"]
        sett_xml = (
            "<AtmosphereSettings>\n"
            "\t\t\t<RayleighScattering>\n"
            "\t\t\t\t<X>%s</X>\n"
            "\t\t\t\t<Y>%s</Y>\n"
            "\t\t\t\t<Z>%s</Z>\n"
            "\t\t\t</RayleighScattering>\n"
            "\t\t\t<MieScattering>%s</MieScattering>\n"
            "\t\t\t<MieColorScattering>\n"
            "\t\t\t\t<X>%s</X>\n"
            "\t\t\t\t<Y>%s</Y>\n"
            "\t\t\t\t<Z>%s</Z>\n"
            "\t\t\t</MieColorScattering>\n"
            "\t\t\t<RayleighHeight>%s</RayleighHeight>\n"
            "\t\t\t<RayleighHeightSpace>%s</RayleighHeightSpace>\n"
            "\t\t\t<RayleighTransitionModifier>%s</RayleighTransitionModifier>\n"
            "\t\t\t<MieHeight>%s</MieHeight>\n"
            "\t\t\t<MieG>%s</MieG>\n"
            "\t\t\t<Intensity>%s</Intensity>\n"
            "\t\t\t<FogIntensity>%s</FogIntensity>\n"
            "\t\t\t<SeaLevelModifier>%s</SeaLevelModifier>\n"
            "\t\t\t<AtmosphereTopModifier>%s</AtmosphereTopModifier>\n"
            "\t\t</AtmosphereSettings>"
            % (
                _fmt(s["rx"]), _fmt(s["ry"]), _fmt(s["rz"]),
                _fmt(s["mie"]),
                _fmt(s["mx"]), _fmt(s["my"]), _fmt(s["mz"]),
                _fmt(s["rh"]), _fmt(s["rhs"]), _fmt(s["rtm"]),
                _fmt(s["mh"]), _fmt(s["mieg"]),
                _fmt(s["intensity"]), _fmt(s["fog"]), _fmt(s["sea_mod"]), _fmt(s["top_mod"]),
            )
        )
        block = _replace_or_insert(block, "AtmosphereSettings", sett_xml)

    return block
