using System;
using System.Collections.Generic;
using NuclearOption.PhysicalHUD;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using JpT.NuclearOption.Aam98i;
using JpT.NuclearOption.SharedAirframes;
using static JpT.NuclearOption.VortexConventional.Fs20Modules;

namespace JpT.NuclearOption.VortexConventional
{
    public sealed partial class VortexConventionalPlugin
    {
        internal static Fs20Modules Modules { get; private set; }
        private readonly List<Harmony> owners = new List<Harmony>();
        private bool buddyReady, strikeReady, buddyRegistered;
        private Harmony Owner(string name)
        {
            var value = new Harmony(PluginId + "." + name);
            owners.Add(value);
            return value;
        }

        // Only atomic groups roll back. Single hook failures must not undo the
        // catalog, shared stock, or unrelated aircraft. Never call UnpatchAll().
        private bool Atomic(string group, string id, Action<Harmony> install, bool required)
        {
            var owner = Owner(id);
            if (Modules.Run(group, id, () => install(owner), required)) return true;
            Remove(owner);
            owners.Remove(owner);
            return false;
        }

        private void Remove(Harmony owner)
        {
            if (owner == null) return;
            try { owner.UnpatchSelf(); }
            catch (Exception ex) { Logger.LogError("FS-20 cleanup " + owner.Id + ": " + ex); }
        }

        private void StartModules(MethodInfo apply, MethodInfo awake)
        {
            Modules = new Fs20Modules(Logger.LogInfo, Logger.LogWarning, Logger.LogError);
            harmony = new Harmony(PluginId);

            // Register the launch guards first. Even if a later step fails, a
            // session may not start with incomplete authority or validation.
            if (!Modules.Run(Network, "launch guards", () => Fs20Multiplayer.InstallGuards(harmony), true) ||
                !Modules.Run(Policy, "spawn restrictions", () => Fs20VariantAvailability.Install(harmony), true) ||
                !Modules.Run(Catalog, "Blueprinter", () => harmony.Patch(apply, postfix:
                    new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(AfterBlueprinter)) { priority = Priority.Last }), true))
            {
                Modules.Report();
                return;
            }

            Modules.Run(Fs20Modules.Hangar, "base inventory", () => {
                if (awake == null || HangarTypes == null) throw new MissingMemberException("Hangar inventory API");
                harmony.Patch(awake, postfix: new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(AfterHangarAwake)));
            }, true);
            Modules.Run(Fs20Modules.Hangar, "selector", () => Fs20FamilyMenu.Install(Modules));
            Modules.Run(Ai, "deployment list", () => Fs20VariantAvailability.InstallAi(harmony), true);
            if (Modules.Run(Stock, "shared inventory", () => SharedAirframeStock.Enable(Logger), true))
                Modules.Run(Fs20Modules.Hangar, "inventory labels", () => SharedAirframeStock.EnableBadges(Modules));
            Modules.Run(Legacy, "fairing", () => harmony.Patch(
                AccessTools.Method(typeof(AccessTools), nameof(AccessTools.TypeByName), new[]{typeof(string)}),
                prefix: new HarmonyMethod(typeof(Fs20IdentityMigration), nameof(Fs20IdentityMigration.ResolveFairing))));
            Modules.Run(Network, "admission and replication", () => Fs20SinglePlayer.Install(Owner("session"), Logger), true);

            // A missing weapon validator must never authorize arbitrary stores.
            // Only install the dependent equipment if the common route is live.
            bool mounts = Modules.Run(Stores, "SpawnMount", () => StoreInterop.Prepare(Modules), true);
            if (mounts)
            {
                Modules.Run(Stores, "legacy racks", Fs20LegacyRack.Spawn.BindPositional, true);
                buddyReady = Atomic(Buddy, "refuel", h => global::Vortex.Buddy.BuddyPlugin.Install(h, Config), true);
                if (!buddyReady) StoreInterop.Buddy = null;
                Modules.Run(Strike, "strike controllers", () => strikeReady = Fs20EPlugin.Install(Owner("strike"), Modules), true);
                if (strikeReady)
                {
                    ef20gHooks = Owner("escortpod");
                    if (!Modules.Run(Ew, "escort equipment", () => Fs20EEscort.EscortPodPlugin.Install(ef20gHooks, Logger), true))
                    {
                        StoreInterop.ClearEscort();
                        Remove(ef20gHooks);
                        owners.Remove(ef20gHooks);
                        ef20gHooks = null;
                    }
                }
                Modules.Run(Stores, "quad rails", () => Fs20QuadRack.Install(Owner("quad"), Logger, transform), true);
            }
            else Modules.Block(Fs20VariantPolicy.Keys);

            Modules.Run(Controls, "fuel", () => harmony.Patch(AccessTools.Method(typeof(Turbojet), "UseFuel",
                new[] {typeof(float)}), prefix: new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(ScaleEngineFuel))), true);
            if (!Modules.Run(Crew, "WSO", () => global::Vortex.StrikeCrew.Fs20Multicrew.Install(this, Config, Logger), true))
                Modules.Run(Crew, "map cleanup", StoreInterop.ReleaseMap);
            Modules.Run(Stores, "CinderSpear", () => cinderSpear = new CinderSpear(Owner("cinder"), Logger, transform), true);
            fqControlsReady = Atomic(Drone, "drone", Fq20FlightControl.Install, true);
            if (!Modules.Run(Controls, "CHS geometry", Fs20CHSGeometry.PrepareGeometry, true)) Modules.Block("JP_FS20_CHS");

            bool Hooks(string group, bool required, params Type[] patches)
            {
                bool ready = true;
                foreach (var patch in patches)
                    ready &= Modules.Run(group, patch.DeclaringType.Name + "." + patch.Name, () => harmony.PatchAll(patch), required);
                return ready;
            }

            if (!Hooks(Controls, true, typeof(Fs20FlightController.FlightSample), typeof(Fs20FlightController.PrepareEnvelope),
                typeof(Fs20FlightController.ContinuousPitchDerivative), typeof(Fs20FlightController.ElevonJob)))
                Modules.Block(Fs20VariantPolicy.Keys);
            if (!Hooks(Controls, true, typeof(Fs20CHSStabilator.Job))) Modules.Block("JP_FS20_CHS");
            Hooks(Visual, false, typeof(Fs20SlatHinge.AnimatePatch));

            Hooks(Night, true, typeof(Fs20NADAS.ThermalGate), typeof(Fs20NADAS.Confirmed),
                typeof(Fs20NARecon.OpticalGate), typeof(Fs20NARecon.SingleSearch), typeof(Fs20NARecon.ConfirmedContact),
                typeof(Fs20NARecon.EmitterContact), typeof(Fs20NASignature.PassiveStart), typeof(Fs20NASignature.NoStartupPulse),
                typeof(Fs20NAThermalSource.ThermalOutput), typeof(Fs20NAYawController.FilterYaw));
            Hooks(Night, false, typeof(Fs20NASignature.FormationLightDefaults), typeof(Fs20NAEotsView.StabilizedNativeFeed));
            Modules.Run(Night, "formation lights", () => Fs20NASignature.BindFormationCompatibility(harmony));

            Hooks(Stores, false, typeof(Fs20ExtraWingStations.DisplayOrder), typeof(Fs20ExtraWingStations.SelectorOptions),
                typeof(Fs20ExtraWingStations.WingtipChoices), typeof(Fs20ExtraWingStations.WingtipMenu),
                typeof(Fs20ExtraWingStations.WingtipSetValue), typeof(Fs20WingtipAlignment.Attach),
                typeof(Fs20BayLoadout.Menu), typeof(Fs20BayLoadout.Options), typeof(Fs20BayLoadout.Selection));
            if (!Hooks(Stores, true, typeof(Fs20ExtraWingStations.Spawn), typeof(Fs20ExtraWingStations.WingtipValidation),
                typeof(Fs20ExtraWingStations.Saved), typeof(Fs20BayLoadout.Spawn), typeof(Fs20BayLoadout.Saved)))
                Modules.Block("JP_FS20_A","JP_FS20_AHS","JP_FS20_CTOL","JP_FS20_CHS","JP_FS20_NA");

            Hooks(Ai, true, typeof(Fs20AiGuidance.GunPoint), typeof(Fs20AiGuidance.ExGunRelease),
                typeof(Fs20AiGuidance.AttitudeOutput), typeof(Fs20TakeoffPlanner.NativePreflight));
            if (!Hooks(Vtol, true, typeof(Fs20TDamageProxy.FragmentScope), typeof(Fs20TDamageProxy.ShockScope),
                typeof(Fs20TPartPhysics.CreateBody), typeof(Fs20TPartPhysics.CreateJoints), typeof(Fs20TPartPhysics.SimpleBody),
                typeof(Fs20TPartPhysics.ComplexBody), typeof(Fs20TPartPhysics.PayloadMass), typeof(Fs20TPartPhysics.PointVelocity),
                typeof(Fs20TPartPhysics.ApplyMoment), typeof(Fs20HookFairing.BayInterlock), typeof(Fs20HookFairing.DepartureInterlock),
                typeof(Fs20HookFairing.ScheduledInterlock), typeof(Fs20HookFairing.ArrestingOverload)))
                Modules.Block("JP_FS20_T");
            Hooks(Vtol, false, typeof(Fs20TFlightDiagnostics.BaselineInputs));
            Hooks(Hud, false, typeof(PhysicalVtolApps), typeof(CanvasVtolApps), typeof(PhysicalVtolGaugeBinding),
                typeof(VtolGaugeBinding), typeof(Fs20StoresMfd.Initialize), typeof(Fs20StoresMfd.NativeUpdate));
            Hooks(Visual, false, typeof(Fs20NANightPaint.PartLivery), typeof(Fs20NANightPaint.NativePaint),
                typeof(Fs20ExteriorPaint.LiveryChanged), typeof(Fs20TDeltaPaint.LiveryChanged), typeof(Fs20PreparedLiveries.Lifetime),
                typeof(Fs20ExteriorPaint.PartLiveryChanged));
            Atomic(Visual, "vapor", h => {
                h.PatchAll(typeof(Fs20VaporDriver.ReadLoads));
                h.PatchAll(typeof(Fs20VaporDriver.Update));
                h.PatchAll(typeof(Fs20VaporDriver.Activate));
            }, false);
            // The last required step runs after chainloader Awake, before a session can start.
            if (!Modules.Run(Ai, "schedule guidance", () => InstallGuidance(), true)) Modules.Finish();
            else Modules.Report();
        }
    }
}
