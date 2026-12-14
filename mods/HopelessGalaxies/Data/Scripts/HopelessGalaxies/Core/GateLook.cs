// HOW AN OPEN GATE LOOKS AT A GIVEN MOMENT: which layers are drawn, how big, how bright, how far turned.
// Pure, so the timing is proven offline; the dial turns these into billboards with the gate's own textures.
//
// Owner, 2026-10-22, from his reference (our own design, nothing of the show's):
//   opening   the liquid POURS IN FROM THE RIM: five flipbook frames (Form0-4) whose hole closes inward over
//             FormS, crossfaded; then the full surface, and one heavy ripple runs out from the centre over HeavyS.
//             Nothing bursts outward.
//   open      a pool of liquid light: two surface layers turning against each other, and ripples running outward
//             from the centre, two at a time, half a cycle apart
//   crossing  a ripple ring sweeps out from the centre over FlashS
//   closing   the mirror of opening: the liquid DRAINS BACK TO THE RIM through the same frames over CloseS
// Scale is a fraction of the opening's radius. Material: 0 surface, 1 ripple, 2..6 the forming frames Form0..Form4.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public struct GateLayer { public int Material; public double Scale, Alpha, Turn; }

    public static class GateLook
    {
        public const double FormS = 1.0, HeavyS = 0.8, CloseS = 1.0, FlashS = 0.6, RippleCycleS = 2.5;
        public const int FormFrames = 5, FirstFormMaterial = 2;

        /// <param name="sinceOpen">seconds since the gate opened (negative: not open)</param>
        /// <param name="sinceClose">seconds since it closed (negative: it has not closed since opening)</param>
        /// <param name="sinceCross">seconds since the last crossing (negative: none)</param>
        /// <param name="t">any running clock, seconds, for the slow turning and the ripples</param>
        public static List<GateLayer> Layers(double sinceOpen, double sinceClose, double sinceCross, double t)
        {
            var L = new List<GateLayer>();
            if (sinceClose >= 0)
            {
                if (sinceClose >= CloseS) return L;
                double k = sinceClose / CloseS;
                Frames(L, 1.0 - k, Math.Sqrt(1.0 - k), t);          // drains: the frames run backwards
                return L;
            }
            if (sinceOpen < 0) return L;
            if (sinceOpen < FormS) { Frames(L, sinceOpen / FormS, 1.0, t); return L; }

            double settle = Clamp((sinceOpen - FormS) / 0.15);          // the full surface takes over from the last frame
            if (settle < 1) L.Add(new GateLayer { Material = FirstFormMaterial + FormFrames - 1, Scale = 1, Alpha = 1 - settle, Turn = t * 0.25 });
            L.Add(new GateLayer { Material = 0, Scale = 1, Alpha = 0.85 * settle, Turn = t * 0.25 });
            L.Add(new GateLayer { Material = 0, Scale = 0.97, Alpha = 0.45 * settle, Turn = -t * 0.4 + 1.0 });
            for (int r = 0; r < 2; r++)
            {
                double ph = t / RippleCycleS + r * 0.5; ph -= Math.Floor(ph);
                L.Add(new GateLayer { Material = 1, Scale = 0.15 + 0.85 * ph, Alpha = 0.3 * (1 - ph) * settle, Turn = 0 });
            }
            double heavy = sinceOpen - FormS;
            if (heavy < HeavyS)
            {
                double k = heavy / HeavyS;
                L.Add(new GateLayer { Material = 1, Scale = 0.1 + 0.9 * k, Alpha = 0.9 * (1 - k), Turn = 0 });
            }
            if (sinceCross >= 0 && sinceCross < FlashS)
            {
                double k = sinceCross / FlashS;
                L.Add(new GateLayer { Material = 1, Scale = 0.3 + 0.9 * k, Alpha = 0.6 * (1 - k), Turn = 0 });
            }
            return L;
        }

        /// <summary>Progress 0..1 through the forming frames (0 = only the rim, 1 = closed over), crossfaded.</summary>
        static void Frames(List<GateLayer> L, double progress, double alpha, double t)
        {
            double f = Clamp(progress) * (FormFrames - 1);
            int a = (int)Math.Floor(f); if (a >= FormFrames - 1) a = FormFrames - 2;
            double w = f - a;
            L.Add(new GateLayer { Material = FirstFormMaterial + a, Scale = 1, Alpha = alpha * (1 - w), Turn = t * 0.25 });
            L.Add(new GateLayer { Material = FirstFormMaterial + a + 1, Scale = 1, Alpha = alpha * w, Turn = t * 0.25 });
        }

        static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    }
}
