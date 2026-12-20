using System;
using HarmonyLib;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal static class Fs20CameraLifetime
    {
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.Method(typeof(UnitPart), "RemovePart"),
                prefix: new HarmonyMethod(typeof(Fs20CameraLifetime), nameof(BeforeRemovePart)));

        private static void BeforeRemovePart(UnitPart __instance)
        {
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) return;
            if (!__instance || !(__instance.parentUnit is Aircraft owner)) return;
            var definition = owner.definition;
            if (!definition || !Fs20EPlugin.IsEFamily(definition.jsonKey)) return;

            var manager = CameraStateManager.i;
            if (!manager) return;
            var part = __instance.transform;
            var pivot = manager.cameraPivot;
            var camera = manager.transform;
            bool attachedPivot = pivot && pivot.IsChildOf(part);
            bool attachedCamera = camera.IsChildOf(part);
            if (!attachedPivot && !attachedCamera) return;

            // The native cockpit parents the shared camera under the pilot's head.
            if (attachedPivot) pivot.SetParent(null, true);
            if (attachedCamera && camera.IsChildOf(part)) camera.SetParent(null, true);
            if (!ReferenceEquals(manager.followingUnit, owner)) return;

            try
            {
                manager.SetFollowingUnit(null);
            }
            catch (Exception error)
            {
                // Camera listeners must not interrupt removal of a damaged aircraft part.
                Debug.LogWarning("FS-20 camera released before part removal. The camera transition failed: " + error.Message);
            }
        }
    }
}
