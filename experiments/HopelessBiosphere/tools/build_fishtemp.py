import json

OFF = "Eakins, R.J. 2026. Ontario Freshwater Fishes Life History Database (v5.0; updated 2026-09-25). Habitat Preference / Thermal Regime fields (compiled from >210 sources incl. Hasnain et al. 2010 and Wismer & Christie 1987). Guild bounds: cold <19, cool 19-25, warm >25 C (summer)."
def off(fid):
    return f"https://www.ontariofishes.ca/fish_detail.php?FID={fid}"
MACKEY = "Mackey, T.E., Hasler, C.T. & Enders, E.C. 2019. Summary of temperature metrics for aquatic invasive fish species in the Prairie region. Can. Tech. Rep. Fish. Aquat. Sci. 3308 (Table 2 / Table A2)"
MACKEY_URL = "https://waves-vagues.dfo-mpo.gc.ca/Library/40789214.pdf"
ELLIOTT = "Elliott, J.M. 1981. Some aspects of thermal stress on freshwater teleosts. In: Pickering, A.D. (ed.) Stress and Fish, Academic Press, pp. 209-245. Table I (optimum range / upper critical range)"
ELLIOTT_URL = "https://www.waterboards.ca.gov/water_issues/programs/tmdl/records/region_1/2003/ref1693.pdf"
SOUCHON = "Souchon, Y. & Tissot, L. 2012. Synthesis of thermal tolerances of the common freshwater fish species in large Western Europe rivers. Knowl. Manag. Aquat. Ecosyst. 405: 03. doi:10.1051/kmae/2012008 (Table III, adult stage)"
SOUCHON_URL = "https://www.kmae-journal.org/articles/kmae/pdf/2012/02/kmae120015.pdf"

def S(value, cite, url):
    return {"value": value, "cite": cite, "url": url}

def rec(pref, kind, ctmax=None, opt=None, guild=None, sources=(), note=None):
    r = {"pref_c": pref, "pref_kind": kind, "ctmax_c": ctmax, "opt_growth_c": opt,
         "thermal_guild": guild, "sources": list(sources)}
    if note:
        r["note"] = note
    return r

D = {}

# ---------------- marine ----------------
D["Mycteroperca bonaci"] = rec([20.9, 31.1], "field (sea temperature range at survey sites; occurrence, not a preferendum)",
    sources=[S("pref_c 20.9-31.1 'Sea Temperature Range'", "Reef Life Survey. Mycteroperca bonaci species page (RLS survey data)", "https://reeflifesurvey.com/species/mycteroperca-bonaci/")],
    note="Weak value: occurrence temperature range, not a lab or field preferendum. Searched: black grouper preferred temperature / thermal tolerance; none found.")
D["Alloclinus holderi"] = rec(None, None,
    note="No published preferred temperature, CTmax or optimum growth found. Searched: 'Alloclinus holderi temperature', Reef Life Survey (page not reachable), FishBase/GBIF/plazi results (no temperature data).")
D["Odax pullus"] = rec(None, None,
    note="No published value found. Reef Life Survey page lists Sea Temperature Range as N/A. Searched: 'Odax pullus temperature', butterfish thermal physiology; NZ MPI stock reports have no temperature preference.")
D["Bairdiella chrysoura"] = rec(None, None,
    note="No published preferred temperature, CTmax or optimum found. Searched: silver perch temperature preference / CTmax / lethal temperature; Moyano et al. 2017 CTmax table lists only B. icistia; St. Johns River hypoxia thesis has no thermal metric.")

# ---------------- North American freshwater ----------------
D["Pimephales promelas"] = rec([21, 29], "field/compiled preferred range", ctmax=[28.6, 40.4], opt=[25.5, 26], guild="warm", sources=[
    S("pref 21-29 C; thermal regime warmwater", OFF, off(68)),
    S("FTP 28.5 and 29 (Coutant 1977); OGT 25.5 and 26 (Jobling 1981); CTmax 28.6-40.4; UILT 28.2-33.2", MACKEY, MACKEY_URL)])
D["Notemigonus crysoleucas"] = rec([17, 24], "field/compiled preferred range", guild="cool", sources=[
    S("pref 17-24 C; thermal regime coolwater", OFF, off(58))],
    note="No CTmax/OGT fetched; Mackey et al. 2019 does not cover this species.")
D["Notropis hudsonius"] = rec([13, 22], "field/compiled preferred range", ctmax=32.8, opt=27.3, guild="cool", sources=[
    S("pref 13-22 C; thermal regime coolwater (listed as Hudsonius hudsonius)", OFF, off(45)),
    S("FTP 14 (Coutant 1977a), 17-20 (Crowder et al. 1981); OGT 27.3 (Kellogg & Gift 1983); CTmax 32.8; UILT 30.6-31.1", MACKEY, MACKEY_URL)],
    note="Valid name now Hudsonius hudsonius.")
D["Rhinichthys atratulus"] = rec([19, 25], "field/compiled preferred range", guild="cool", sources=[
    S("pref 19-25 C; thermal regime coolwater", OFF, off(69))])
D["Semotilus atromaculatus"] = rec(20.8, "compiled preferred temperature (single value)", guild="cool", sources=[
    S("pref 20.8 C; thermal regime coolwater", OFF, off(73))])
D["Lepomis macrochirus"] = rec([27.4, 32], "final preferendum (lab, compiled)", ctmax=[38.3, 41.5], opt=[24, 31], guild="warm", sources=[
    S("FTP 27.4 and 32 (Coutant 1977), 31 (Cravens 1982); OGT 30-31 (McCauley & Casselman 1980), 24-27 (Brown 1974); CTmax 38.3-41.5; UILT 31-34", MACKEY, MACKEY_URL)],
    note="Ontario database page for bluegill (FID 127) could not be fetched; guild 'warm' follows the FTP >25 C rule of the same Ontario guild bounds.")
D["Lepomis gibbosus"] = rec([22, 30], "field/compiled preferred range", ctmax=[30.1, 37.5], opt=25, guild="warm", sources=[
    S("pref 22-30 C; thermal regime warmwater", OFF, "https://www.ontariofishes.ca/fish_detail.php?FID=124"),
    S("FTP 24.2, 27.7 (Coutant 1977a), 28.5, 31.7 (Talmage & Coutant 1979), 22.9-30.3 (Evans 1977); OGT 25 (Hasnain 2012); CTmax 30.1-37.5", MACKEY, MACKEY_URL)])
D["Pomoxis nigromaculatus"] = rec([21, 25], "field/compiled preferred range", ctmax=34.9, opt=[22, 25], guild="cool", sources=[
    S("pref 21-25 C; thermal regime coolwater", OFF, off(132)),
    S("FTP 20.5-24 (Coutant 1977), 24.6 (Reutter & Herdendorf 1976); OGT 22-25 (Brown 1974); CTmax 34.9", MACKEY, MACKEY_URL)])
D["Perca flavescens"] = rec([18, 24], "field/compiled preferred range", ctmax=35, opt=[22.5, 30], guild="cool", sources=[
    S("pref 18-24 C; thermal regime coolwater", OFF, off(149)),
    S("OGT 22.5 (McCauley & Casselman 1980), 23 (Smagula & Adelman 1982), 26-30 (Kitchell et al. 1977); FTP 21 (Coutant 1977); CTmax 35", MACKEY, MACKEY_URL)])
D["Sander vitreus"] = rec([19, 23], "field/compiled preferred range", ctmax=[31, 33], opt=[19, 26], guild="cool", sources=[
    S("pref 19-23 C; thermal regime coolwater", OFF, off(156)),
    S("FTP 20-23 (Ferguson 1958), 20.6-23.2 (Coutant 1977); OGT 20-26 (McMahon et al. 1984), 19-25 (Hokanson & Koenst 1986), 20 (Colby et al. 1979); UILT 31-33 (used for ctmax_c)", MACKEY, MACKEY_URL)],
    note="ctmax_c holds the UILT range; Mackey's printed CTmax for walleye (23.4) looked wrong and was not used.")
D["Micropterus salmoides"] = rec([26, 30], "field/compiled preferred range", ctmax=[33.6, 41.8], opt=[18, 25], guild="warm", sources=[
    S("pref 26-30 C; thermal regime warmwater (page lists Micropterus nigricans)", OFF, off(130)),
    S("FTP 27-32 (Talmage & Coutant 1979); OGT 18-25 (Niimi & Beamish 1974); CTmax 33.6-41.8; UILT 28.9-36.4", MACKEY, MACKEY_URL)],
    note="Northern populations now often split as Micropterus nigricans.")
D["Micropterus dolomieu"] = rec([20, 27], "field/compiled preferred range", ctmax=36.3, opt=[25, 27], guild="cool", sources=[
    S("pref 20-27 C; thermal regime coolwater", OFF, "https://www.ontariofishes.ca/fish_detail.php?FID=129"),
    S("OGT 25-27 (McCauley & Casselman 1980), 26.6 (Cherry et al. 1977); FTP 12-31.3 (Coutant 1977); CTmax 36.3; UILT 35-37", MACKEY, MACKEY_URL)])
D["Esox lucius"] = rec([17, 24], "field/compiled preferred range", ctmax=33.3, opt=[19, 21], guild="cool", sources=[
    S("pref 17-24 C; thermal regime coolwater", OFF, off(86)),
    S("FTP 19-20 (Casselman 1978); OGT 20.9 (Casselman 1978), 19-21 (McCauley & Casselman 1980); CTmax 33.3; UILT 29.4-33", MACKEY, MACKEY_URL),
    S("adult optimum 10-24, upper limit 31 (adult)", SOUCHON, SOUCHON_URL)])
D["Esox masquinongy"] = rec([22, 26], "field/compiled preferred range", ctmax=32, opt=[24, 26.6], guild="warm", sources=[
    S("pref 22-26 C; thermal regime warmwater", OFF, off(88)),
    S("FTP >25.5 (Minor & Crossman 1979); OGT 24-26.6 (Jobling 1981); CTmax 32; UILT 29-34", MACKEY, MACKEY_URL)])
D["Salvelinus namaycush"] = rec([10.1, 10.2], "final preferendum (lab, age-0)", opt=12.5, guild="cold", sources=[
    S("final thermal preferendum 10.1-10.2 C; growth highest at about 12.5 C", "Edsall, T.A. & Cleland, J. 2000. Optimum temperature for growth and preferred temperatures of age-0 lake trout. N. Am. J. Fish. Manage. 20(3): 804-809. doi:10.1577/1548-8675(2000)020<0804:OTFGAP>2.3.CO;2", "https://pubs.usgs.gov/publication/1000915"),
    S("pref 9-13 C; thermal regime coldwater", OFF, off(113))])
D["Coregonus clupeaformis"] = rec([15.6, 16.8], "final preferendum (lab, juveniles; decreases with size)", ctmax=26.65, guild="cold", sources=[
    S("final preferendum 16.8 C (1.9 g fish) to 15.6 C (age-1, 3.9 g)", "Edsall, T.A. 1999. Preferred temperatures of juvenile lake whitefish. J. Great Lakes Res. 25(3): 583-588. doi:10.1016/S0380-1330(99)70761-6", "https://pubs.usgs.gov/publication/1000485"),
    S("ultimate upper lethal temperature (UUILT) 26.65 C, young-of-year", "Edsall, T.A. & Rottiers, D.V. 1976. Temperature tolerance of young-of-the-year lake whitefish, Coregonus clupeaformis. J. Fish. Res. Board Can. 33(1): 177-180. doi:10.1139/f76-021", "https://pubs.usgs.gov/publication/1000170"),
    S("pref 8-14 C (adult habitat); thermal regime coldwater", OFF, off(93))],
    note="Adults use colder water (8-14 C per Ontario database) than the juvenile lab preferendum.")
D["Cyprinus carpio"] = rec([27, 32], "field/compiled preferred range", ctmax=[38, 41], opt=[20, 32], guild="warm", sources=[
    S("pref 27-32 C; thermal regime warmwater", OFF, off(33)),
    S("FTP 29.7 (Reutter & Herdendorf 1976), 29 and OGT 30-32 (Jobling 1981), 31.5-32 (Lechleitner 1992), 29-31 (Golovanov 2013); CTmax 38-41; UILT 31-41.9", MACKEY, MACKEY_URL),
    S("optimum 15-32, upper critical 30-41", ELLIOTT, ELLIOTT_URL)])
D["Ameiurus nebulosus"] = rec([25, 31], "field/compiled preferred range", opt=32, guild="warm", sources=[
    S("pref 25-31 C; thermal regime warmwater", OFF, off(77)),
    S("FTP 11.9-31 (Coutant 1977), 28.2-29.9 (Richards & Ibara 1978); OGT 32 (Jobling 1981)", MACKEY, MACKEY_URL)],
    note="Mackey Table 2 CTmax/UILT rows for bullhead and channel catfish are merged, so no CTmax was taken.")
D["Ictalurus punctatus"] = rec([25, 31], "field/compiled preferred range", opt=[28, 30], guild="warm", sources=[
    S("pref 25-31 C; thermal regime warmwater", OFF, off(78)),
    S("OGT 28-30 (Jobling 1981); FTP values 25.2-30.5 (Spotila et al. 1979; column alignment unclear)", MACKEY, MACKEY_URL)])
D["Pylodictis olivaris"] = rec([31.5, 33.5], "field/compiled preferred range", guild="warm", sources=[
    S("pref 31.5-33.5 C; thermal regime warmwater", OFF, "https://www.ontariofishes.ca/fish_detail.php?FID=84")])
D["Catostomus commersonii"] = rec([17, 24], "field/compiled preferred range", guild="cool", sources=[
    S("pref 17-24 C; thermal regime coolwater", OFF, off(19))])
D["Lota lota"] = rec([11.4, 14.2], "final preferendum (lab; 11.4 small, 14.2 large burbot)", guild="cold", sources=[
    S("final temperature preferendum 11.4 C (10-20 cm) and 14.2 C (20-30 cm); CTmax given only as regressions on acclimation temp (small: 0.3254*AT+25.11; large: 0.3688*AT+24.30)", "Hofmann, N. & Fischer, P. 2002. Temperature preferences and critical thermal limits of burbot: implications for habitat selection and ontogenetic habitat shift. Trans. Am. Fish. Soc. 131: 1164-1172. doi:10.1577/1548-8659(2002)131<1164:TPACTL>2.0.CO;2", "https://informahealthcare.com/doi/abs/10.1577/1548-8659%282002%29131%3C1164%3ATPACTL%3E2.0.CO%3B2"),
    S("pref 7-18 C; thermal regime coldwater", OFF, off(116))])
D["Acipenser fulvescens"] = rec([15, 17], "field/compiled preferred range", guild="cool", sources=[
    S("pref 15-17 C; thermal regime coolwater", OFF, off(7))])
D["Lepisosteus osseus"] = rec([25.3, 33.1], "field/compiled preferred range", opt=26.4, guild="warm", sources=[
    S("pref 25.3-33.1 C; thermal regime warmwater", OFF, off(9)),
    S("optimum growth 26.4 C (lab; Scott & Crossman 1973)", "Wismer, D.A. & Christie, A.E. 1987. Temperature relationships of Great Lakes fishes: a data compilation. GLFC Spec. Pub. 87-3 (partial copy, EPA docket AR-196)", "https://yosemite.epa.gov/oa/EAB_Web_Docket.nsf/Attachments By ParentFilingId/CA2563CFD9DABCD98525861C0041599C/$FILE/46_AR-196%20(Wismer%20and%20Christie).pdf")])
D["Amia calva"] = rec([28, 32], "field/compiled preferred range", ctmax=37, guild="warm", sources=[
    S("pref 28-32 C; thermal regime warmwater (page is for Emerald Bowfin, Amia ocellicauda)", OFF, "https://ontariofishes.ca/fish_detail.php?FID=10"),
    S("FTP 30.5 (Houston 1982), 30.3 (Hasnain 2012); CTmax 37", MACKEY, MACKEY_URL)],
    note="Ontario/northern bowfin were split off as Amia ocellicauda (2022); values come from those populations.")
D["Gambusia affinis"] = rec(27, "lab selected temperature (gradient, after 1 month; 28-29 at first)", sources=[
    S("selected temperature about 27 C after one month in gradient (initially 28-29 C), fish acclimated to 20 C; males chose cooler water than females", "Bacon, E.J. Jr. 1967. Temperature selection and heat resistance of the mosquito fish, Gambusia affinis. Proc. Annu. Conf. Southeast. Assoc. Game Fish Comm. 21: 411-416", "https://seafwa.org/journal/1967/temperature-selection-and-heat-resistance-mosquito-fish-gambusia-affinis")],
    note="Not an Ontario species; no guild assigned. CTmax not found in the abstract.")
D["Cottus bairdii"] = rec([13, 18], "field/compiled preferred range", guild="cool", sources=[
    S("pref 13-18 C; thermal regime coolwater", OFF, "https://www.ontariofishes.ca/fish_detail.php?FID=133")])
D["Etheostoma caeruleum"] = rec(19.8, "compiled preferred temperature (single value)", guild="cool", sources=[
    S("pref 19.8 C; thermal regime coolwater", OFF, "https://ontariofishes.ca/fish_detail.php?FID=142")])

# ---------------- European freshwater ----------------
PROXY = "PROXY: optimum range (no true preferendum found)"
D["Perca fluviatilis"] = rec([16, 27], PROXY + " - adult optimum", ctmax=33, opt=[8, 27], sources=[
    S("adult optimum 16-27, juvenile 10-25; upper limit 33 adult / 32 juvenile", SOUCHON, SOUCHON_URL),
    S("optimum range 8-27; upper critical 23-36 (as printed, overlaps optimum)", ELLIOTT, ELLIOTT_URL)],
    note="Searched for European perch final preferendum (Christensen et al. 2020 J Fish Biol size-dependent Tpref; page not reachable).")
D["Sander lucioperca"] = rec([27, 30], PROXY + " - juvenile/adult optimum", ctmax=35.4, opt=[12, 30], sources=[
    S("optimum 27-30 (juvenile, adult set equal); upper limit 34 juv / 35 adult; adult CTmax 35.4 (Willemsen 1977)", SOUCHON, SOUCHON_URL),
    S("optimum range 12-30; upper critical 32-37", ELLIOTT, ELLIOTT_URL),
    S("max aerobic scope at 18.8 C; adult optimum (80% of max scope) 10.4-26.9 C", "Frisk, M., Skov, P.V. & Steffensen, J.F. 2012. Thermal optimum for pikeperch (Sander lucioperca) and the use of ventilation frequency as a predictor of metabolic rate. Aquaculture 324-325: 151-157. doi:10.1016/j.aquaculture.2011.10.024", "https://orbit.dtu.dk/en/publications/thermal-optimum-for-pikeperch-sander-lucioperca-and-the-use-of-ve/")])
D["Thymallus thymallus"] = rec([4, 18], PROXY, ctmax=[18, 24], opt=[4, 18], guild="cold", sources=[
    S("optimum range 4-18; upper critical 18-24 (column position inferred)", ELLIOTT, ELLIOTT_URL)],
    note="Guild 'cold' follows the <19 C summer bound used for the Ontario guilds, applied to Elliott's optimum.")
D["Carassius carassius"] = rec(27, PROXY + " (c. 27)", ctmax=[35, 38], opt=27, sources=[
    S("optimum c.27; upper critical 35-38", ELLIOTT, ELLIOTT_URL)])
D["Tinca tinca"] = rec([28, 34], "field/compiled preferred range", ctmax=37, opt=[20, 26], guild="warm", sources=[
    S("pref 28-34 C; thermal regime warmwater (introduced population)", OFF, off(35)),
    S("optimum range 20-26; upper critical 26-39", ELLIOTT, ELLIOTT_URL),
    S("FTP 15-23.5, 20-24, 20-27 (Cudmore & Mandrak 2011); OGT 12-30 (Schofield et al. 2005); CTmax 37", MACKEY, MACKEY_URL)])
D["Rutilus rutilus"] = rec([12, 25], PROXY + " - adult optimum", ctmax=31, opt=[8, 25], sources=[
    S("adult optimum 12-25, juvenile 7-21; upper limit 31 adult / 30 juvenile", SOUCHON, SOUCHON_URL),
    S("optimum range 8-25; upper critical 25-38", ELLIOTT, ELLIOTT_URL)])
D["Abramis brama"] = rec([10, 26], PROXY + " - adult optimum", ctmax=35, opt=[8, 28], sources=[
    S("adult optimum 10-26; adult upper limit 35", SOUCHON, SOUCHON_URL),
    S("optimum range 8-28; upper critical 28-36", ELLIOTT, ELLIOTT_URL)])
D["Scardinius erythrophthalmus"] = rec([14, 28], PROXY, ctmax=[29, 38], opt=[14, 28], guild="cool", sources=[
    S("optimum range 14-28; upper critical 29-38", ELLIOTT, ELLIOTT_URL),
    S("OGT 14-28 (Lehtonen 1996); CTmax 29-38", MACKEY, MACKEY_URL),
    S("thermal regime coolwater; no preferred temperature printed", OFF, off(72))])
D["Silurus glanis"] = rec([12, 28], PROXY + " - adult optimum", ctmax=32, sources=[
    S("adult optimum 12-28; adult upper limit 32 (IULT-based)", SOUCHON, SOUCHON_URL)],
    note="Not in Elliott 1981 Table I.")

order = ["Mycteroperca bonaci","Alloclinus holderi","Odax pullus","Bairdiella chrysoura","Pimephales promelas","Notemigonus crysoleucas","Notropis hudsonius","Rhinichthys atratulus","Semotilus atromaculatus","Lepomis macrochirus","Lepomis gibbosus","Pomoxis nigromaculatus","Perca flavescens","Perca fluviatilis","Sander vitreus","Sander lucioperca","Micropterus salmoides","Micropterus dolomieu","Esox lucius","Esox masquinongy","Salvelinus namaycush","Coregonus clupeaformis","Thymallus thymallus","Cyprinus carpio","Carassius carassius","Tinca tinca","Rutilus rutilus","Abramis brama","Scardinius erythrophthalmus","Ameiurus nebulosus","Ictalurus punctatus","Pylodictis olivaris","Silurus glanis","Catostomus commersonii","Lota lota","Acipenser fulvescens","Lepisosteus osseus","Amia calva","Gambusia affinis","Cottus bairdii","Etheostoma caeruleum"]
assert len(order) == 41 and set(order) == set(D), (len(order), set(order) ^ set(D))
out = {k: D[k] for k in order}
with open("/home/claude/seabed/research/fish_temp_lit.json", "w") as f:
    json.dump(out, f, indent=2, ensure_ascii=False)
n = sum(1 for v in out.values() if v["pref_c"] is not None)
proxy = sum(1 for v in out.values() if v["pref_kind"] and v["pref_kind"].startswith("PROXY"))
print("species", len(out), "pref_c", n, "proxy", proxy,
      "ctmax", sum(v["ctmax_c"] is not None for v in out.values()),
      "opt", sum(v["opt_growth_c"] is not None for v in out.values()))
