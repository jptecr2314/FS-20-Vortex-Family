using System;

namespace Japensou.NuclearOption.VortexConventional
{
    // Artistic condensation response, not a humidity/thermodynamic simulation.
    internal sealed class Fs20VaporEnvelope
    {
        internal float Strength { get; private set; }
        internal float Left { get; private set; }
        internal float Right { get; private set; }

        internal static float Target(float speed, float density, float alpha, float normalG, float radarAlt, float detail)
        {
            float maneuver = Fs20TVaporEnvelope.Maneuver(speed, density, radarAlt, alpha, normalG);
            if (maneuver <= 0f || !Fs20TVaporEnvelope.Finite(detail)) return 0f;
            float air = (float)Math.Pow(Math.Max(0, Math.Min(1, density / 1.225f)), .65);
            return maneuver * air * Smooth((detail - .4f) / .35f);
        }

        internal void Step(float speed, float density, float alpha, float normalG, float radarAlt, float detail, float rollRate, float dt, float threshold = 0f)
        {
            float target = Target(speed, density, alpha, normalG, radarAlt, detail);
            // Blend around the donor's onset instead of firing at full intensity
            // on a single high-G sample. Keep the sign for upper-surface mist.
            if (threshold > 0f)
                target *= Smooth((alpha - .75f * threshold) / (.5f * threshold));
            float step = Math.Max(0, Math.Min(.1f, dt)) * (target > Strength ? 4f : 5f);
            Strength += Math.Max(-step, Math.Min(step, target - Strength));
            float bank = Math.Max(-1, Math.Min(1, rollRate / 3f)) * .18f;
            Left = Math.Max(0, Math.Min(1, Strength * (1 + bank)));
            Right = Math.Max(0, Math.Min(1, Strength * (1 - bank)));
        }

        internal void Reset() => Strength = Left = Right = 0f;

        private static float Smooth(float x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return x * x * (3 - 2 * x);
        }
    }
}
