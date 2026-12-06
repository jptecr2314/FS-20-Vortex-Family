using System;

namespace Japensou.NuclearOption.VortexConventional
{
    // This policy never removes definitions or changes saved/network indices.
    internal static class Fs20VariantPolicy
    {
        internal const ushort All = 0x07ff;
        internal static readonly string[] Keys = { "JP_FS20_A", "JP_FS20_AHS", "SmallFighter1", "JP_FS20_CTOL", "JP_FS20_CHS", "JP_FS20_T", "JP_FS20_NA", "JP_FS20_E", "JP_FQ20_A", "JP_FS20_EX", "JP_EF20_G" };
        internal static readonly string[] Labels = { "FS-20A", "FS-20AHS", "FS-20B", "FS-20C", "FS-20CHS", "FS-20T", "FS-20NA", "FS-20E", "FQ-20A", "FS-20EX", "E/F-20G" };
        internal static bool Enabled(ushort mask, string key)
        {
            for (int i = 0; i < Keys.Length; i++)
                if (key == Keys[i]) return (mask & (1 << i)) != 0;
            return true; // Other aircraft and native null validation are untouched.
        }
        internal static bool Selectable(ushort mask, string key, bool owned) => owned || Enabled(mask, key);
    }
}
