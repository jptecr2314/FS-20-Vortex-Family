using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Unity assigns separate rigidbodies to articulated UnitParts. Mating engine
// surfaces must only regain contact with this airframe when a part separates.
[DefaultExecutionOrder(-1000)]
public sealed class Fs20EAssemblyContacts : MonoBehaviour
{
    [SerializeField] Collider[] shapes;
    [SerializeField] UnitPart[] owners;
    [SerializeField] bool[] changed;
    readonly List<Pair> pairs = new List<Pair>();
    struct Pair { public int a,b; public bool ours; }
    Rigidbody[] bodies;
    bool[] available;
    bool[] attached;

    internal void Configure(Transform root)
    {
        shapes = root.GetComponentsInChildren<Collider>(true).Where(c=>!c.isTrigger).ToArray();
        owners = shapes.Select(c=>c.GetComponentInParent<UnitPart>(true)).ToArray();
        changed = owners.Select(p=>p && (p.name=="engine" || p.name=="engine_R" ||
            p.GetComponent<JetNozzle>() || p.GetComponent<Fs20ENativeCanard>())).ToArray();
    }

    void Awake()
    {
        bodies = new Rigidbody[shapes.Length];
        available = new bool[shapes.Length];
        attached = new bool[shapes.Length];
        for (int i=0; i<shapes.Length; i++)
        for (int j=i+1; j<shapes.Length; j++)
            if ((changed[i] || changed[j]) && owners[i] && owners[j] && owners[i]!=owners[j])
                pairs.Add(new Pair {a=i,b=j});
        Refresh(true);
    }

    void FixedUpdate() => Refresh(false);

    void Refresh(bool force)
    {
        bool update = force;
        for (int i=0; i<shapes.Length; i++)
        {
            bool live = shapes[i] && shapes[i].enabled && shapes[i].gameObject.activeInHierarchy;
            bool intact = owners[i] && !owners[i].IsDetached();
            var rb = live ? shapes[i].attachedRigidbody : null;
            if (live!=available[i] || intact!=attached[i] || rb!=bodies[i]) update=true;
            available[i]=live; attached[i]=intact; bodies[i]=rb;
        }
        if (!update) return;
        for (int i=0; i<pairs.Count; i++)
        {
            var pair = pairs[i]; int a=pair.a, b=pair.b;
            if (available[a] && available[b])
            {
                if (attached[a] && attached[b])
                {
                    if (!Physics.GetIgnoreCollision(shapes[a],shapes[b]))
                    {
                        Physics.IgnoreCollision(shapes[a],shapes[b],true);
                        pair.ours=true;
                    }
                }
                else if (pair.ours)
                {
                    Physics.IgnoreCollision(shapes[a],shapes[b],false);
                    pair.ours=false;
                }
            }
            pairs[i]=pair;
        }
    }

    void OnDestroy()
    {
        foreach (var pair in pairs)
            if (pair.ours && shapes[pair.a] && shapes[pair.b] &&
                shapes[pair.a].gameObject.activeInHierarchy && shapes[pair.b].gameObject.activeInHierarchy)
                Physics.IgnoreCollision(shapes[pair.a],shapes[pair.b],false);
    }
}
