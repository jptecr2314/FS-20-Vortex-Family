using System;

namespace Japensou.NuclearOption.VortexConventional
{
    // Reduced-order condensation, not a surface-pressure solver. Native part
    // loads provide mean pressure jumps; thin-airfoil theory estimates suction.
    // Temperature and humidity are explicit ISA/RH boundary assumptions.
    internal static class Fs20TVaporEnvelope
    {
        internal struct Atmosphere
        {
            internal float Temperature, Pressure, MixingRatio;
            internal bool Valid;
        }
        internal struct Condensation
        {
            internal float Opacity, Water, Temperature, Pressure;
        }
        internal static Atmosphere Ambient(float density,float altitude,float humidity)
        {
            if(!Finite(density) || !Finite(altitude) || !Finite(humidity) || density<=0f)return default;
            float temperature=288.15f-.0065f*Clamp(altitude,0f,11000f);
            float pressure=density*287.05f*temperature;
            float vapor=Clamp(humidity,0f,1f)*Saturation(temperature);
            return new Atmosphere{Temperature=temperature,Pressure=pressure,
                MixingRatio=.622f*vapor/Math.Max(1f,pressure-vapor),Valid=pressure>1000f};
        }
        // Buck saturation over liquid water, including supercooled droplets.
        // Ice nucleation and persistent high-altitude contrails are not simulated.
        internal static float Saturation(float kelvin)
        {
            float c=Clamp(kelvin-273.15f,-80f,50f);
            return 611.21f*(float)Math.Exp((18.678f-c/234.5f)*c/(257.14f+c));
        }
        internal static float ChordWeight(float fraction)
        {
            float x=Clamp(fraction,.025f,.975f);
            return (float)(2d/Math.PI*Math.Sqrt((1f-x)/x));
        }
        internal static Condensation Evaluate(Atmosphere air,float suction,float opticalDepth)
        {
            if(!air.Valid || !Finite(suction) || !Finite(opticalDepth))return default;
            // Bound this approximation before near-vacuum/unmodelled shock flow.
            float pressure=air.Pressure-Clamp(suction,0f,air.Pressure*.35f);
            float temperature=air.Temperature*(float)Math.Pow(pressure/air.Pressure,2d/7d);
            float saturation=Saturation(temperature);
            float saturatedMix=.622f*saturation/Math.Max(1f,pressure-saturation);
            float dryCondensate=Math.Max(0f,air.MixingRatio-saturatedMix);
            // Saturation adjustment includes latent heat rather than assuming
            // all excess water condenses without warming the expanding parcel.
            float low=0f,high=dryCondensate;
            for(int iteration=0;iteration<6 && high>0f;iteration++){
                float condensed=(low+high)*.5f;
                float warm=temperature+2490f*condensed;
                float es=Saturation(warm);
                float available=Math.Max(0f,air.MixingRatio-.622f*es/Math.Max(1f,pressure-es));
                if(condensed>available)high=condensed;else low=condensed;
            }
            float liquid=(low+high)*.5f;
            temperature+=2490f*liquid;
            float water=pressure/(287.05f*temperature)*liquid;
            // Geometric-optics extinction: 2 um effective droplet radius,
            // 1000 kg/m3 liquid water. OpticalDepth is cloud thickness in metres.
            float opacity=1f-(float)Math.Exp(-750f*water*Math.Max(0f,opticalDepth));
            return new Condensation{Opacity=opacity,Water=water,Temperature=temperature,Pressure=pressure};
        }
        internal static float TipSuction(float lift,float density,float speed,float span,float chord)
        {
            if(!Finite(lift) || density<=0f || speed<=1f || span<=.01f)return 0f;
            // Elliptical semispan loading with a finite Rankine core.
            float circulation=4f*Math.Abs(lift)/((float)Math.PI*density*speed*span);
            float core=Math.Max(.08f,chord*.03f);
            return density*circulation*circulation/(4f*(float)(Math.PI*Math.PI)*core*core);
        }
        // A visibility envelope only. Local force and humidity still determine
        // whether there is any condensate. Do not count steady trim as a pull.
        internal static float Maneuver(float forward,float density,float height,float alpha,float normalG)
        {
            if(!Finite(forward)||!Finite(density)||!Finite(height)||!Finite(alpha)||!Finite(normalG)||
               density<=0f||forward<=0f||height<=3f||normalG<=0f)return 0f;
            float eas=forward*(float)Math.Sqrt(density/1.225f);
            float pull=Smooth((normalG-1.25f)/3.75f);
            // A slow high-incidence turn can still produce local condensation.
            float incidence=Smooth((alpha-8f)/12f)*Smooth((normalG-1.1f)/.9f);
            return Smooth((eas-52f)/52f)*Smooth((height-3f)/7f)*Math.Max(pull,incidence);
        }
        private static float Smooth(float value)
        {
            float t=Clamp(value,0f,1f);
            return t*t*(3f-2f*t);
        }
        internal const float Depth=.30f;
        // A single atmosphere per aircraft and simulation sample. Resolve
        // latent heating once per occupied pressure interval, not per pixel
        // or overlapping panel. Keep the dry / wet boundary exact.
        internal sealed class WaterTable
        {
            private const int N=96;
            private readonly Condensation[] values=new Condensation[N+1];
            private readonly int[] seen=new int[N+1];
            private int sample;
            private Atmosphere air;
            internal void Begin(Atmosphere current)
            {
                air=current;
                if(++sample==int.MaxValue){Array.Clear(seen,0,seen.Length);sample=1;}
            }
            private Condensation At(int i)
            {
                if(seen[i]!=sample){
                    values[i]=Evaluate(air,air.Pressure*(.35f/N)*i,Depth);
                    seen[i]=sample;
                }
                return values[i];
            }
            internal Condensation Read(float suction)
            {
                if(!air.Valid || !Finite(suction) || suction<=0f)return default;
                float bin=Math.Min(N,suction*(N/.35f)/air.Pressure);
                int i=Math.Min(N-1,(int)bin);
                var a=At(i);var b=At(i+1);
                if(a.Water==0f && b.Water>0f)return Evaluate(air,suction,Depth);
                float t=bin-i;
                return new Condensation{Water=a.Water+(b.Water-a.Water)*t,
                    Temperature=a.Temperature+(b.Temperature-a.Temperature)*t,
                    Pressure=a.Pressure+(b.Pressure-a.Pressure)*t};
            }
        }
        // The donor curve follows true airspeed. Gate the visual zones in
        // degrees around it, after the local load and humidity tests.
        internal static float Region(float alpha, float reference, float factor)
        {
            if (!Finite(alpha) || !Finite(reference) || reference<=0f) return 0f;
            return Smooth((alpha-reference*factor+2.4f)/4.8f);
        }
        internal static float SheetOpacity(float water,float chord,float maneuver)
        {
            if(!(water>0f) || !(maneuver>0f))return 0f;
            // Thin the aft cloud even when the leading edge is saturated.
            float fade=Smooth((chord-.16f)/.84f);
            return maneuver*(1f-.85f*fade)*(1f-(float)Math.Exp(-750f*water*Depth));
        }
        // Relax a moving parcel toward local liquid water equilibrium. The
        // step is travel time across one station, independent of frame rate.
        // Empirical 2/6 ms times, with only one exponential per panel.
        internal readonly struct DropletTransit
        {
            readonly float growth, evaporation;
            internal DropletTransit(float seconds)
            {
                float remaining=(float)Math.Exp(-Math.Max(0f,seconds)/.006f);
                growth=1f-remaining*remaining*remaining;
                evaporation=1f-remaining;
            }
            internal float Advance(float water,float equilibrium)
            {
                float fraction=equilibrium>=water?growth:evaporation;
                // When the exponential rounds to zero at very low airflow,
                // return the exact target instead of subtracting near-equals.
                return fraction>=1f ? equilibrium : water+(equilibrium-water)*fraction;
            }
        }
        // The pressure peak is at the lip. The visible cloud needs some
        // travel to grow, then thins as the transported water evaporates.
        // Keep the FS-20T and legacy profiles independent.
        internal static float FlowCloud(float water,float chord,float drive,float gain)
        {
            if(!(water>0f) || !(drive>0f))return 0f;
            float develop=.31f+.69f*Smooth(chord/.30f);
            float taper=1f-.31f*Smooth((chord-.42f)/.58f);
            float density=1f-(float)Math.Exp(-750f*water*Depth);
            return Feather(drive*gain*density*develop*taper,chord*.82f);
        }
        // Roll off peaks instead of pinning an entire chord to the same
        // white plateau. Thin fluid near the exit breaks up into streaks.
        internal static float Feather(float approach,float chord)
        {
            float x=Math.Max(0f,approach);
            float peak=x<.76f?x:.76f+.235f*(x-.76f)/(.235f+x-.76f);
            return peak*(1f-.58f*Smooth((chord-.60f)/.40f));
        }
        // Front clears first after unloading. The last moisture travels aft.
        internal static float Dissolve(float previous,float dt,float chord) =>
            previous*(float)Math.Exp(-Clamp(dt,0,.1f)*(26f-11f*chord));
        internal static float Approach(float previous,float target,float dt) =>
            previous+(target-previous)*(1f-(float)Math.Exp(-Clamp(dt,0f,.1f)/(target>previous?.12f:.22f)));
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static float Clamp(float value,float min,float max) => Math.Max(min,Math.Min(max,value));
    }
}
