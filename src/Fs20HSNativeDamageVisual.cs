using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    // One native AircraftSkin mesh, native HP/masks/UVs and native joints.
    // No mesh cutting, stage thresholds, collider swaps or aerodynamic scaling.
    public sealed class Fs20HSNativeDamageVisual : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<UnitPart,float> Health = AccessTools.FieldRefAccess<UnitPart,float>("hitPoints");
        private static readonly AccessTools.FieldRef<UnitPart,bool> Fragmented = AccessTools.FieldRefAccess<UnitPart,bool>("fragmented");
        private static readonly int HpId = Shader.PropertyToID("_HitPoints");
        [SerializeField] private AeroPart owner;
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private GameObject[] geometry;
        [SerializeField] private Renderer[] skins, legacy;
        private float nextPoll;
        private bool initialized, lastFragmented;

        internal void Configure(AeroPart part, Aircraft unit, GameObject[] objects, Renderer[] painted, Renderer[] replaced)
        {
            if (part == null || objects == null || painted == null || painted.Length != 3)
                throw new ArgumentException("Incomplete native HS skin binding");
            owner=part;aircraft=unit;geometry=objects;skins=painted;legacy=replaced??Array.Empty<Renderer>();
            HideLegacy(); // Inactive templates must not read HP before native Awake.
        }
        internal void Include(GameObject obj)
        { if (obj != null && !geometry.Contains(obj)) geometry=geometry.Concat(new[]{obj}).ToArray(); }
        private void HideLegacy()
        { if (legacy != null) foreach (var renderer in legacy) if (renderer != null) renderer.forceRenderingOff=true; }
        private void Awake() => HideLegacy();
        private void OnEnable() { initialized=false;nextPoll=0;HideLegacy(); }

        private void LateUpdate()
        {
            if (owner==null || Time.unscaledTime<nextPoll) return;
            nextPoll=Time.unscaledTime+.05f;
            bool fragmented=Fragmented(owner);
            if (!initialized || fragmented!=lastFragmented)
            {
                HideLegacy();
                foreach (var obj in geometry) if (obj!=null) obj.SetActive(!fragmented);
                initialized=true;lastFragmented=fragmented;
                if (aircraft!=null) aircraft.GetComponent<Fs20TNativeContacts>()?.RequestRefresh();
            }
            if (fragmented) return;
            float hp=Health(owner);
            // ApplyDamage already writes this native property. Repair only
            // changes HP, and SetLivery can replace materials. Reconcile those
            // cases without altering maps, the shared donor or health itself.
            // Healthy clones reuse shared materials; instantiate only if a
            // material's scalar actually differs from its native owner's HP.
            foreach (var renderer in skins)
            {
                if (renderer==null) continue;
                var material=renderer.sharedMaterial;
                if (material!=null && material.HasProperty(HpId) && material.GetFloat(HpId)!=hp)
                    renderer.material.SetFloat(HpId,hp);
            }
        }
    }
}
