using System;

namespace Japensou.NuclearOption.VortexConventional
{
    // This policy never removes definitions or changes saved/network indices.
    internal static class Fs20VariantPolicy
    {
        internal const byte All = 127;
        internal static readonly string[] Keys = { "JP_FS20_A", "JP_FS20_AHS", "SmallFighter1", "JP_FS20_CTOL", "JP_FS20_CHS", "JP_FS20_T", "JP_FS20_NA" };
        internal static readonly string[] Labels = { "FS-20A", "FS-20AHS", "FS-20B", "FS-20C", "FS-20CHS", "FS-20T", "FS-20NA" };
        internal static bool Valid(byte mask) => (mask & ~All) == 0;
        internal static bool Enabled(byte mask, string key)
        {
            for (int i = 0; i < Keys.Length; i++)
                if (key == Keys[i]) return (mask & (1 << i)) != 0;
            return true; // Other aircraft and native null validation are untouched.
        }
        internal static bool Selectable(byte mask, string key, bool owned) => owned || Enabled(mask, key);
    }
}
