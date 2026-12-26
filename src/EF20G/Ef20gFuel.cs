using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace JpT.NuclearOption.Fs20EEscort
{
    internal sealed class Ef20gFuel : MonoBehaviour
    {
        internal const float CapacityPerTank = 1000f;
        static readonly AccessTools.FieldRef<FuelTank, float> Capacity =
            AccessTools.FieldRefAccess<FuelTank, float>("fuelCapacity");
        static readonly AccessTools.FieldRef<FuelTank, UnitPart> FuelOwner =
            AccessTools.FieldRefAccess<FuelTank, UnitPart>("part");
        static readonly AccessTools.FieldRef<FuelTank, Aircraft> FuelAircraft =
            AccessTools.FieldRefAccess<FuelTank, Aircraft>("aircraft");

        [SerializeField] FuelTank[] tanks;
        Aircraft aircraft;
        Hardpoint[] pylons;
        internal bool Released { get; private set; }

        internal static void Install(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(Ef20gFuel), nameof(UseExternalFuelFirst))
            {
                priority = Priority.First,
                before = new[] { "com.aryx.weaponpack1" }
            };
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.UseFuel)), prefix: prefix);
        }

        internal static void AddToPrefab(Aircraft aircraft, HardpointSet station)
        {
            if (aircraft.gameObject.activeInHierarchy || station.hardpoints.Any(point => !point.part))
                throw new InvalidOperationException("External fuel requires an inactive E/F-20G prefab with native pylon owners.");

            var system = aircraft.gameObject.AddComponent<Ef20gFuel>();
            system.tanks = station.hardpoints.Select(point =>
            {
                var reservoir = new GameObject("E/F-20G external fuel");
                reservoir.SetActive(false);
                reservoir.transform.SetParent(aircraft.transform, false);
                var tank = reservoir.AddComponent<FuelTank>();
                FuelOwner(tank) = point.part;
                return tank;
            }).ToArray();
        }

        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            pylons = Ef20gTanks.TankStation(aircraft).hardpoints.ToArray();
            foreach (var tank in tanks)
            {
                // Use native fuel transfer and mass accounting without registering a
                // second damage effect against the pylon owner's existing tank ID.
                FuelAircraft(tank) = aircraft;
                aircraft.RegisterFuelTank(tank);
            }
            aircraft.weaponManager.OnWeaponsLoaded += ReconcileMounts;
        }

        void OnDestroy()
        {
            if (aircraft && aircraft.weaponManager)
                aircraft.weaponManager.OnWeaponsLoaded -= ReconcileMounts;
        }

        void ReconcileMounts()
        {
            if (!pylons.Any(point => Ef20gTanks.IsTank(point.GetMount().WeaponMount))) Released = false;
            bool changed = false;
            for (int i = 0; i < pylons.Length; i++)
            {
                var pylon = pylons[i];
                bool mounted = !Released && pylon.part && !pylon.part.IsDetached() && Ef20gTanks.IsTank(pylon.GetMount().WeaponMount);
                changed |= SetMounted(i, mounted);
            }
            if (changed) aircraft.RecalcFuelCapacity();
        }

        void LateUpdate()
        {
            // The manager also removes stores outside its loadout rebuild path.
            // Rebuilding a loadout with the same tanks preserves their contents.
            for (int i = 0; i < pylons.Length; i++)
            {
                var pylon = pylons[i];
                if (tanks[i].FuelCapacity > 0f &&
                    (!pylon.part || pylon.part.IsDetached() || !Ef20gTanks.IsTank(pylon.GetMount().WeaponMount)))
                {
                    ReconcileMounts();
                    return;
                }
            }
        }

        bool SetMounted(int index, bool mounted)
        {
            var tank = tanks[index];
            float desired = mounted ? CapacityPerTank : 0f;
            if (tank.FuelCapacity == desired) return false;

            Capacity(tank) = desired;
            var owner = FuelOwner(tank);
            if (owner && owner.rb)
            {
                // Refuel(0) rejects leaking tanks. Remove the remaining mass exactly
                // once when the store departs, even if its valve is damaged.
                if (!mounted) {
                    float discarded = tank.fuelMass;
                    tank.fuelMass = 0f;
                    if (discarded > 0f) owner.ModifyMass(-discarded);
                }
                else tank.Refuel(Mathf.Clamp01(aircraft.NetworkfuelLevel));
                var pylon = pylons[index];
                float sign = mounted ? 1f : -1f;
                pylon.ModifyMass(sign * Ef20gTanks.DryMass);
                pylon.ModifyDrag(sign * Ef20gTanks.Drag);
                pylon.ModifyRCS(sign * Ef20gTanks.Rcs);
            }
            else
                tank.fuelMass = 0f;
            return true;
        }

        internal void SyncReleased()
        {
            if(Released)return;
            Released=true;
            ReconcileMounts();
        }

        internal bool ReleasePair(WeaponStation station)
        {
            if (Released || !tanks.Any(tank => tank.FuelCapacity > 0f)) return false;

            Released = true;
            foreach (var weapon in station.Weapons.OfType<Ef20gTankRelease>())
                weapon.ReleaseVisual(aircraft);
            ReconcileMounts();
            station.AccountAmmo();
            return true;
        }

        static bool UseExternalFuelFirst(Aircraft __instance, ref float __0, ref bool __result)
        {
            if (__0 <= 0f || !__instance.TryGetComponent<Ef20gFuel>(out var system)) return true;
            var tanks = system.tanks;
            float available = tanks[0].fuelMass + tanks[1].fuelMass;
            if (available <= 0f) return true;

            float draw = Mathf.Min(available, __0);
            foreach (var tank in tanks)
                tank.UseFuel(draw * (tank.fuelMass / available));
            __0 -= draw;

            // Leave any draw beyond the pair's remaining fuel to the game's
            // existing internal-tank path, including any other installed mods.
            float remaining = __instance.GetFuelQuantity();
            if (__0 > 0f && remaining > 0f) return true;
            float capacity = __instance.GetFuelTanks().Sum(tank => tank.FuelCapacity);
            __instance.CheckNeedsFuel(capacity > 0f ? remaining / capacity : 0f);
            __result = true;
            return false;
        }
    }
}
