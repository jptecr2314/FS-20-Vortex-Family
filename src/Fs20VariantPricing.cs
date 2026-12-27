using System;

namespace JpT.NuclearOption.VortexConventional
{
    // Native value units are millions of in-game dollars. Keep these in the
    // shared definition used by native UI and server purchase/sale commands.
    internal static class Fs20VariantPricing
    {
        internal static float Price(string key)
        {
            switch(key) {
                case "JP_FS20_A": return 75f;
                case AnBay.Key:
                case Fq20Airframe.Key: return 80f;
                case Fs20EPlugin.Key: return 155f;
                case Fs20EPlugin.ExKey: return 210f;
                case Fs20EEscort.Ef20gTanks.AircraftKey: return 170f;
                case "JP_FS20_AHS": return Price("JP_FS20_A") + 2f;
                case "SmallFighter1": return 90f;
                case "JP_FS20_CTOL": return 105f;
                case "JP_FS20_CHS": return Price("JP_FS20_CTOL") + 2f;
                case "JP_FS20_T": return 125f;
                case "JP_FS20_NA": return 150f;
                default: throw new ArgumentOutOfRangeException(nameof(key));
            }
        }
        internal static void Apply(AircraftDefinition definition)
        {
            if(definition==null)throw new ArgumentNullException(nameof(definition));
            definition.value=Price(definition.jsonKey);
        }
    }
}
