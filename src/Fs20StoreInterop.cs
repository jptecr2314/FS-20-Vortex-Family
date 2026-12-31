using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace JpT.NuclearOption.VortexConventional
{
    using Mount = global::NuclearOption.SavedMission.Loadout.Mount;

    // HarmonyX keeps rejected callbacks in its patch list. Rebuilding that list
    // fails again even for valid positional callbacks. Leave foreign owners alone.
    internal static class StoreInterop
    {
        private static IDisposable storeHook, mapHook;
        internal static bool Active => storeHook != null;
        internal static Func<Hardpoint, Aircraft, Mount, HardpointSet, bool> Buddy;
        internal static Func<Hardpoint, Aircraft, Mount, bool> Escort, Wingtip, Tank;
        internal static Action<Hardpoint, Aircraft, Mount> Fit;
        internal static Action<Hardpoint, Aircraft, Mount, GameObject> Bind, Quad;
        internal delegate void Adjust(Hardpoint point, Aircraft plane, ref Mount mount);
        internal static Adjust Offset;
        internal static Action<Hardpoint, GameObject> Finish;

        internal static void Prepare(Fs20Modules report)
        {
            if (Active) throw new InvalidOperationException("Duplicate FS-20 store route.");
            var method = AccessTools.DeclaredMethod(typeof(Hardpoint), "SpawnMount",
                new[] { typeof(Aircraft), typeof(Mount), typeof(HardpointSet) });
            if (method == null || method.ReturnType != typeof(GameObject))
                throw new MissingMethodException("Hardpoint", "SpawnMount");
            // A single stable chain entry replaces seven rewrites of the same
            // method. Even late invalid Harmony patches cannot erase our filters.
            storeHook = Fs20SharedMethods.Wrap(method, AccessTools.DeclaredMethod(typeof(StoreInterop), nameof(Spawn)));
            report.Watch(Fs20Modules.Stores, method);
        }

        private delegate GameObject Next(Hardpoint point, Aircraft plane, Mount mount, HardpointSet set);
        private static GameObject Spawn(Next next, Hardpoint point, Aircraft plane, Mount mount, HardpointSet set)
        {
            if (Buddy?.Invoke(point, plane, mount, set) == false ||
                Escort?.Invoke(point, plane, mount) == false ||
                Wingtip?.Invoke(point, plane, mount) == false ||
                Tank?.Invoke(point, plane, mount) == false) return null;
            Offset?.Invoke(point, plane, ref mount);
            Fit?.Invoke(point, plane, mount);
            var result = next(point, plane, mount, set);
            Bind?.Invoke(point, plane, mount, result);
            Quad?.Invoke(point, plane, mount, result);
            Finish?.Invoke(point, result);
            return result;
        }

        // Do not force an existing map transpiler to rewrite the input loop again.
        internal static void InstallMap(MethodInfo original, MethodInfo wrapper)
        {
            if (mapHook != null) throw new InvalidOperationException("Duplicate FS-20 map route.");
            mapHook = Fs20SharedMethods.Wrap(original, wrapper);
            VortexConventionalPlugin.Modules.Watch(Fs20Modules.Crew, original);
        }

        internal static void ClearEscort()
        {
            Escort = Wingtip = Tank = null;
            Bind = null;
        }

        internal static void ReleaseMap()
        {
            mapHook?.Dispose();
            mapHook = null;
        }

        internal static void Reset()
        {
            storeHook?.Dispose();
            storeHook = null;
            ClearEscort();
            Buddy = null;
            Fit = null;
            Quad = null;
            Offset = null;
            Finish = null;
        }
    }
}
