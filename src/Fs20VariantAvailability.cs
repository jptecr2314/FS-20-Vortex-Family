using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;

namespace JpT.NuclearOption.VortexConventional
{
    internal static class Fs20VariantAvailability
    {
        private static ConfigEntry<bool>[] entries;
        private static Action changed;
        private static ushort localMask = Fs20VariantPolicy.All;
        internal static ushort LocalMask => localMask;
        internal static ushort EffectiveMask => Fs20Multiplayer.VariantMask;
        private static bool Safe(AircraftDefinition d) => d == null || VortexConventionalPlugin.Modules?.Usable(d.jsonKey) != false;
        internal static bool Enabled(AircraftDefinition definition) => Safe(definition) && AnBay.Available(definition) && Fs20VariantPolicy.Enabled(EffectiveMask, definition == null ? null : definition.jsonKey);
        internal static bool Selectable(AircraftDefinition definition, Player player) => Enabled(definition) || (Safe(definition) && AnBay.Available(definition) && Owns(player, definition));
        private static bool Owns(Player player, AircraftDefinition definition) => player != null && definition != null && player.OwnsAirframe(definition, true);

        internal static void Configure(ConfigFile config, Action refresh)
        {
            Shutdown();changed=refresh;entries=new ConfigEntry<bool>[Fs20VariantPolicy.Keys.Length];
            const string description = "Allow this variant in the family selector, new purchases/reservations and automatic AI deployment. Existing owned/in-flight and mission-placed aircraft are preserved. In multiplayer the host's choices apply to everyone; changes take effect in the next session. Client preferences are saved for their own offline/host sessions. Requires BepInEx Configuration Manager for the F1 menu.";
            for (int i=0;i<entries.Length;i++)
            {
                entries[i]=config.Bind("Variants",Fs20VariantPolicy.Labels[i],true,description);
                entries[i].SettingChanged+=OnChanged;
            }
            ReadMask();
        }
        private static void ReadMask()
        {
            ushort mask=0;for(int i=0;i<entries.Length;i++)if(entries[i].Value)mask|=(ushort)(1<<i);
            localMask=mask;
        }
        private static void OnChanged(object sender, EventArgs args) { ReadMask();changed?.Invoke(); }
        internal static void Shutdown()
        {
            if(entries!=null)foreach(var entry in entries)if(entry!=null)entry.SettingChanged-=OnChanged;
            entries=null;changed=null;localMask=Fs20VariantPolicy.All;
        }
        internal static void Install(Harmony harmony)
        {
            foreach(var patch in new[]{typeof(Purchase),typeof(Reserve),typeof(Afford),typeof(SpawnAllowed),typeof(TrySpawn)})harmony.PatchAll(patch);
        }

        internal static void InstallAi(Harmony harmony) => harmony.PatchAll(typeof(AIChoices));

        // Restrict new acquisition on the authoritative native command, before
        // any allocation/supply/owned-cell mutation. Selling/recovery stay native.
        [HarmonyPatch(typeof(Player),"UserCode_CmdPurchaseAirframe_787674834")]
        private static class Purchase { [HarmonyPriority(Priority.First)] private static bool Prefix(AircraftDefinition __0) => Enabled(__0); }
        [HarmonyPatch(typeof(FactionHQ),"RequestReservedAirframe")]
        private static class Reserve { private static bool Prefix(AircraftDefinition __1) => Enabled(__1); }
        [HarmonyPatch(typeof(Player),"CanAffordAirframe")]
        private static class Afford { private static void Postfix(AircraftDefinition __0,ref bool __result) { __result &= Enabled(__0); } }
        [HarmonyPatch(typeof(Spawner),"AllowedToSpawn")]
        private static class SpawnAllowed
        {
            private static bool Prefix(AircraftDefinition __1,Player __3,ref bool __result)
            { if(Selectable(__1,__3))return true;__result=false;return false; }
        }
        [HarmonyPatch]
        private static class TrySpawn
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Airbase),"TrySpawnAircraft");
                yield return AccessTools.Method(typeof(Hangar),"TrySpawnAircraft");
            }
            private static bool Prefix(Player __0,AircraftDefinition __1,ref Airbase.TrySpawnResult __result)
            { if(Selectable(__1,__0))return true;__result=default(Airbase.TrySpawnResult);return false; }
        }
        internal static List<AircraftDefinition> ForAI(List<AircraftDefinition> choices) => choices==null ? null : choices.Where(Enabled).ToList();
        [HarmonyPatch(typeof(FactionHQ),"DeployAIAircraft")]
        private static class AIChoices
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = instructions.ToList();
                var field = AccessTools.Field(typeof(Encyclopedia), "aircraft");
                var reads = code.FindAll(i => i.opcode == OpCodes.Ldfld && Equals(i.operand, field));
                if (reads.Count != 1)
                {
                    // No partial rewrite and no exception during another mod's rebuild.
                    // The authoritative purchase, reservation and spawn checks stay active.
                    VortexConventionalPlugin.Modules?.Fail(Fs20Modules.Ai, "deployment filter",
                        new InvalidOperationException("Expected one aircraft list, found " + reads.Count), true);
                    return code;
                }
                code.Insert(code.IndexOf(reads[0]) + 1, new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(Fs20VariantAvailability), nameof(ForAI))));
                return code;
            }
        }
    }
}
