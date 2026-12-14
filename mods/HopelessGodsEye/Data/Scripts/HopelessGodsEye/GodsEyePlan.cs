// GodsEyePlan - which contact the camera follows, and from where. PURE.
//
// Candidates are the ships, stations and engineers within CycleRange of the
// screen, your own ship first, then nearest first. The camera stays on one
// for Cycle seconds, then moves to the next; Target= in Custom Data pins one
// by name. A change of target glides over SwitchSeconds instead of cutting,
// unless the jump is too far to be worth watching.

using System;
using System.Collections.Generic;

namespace HopelessGodsEye
{
    public struct ViewPlan
    {
        public Contact Target;
        public V3 Focus;
        public V3 Up, North;
        public double Distance;
        public double YawRad;
        public bool OnPlanet;
        public int CandidateCount;
        public int TargetIndex;
        public List<Contact> Candidates;
        public double CycleRangeM;
        /// <summary>Camera angle below the horizon, degrees, all choices applied.</summary>
        public double TiltDeg;
    }

    public class EyePlanner
    {
        long _targetId;
        double _since = double.NaN;
        V3 _fromFocus, _lastFocus;
        double _fromDist, _lastDist;
        double _switchAt = -1e9;
        bool _haveLast;
        bool _frozen; double _frozenYawDeg;
        public const double CinemaCycle = 12, CinemaOrbit = 6, ChaseTilt = 15;

        public const double SwitchSeconds = 1.6;
        public const double ArcFrac = 0.6, ArcMaxM = 50000;
        public const double SnapBeyondM = 25000;

        public ViewPlan Plan(EyeWorld w, EyeSettings s) { return Plan(w, s, null); }

        /// <summary>Plan with the player's touch choices applied (ui may be null).</summary>
        public ViewPlan Plan(EyeWorld w, EyeSettings s, UiState ui)
        {
            var plan = new ViewPlan();
            var cands = new List<Contact>();
            for (int i = 0; i < w.Contacts.Count; i++)
            {
                var c = w.Contacts[i];
                if (c == null || !c.Position.IsFinite()) continue;
                if (c.Kind == ContactKind.Planet || c.Kind == ContactKind.Asteroid) continue;
                c.Distance = (c.Position - w.ScreenPosition).Length();
                if (c.Rel != Relation.Self && c.Distance > s.CycleRangeM) continue;
                if (ui != null && !ui.Passes(c)) continue;
                if (!EyeSettings.ShowPasses(s.Show, c.Rel)) continue;
                cands.Add(c);
            }
            Intel.Fill(cands, Intel.SelfOf(cands), w.ScreenPosition);
            bool threatFirst = s.ThreatFirst;
            cands.Sort((a, b) =>
            {
                int sa = a.Rel == Relation.Self ? 0 : 1, sb = b.Rel == Relation.Self ? 0 : 1;
                if (sa != sb) return sa.CompareTo(sb);
                if (threatFirst)
                {
                    int ha = a.Rel == Relation.Hostile ? 0 : 1, hb = b.Rel == Relation.Hostile ? 0 : 1;
                    if (ha != hb) return ha.CompareTo(hb);
                    if (ha == 0 && a.Threat != b.Threat) return b.Threat.CompareTo(a.Threat);
                }
                return a.Distance.CompareTo(b.Distance);
            });
            plan.Candidates = cands;
            plan.CycleRangeM = s.CycleRangeM;
            plan.CandidateCount = cands.Count;

            double now = w.SessionSeconds;
            int index = -1;
            if (!string.IsNullOrEmpty(s.Target))
                for (int i = 0; i < cands.Count; i++)
                    if (cands[i].Name.IndexOf(s.Target, StringComparison.OrdinalIgnoreCase) >= 0) { index = i; break; }

            // The player's choices on the screen come next: a step with
            // PREV/NEXT, then a contact they locked by touching it.
            if (index < 0 && ui != null && cands.Count > 0)
            {
                if (ui.StepRequest != 0)
                {
                    int cur = 0;
                    for (int i = 0; i < cands.Count; i++) if (cands[i].Id == _targetId) { cur = i; break; }
                    index = ((cur + ui.StepRequest) % cands.Count + cands.Count) % cands.Count;
                    ui.PinnedId = cands[index].Id;
                    ui.StepRequest = 0;
                }
                else if (ui.PinnedId != 0)
                {
                    for (int i = 0; i < cands.Count; i++) if (cands[i].Id == ui.PinnedId) { index = i; break; }
                }
            }

            bool cinema = ui != null && ui.Cinema;
            bool cycling = ui == null || ui.AutoCycle || cinema;
            double cycleSec = cinema ? CinemaCycle : s.CycleSeconds;
            if (index < 0 && cands.Count > 0)
            {
                int cur = -1;
                for (int i = 0; i < cands.Count; i++) if (cands[i].Id == _targetId) { cur = i; break; }
                if (cur < 0 || double.IsNaN(_since)) { cur = 0; _since = now; }
                else if (cycling && cycleSec > 0 && now - _since >= cycleSec)
                {
                    cur = (cur + 1) % cands.Count;
                    _since = now;
                }
                index = cur;
            }

            Contact t = index >= 0 ? cands[index] : null;
            plan.Target = t;
            plan.TargetIndex = index;

            // A saved spot replaces the contact: no target, the camera on the spot.
            if (ui != null && ui.HasAnchor) { t = null; plan.Target = null; plan.TargetIndex = -1; }
            V3 focus = ui != null && ui.HasAnchor ? ui.Anchor : (t != null ? t.Position : w.ScreenPosition);
            // A zoom preset: set the multiplier so the camera stands that far off.
            if (ui != null && ui.ZoomToM > 0)
            {
                ui.ZoomMul = Math.Max(UiState.ZoomMin, Math.Min(UiState.ZoomMax, ui.ZoomToM / (AutoDistance(t) * Math.Max(0.01, s.Zoom))));
                ui.ZoomToM = 0;
            }
            double dist = AutoDistance(t) * s.Zoom * (ui != null ? ui.ZoomMul : 1);

            // Glide on a change of target.
            long id = t != null ? t.Id : (ui != null && ui.HasAnchor ? -1 : 0);
            if (id != _targetId)
            {
                if (_haveLast && (focus - _lastFocus).Length() < SnapBeyondM)
                {
                    _fromFocus = _lastFocus; _fromDist = _lastDist; _switchAt = now;
                }
                else _switchAt = -1e9;
                _targetId = id;
            }
            double k = (now - _switchAt) / SwitchSeconds;
            if (k < 1 && k >= 0)
            {
                double e = k * k * (3 - 2 * k);
                double hop = (focus - _fromFocus).Length();
                focus = _fromFocus + (focus - _fromFocus) * e;
                // Fly-to arc: pull back mid-way, so the move reads as a flight
                // between the two, not a slide along the ground.
                dist = _fromDist + (dist - _fromDist) * e + Math.Min(ArcMaxM, hop * ArcFrac) * Math.Sin(Math.PI * k);
            }
            _lastFocus = focus; _lastDist = dist; _haveLast = true;

            plan.Focus = focus;
            plan.Distance = dist;

            // Local vertical: away from the planet's centre when there is one
            // close enough to matter, else the target's own Up.
            if (w.Planet.Valid)
            {
                double reach = Math.Max(w.Planet.AtmosphereRadius, w.Planet.Radius * 1.5);
                V3 fromCenter = focus - w.Planet.Center;
                if (fromCenter.Length() < reach)
                {
                    plan.Up = fromCenter.Normalized();
                    plan.OnPlanet = true;
                }
            }
            if (!plan.OnPlanet)
                plan.Up = t != null && t.Up.LengthSq() > 0.5 ? t.Up.Normalized() : new V3(0, 1, 0);
            // Planets in Space Engineers are not rotated, so world +Y is north.
            plan.North = new V3(0, 1, 0);
            if (Math.Abs(V3.Dot(plan.North, plan.Up)) > 0.98) plan.North = new V3(0, 0, -1);

            // Yaw and tilt from the follow mode, then the player's drag on top.
            FollowMode follow = ui != null ? ui.Follow : FollowMode.Orbit;
            double orbit = cinema ? CinemaOrbit : s.OrbitDegPerSec;
            double yawDeg;
            if (follow == FollowMode.Fixed)
            {
                if (!_frozen) { _frozenYawDeg = now * orbit + (Seed % 360); _frozen = true; }
                yawDeg = _frozenYawDeg;
            }
            else
            {
                _frozen = false;
                yawDeg = now * orbit + (Seed % 360);
            }
            plan.YawRad = yawDeg * Math.PI / 180.0 + (ui != null ? ui.YawOffsetRad : 0);
            double tilt = s.TiltDeg;
            if (follow == FollowMode.Chase && t != null)
            {
                // Behind the target: the horizontal look is the target's forward.
                V3 f = t.Velocity.Length() > 2 ? t.Velocity : t.Forward;
                V3 fh = f - plan.Up * V3.Dot(f, plan.Up);
                if (fh.LengthSq() > 1e-6)
                {
                    V3 n0 = (plan.North - plan.Up * V3.Dot(plan.North, plan.Up)).Normalized();
                    V3 e0 = V3.Cross(n0, plan.Up).Normalized();
                    fh = fh.Normalized();
                    plan.YawRad = Math.Atan2(V3.Dot(fh, e0), V3.Dot(fh, n0)) + (ui != null ? ui.YawOffsetRad : 0);
                }
                if (ui == null || !ui.HasTilt) tilt = ChaseTilt;
            }
            plan.TiltDeg = Math.Max(5, Math.Min(90, tilt + (ui != null ? ui.TiltOffsetDeg : 0)));

            // Pan: move the camera's point along the view's own right and forward.
            if (ui != null && (ui.PanRight != 0 || ui.PanFwd != 0))
            {
                V3 n1 = (plan.North - plan.Up * V3.Dot(plan.North, plan.Up)).Normalized();
                V3 e1 = V3.Cross(n1, plan.Up).Normalized();
                V3 h = n1 * Math.Cos(plan.YawRad) + e1 * Math.Sin(plan.YawRad);
                V3 r = V3.Cross(h, plan.Up).Normalized();
                plan.Focus = plan.Focus + r * ui.PanRight + h * ui.PanFwd;
            }
            return plan;
        }

        /// <summary>A per-screen offset so two screens do not orbit in step.</summary>
        public uint Seed;

        /// <summary>How far the camera stands off: the target fills about a
        /// third of the lens.</summary>
        public static double AutoDistance(Contact t)
        {
            if (t == null) return 400;
            if (t.Kind == ContactKind.Character) return 30;
            return Math.Max(80, t.Radius * 9);
        }

        /// <summary>Half the side of the ground square to sample for this view.</summary>
        public static double FieldHalf(double distance) { return distance * 0.95; }

        /// <summary>Whether the ground being sampled no longer fits the view.</summary>
        public static bool NeedsNewField(HeightField f, ViewPlan p)
        {
            if (!p.OnPlanet) return false;
            if (f == null) return true;
            double want = FieldHalf(p.Distance);
            if (f.Half > want * 1.6 || f.Half < want / 1.6) return true;
            V3 d = p.Focus - f.Center;
            double flat = (d - f.Up * V3.Dot(d, f.Up)).Length();
            if (flat > f.Half * 0.3) return true;
            if (V3.Dot(f.Up, p.Up) < 0.999) return true;
            return false;
        }
    }
}
