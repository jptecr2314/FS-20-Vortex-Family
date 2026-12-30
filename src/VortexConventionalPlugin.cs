using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using JpT.NuclearOption.Aam98i;
using JpT.NuclearOption.SharedAirframes;
using Mirage;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace JpT.NuclearOption.VortexConventional
{
    [BepInPlugin(PluginId, "FS-20 Vortex Family", ReleaseVersion)]
    [BepInDependency("com.nikkorap.blueprinter", "2.2.0")]
    [BepInDependency("com.nikkorap.spiny.loadoutpresets", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.offiry.qol", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class VortexConventionalPlugin : BaseUnityPlugin
    {
        private const string PluginId = Fs20IdentityMigration.Id;
        internal const string ReleaseVersion = "0.8.2.9";
        private const string StockKey = "SmallFighter1";
        private const string VariantKey = "JP_FS20_CTOL";
        private const int PrefabHash = 0x6A20C701;
        private const string Label = "FS-20C Vortex";
        // Budget removed hardware separately from retained structures.
        private const float LiftFanHardwareMass = 300f;
        private const float RollPostHardwareMass = 25f;
        private const float RemovedVtolMass = LiftFanHardwareMass + 2f * RollPostHardwareMass;
        private static readonly FieldInfo HangarTypes = AccessTools.Field(typeof(Hangar), "availableAircraft");
        private static VortexConventionalPlugin instance;
        private AircraftDefinition original;
        private AircraftDefinition variant;
        private AircraftDefinition variantA;
        private AircraftDefinition variantT;
        private AircraftDefinition variantNA;
        private AircraftDefinition variantCHS;
        private AircraftDefinition variantAHS;
        private AircraftDefinition variantE;
        private AircraftDefinition variantEx;
        private AircraftDefinition variantG;
        private AircraftDefinition variantFq, variantAn;
        private bool fqControlsReady;
        private Harmony harmony;
        private Harmony ef20gHooks;
        private CinderSpear cinderSpear;
        private ConfigEntry<Fs20FlapMode> flapMode;
        private ConfigEntry<bool> sharedStock;
        private ConfigEntry<bool> tDiagnostics;
        private ConfigEntry<bool> bDiagnostics;
        private ConfigEntry<float> vaporHumidity;
        private ConfigEntry<int> fuelEfficiency;
        private readonly System.Collections.Generic.Dictionary<string, ConfigEntry<int>> variantEfficiency =
            new System.Collections.Generic.Dictionary<string, ConfigEntry<int>>();
        private static void ScaleEngineFuel(Aircraft ___aircraft, ref float __0)
        {
            if (!___aircraft || !___aircraft.definition ||
                !instance.variantEfficiency.TryGetValue(___aircraft.definition.jsonKey, out var variant)) return;
            __0 *= 10000f / (instance.fuelEfficiency.Value * variant.Value);
        }
        // Read-only counterpart of the existing fuel prefix, for live instruments.
        // Does not change the simulation or the configuration values.
        internal static float EngineFuelScale(Aircraft craft)
        {
            if (!craft || !craft.definition || instance == null || instance.fuelEfficiency == null ||
                !instance.variantEfficiency.TryGetValue(craft.definition.jsonKey, out var setting)) return 1f;
            return 10000f / (instance.fuelEfficiency.Value * setting.Value);
        }
        private bool refreshInventory;
        internal static float VaporHumidity => instance==null || instance.vaporHumidity==null ? .85f : instance.vaporHumidity.Value/100f;
        internal static Fs20FlapMode FlapMode => instance == null ? Fs20FlapMode.Auto : instance.flapMode.Value;
        internal static void ReportAssetState(string message) => instance?.Logger.LogInfo(message);
        internal static bool RecordTDiagnostics => instance != null && instance.tDiagnostics != null && instance.tDiagnostics.Value;
        internal static bool RecordBDiagnostics => instance != null && instance.bDiagnostics != null && instance.bDiagnostics.Value;

        private void Awake()
        {
            // Avoid installing duplicate stock, aircraft and weapon hooks from standalone builds.
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.Keys.Any(Fs20IdentityMigration.IsStandalone))
            {
                Logger.LogError("FS-20: conflicting legacy standalone plugin detected. Keep only the family build.");
                return;
            }
            Fs20IdentityMigration.Apply(Config, Logger);
            instance = this;
            sharedStock = SharedAirframeStock.Configure(Config);
            sharedStock.SettingChanged += OnStockSettingChanged;
            Fs20VariantAvailability.Configure(Config, () => refreshInventory = true);
            tDiagnostics = Config.Bind("FS-20T", "Record flight diagnostics", false, "Opt-in debugging: record the local FS-20T forces, moments and controls to BepInEx/FS20T-flight at 10 Hz for up to 120 seconds per aircraft. Disk recording adds overhead; leave disabled for normal play.");
            bDiagnostics = Config.Bind("FS-20T", "Record baseline B diagnostics", false, "Also record the local stock FS-20B for comparison, without changing its physics or controls.");
            var naPaint=Config.Bind("FS-20NA", "Night livery", Fs20NANightScheme.NightGraphite, "Legacy fallback night scheme. Select Night Graphite, Midnight Blue or Low Contrast Charcoal in the game's Livery menu; each NA keeps its selected paint.");
            Fs20NANightPaint.Scheme=naPaint.Value;
            naPaint.SettingChanged+=(sender,args)=>{Fs20NANightPaint.Scheme=naPaint.Value;foreach(var paint in Resources.FindObjectsOfTypeAll<Fs20NANightPaint>())paint.Queue();};
            flapMode = Config.Bind("FS-20C", "Flap mode", Fs20FlapMode.Auto, "Auto schedules takeoff, approach and combat flaps. Other modes override the schedule; high-speed retraction stays active.");
            vaporHumidity=Config.Bind("Vapor", "Assumed relative humidity percent",85f,
                new ConfigDescription("Assumed relative humidity for condensation on the ten mod variants. Lower values produce less mist. Local humidity is unavailable in game. The stock FS-20B and flight physics are unchanged.",new AcceptableValueRange<float>(0f,100f)));
            fuelEfficiency = Config.Bind("Fuel", "Engine efficiency percent", 100,
                new ConfigDescription("Applies to all mod variants. 100% uses native variant rates, 50% doubles fuel burn, 200% halves it. Includes afterburner. Use the same setting in multiplayer.", new AcceptableValueRange<int>(25, 200)));
            for (int i = 0; i < Fs20VariantPolicy.Keys.Length; i++)
            {
                string key = Fs20VariantPolicy.Keys[i];
                if (key == StockKey) continue;
                variantEfficiency[key] = Config.Bind("Fuel", Fs20VariantPolicy.Labels[i] + " efficiency percent", 100,
                    new ConfigDescription("Scales this variant's efficiency relative to the general setting. 100% keeps the general setting; 50% doubles this variant's burn.", new AcceptableValueRange<int>(25, 200)));
            }
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            var hangarAwake = AccessTools.Method(typeof(Hangar), "Awake");
            if (apply == null || hangarAwake == null || HangarTypes == null)
            {
                Logger.LogError("Vortex CTOL: required game or Blueprinter API missing.");
                return;
            }

            harmony = new Harmony(PluginId);
            // Private hook controllers may still look up the fairing by its old qualified name.
            try
            {
                harmony.Patch(AccessTools.Method(typeof(AccessTools), nameof(AccessTools.TypeByName), new[]{typeof(string)}),
                    prefix: new HarmonyMethod(typeof(Fs20IdentityMigration), nameof(Fs20IdentityMigration.ResolveFairing)));
            }
            catch (Exception ex) { Logger.LogWarning("Optional FS-20 fairing lookup unavailable: " + ex.Message); }
            global::Vortex.Buddy.BuddyPlugin.Install(harmony, Config);
            try
            {
                Fs20SinglePlayer.Install(harmony, Logger);
                Fs20EPlugin.Install(harmony);
                harmony.Patch(AccessTools.Method(typeof(Turbojet), "UseFuel", new[] { typeof(float) }), prefix: new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(ScaleEngineFuel)));
            }
            catch (Exception error)
            {
                harmony.UnpatchSelf();
                Logger.LogError("FS-20 runtime hooks could not be installed: " + error);
                return;
            }

            try
            {
                ef20gHooks = new Harmony("fs20vortexfamily.escortpod");
                Fs20EEscort.EscortPodPlugin.Install(ef20gHooks, Logger);
            }
            catch (Exception error)
            {
                ef20gHooks?.UnpatchSelf();
                ef20gHooks = null;
                Logger.LogError("E/F-20G equipment hooks unavailable: " + error);
            }
            Fs20VariantAvailability.Install(harmony);
            global::Vortex.StrikeCrew.Fs20Multicrew.Install(this, Config, Logger);
            try { cinderSpear = new CinderSpear(harmony, Logger, transform); }
            catch (Exception error) { Logger.LogError("Integrated CinderSpear hooks unavailable: " + error); }
            try { Fs20QuadRack.Install(harmony, Logger, transform); }
            catch (Exception error) { Logger.LogError("FS-20 quad rack hooks unavailable: " + error); }
            try
            {
                Fq20FlightControl.Install(harmony);
                fqControlsReady = true;
            }
            catch (Exception error) { Logger.LogError("FQ-20A flight control unavailable: " + error); }
            Fs20CHSGeometry.PrepareGeometry();
            harmony.Patch(apply, postfix: new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(AfterBlueprinter)) { priority = Priority.Last });
            harmony.Patch(hangarAwake, postfix: new HarmonyMethod(typeof(VortexConventionalPlugin), nameof(AfterHangarAwake)));
            harmony.PatchAll(typeof(Fs20FlightController.FlightSample));
            harmony.PatchAll(typeof(Fs20NADAS.ThermalGate));
            harmony.PatchAll(typeof(Fs20NADAS.Confirmed));
            harmony.PatchAll(typeof(Fs20NARecon.OpticalGate));
            harmony.PatchAll(typeof(Fs20NARecon.SingleSearch));
            harmony.PatchAll(typeof(Fs20NARecon.ConfirmedContact));
            harmony.PatchAll(typeof(Fs20NARecon.EmitterContact));
            harmony.PatchAll(typeof(Fs20NASignature.PassiveStart));
            harmony.PatchAll(typeof(Fs20NASignature.NoStartupPulse));
            harmony.PatchAll(typeof(Fs20NASignature.FormationLightDefaults));
            Fs20NASignature.BindFormationCompatibility(harmony);
            harmony.PatchAll(typeof(Fs20NAThermalSource.ThermalOutput));
            harmony.PatchAll(typeof(Fs20NAEotsView.StabilizedNativeFeed));
            harmony.PatchAll(typeof(Fs20NAYawController.FilterYaw));
            harmony.PatchAll(typeof(Fs20NANightPaint.PartLivery));
            harmony.PatchAll(typeof(Fs20NANightPaint.NativePaint));
            harmony.PatchAll(typeof(Fs20FlightController.PrepareEnvelope));
            harmony.PatchAll(typeof(Fs20ExtraWingStations.Spawn));
            // Optional station UI hooks must not prevent the family menu from loading.
            try { harmony.PatchAll(typeof(Fs20ExtraWingStations.DisplayOrder)); }
            catch (Exception error) { Logger.LogError("FS-20 loadout column ordering unavailable; continuing family initialization: " + error); }
            // Optional station UI hooks must not prevent the family menu from loading.
            try { harmony.PatchAll(typeof(Fs20ExtraWingStations.SelectorOptions)); }
            catch (Exception error) { Logger.LogError("FS-20 inner/central option synchronization unavailable; continuing family initialization: " + error); }
            try { harmony.PatchAll(typeof(Fs20StoresMfd.Initialize)); harmony.PatchAll(typeof(Fs20StoresMfd.NativeUpdate)); }
            catch (Exception error) { Logger.LogError("FS-20 stores MFD hooks unavailable; continuing family initialization: " + error); }
            try { harmony.PatchAll(typeof(Fs20ExtraWingStations.WingtipChoices)); harmony.PatchAll(typeof(Fs20ExtraWingStations.WingtipValidation)); }
            catch (Exception error) { Logger.LogError("FS-20 mod wingtip menu synchronization unavailable; continuing family initialization: " + error); }
            try { harmony.PatchAll(typeof(Fs20ExtraWingStations.WingtipMenu)); harmony.PatchAll(typeof(Fs20ExtraWingStations.WingtipSetValue)); }
            catch (Exception error) { Logger.LogError("FS-20 wingtip option display compatibility unavailable; continuing family initialization: " + error); }
            try { harmony.PatchAll(typeof(Fs20WingtipAlignment.Attach)); }
            catch (Exception error) { Logger.LogError("FS-20 wingtip alignment unavailable; continuing family initialization: " + error); }
            harmony.PatchAll(typeof(Fs20ExtraWingStations.Saved));
            harmony.PatchAll(typeof(Fs20FlightController.ContinuousPitchDerivative));
            harmony.PatchAll(typeof(Fs20AiGuidance.GuidanceScope));
            harmony.PatchAll(typeof(Fs20AiGuidance.GunPoint));
            harmony.PatchAll(typeof(Fs20AiGuidance.ExGunRelease));
            harmony.PatchAll(typeof(Fs20AiGuidance.AttitudeOutput));
            harmony.PatchAll(typeof(Fs20TakeoffPlanner.NativePreflight));
            harmony.PatchAll(typeof(Fs20FlightController.ElevonJob));
            harmony.PatchAll(typeof(Fs20CHSStabilator.Job));
            harmony.PatchAll(typeof(Fs20SlatHinge.AnimatePatch));
            harmony.PatchAll(typeof(Fs20TDamageProxy.FragmentScope));
            harmony.PatchAll(typeof(Fs20TDamageProxy.ShockScope));
            harmony.PatchAll(typeof(Fs20TPartPhysics.CreateBody));
            harmony.PatchAll(typeof(Fs20TPartPhysics.CreateJoints));
            harmony.PatchAll(typeof(Fs20TPartPhysics.SimpleBody));
            harmony.PatchAll(typeof(Fs20TPartPhysics.ComplexBody));
            harmony.PatchAll(typeof(Fs20TPartPhysics.PayloadMass));
            harmony.PatchAll(typeof(Fs20TPartPhysics.PointVelocity));
            harmony.PatchAll(typeof(Fs20TPartPhysics.ApplyMoment));
            harmony.PatchAll(typeof(Fs20TFlightDiagnostics.BaselineInputs));
            harmony.PatchAll(typeof(PhysicalVtolApps));
            harmony.PatchAll(typeof(CanvasVtolApps));
            harmony.PatchAll(typeof(PhysicalVtolGaugeBinding));
            harmony.PatchAll(typeof(VtolGaugeBinding));
            harmony.PatchAll(typeof(Fs20FamilyMenu.InitializePatch));
            harmony.PatchAll(typeof(Fs20FamilyMenu.RefreshPatch));
            harmony.PatchAll(typeof(Fs20HookFairing.BayInterlock));
            harmony.PatchAll(typeof(Fs20HookFairing.DepartureInterlock));
            harmony.PatchAll(typeof(Fs20HookFairing.ScheduledInterlock));
            harmony.PatchAll(typeof(Fs20HookFairing.ArrestingOverload));
            harmony.PatchAll(typeof(Fs20LegacyRack.Spawn));
            harmony.PatchAll(typeof(Fs20BayLoadout.Menu));
            harmony.PatchAll(typeof(Fs20BayLoadout.Options));
            harmony.PatchAll(typeof(Fs20BayLoadout.Selection));
            harmony.PatchAll(typeof(Fs20BayLoadout.Spawn));
            harmony.PatchAll(typeof(Fs20BayLoadout.Saved));
            harmony.PatchAll(typeof(Fs20ExteriorPaint.LiveryChanged));
            harmony.PatchAll(typeof(Fs20TDeltaPaint.LiveryChanged));
            harmony.PatchAll(typeof(Fs20PreparedLiveries.Lifetime));
            harmony.PatchAll(typeof(Fs20VaporDriver.Activate));
            harmony.PatchAll(typeof(Fs20VaporDriver.Update));
            harmony.PatchAll(typeof(Fs20VaporDriver.ReadLoads));
            harmony.PatchAll(typeof(Fs20ExteriorPaint.PartLiveryChanged));
            SharedAirframeStock.Enable(Logger);
        }

        private void OnStockSettingChanged(object sender, EventArgs args)
        {
            refreshInventory = true;
        }

        private void OnGUI() => Fs20SinglePlayer.DrawNotice();
        private void Update()
        {
            global::Vortex.Buddy.BuddyOps.Update();
            if (!refreshInventory)
                return;
            refreshInventory = false;
            foreach (var menu in Resources.FindObjectsOfTypeAll<AircraftInventoryMenu>())
                if (menu.isActiveAndEnabled)
                    menu.Refresh();
        }

        private void OnDestroy()
        {
            if (sharedStock != null)
                sharedStock.SettingChanged -= OnStockSettingChanged;
            Fs20VariantAvailability.Shutdown();
            SharedAirframeStock.Disable();
            ef20gHooks?.UnpatchSelf();
            harmony?.UnpatchSelf();
        }

        private static void AfterBlueprinter(Encyclopedia __0)
        {
            try
            {
                instance.Register(__0);
                if (instance.variantCHS == null) instance.variantCHS = Fs20CHSAirframe.Register(__0, instance.variant);
            }
            catch (Exception error)
            {
                instance.Logger.LogError("Vortex CTOL registration failed: " + error);
            }

            try
            {
                instance.RegisterA(__0);
                if (instance.variantAHS == null) instance.variantAHS = Fs20AHSAirframe.Register(__0, instance.variantA);
            }
            catch (Exception error)
            {
                instance.Logger.LogError("FS-20A registration failed: " + error);
            }
            try
            {
                instance.RegisterT(__0);
            }
            catch (Exception error)
            {
                instance.Logger.LogError("FS-20T registration failed; A/B/C remain available: " + error);
            }
            try { instance.RegisterNA(__0); }
            catch (Exception error) { instance.Logger.LogError("FS-20NA registration failed; existing family preserved: " + error); }
            try
            {
                instance.variantE = Fs20EPlugin.Register(__0);
                foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) instance.AddToHangar(hangar);
            }
            catch (Exception error) { instance.Logger.LogError("FS-20E registration failed: " + error); }
            try
            {
                if (instance.fqControlsReady && instance.variantFq == null && instance.variantA)
                {
                    instance.variantFq = Fq20Airframe.Register(__0, instance.variantA);
                    foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) instance.AddToHangar(hangar);
                    instance.Logger.LogInfo("Registered FQ-20A from the current FS-20A, with a compact cockpit camera and rate-command FBW.");
                }
            }
            catch (Exception error) { instance.Logger.LogError("FQ-20A registration failed: " + error); }
            try
            {
                if(instance.fqControlsReady && instance.variantFq && !instance.variantAn)
                {
                    instance.variantAn=Fq20Airframe.Register(__0, instance.variantA, true);
                    foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) instance.AddToHangar(hangar);
                }
            }
            catch(Exception error){instance.Logger.LogError("FQ-20AN registration failed: "+error);}
            try
            {
                if (instance.variantE && !instance.variantEx)
                {
                    instance.variantEx = Fs20EPlugin.RegisterEx(__0);
                    foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) instance.AddToHangar(hangar);
                }
            }
            catch (Exception error) { instance.Logger.LogError("FS-20EX registration failed: " + error); }
            try
            {
                if (instance.ef20gHooks != null && instance.variantE && !instance.variantG)
                {
                    instance.variantG = Fs20EEscort.EscortPodPlugin.RegisterFamily(__0, instance.variantE);
                    foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) instance.AddToHangar(hangar);
                    instance.Logger.LogInfo("Registered E/F-20G from the FS-20E with its original EW equipment and fuel options.");
                }
            }
            catch (Exception error) { instance.Logger.LogError("E/F-20G registration failed: " + error); }
            try { instance.cinderSpear?.Register(__0); }
            catch (Exception error) { instance.Logger.LogError("Integrated CinderSpear registration failed: " + error); }
            try { global::Vortex.Buddy.BuddyPlugin.Register(__0); }
            catch (Exception error) { instance.Logger.LogError("Buddy setup failed: " + error); }
            try { Fs20QuadRack.RegisterFamily(__0); }
            catch (Exception error) { instance.Logger.LogError("FS-20 quad rack registration failed: " + error); }
            var missing = Fs20VariantPolicy.Keys.Where(key => !__0.aircraft.Any(d => d && d.jsonKey == key && d.unitPrefab)).ToArray();
            if (missing.Length != 0)
                instance.Logger.LogError("FS-20 catalog incomplete. Missing " + string.Join(", ", missing) + ". Check registration errors above.");
            else
                instance.Logger.LogInfo("FS-20 catalog ready (10 variants + B). Select the FS-20 tile to open the variant menu. Hangar, mission and host restrictions apply.");
        }

        private void RegisterNA(Encyclopedia encyclopedia)
        {
            if (variantNA != null || original == null) return;
            variantNA = Fs20NAAirframe.Register(encyclopedia, original);
            try { Fs20TVapor.Install(variantNA.unitPrefab.transform); }
            catch (Exception error) { Logger.LogError("FS-20NA vapor setup failed: " + error); }
            foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) AddToHangar(hangar);
        }

        private void RegisterT(Encyclopedia encyclopedia)
        {
            if (variantT != null || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
            if (original == null) original = encyclopedia.aircraft.FirstOrDefault(d => d != null && d.jsonKey == StockKey);
            if (original == null) throw new InvalidOperationException("FS-20T donor unavailable.");
            variantT = Fs20TAirframe.Register(encyclopedia, original);
            try { Fs20TVapor.Install(variantT.unitPrefab.transform); }
            catch (Exception error) { Logger.LogError("FS-20T vapor setup failed: " + error); }
            foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>()) AddToHangar(hangar);
        }

        private void RegisterA(Encyclopedia encyclopedia)
        {
            if (variantA != null || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null)
                return;
            if (original == null)
                original = encyclopedia.aircraft.FirstOrDefault(d => d != null && d.jsonKey == StockKey);
            if (original == null)
                throw new InvalidOperationException("FS-20A donor unavailable.");
            variantA = Fs20AirframeA.Register(encyclopedia, original);
            TryInstallVapor(variantA, false);
            foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>())
                AddToHangar(hangar);
            Logger.LogInfo($"Registered FS-20A Vortex ({Fs20AirframeA.Key}), original wings, native thrust, extra internal fuel and A-specific 11 G FBW, " + $"nominal empty {variantA.aircraftInfo.emptyWeight:F0} kg, prefab part mass {variantA.mass:F0} kg, " + $"internal fuel {variantA.unitPrefab.GetComponentsInChildren<FuelTank>(true).Sum(t => t.GetCapacity()):F0} kg; runway configuration awaits flight testing.");
        }

        private void Register(Encyclopedia encyclopedia)
        {
            if (variant != null || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup.ContainsKey(VariantKey))
                return;
            original = encyclopedia.aircraft.FirstOrDefault(definition => definition != null && definition.jsonKey == StockKey);
            if (original == null || original.unitPrefab == null || original.aircraftParameters == null)
                throw new InvalidOperationException("Native FS-20 definition is unavailable.");
            Fs20VariantPricing.Apply(original);
            if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(definition => definition != null && definition.unitPrefab != null && definition.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == PrefabHash))
                throw new InvalidOperationException("Vortex CTOL prefab hash is already in use.");
            GameObject holder = null;
            AircraftDefinition definitionCopy = null;
            AircraftParameters parameters = null;
            try
            {
                holder = new GameObject(VariantKey + " templates");
                holder.SetActive(false);
                DontDestroyOnLoad(holder);
                var prefab = Instantiate(original.unitPrefab, holder.transform, false);
                prefab.name = VariantKey;
                var aircraft = prefab.GetComponent<Aircraft>();
                var network = prefab.GetComponent<NetworkIdentity>();
                var swivel = prefab.GetComponent<SwivelDuctSystem>();
                if (aircraft == null || network == null || swivel == null)
                    throw new InvalidOperationException("Native FS-20 prefab layout changed.");
                RemoveVtolHardware(prefab.transform, swivel);
                Fs20Geometry.Apply(prefab.transform);
                Fs20WingOutletCleanup.Apply(prefab.transform, true);
                ConfigureMassAndStructure(prefab.transform);
                Fs20ExpandedBays.Install(encyclopedia, prefab.transform, true);
                Fs20Tuning.Configure(prefab.transform);
                prefab.AddComponent<Fs20FlightController>();
                prefab.AddComponent<Fs20TakeoffPlanner>().Variant="C";
                parameters = Instantiate(original.aircraftParameters);
                parameters.aircraftName = Label;
                parameters.verticalLanding = false;
                // Retain the C's pre-calibration metadata. This is not proof of a
                // 50 m physical ground roll or permission to recover on the Cursor.
                parameters.takeoffDistance = 50f;
                parameters.DefaultFuelLevel = 0.35f;
                Fs20AiCalibration.Apply("C", parameters);
                definitionCopy = Instantiate(original);
                definitionCopy.name = definitionCopy.jsonKey = VariantKey;
                definitionCopy.unitName = Label;
                definitionCopy.code = "FS-20C";
                Fs20VariantPricing.Apply(definitionCopy);
                definitionCopy.description = "Composite-wing Vortex with a lighter fixed engine installation, 110/165 kN thrust, " + "integrated flaperons, adaptive 11 G flight assist and maneuvering thrust vectoring. Conventional landing; experimental short-deck takeoff configuration.";
                definitionCopy.width = Fs20Geometry.Span;
                definitionCopy.aircraftParameters = parameters;
                var stockInfo = original.aircraftInfo;
                definitionCopy.aircraftInfo = new AircraftInfo
                {
                    emptyWeight = Fs20Tuning.EmptyMass + Fs20BaySpec.AirframeMassIncrease + Fs20BaySpec.HookWellMass,
                    maxSpeed = stockInfo.maxSpeed,
                    stallSpeed = stockInfo.stallSpeed,
                    maneuverability = Fs20FlightEnvelope.MaximumG,
                    maxWeight = stockInfo.maxWeight
                };
                definitionCopy.unitPrefab = prefab;
                ((Unit)aircraft).definition = definitionCopy;
                network.PrefabHash = PrefabHash;
                // Complete optional equipment while the template is inactive;
                // never expose a selectable C with a half-built hook assembly.
                Fs20TailHook.Add(encyclopedia, definitionCopy);
                Fs20ExpandedBays.AddCarrierWeapons(encyclopedia, prefab.transform);
                Fs20ExtraWingStations.Install(encyclopedia, prefab.transform, "C");
                Fs20ExteriorPaint.Install(prefab.transform);
                prefab.SetActive(true);
                definitionCopy.mass = prefab.GetComponentsInChildren<UnitPart>(true).Sum(part => part.GetMass());
                encyclopedia.aircraft.Add(definitionCopy);
                Encyclopedia.Lookup.Add(VariantKey, definitionCopy);
                ((INetworkDefinition)definitionCopy).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(definitionCopy);
            }
            catch
            {
                if (definitionCopy != null)
                {
                    encyclopedia.aircraft.Remove(definitionCopy);
                    if (Encyclopedia.Lookup.TryGetValue(VariantKey, out var registered) && registered == definitionCopy)
                        Encyclopedia.Lookup.Remove(VariantKey);
                    encyclopedia.IndexLookup.Remove(definitionCopy);
                    Destroy(definitionCopy);
                }

                if (holder != null)
                    Destroy(holder);
                if (parameters != null)
                    Destroy(parameters);
                throw;
            }

            variant = definitionCopy;
            TryInstallVapor(variant, true);
            Logger.LogInfo("FS-20C template complete: hook=" + variant.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Any(s => s.weaponOptions.Any(w => w != null && w.jsonKey == Fs20TailHook.Key)) + ", groups=" + variant.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Length + ", paint=" + (variant.unitPrefab.GetComponent<Fs20ExteriorPaint>() != null) + ".");
            foreach (var hangar in Resources.FindObjectsOfTypeAll<Hangar>())
                AddToHangar(hangar);
            Logger.LogInfo($"Registered {Label} ({VariantKey}), span {variant.width:F2} m, " + $"110/165 kN, nominal empty {variant.aircraftInfo.emptyWeight:F0} kg, " + $"prefab part mass {variant.mass:F0} kg; short-deck performance requires flight validation.");
        }

        private void TryInstallVapor(AircraftDefinition definition, bool extendedWing)
        {
            try
            {
                if(extendedWing)Fs20TVapor.InstallConventional(definition.unitPrefab.transform);
                else Fs20ManeuverVapor.Install(definition.unitPrefab.transform);
                Logger.LogInfo(definition.code + " maneuver vapor configured; native lifecycle driver for C, structural owners bound.");
            }
            catch (Exception error)
            {
                Logger.LogError(definition.code + " wing vapor setup failed: " + error);
            }
        }

        internal static void RemoveVtolHardware(Transform root, SwivelDuctSystem swivel)
        {
            // Remove VTOL-only mounts; retain the bay skin and main nozzle.
            DestroyImmediate(swivel);
            RemoveEquipment(root, "liftFan", LiftFanHardwareMass, "liftFan_blades", "liftFan_thrustTransform");
            RemoveEquipment(root, "wing1a_L/wing2a_L", RollPostHardwareMass, "rollPost_L");
            RemoveEquipment(root, "wing1a_R/wing2a_R", RollPostHardwareMass, "rollPost_R");
            Fs20VtolGeometry.Remove(root);
        }

        // Cold Front has independent 3D and canvas HUD managers. Their lists
        // drive visor docking, the startup checklist and automatic 2D fallback.
        // A missing INozzleGauge alone only stops updates and leaves the default
        // NOZZLE 0 artwork on the glass. Filter the instance, never the B asset.
        private static bool ConventionalHud(Aircraft owner)
        {
            if (!owner || !owner.definition) return false;
            var key = owner.definition.jsonKey;
            return key != StockKey && key != Fs20TAirframe.Key &&
                   Array.IndexOf(Fs20VariantPolicy.Keys, key) >= 0 &&
                   !owner.GetComponent<SwivelDuctSystem>();
        }

        private static bool VtolOnly(Behaviour app) =>
            app is NozzleGauge || app is PhysicalNozzleGauge ||
            app is HoverIndicator || app is PhysicalHoverIndicator;

        private static void RemoveVtolReadouts<T>(Aircraft owner, ref T[] apps) where T : Behaviour
        {
            if (apps == null || !ConventionalHud(owner) || !Array.Exists(apps, a => VtolOnly(a))) return;
            foreach (var app in apps)
                if (app && VtolOnly(app)) app.gameObject.SetActive(false);
            apps = apps.Where(a => !VtolOnly(a)).ToArray();
        }

        [HarmonyPatch(typeof(PhysicalHUDAppManager), "RebuildSupportedTypes")]
        private static class PhysicalVtolApps
        {
            // Called directly after GetComponentsInChildren(true), before
            // app lookup, HMD docking and PhysicalLoadingScreen see the list.
            private static void Prefix(PhysicalHUDAppManager __instance, ref PhysicalHUDApp[] ___apps) =>
                RemoveVtolReadouts(__instance.Aircraft, ref ___apps);
        }

        [HarmonyPatch(typeof(HUDAppManager), nameof(HUDAppManager.EvaluateGranularFallback))]
        private static class CanvasVtolApps
        {
            // Do not let the legacy fallback switch a removed widget back on.
            private static void Prefix(Aircraft ___aircraft, ref HUDApp[] ___apps) =>
                RemoveVtolReadouts(___aircraft, ref ___apps);
        }

        // The T retains the B's swivel duct under a different root name.
        // Both gauges use the same named-part lookup in the original game.
        [HarmonyPatch(typeof(NozzleGauge), nameof(NozzleGauge.Initialize))]
        private static class VtolGaugeBinding
        {
            private static void Postfix(Aircraft __0, string ___sourceName, ref INozzleGauge ___system) =>
                BindSwivel(__0, ___sourceName, ref ___system);
        }

        [HarmonyPatch(typeof(PhysicalNozzleGauge), nameof(PhysicalNozzleGauge.Initialize))]
        private static class PhysicalVtolGaugeBinding
        {
            private static void Postfix(Aircraft __0, string ___sourceName, ref INozzleGauge ___system) =>
                BindSwivel(__0, ___sourceName, ref ___system);
        }

        private static void BindSwivel(Aircraft owner, string source, ref INozzleGauge system)
        {
            if (source == StockKey && owner && owner.definition && owner.definition.jsonKey == Fs20TAirframe.Key)
                system = owner.GetComponent<SwivelDuctSystem>();
        }

        private static void RemoveEquipment(Transform root, string path, float mass, params string[] hardware)
        {
            var mount = root.Find(path);
            var part = mount == null ? null : mount.GetComponent<AeroPart>();
            if (part == null || part.mass <= mass)
                throw new InvalidOperationException("Invalid Vortex VTOL assembly mass: " + path);
            foreach (var name in hardware)
            {
                var component = mount.Find(name);
                if (component == null)
                    throw new InvalidOperationException("Vortex VTOL component is missing: " + name);
                DestroyImmediate(component.gameObject);
            }

            // Set part mass before Awake and definition mass caching.
            part.mass -= mass;
        }

        private static void ConfigureMassAndStructure(Transform root)
        {
            // C mass budget: 350 kg VTOL + 400 kg engine/nozzle + 450 kg wings.
            root.Find("engine").GetComponent<AeroPart>().mass -= 200f;
            root.Find("engine/nozzle").GetComponent<AeroPart>().mass -= 200f;
            var wings = Fs20Geometry.WingPaths.SelectMany(path => root.Find(path).GetComponentsInChildren<AeroPart>(true)).ToArray();
            float wingMass = wings.Sum(part => part.mass);
            float ratio = (wingMass - 450f) / wingMass;
            var jointsField = Fs20Tuning.Field(typeof(AeroPart), "joints");
            foreach (var part in wings)
            {
                part.mass *= ratio;
                // Allow for the longer moment arm while retaining breakaway joints.
                foreach (var joint in (Array)jointsField.GetValue(part))
                {
                    foreach (string name in new[]
                    {
                        "breakForce",
                        "breakTorque"
                    }

                    )
                    {
                        var field = Fs20Tuning.Field(joint.GetType(), name);
                        field.SetValue(joint, (float)field.GetValue(joint) * 1.25f);
                    }
                }
            }
        }

        private static void AfterHangarAwake(Hangar __instance)
        {
            instance.AddToHangar(__instance);
        }

        private void AddToHangar(Hangar hangar)
        {
            if (hangar == null || original == null)
                return;
            var available = HangarTypes.GetValue(hangar) as AircraftDefinition[];
            if (available == null) return;
            bool hasStock = available.Contains(original);
            bool hasRunway = variantE != null && !(hangar.attachedUnit is Ship) && hangar.GetComponentInParent<Ship>() == null
                && (hasStock || (variantA != null && available.Contains(variantA)))
                && available.Any(d => d != null && d.aircraftParameters != null && !d.aircraftParameters.verticalLanding
                    && d.aircraftParameters.takeoffDistance > 0 && !d.jsonKey.StartsWith("JP_", StringComparison.Ordinal));
            if (!hasStock && !hasRunway) return;
            var updated = available.ToList();
            if (hasStock && variant != null && !updated.Contains(variant))
                updated.Add(variant);
            if (hasStock && variantCHS != null && !updated.Contains(variantCHS)) updated.Add(variantCHS);
            if (hasStock && variantNA != null && !updated.Contains(variantNA)) updated.Add(variantNA);
            if (hasStock && variantT != null && !updated.Contains(variantT))
                updated.Add(variantT);
            if (hasStock && variantA != null && !updated.Contains(variantA) && !(hangar.attachedUnit is Ship) && hangar.GetComponentInParent<Ship>() == null)
                updated.Add(variantA);
            if (hasStock && variantAHS != null && !updated.Contains(variantAHS) && !(hangar.attachedUnit is Ship) && hangar.GetComponentInParent<Ship>() == null) updated.Add(variantAHS);
            if (variantFq && variantA && updated.Contains(variantA) && !updated.Contains(variantFq) &&
                !(hangar.attachedUnit is Ship) && hangar.GetComponentInParent<Ship>() == null)
                updated.Add(variantFq);
            if(variantAn && variantFq && updated.Contains(variantFq) && !updated.Contains(variantAn))updated.Add(variantAn);
            if (hasRunway && !updated.Contains(variantE)) updated.Add(variantE);
            if (hasRunway && variantEx && !updated.Contains(variantEx)) updated.Add(variantEx);
            if (hasRunway && variantG && !updated.Contains(variantG)) updated.Add(variantG);
            if (updated.Count != available.Length)
                HangarTypes.SetValue(hangar, updated.ToArray());
        }
    }
}



