using System;
using System.Text;
using Sandbox.ModAPI;

namespace ProceduralSystems
{
    /// <summary>
    /// Reads and writes the server-side config file.
    ///
    /// File location (SE world storage):
    ///   %APPDATA%\SpaceEngineers\Saves\{world}\Storage\ProceduralSystems\ProcSys_config.xml
    ///
    /// SELF-REPAIR ON UPDATE
    ///
    /// The file used to be written only when ABSENT, which meant a mod update
    /// that added a setting never added it to an existing file. The setting
    /// worked -- the missing element reads as its default -- but it was
    /// invisible: someone looking for WaterCoveragePercent in their config
    /// found nothing, and the only fix was to delete the file and lose every
    /// edit they had made.
    ///
    /// Now a file that is missing elements is rewritten from the object that
    /// was just read out of it. That is a round trip, so every value the
    /// operator set is carried over exactly and only the absent ones appear,
    /// at their defaults. The original is copied to ProcSys_config.backup.xml
    /// first, because "the mod rewrote my config" should never be a sentence
    /// anybody says without also being able to get the old one back.
    ///
    /// A file that FAILS TO PARSE is never rewritten. A typo must not cost
    /// somebody their edits -- that path still logs, runs on defaults, and
    /// leaves the file exactly as it is.
    ///
    /// Uses MyAPIGateway.Utilities.SerializeToXML / SerializeFromXML rather
    /// than System.Xml.Serialization.XmlSerializer, which is prohibited in
    /// the SE mod sandbox despite being available in the host assembly.
    ///
    /// Server-only. Clients never read or write config.
    /// </summary>
    public static class ConfigIO
    {
        private const string FileName = "ProcSys_config.xml";
        private const string BackupName = "ProcSys_config.backup.xml";

        /// <summary>
        /// The config file THIS edition reads, for anything that has to tell a
        /// player which file to edit.
        ///
        /// Exposed rather than retyped in the command handler, because the
        /// whole point is that the two editions differ here and a second copy
        /// of the name would be the one that goes stale.
        /// </summary>
        public static string ConfigFileName { get { return FileName; } }

        /// <summary>
        /// Which edition this build is, DERIVED from the config filename for
        /// the same reason the other name is: a literal would be rewritten.
        /// </summary>
        public static string EditionName
        {
            get
            {
                return FileName.IndexOf("Vanilla", StringComparison.Ordinal) >= 0
                     ? "Vanilla" : "Standard";
            }
        }

        /// <summary>
        /// The config file the OTHER edition reads, DERIVED from this one and
        /// never spelled out.
        ///
        /// The vanilla edition is generated from this source by a rewrite that
        /// turns the config filename into its own. Writing the other name as a
        /// literal would therefore be rewritten too, leaving both editions
        /// naming the same file -- which is precisely the confusion this
        /// property exists to detect. It has already happened once, to a
        /// comment that named both files. So: no second literal, anywhere.
        /// </summary>
        public static string OtherEditionFileName
        {
            get
            {
                const string tag = "Vanilla";
                int at = FileName.IndexOf(tag, StringComparison.Ordinal);
                if (at >= 0) return FileName.Remove(at, tag.Length);

                at = FileName.IndexOf("_config", StringComparison.Ordinal);
                return at < 0 ? null : FileName.Insert(at, tag);
            }
        }

        /// <summary>
        /// True when the other edition's config is sitting in this world's
        /// storage. It means somebody has probably been editing it.
        ///
        /// THE FAILURE THIS CATCHES cost a server admin a week. Both editions
        /// log under the same [ProcSys] tag and neither announced which file it
        /// read, so a server running one edition while its owner edited the
        /// other's config looked exactly like a mod ignoring its settings:
        /// every value typed correctly, every value ignored, and /procsys
        /// reseed changing nothing because the running config was still the
        /// defaults. Nothing in the game can tell the two apart from outside.
        /// </summary>
        public static bool OtherEditionConfigPresent()
        {
            try
            {
                string other = OtherEditionFileName;
                if (string.IsNullOrEmpty(other)) return false;
                return MyAPIGateway.Utilities.FileExistsInWorldStorage(
                    other, typeof(ConfigIO));
            }
            catch { return false; }
        }

        /// <summary>
        /// Names added by the self-repair pass, for /procsys config to report.
        /// Empty when the file was already complete.
        /// </summary>
        public static string[] RepairedFields = new string[0];

        /// <summary>Full path hint shown by /procsys config.</summary>
        public static string FileNameOnDisk { get { return FileName; } }

        // ====================================================================
        //  Public API
        // ====================================================================

        /// <summary>
        /// Load config from world storage. Writes defaults if absent.
        /// Never throws -- returns a safe default on any failure.
        /// </summary>
        public static ValidatedConfig Load()
        {
            try
            {
                if (!FileExists())
                {
                    Log.Info("Config not found. Writing defaults.");
                    WriteDefaults();
                }

                return ReadAndValidate();
            }
            catch (Exception ex)
            {
                Log.Error("Config load failed. Using hardcoded defaults.", ex);
                return new ModConfig().Validate();
            }
        }

        /// <summary>
        /// Overwrite the config file. Never throws.
        /// </summary>
        public static bool Save(ModConfig config)
        {
            try { Write(config); return true; }
            catch (Exception ex) { Log.Error("Config save failed", ex); return false; }
        }

        /// <summary>
        /// The config exactly as the operator wrote it, BEFORE Validate() clamps
        /// anything.
        ///
        /// A settings menu has to edit the raw object, not the validated one.
        /// ValidatedConfig is a different shape -- it holds derived values in
        /// different units (orbits in metres, sizes in metres) and it has already
        /// had bounds applied. Round-tripping through it would quietly rewrite
        /// the operator's file into clamped, unit-converted values the first time
        /// anyone opened a menu, whether or not they changed anything.
        ///
        /// Returns a fresh default on any failure rather than throwing, matching
        /// Load(). A menu that opens with defaults is a nuisance; an exception
        /// out of a UI callback takes the session down.
        /// </summary>
        public static ModConfig LoadRaw()
        {
            try
            {
                if (!FileExists()) WriteDefaults();

                string xml = ReadFile();
                if (string.IsNullOrWhiteSpace(xml)) return new ModConfig();

                ModConfig config = MyAPIGateway.Utilities.SerializeFromXML<ModConfig>(xml);
                return config ?? new ModConfig();
            }
            catch (Exception ex)
            {
                Log.Error("Raw config read failed -- the settings menu will show defaults", ex);
                return new ModConfig();
            }
        }

        // ====================================================================
        //  Internal
        // ====================================================================

        private static ValidatedConfig ReadAndValidate()
        {
            string xml = ReadFile();
            if (string.IsNullOrWhiteSpace(xml))
            {
                Log.Info("Config file empty. Using defaults.");
                return new ModConfig().Validate();
            }

            ModConfig config = null;
            try
            {
                config = MyAPIGateway.Utilities.SerializeFromXML<ModConfig>(xml);
            }
            catch (Exception ex)
            {
                Log.Error("Config parse failed. Fix or delete to regenerate.", ex);
                return new ModConfig().Validate();
            }

            if (config == null)
            {
                Log.Error("Config deserialised to null. Using defaults.");
                return new ModConfig().Validate();
            }

            // Only now that it parsed cleanly. See the self-repair note on the
            // class: a file we could not read is a file we must not rewrite.
            RepairIfIncomplete(config, xml);

            ValidatedConfig v = config.Validate();

            // SYSTEMS IS PRINTED BECAUSE ITS ABSENCE COST SOMEBODY A DAY.
            //
            // A server operator set SystemCount to 3, reloaded, and got one
            // system. Nothing in the log named the setting, so there was no way
            // to tell whether the file had been read, whether the value had
            // been clamped, or whether the layout simply predated the edit --
            // which is what it was. A number you can change and never see again
            // is a number nobody can debug.
            // WHICH FILE, SAID OUT LOUD, EVERY LOAD.
            //
            // Both editions log under the same [ProcSys] tag and read config
            // files whose names DIFFER -- the vanilla edition's carries Vanilla
            // in it, and no comment here spells both out, because vanillaize.py
            // rewrites that name and would turn the pair into the same file
            // twice. So an operator running one edition and
            // editing the other's file gets a log that looks completely normal,
            // a config full of the values they typed, and a world that ignores
            // every one of them. There is no way to tell from the outside which
            // mod is running, which is this line's whole job.
            Log.Info("Reading " + FileName + " from this world's storage. If you are editing a " +
                     "file with a different name, this edition is not reading it.");

            // The loudest line this mod can print, because it is the one
            // failure a player cannot diagnose from inside the game.
            if (OtherEditionConfigPresent())
                Log.Error("WRONG CONFIG FILE. " + OtherEditionFileName + " is also in this " +
                          "world's storage, and THIS edition does not read it. Every setting " +
                          "you change in that file will be ignored, /procsys reseed included. " +
                          "Edit " + FileName + " instead, or run the other edition.", null);

            Log.Info("Config loaded: seed=" + v.Seed +
                     " systems=" + v.SystemCount +
                     " planets=" + v.MinPlanets + "-" + v.MaxPlanets +
                     " size=" + (v.MinPlanetSize / 1000f).ToString("0") + "-" +
                     (v.MaxPlanetSize / 1000f).ToString("0") + "km" +
                     " inner=[" + string.Join(",", v.InnerGenerators) + "]" +
                     " outer=[" + string.Join(",", v.OuterGenerators) + "]" +
                     " moons=[" + string.Join(",", v.MoonGenerators) + "]");

            return v;
        }

        private static void WriteDefaults()
        {
            Write(new ModConfig());
        }

        // ====================================================================
        //  Self-repair
        // ====================================================================

        /// <summary>
        /// Rewrite the file if it is missing any element the current ModConfig
        /// emits, preserving everything it does contain.
        ///
        /// The comparison is done on element NAMES against a reference
        /// serialisation of the very object that was just read back, not
        /// against a fresh default. That distinction matters: it means the
        /// reference has the operator's own values in it, so this can never
        /// mistake "they set it to something unusual" for "it is missing".
        ///
        /// Deliberately a substring test rather than an XML walk. The mod
        /// sandbox has no XmlDocument, hand-rolling a parser to answer a
        /// yes/no question would be a lot of surface area for very little, and
        /// the failure mode of a false "present" is simply that one field
        /// stays invisible for another update -- exactly where we were before.
        /// A false "missing" is the one that would be bad, and it cannot
        /// happen: the name came out of the serialiser.
        /// </summary>
        private static void RepairIfIncomplete(ModConfig config, string original)
        {
            RepairedFields = new string[0];

            try
            {
                string reference = MyAPIGateway.Utilities.SerializeToXML(config);
                if (string.IsNullOrWhiteSpace(reference) ||
                    string.IsNullOrWhiteSpace(original)) return;

                var missing = new System.Collections.Generic.List<string>();
                var seen = new System.Collections.Generic.HashSet<string>(
                    StringComparer.Ordinal);

                // SettingNames, not ElementNames. ElementNames returns EVERY
                // element in the document, which here included the root and the
                // per-item elements inside the lists -- Command, Subtype, Word.
                //
                // The consequence was not theoretical. Empty one of those lists
                // (the terminal menu now lets you, and ModdedPlanetBlacklist
                // already ships empty) and the reference document still has the
                // item element in it while the player's file no longer does. The
                // repair then decides a setting called "Word" is missing, backs
                // the config up, rewrites it, and logs that it added a setting
                // that does not exist -- on EVERY load, because rewriting never
                // makes the phantom appear.
                foreach (string name in SettingNames(reference))
                {
                    if (!seen.Add(name)) continue;
                    if (original.IndexOf("<" + name, StringComparison.Ordinal) < 0)
                        missing.Add(name);
                }

                if (missing.Count == 0) return;

                // Back up before touching anything. If this fails, do NOT
                // proceed -- an un-backed-up rewrite is worse than a config
                // that is missing a few lines.
                if (!WriteNamedFile(BackupName, original))
                {
                    Log.Error("Config is missing " + missing.Count + " setting(s) but the " +
                              "backup could not be written, so it was left alone. Missing: " +
                              string.Join(", ", missing.ToArray()));
                    return;
                }

                Write(config);
                RepairedFields = missing.ToArray();

                Log.Info("Config updated: added " + missing.Count + " new setting(s) at their " +
                         "defaults, keeping every value you had set. Previous file saved as " +
                         BackupName + ". Added: " + string.Join(", ", missing.ToArray()));
            }
            catch (Exception ex)
            {
                // Never let a cosmetic repair take the world down with it.
                Log.Error("Config self-repair failed -- file left as it was", ex);
            }
        }

        /// <summary>
        /// Every element name in an XML string, in document order, duplicates
        /// included. Skips the declaration, comments and closing tags.
        /// </summary>
        /// <remarks>internal, not private, so the offline regression can
        /// exercise it directly. Mods compile as a single assembly, so this
        /// adds nothing to the surface anyone else can reach.</remarks>
        /// <summary>
        /// The names of the SETTINGS in a serialised config: the direct
        /// children of the root, in document order, once each.
        ///
        /// Depth is the rule, not a list of names to skip. A blacklist has to
        /// be updated every time a list gains a new item element name, and the
        /// consequence of forgetting is silent -- so there is no blacklist.
        /// </summary>
        internal static System.Collections.Generic.List<string> SettingNames(string xml)
        {
            var names = new System.Collections.Generic.List<string>();
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(xml)) return names;

            bool haveRoot = false;
            int i = 0;
            while (i < xml.Length)
            {
                int open = xml.IndexOf('<', i);
                if (open < 0 || open + 1 >= xml.Length) break;

                char c = xml[open + 1];
                if (c == '/' || c == '?' || c == '!') { i = open + 1; continue; }
                if (!char.IsLetter(c) && c != '_') { i = open + 1; continue; }

                int nameEnd = open + 1;
                while (nameEnd < xml.Length &&
                       (char.IsLetterOrDigit(xml[nameEnd]) || xml[nameEnd] == '_' ||
                        xml[nameEnd] == '-'))
                    nameEnd++;

                string name = xml.Substring(open + 1, nameEnd - open - 1);

                int tagEnd = xml.IndexOf('>', nameEnd);
                if (tagEnd < 0) break;
                bool selfClosing = xml[tagEnd - 1] == '/';

                if (!haveRoot)                       // step inside the root
                {
                    haveRoot = true;
                    if (selfClosing) break;
                    i = tagEnd + 1;
                    continue;
                }

                if (seen.Add(name)) names.Add(name);

                if (selfClosing) { i = tagEnd + 1; continue; }

                // Skip the whole element so nothing nested is ever counted.
                string closeTag = "</" + name + ">";
                int close = xml.IndexOf(closeTag, tagEnd, StringComparison.Ordinal);
                i = close < 0 ? tagEnd + 1 : close + closeTag.Length;
            }

            return names;
        }

        internal static System.Collections.Generic.List<string> ElementNames(string xml)
        {
            var names = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(xml)) return names;

            for (int i = 0; i < xml.Length; i++)
            {
                if (xml[i] != '<') continue;

                int j = i + 1;
                if (j >= xml.Length) break;

                char c = xml[j];
                if (c == '/' || c == '?' || c == '!') continue;   // close, decl, comment
                if (!char.IsLetter(c) && c != '_') continue;

                int start = j;
                while (j < xml.Length &&
                       (char.IsLetterOrDigit(xml[j]) || xml[j] == '_' || xml[j] == '-'))
                    j++;

                if (j > start) names.Add(xml.Substring(start, j - start));
                i = j;
            }

            return names;
        }

        private static void Write(ModConfig config)
        {
            string body = MyAPIGateway.Utilities.SerializeToXML(config);

            // Header comments must go AFTER the XML declaration. An XML
            // declaration is only valid as the very first thing in a
            // document -- putting comments above it makes the file
            // malformed, so the mod cannot read back what it just wrote.
            WriteFile(InsertHeaderComments(body));
        }

        /// <summary>
        /// Insert explanatory comments immediately after the XML declaration
        /// (or at the very top if the serializer emitted none).
        /// </summary>
        private static string InsertHeaderComments(string xml)
        {
            const string header =
                "<!-- ProceduralSystems config. Edit with the game CLOSED. -->\r\n" +
                "<!-- All size values are in KILOMETRES. -->\r\n" +
                "<!-- Bad values are clamped automatically; warnings appear in SpaceEngineers.log. -->\r\n" +
                "<!-- To add a modded planet, put its SubtypeId in InnerGenerators/OuterGenerators/MoonGenerators. -->\r\n" +
                // Put where the person editing the file will actually see it.
                // A player reported editing SingularityGravityG, saving,
                // quitting and reseeding, and finding the black hole still at
                // 100000g. It always would be: a planet's gravity is built
                // from its own mod's generator definition and no mod can set
                // it per body. The value here is now READ from that definition
                // rather than trusted, but the element still exists in the
                // file, and an element that looks adjustable will be adjusted.
                "<!-- A planet's GRAVITY comes from the mod that defines that planet, not from this file. -->\r\n" +
                "<!-- SingularityGravityG is read from the black hole's own definition and overwritten here. -->\r\n" +
                "<!-- Editing it changes nothing you can feel; to change black hole gravity, change that mod. -->\r\n";

            if (string.IsNullOrEmpty(xml)) return xml;

            // Find the end of the XML declaration, if present.
            int declEnd = xml.IndexOf("?>", StringComparison.Ordinal);
            if (declEnd < 0)
                return header + xml;   // no declaration: comments can lead

            declEnd += 2;

            // Skip any newline that follows the declaration so the comments
            // land on their own line rather than mid-line.
            while (declEnd < xml.Length && (xml[declEnd] == '\r' || xml[declEnd] == '\n'))
                declEnd++;

            return xml.Substring(0, declEnd) + header + xml.Substring(declEnd);
        }

        // ====================================================================
        //  SE file API wrappers
        // ====================================================================

        private static bool FileExists()
        {
            try
            {
                return MyAPIGateway.Utilities.FileExistsInWorldStorage(
                    FileName, typeof(ConfigIO));
            }
            catch { return false; }
        }

        private static string ReadFile()
        {
            try
            {
                using (var tr = MyAPIGateway.Utilities.ReadFileInWorldStorage(
                    FileName, typeof(ConfigIO)))
                    return tr.ReadToEnd();
            }
            catch (Exception ex)
            {
                Log.Error("ReadFile failed", ex);
                return null;
            }
        }

        private static void WriteFile(string content)
        {
            WriteNamedFile(FileName, content);
        }

        private static bool WriteNamedFile(string name, string content)
        {
            try
            {
                using (var tw = MyAPIGateway.Utilities.WriteFileInWorldStorage(
                    name, typeof(ConfigIO)))
                    tw.Write(content);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("WriteFile failed for " + name, ex);
                return false;
            }
        }
    }
}
