using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.Fs20EEscort
{
    internal sealed class Ef20gTankRelease : Weapon
    {
        internal const string ReleasedModelName = "E/F-20G released fuel tank";
        Ef20gFuel fuel;
        Transform shell;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.UpdateLastFired)),
                prefix: new HarmonyMethod(typeof(Ef20gTankRelease), nameof(AccountReleasedPair)));
        }

        static bool AccountReleasedPair(WeaponStation __instance)
        {
            if (__instance.Weapons.Count == 0 || !(__instance.Weapons[0] is Ef20gTankRelease)) return true;
            // A single activation drops two stores. Native client-side bookkeeping
            // otherwise subtracts one round from the already reconciled count.
            __instance.AccountAmmo();
            __instance.LastFiredTime = Time.timeSinceLevelLoad;
            return false;
        }

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint point, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(aircraft, point, weaponMount);
            fuel = aircraft.GetComponent<Ef20gFuel>();
            bool right = aircraft.transform.InverseTransformPoint(point.transform.position).x > 0f;
            shell = transform.Find(right ? "Right" : "Left");
            ammo = fuel.Released ? 0 : 1;
            shell.gameObject.SetActive(!fuel.Released);
        }

        public override int GetAmmoLoaded() => ammo;
        public override int GetAmmoTotal() => ammo;

        public override void Fire(Unit owner, Unit target, Vector3 velocity, WeaponStation station, GlobalPosition aimpoint)
        {
            if (ammo == 0 || !(owner is Aircraft aircraft) ||
                (aircraft.LocalSim && station.SafetyIsOn(aircraft)) || !fuel.ReleasePair(station))
                return;
            if (!aircraft.networked) return;

            // A non-targeted, single activation through the stock launch
            // command lets the server and observers run the same release.
            if (aircraft.IsServer)
                aircraft.RpcLaunchMissile(station.Number, null, aimpoint);
            else if (aircraft.HasAuthority)
                aircraft.CmdLaunchMissile(station.Number, null, aimpoint);
        }

        internal bool SyncReleased()
        {
            if(!fuel||!shell)return false;
            bool changed=!fuel.Released||ammo!=0||shell.gameObject.activeSelf;
            fuel.SyncReleased();
            ammo=0;
            shell.gameObject.SetActive(false);
            return changed;
        }

        internal void ReleaseVisual(Aircraft aircraft)
        {
            ammo = 0;
            if (!shell.gameObject.activeInHierarchy || hardpoint.part.IsDetached())
            {
                shell.gameObject.SetActive(false);
                return;
            }

            var renderers = shell.GetComponentsInChildren<MeshRenderer>();
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            var falling = new GameObject(ReleasedModelName);
            falling.transform.position = bounds.center;
            var copy = Instantiate(shell.gameObject, shell.position, shell.rotation, falling.transform);
            var copies = copy.GetComponentsInChildren<MeshRenderer>();
            var paint = new MaterialPropertyBlock();
            for (int i = 0; i < copies.Length; i++)
            {
                renderers[i].GetPropertyBlock(paint);
                copies[i].SetPropertyBlock(paint);
            }
            shell.gameObject.SetActive(false);

            var body = falling.AddComponent<Rigidbody>();
            body.mass = Ef20gTanks.DryMass;
            body.detectCollisions = false;
            body.velocity = aircraft.rb.GetPointVelocity(bounds.center) - aircraft.transform.up * 2f;
            Destroy(falling, 8f);
        }
    }
}
