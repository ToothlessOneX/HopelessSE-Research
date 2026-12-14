using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.Voxels;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// *** WHAT IS IN FRONT OF THE PLAYER, READ EXACTLY. ***
    ///
    /// Owner, 2026-10-04: "you can already see the edges of blocks and geometry. That is not a
    /// barrier."
    ///
    /// HE IS RIGHT AND MY FIRST VERSION OF THIS FILE WAS THE WEAK ONE. I had written that Space
    /// Engineers lacks the authored affordances Assassin's Creed relies on, and treated "no tags"
    /// as "no information". That is backwards. AC NEEDS tags because its geometry is arbitrary
    /// art mesh with no queryable structure. SE's geometry is:
    ///
    ///   * a block grid -- an INTEGER LATTICE. `WorldToGridInteger` + `CubeExists` answer
    ///     "is this cell solid" exactly, and `GetCubeBlock` even says WHAT it is, so a catwalk
    ///     and a wall are distinguishable. That is strictly more than a ledge tag.
    ///   * voxel terrain -- a DENSITY FIELD. `IMyStorage.ReadRange` returns the real content
    ///     bytes, which is how `Cavity` already decides rock from void.
    ///
    /// So affordances are DERIVED, not looked up, and deriving them from a known lattice and a
    /// known field is arithmetic rather than research. The first version fired 8 rays and called
    /// it sensing; rays sample, and sampling misses a thin rail, clips a corner and stops on a
    /// decorative antenna. **This version reads occupancy.**
    ///
    /// ALL VERIFIED AVAILABLE TO A MOD (probekit + a compile against the real assemblies):
    ///   IMyCubeGrid.WorldToGridInteger / CubeExists / GetCubeBlock / GridIntegerToWorld / GridSize
    ///   IMySlimBlock.BlockDefinition.Id.SubtypeName                      ALLOWED (ModApi)
    ///   MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere)            ALLOWED (ModApi)
    ///   IMyStorage.ReadRange(Content)                                    ALLOWED (ModApi)
    ///
    /// IT STILL REPORTS ONLY. Nothing here moves the player or fires an animation. `/parkour`
    /// prints the column profile so it can be held up against what the owner is looking at,
    /// because a sensor that has never been checked against a real wall is a guess with a struct
    /// around it.
    /// </summary>
    public static class Traverse
    {
        /// <summary>How far ahead to profile, metres, and the sample spacing along it.</summary>
        public static double ReachM = 2.5;
        public static double StepM = 0.25;

        /// <summary>Vertical span probed per column, metres above and below the feet.</summary>
        public static double UpM = 2.8;
        public static double DownM = 4.0;
        public static double VStepM = 0.1;

        public static double StepUpMax    = 0.45;
        public static double VaultMax     = 1.25;
        public static double MantleMax    = 2.20;
        public static double LedgeDropMin = 0.60;

        /// <summary>How close the surface under the feet must be to count as standing on it.
        /// Matches Buoyancy.StandClearanceM so the two agree about what "grounded" means.</summary>
        public static double GroundTolM = 0.35;

        /// <summary>How far BELOW THE FEET a landing may be and still count. Measured from the
        /// feet, not from the obstacle top: you land on the floor past a crate, not on the crate.</summary>
        public static double LandingDropMax = 1.50;

        /// <summary>
        /// *** THE ISO LEVEL, AND WHY THE FIRST VERSION'S RESOLUTION WAS USELESS. ***
        ///
        /// Measured from his readings: on a BLOCK floor the surface landed at exactly +0.00 m from
        /// the feet; on TERRAIN it read +0.30 m, twice. That is not noise, it is QUANTISATION --
        /// the first version floored the sample point to an integer voxel cell and asked
        /// "content >= 96", so terrain resolution was ONE METRE. The vault threshold is 1.25 m
        /// and the step threshold is 0.45 m, so **both live inside the error bar**, and a kerb was
        /// indistinguishable from a waist-high obstacle.
        ///
        /// Voxel content is a DENSITY field, not an occupancy bitmap, and the visible ground is
        /// its iso-surface at 127. So the field is trilinearly interpolated between the eight
        /// surrounding cells and the crossing is solved between the two straddling samples. That
        /// recovers the surface the renderer actually draws, at the sample spacing rather than at
        /// the cell size. It invents no precision: the field is still 1 m, interpolation just
        /// stops throwing away where inside the cell the surface sits.
        /// </summary>
        public static float IsoLevel = 127f;

        public enum Affordance { None = 0, StepUp, Vault, Mantle, Wall, LedgeDrop, Gap }

        public static Affordance What = Affordance.None;
        public static double ObstacleH, DropH, GapW, SurfaceDy, FeetDy;
        /// <summary>Distance to the nearest obstacle and the nearest edge, metres; NaN if none.
        /// Both are reported because both can be true at once.</summary>
        public static double ObstacleAtM = double.NaN, ObstacleEndAtM = double.NaN, EdgeAtM = double.NaN;
        public static bool Grounded;

        /// <summary>
        /// WHAT THE ENGINE SAYS THE CHARACTER IS DOING, verbatim.
        ///
        /// Owner, 2026-10-04: "i was on the fucking ground!"
        ///
        /// Both readings on 2026-10-03 were filed as AIRBORNE and neither was. The grounded flag
        /// was DERIVED -- `|topDy[0]| &lt;= GroundTolM` -- from this class's own iso-surface solve,
        /// so any error in that solve did not show up as a wrong height, it showed up as the
        /// sensor REFUSING TO CLASSIFY AT ALL. A derived fact that can veto the whole reading is
        /// worse than a missing one.
        ///
        /// `IMyCharacter.CurrentMovementState` is the engine's own answer and it is already used
        /// in this same mod, in SwimAnim.cs, which compiles. The answer was in the codebase and
        /// the reading was computed anyway. That is the error, not the arithmetic.
        /// </summary>
        public static string EngineState = "-";

        /// <summary>-1 unknown (fall back to geometry), 0 airborne, 1 grounded.</summary>
        public static int EngineGrounded = -1;

        /// <summary>The raw inputs behind the feet datum, so a wrong `FeetDy` is explainable
        /// from the log instead of needing another in-game run to guess at.</summary>
        public static string Geom = "-";
        public static string TopBlock = "-";
        public static bool Valid;
        public static string Why = "not read yet";
        public static int Reads;
        public static long Cells;
        public static string Profile = "";

        static readonly List<IMyEntity> s_ents = new List<IMyEntity>();
        static MyStorageData s_vox;
        /// <summary>Cell contents already read this pass. 11 columns of 68 samples touch only
        /// ~80 distinct cells, so the cache turns 750 reads into 80.</summary>
        static readonly Dictionary<Vector3I, float> s_cell = new Dictionary<Vector3I, float>();

        static float CellContent(IMyStorage st, Vector3I c, Vector3I size)
        {
            float v;
            if (s_cell.TryGetValue(c, out v)) return v;
            v = 0f;
            if (c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < size.X && c.Y < size.Y && c.Z < size.Z)
            {
                try
                {
                    if (s_vox == null) s_vox = new MyStorageData();
                    s_vox.Resize(Vector3I.One);
                    st.ReadRange(s_vox, MyStorageDataTypeFlags.Content, 0, c, c);
                    var z = Vector3I.Zero;
                    v = s_vox.Content(s_vox.ComputeLinear(ref z));
                    Cells++;
                }
                catch { v = 0f; }
            }
            s_cell[c] = v;
            return v;
        }

        /// <summary>Trilinearly interpolated density at a world point. 0 = empty, 255 = solid.</summary>
        static float Density(IMyVoxelBase vb, IMyStorage st, Vector3D w)
        {
            Vector3D rel = w - vb.PositionLeftBottomCorner - new Vector3D(0.5);  // cell centres
            Vector3I b = new Vector3I((int)Math.Floor(rel.X), (int)Math.Floor(rel.Y), (int)Math.Floor(rel.Z));
            double fx = rel.X - b.X, fy = rel.Y - b.Y, fz = rel.Z - b.Z;
            Vector3I size = st.Size;
            float c000 = CellContent(st, b, size);
            float c100 = CellContent(st, b + new Vector3I(1, 0, 0), size);
            float c010 = CellContent(st, b + new Vector3I(0, 1, 0), size);
            float c110 = CellContent(st, b + new Vector3I(1, 1, 0), size);
            float c001 = CellContent(st, b + new Vector3I(0, 0, 1), size);
            float c101 = CellContent(st, b + new Vector3I(1, 0, 1), size);
            float c011 = CellContent(st, b + new Vector3I(0, 1, 1), size);
            float c111 = CellContent(st, b + new Vector3I(1, 1, 1), size);
            double x00 = c000 + (c100 - c000) * fx, x10 = c010 + (c110 - c010) * fx;
            double x01 = c001 + (c101 - c001) * fx, x11 = c011 + (c111 - c011) * fx;
            double y0 = x00 + (x10 - x00) * fy, y1 = x01 + (x11 - x01) * fy;
            return (float)(y0 + (y1 - y0) * fz);
        }

        /// <summary>
        /// Solid test at a world point: the block lattice first (exact), then the voxel field.
        /// Grids win because a catwalk over a canyon is standable and the voxel below it is not.
        /// </summary>
        static bool Solid(Vector3D w, List<IMyCubeGrid> grids, MyPlanet planet, out string what)
        {
            what = null;
            for (int i = 0; i < grids.Count; i++)
            {
                var g = grids[i];
                try
                {
                    Vector3I c = g.WorldToGridInteger(w);
                    if (!g.CubeExists(c)) continue;
                    Cells++;
                    var b = g.GetCubeBlock(c);
                    what = b != null ? b.BlockDefinition.Id.SubtypeName : "block";
                    return true;
                }
                catch { }
            }
            if (planet != null)
            {
                try
                {
                    var vb = planet as IMyVoxelBase;
                    IMyStorage st = vb != null ? vb.Storage : null;
                    if (st != null && Density(vb, st, w) >= IsoLevel)
                    { what = "terrain"; return true; }
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// The classifier, split out so it can be GATED without a running game. `topDy` is the
        /// surface height of each column RELATIVE TO THE FEET; NaN where no surface was found.
        /// This is where the datum bug lived, so this is the part that gets a regression test.
        /// </summary>
        /// <summary>
        /// The classifier. Split out so it can be GATED with no running game, and called by
        /// `Read()` so there is exactly ONE copy — the depth-gauge rule: two sources of truth for
        /// one number is the bug.
        ///
        /// *** IT REPORTS BOTH FEATURES, NOT ONE LABEL. ***
        /// His fourth reading was `+0.3 +0.5 +0.3 -2.5 -0.8 -0.2`: a 0.6 m lip, then a 2.5 m deep
        /// notch about a metre wide, and the ground returns to -0.2. BOTH things are true — there
        /// is something to vault AND a gap immediately past it — and a single enum had to throw
        /// one of them away. Forcing the label was the design flaw, not the threshold.
        ///
        /// So the obstacle and the edge are found independently, each with its distance, and the
        /// enum is only the NEAREST significant feature. A consumer that wants to vault can see
        /// the gap is 1 m beyond and decide not to.
        ///
        /// *** AND LANDING IS MEASURED FROM THE FEET, NOT FROM THE OBSTACLE TOP. ***
        /// The previous rule asked for ground near the obstacle's own height, which rejected the
        /// canonical vault — a 1 m crate with the floor resuming on the far side. You land on the
        /// floor past it, not on top of it. `LandingDropMax` is how far below the feet a landing
        /// may be.
        /// </summary>
        public static Affordance Classify(double[] topDy, bool[] headBlockedPer, double stepM,
                                          out double rise, out double dropH, out double gapW,
                                          out bool grounded, out string why)
        {
            // the geometry-only route: no engine opinion available
            return Classify(topDy, headBlockedPer, stepM, -1,
                            out rise, out dropH, out gapW, out grounded, out why);
        }

        /// <summary>
        /// As above, but the ENGINE'S grounded flag outranks this class's own geometry.
        ///
        /// `engineGrounded`: 1 grounded, 0 airborne, -1 unknown. Unknown falls back to the
        /// surface solve, so the geometry-only overload above keeps behaving exactly as it did
        /// and the existing gate cases still describe real behaviour. A NEW PATH BESIDE THE
        /// WORKING ONE, not a replacement of it.
        /// </summary>
        public static Affordance Classify(double[] topDy, bool[] headBlockedPer, double stepM,
                                          int engineGrounded,
                                          out double rise, out double dropH, out double gapW,
                                          out bool grounded, out string why)
        {
            int n = topDy.Length - 1;
            if (engineGrounded == 1) grounded = true;
            else if (engineGrounded == 0) grounded = false;
            else grounded = !double.IsNaN(topDy[0]) && Math.Abs(topDy[0]) <= GroundTolM;
            dropH = 0.0; gapW = 0.0;
            ObstacleAtM = double.NaN; ObstacleEndAtM = double.NaN; EdgeAtM = double.NaN;

            // *** THE MAX RISE IS COMPUTED ALWAYS. ***
            // It used to be computed only once an obstacle cleared StepUpMax, so a 0.30 m kerb
            // left `rise` at 0 and the StepUp branch below could never fire. A quantity the
            // report prints must not depend on which branch was taken to get there.
            rise = 0.0;
            for (int i = 1; i <= n; i++)
                if (!double.IsNaN(topDy[i]) && topDy[i] > rise) rise = topDy[i];

            // nearest obstacle, and HOW FAR IT EXTENDS
            int obsAt = -1;
            for (int i = 1; i <= n; i++)
            {
                if (double.IsNaN(topDy[i])) continue;
                if (topDy[i] > StepUpMax) { obsAt = i; break; }
            }
            int obsEnd = obsAt;
            if (obsAt >= 0)
            {
                while (obsEnd + 1 <= n && !double.IsNaN(topDy[obsEnd + 1]) && topDy[obsEnd + 1] > StepUpMax)
                    obsEnd++;
                ObstacleAtM = obsAt * stepM;
                ObstacleEndAtM = (obsEnd + 1) * stepM;
            }

            // nearest edge
            int edgeAt = -1;
            for (int i = 1; i <= n; i++)
                if (double.IsNaN(topDy[i]) || topDy[i] < -LedgeDropMin) { edgeAt = i; break; }
            if (edgeAt >= 0)
            {
                dropH = double.IsNaN(topDy[edgeAt]) ? DownM : -topDy[edgeAt];
                for (int i = edgeAt; i <= n; i++)
                    if (!double.IsNaN(topDy[i]) && -topDy[i] > dropH) dropH = -topDy[i];
                EdgeAtM = edgeAt * stepM;
                for (int i = edgeAt + 1; i <= n; i++)
                    if (!double.IsNaN(topDy[i]) && topDy[i] >= -LandingDropMax)
                    { gapW = (i - edgeAt) * stepM; break; }
            }

            bool head = false;
            if (headBlockedPer != null)
                for (int i = 1; i < headBlockedPer.Length; i++) if (headBlockedPer[i]) { head = true; break; }

            // *** ONE OWNER FOR EVERY REPORTED FACT. ***
            // ObstacleAtM/EdgeAtM were written here while ObstacleH/DropH/GapW were written by
            // Read(), so the gate read a zero GapW that the classifier had actually computed.
            // Same disease as the depth gauge: a number with two writers has a stale one.
            ObstacleH = rise; DropH = dropH; GapW = gapW; Grounded = grounded;

            if (!grounded) { why = "airborne"; return Affordance.None; }

            bool obstacleFirst = obsAt >= 0 && (edgeAt < 0 || obsAt <= edgeAt);
            if (obstacleFirst)
            {
                // somewhere to land past it, measured from the FEET
                // *** PAST THE WHOLE OBSTACLE, NOT ONE COLUMN INTO IT. ***
                // Searching from obsAt+1 found the obstacle's OWN top and called it a landing, so
                // a crate with a 4 m void past it still read as vaultable. The search starts
                // after the obstacle ends.
                bool landing = (obsEnd >= n);
                for (int i = obsEnd + 1; i <= n && !landing; i++)
                    if (!double.IsNaN(topDy[i]) && topDy[i] >= -LandingDropMax) landing = true;

                string beyond = edgeAt >= 0
                    ? "; edge " + dropH.ToString("0.0") + " m down at " + (edgeAt * stepM).ToString("0.0") + " m"
                      + (gapW > 0.0 ? (", gap " + gapW.ToString("0.0") + " m") : " with no far side")
                    : "";
                if (!landing)
                {
                    why = "rise " + rise.ToString("0.00") + " m with NOTHING TO LAND ON past it" + beyond;
                    return gapW > 0.0 ? Affordance.Gap
                         : (dropH > LedgeDropMin ? Affordance.LedgeDrop : Affordance.None);
                }
                if (rise <= VaultMax && !head) { why = "waist-high, landing beyond" + beyond; return Affordance.Vault; }
                if (rise <= MantleMax && !head) { why = "chest/head high, landing beyond" + beyond; return Affordance.Mantle; }
                why = (head ? "solid above head height" : "too high to climb") + beyond;
                return Affordance.Wall;
            }

            if (edgeAt >= 0)
            {
                string also = obsAt >= 0
                    ? "; obstacle " + rise.ToString("0.0") + " m at " + (obsAt * stepM).ToString("0.0") + " m" : "";
                if (gapW > 0.0)
                { why = "gap " + gapW.ToString("0.00") + " m wide, far side stands" + also; return Affordance.Gap; }
                why = "surface falls away " + dropH.ToString("0.0") + " m" + also;
                return Affordance.LedgeDrop;
            }

            if (rise > 0.05) { why = "kerb"; return Affordance.StepUp; }
            why = "open ground"; return Affordance.None;
        }

        public static bool Read(IMyCharacter ch)
        {
            Valid = false; Cells = 0; TopBlock = "-"; s_cell.Clear();
            if (ch == null) { Why = "no character"; return false; }
            Reads++;

            Vector3D p = ch.PositionComp.GetPosition();
            Vector3D centre = PlanetWater.Centre;
            Vector3D up = p - centre;
            double r = up.Length();
            if (r < 1.0) { Why = "no local up"; return false; }
            up /= r;

            Vector3D fwd;
            try { fwd = ch.WorldMatrix.Forward; } catch { Why = "no world matrix"; return false; }
            fwd = fwd - up * Vector3D.Dot(fwd, up);
            double fl = fwd.Length();
            if (fl < 1e-6) { Why = "looking straight up or down"; return false; }
            fwd /= fl;

            double footOff = 0.0, height = 1.8;
            try { PlanetWater.CharacterExtent(ch, out height, out footOff); } catch { }
            Vector3D feet = p + up * footOff;

            // *** ASK THE ENGINE WHETHER HE IS STANDING. DO NOT DERIVE IT. ***
            // See EngineState. An unknown or throwing state leaves EngineGrounded at -1 and the
            // surface solve decides, exactly as before.
            EngineState = "-"; EngineGrounded = -1;
            try
            {
                VRage.Game.MyCharacterMovementEnum st = ch.CurrentMovementState;
                EngineState = st.ToString();
                // The NOT-ON-A-SURFACE set is named EXPLICITLY and everything else counts as
                // grounded. That direction matters: an enum member this mod has never seen then
                // classifies instead of refusing, and refusing is the bug being fixed.
                //
                // *** ALL 40 MEMBERS WERE ENUMERATED OUT OF VRage.Game.dll, NOT RECALLED. ***
                // `ikdasm VRage.Game.dll`, 2026-10-04 -- the full list is in
                // tools/parkourgate/README.md so it is never guessed at again.
                //
                // The first draft of this line carried only Falling/Jump/Flying, copied from
                // SwimAnim.cs. The dump says that is INCOMPLETE: `Sitting` (in a cockpit),
                // `Died`, and the four Ladder states are all "not standing on a surface" too,
                // and all six would have been filed as grounded. Sitting matters most -- these
                // tests happen next to ships.
                bool air = st == VRage.Game.MyCharacterMovementEnum.Falling
                        || st == VRage.Game.MyCharacterMovementEnum.Jump
                        || st == VRage.Game.MyCharacterMovementEnum.Flying
                        || st == VRage.Game.MyCharacterMovementEnum.Sitting
                        || st == VRage.Game.MyCharacterMovementEnum.Died
                        || st == VRage.Game.MyCharacterMovementEnum.Ladder
                        || st == VRage.Game.MyCharacterMovementEnum.LadderUp
                        || st == VRage.Game.MyCharacterMovementEnum.LadderDown
                        || st == VRage.Game.MyCharacterMovementEnum.LadderOut;
                EngineGrounded = air ? 0 : 1;
            }
            catch { }

            // The raw inputs behind the datum. `footOff` is LocalAABB.Min.Y -- a distance along
            // the character's OWN y axis -- while it is applied along the PLANET'S up here, so
            // the alignment is logged too: the two only agree while he is upright.
            double upDot = 1.0;
            try { upDot = Vector3D.Dot(ch.WorldMatrix.Up, up); } catch { }
            Geom = "p|r " + r.ToString("0.00") + ", footOff " + footOff.ToString("+0.00;-0.00")
                 + " m, height " + height.ToString("0.00") + " m, up.dot " + upDot.ToString("0.000");

            // every grid whose cells could fall inside the probe volume
            var grids = new List<IMyCubeGrid>();
            try
            {
                var sph = new BoundingSphereD(feet + fwd * (ReachM * 0.5), ReachM + 4.0);
                s_ents.Clear();
                var found = MyAPIGateway.Entities.GetEntitiesInSphere(ref sph);
                for (int i = 0; i < found.Count; i++)
                {
                    var g = found[i] as IMyCubeGrid;
                    if (g != null) grids.Add(g);
                }
            }
            catch { }
            MyPlanet planet = PlanetWater.BoundPlanet;

            // ---- THE COLUMN PROFILE. For each step ahead, the top of the solid stack and
            // whether anything stands above head height. This is the whole reading. ----
            int n = (int)Math.Round(ReachM / StepM);
            var topDy = new double[n + 1];
            var blocked = new bool[n + 1];
            var names = new string[n + 1];
            var sb = new System.Text.StringBuilder();

            for (int i = 0; i <= n; i++)
            {
                double d = i * StepM;
                double top = double.NaN;
                bool anyAbove = false;
                string nm = null;
                // walk DOWN from head height: the first solid cell is the surface of this column
                double prevH = UpM + VStepM;
                for (double h = UpM; h >= -DownM; h -= VStepM)
                {
                    string w2;
                    Vector3D at = feet + fwd * d + up * h;
                    if (Solid(at, grids, planet, out w2))
                    {
                        if (h > MantleMax) { anyAbove = true; if (nm == null) nm = w2; prevH = h; continue; }
                        // *** SOLVE THE CROSSING instead of taking the sample height. ***
                        // The binary step only brackets the surface to VStepM; on terrain the
                        // density field places it exactly, which is the whole point of
                        // interpolating. On a block grid there is no density, so the bracket IS
                        // the answer and the sample height stands.
                        top = h;
                        if (w2 == "terrain" && planet != null)
                        {
                            try
                            {
                                var vb = planet as IMyVoxelBase;
                                IMyStorage st = vb != null ? vb.Storage : null;
                                if (st != null)
                                {
                                    float dIn = Density(vb, st, at);
                                    float dOut = Density(vb, st, feet + fwd * d + up * prevH);
                                    if (dIn != dOut)
                                    {
                                        double t = (IsoLevel - dOut) / (dIn - dOut);
                                        if (t >= 0.0 && t <= 1.0) top = prevH + (h - prevH) * t;
                                    }
                                }
                            }
                            catch { }
                        }
                        if (nm == null) nm = w2;
                        break;
                    }
                    prevH = h;
                }
                topDy[i] = top; blocked[i] = anyAbove; names[i] = nm;
                if (i % 2 == 0)
                    sb.Append(double.IsNaN(top) ? "  ." : (top >= 0 ? "+" : "") + top.ToString("0.0")).Append(' ');
            }
            Profile = sb.ToString().Trim();

            // ---- AM I EVEN STANDING ON ANYTHING? ----
            // *** THE FIRST VERSION USED topDy[0] AS THE DATUM AND THAT WAS THE BUG. ***
            // Measured in game: hovering ~2.8 m above a slope, the profile read
            // `-2.8 -2.9 -1.6 -1.6 -1.6 -1.7` -- every sample BELOW the feet, which is a drop --
            // and it reported "Vault, rise 1.20 m". The rise was 1.20 because it was measured
            // against topDy[0] = -2.8 rather than against the feet, so a slope climbing from
            // 2.8 m below to 1.6 m below scored as a waist-high obstacle.
            //
            // The datum is the FEET, at zero, always. And whether the feet are on anything is a
            // separate fact that has to be stated, because no traversal decision means anything
            // while airborne.
            // *** Grounded IS NOT ASSIGNED HERE. ***
            // It was, and Classify() assigns it too -- the same two-writers fault already paid
            // for once on GapW/DropH/ObstacleH. Classify() owns it. This line only records what
            // the surface solve thinks, which is now a REPORTED NUMBER rather than a veto.
            FeetDy = topDy[0];

            double rise = 0.0; int riseAt = -1;
            for (int i = 1; i <= n; i++)
            {
                if (double.IsNaN(topDy[i])) continue;
                if (topDy[i] > rise) { rise = topDy[i]; riseAt = i; }   // datum = the feet
            }
            SurfaceDy = topDy[n];
            ObstacleH = rise;
            TopBlock = riseAt >= 0 && names[riseAt] != null ? names[riseAt] : "-";

            // a drop: the surface falls away BELOW THE FEET and does not come back within reach
            DropH = 0.0; GapW = 0.0;
            int fell = -1;
            for (int i = 1; i <= n; i++)
            {
                double t = topDy[i];
                if (double.IsNaN(t) || t < -LedgeDropMin) { fell = i; break; }
            }
            if (fell >= 0)
            {
                DropH = double.IsNaN(topDy[fell]) ? DownM : -topDy[fell];
                for (int i = fell + 1; i <= n; i++)
                    if (!double.IsNaN(topDy[i]) && topDy[i] >= -LedgeDropMin)
                    { GapW = (i - fell) * StepM; break; }
            }


            // *** ONE CLASSIFIER, NOT TWO. ***
            // Read() used to repeat the classification inline, so the gate tested one copy and
            // the game ran the other -- which is the "two sources of truth" rule this project
            // already earned once on the depth gauge. Read() now calls Classify().
            double cRise, cDrop, cGap; bool cGround; string cWhy;
            What = Classify(topDy, blocked, StepM, EngineGrounded,
                            out cRise, out cDrop, out cGap, out cGround, out cWhy);
            // Classify() has already written ObstacleH/DropH/GapW/Grounded. Re-assigning them
            // here is what created the second writer in the first place.
            Why = cWhy;
            if (!Grounded)
                Why = "AIRBORNE per " + (EngineGrounded == 0 ? "engine state '" + EngineState + "'"
                        : "surface solve (engine state unavailable)")
                    + ", surface " + (double.IsNaN(FeetDy) ? "not found within reach"
                        : FeetDy.ToString("0.00") + " m from the feet (" + (-FeetDy).ToString("0.00")
                          + " m drop)") + " -- no traversal from here";
            TopBlock = "-";
            for (int i = 1; i <= n; i++)
                if (!double.IsNaN(topDy[i]) && topDy[i] >= cRise - 0.01 && names[i] != null)
                { TopBlock = names[i]; break; }
            Valid = true;
            return true;
        }

        public static string Report()
        {
            if (!Valid) return "parkour: no reading -- " + Why;
            return "parkour: " + What + " (" + Why + ")"
                 + "; " + (Grounded ? "grounded" : "AIRBORNE")
                 + " per " + (EngineGrounded < 0 ? "surface solve" : "engine '" + EngineState + "'")
                 + " (feet " + (double.IsNaN(FeetDy) ? "no surface" : FeetDy.ToString("+0.00;-0.00") + " m") + ")"
                 // *** THE DISAGREEMENT IS THE MEASUREMENT. ***
                 // If the engine says he is standing and the surface solve puts the ground 1.9 m
                 // under his boots, that gap is the bug being hunted and it has to be ON THE LINE
                 // -- not reconciled away, and not discovered by a third in-game run.
                 + (EngineGrounded == 1 && !double.IsNaN(FeetDy) && Math.Abs(FeetDy) > GroundTolM
                      ? " *** SOLVE DISAGREES: engine says standing, surface solve says "
                        + FeetDy.ToString("+0.00;-0.00") + " m, off by "
                        + Math.Abs(FeetDy).ToString("0.00") + " m *** " + Geom
                      : "")
                 + "; obstacle " + ObstacleH.ToString("0.00") + " m on '" + TopBlock + "'"
                 + (double.IsNaN(ObstacleAtM) ? " (none)" : " at " + ObstacleAtM.ToString("0.0") + " m")
                 + "; edge " + (double.IsNaN(EdgeAtM) ? "none" : DropH.ToString("0.0") + " m down at " + EdgeAtM.ToString("0.0") + " m")
                 + ", surface at reach " + (double.IsNaN(SurfaceDy) ? "none" : SurfaceDy.ToString("+0.00;-0.00") + " m")
                 + ", drop " + DropH.ToString("0.00") + ", gap " + GapW.ToString("0.00")
                 + "; cells hit " + Cells + " over " + Reads + " reads";
        }

        public static string ProfileLine()
        {
            return "profile (surface height every " + (StepM * 2).ToString("0.0") + " m out to "
                 + ReachM.ToString("0.0") + " m): " + Profile;
        }

        public static void Forget()
        { Valid = false; Reads = 0; Cells = 0; s_vox = null; s_cell.Clear(); Why = "not read yet"; }
    }
}
