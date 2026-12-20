using UnityEngine;

namespace Japensou.NuclearOption.Aam98i
{
    // Adapts the in-game faction contact to the native IRM-S2 seeker.
    public sealed class Aam98iSeeker : IRSeeker
    {
        public const float InfraredHandoffRange = 8000f;

        private Unit designated;
        private GlobalPosition lastContact;
        public bool InfraredActive { get; private set; }
        public int DatalinkUpdates { get; private set; }
        public float HandoffDistance { get; private set; }

        // Inherit the native IR key. ThreatList and countermeasures use it for exact lookup.

        public override void Initialize(Unit target, GlobalPosition fallback)
        {
            designated = target is Aircraft ? target : null;
            targetUnit = designated;
            lastContact = fallback;
            missile.NetworkseekerMode = (Missile.SeekerMode)3;
        }

        public override void Seek()
        {
            if (InfraredActive)
            {
                base.Seek();
                return;
            }

            var faction = missile.NetworkHQ;
            if (designated && !designated.disabled && faction &&
                faction.TryGetKnownPosition(designated, out var contact))
            {
                if (DatalinkUpdates == 0 || (contact - lastContact).sqrMagnitude > .01f)
                    DatalinkUpdates++;
                lastContact = contact;
                float distance = (lastContact - missile.GlobalPosition()).magnitude;
                if (distance <= InfraredHandoffRange && designated.HasIRSignature() &&
                    designated.LineOfSight(transform.position, 1000f))
                {
                    HandoffDistance = distance;
                    InfraredActive = true;
                    base.Initialize(designated, lastContact);
                    base.Seek();
                    return;
                }
            }

            missile.SetAimpoint(lastContact, Vector3.zero);
        }
    }
}
