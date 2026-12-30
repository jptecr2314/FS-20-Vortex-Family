using System;
using System.Text;
using Mirage;
using UnityEngine;

internal static class Fs20ENetwork
{
    internal static void Configure(Aircraft aircraft)
    {
        var marker = aircraft.gameObject.AddComponent<Fs20ENetworkSlats>();
        marker.devices = aircraft.GetComponentsInChildren<HighLiftDevice>(true);
        if (marker.devices.Length != 2)
            throw new InvalidOperationException("Expected two native FS-20E slat devices.");
    }

    internal static void AppendAircraftContracts(Action<string,string> record)
    {
        Append(record, Fs20EPlugin.Key, Fs20EPlugin.Hash);
        Append(record, Fs20EPlugin.ExKey, Fs20EPlugin.ExHash);
        Append(record, JpT.NuclearOption.Fs20EEscort.Ef20gTanks.AircraftKey, JpT.NuclearOption.Fs20EEscort.Ef20gTanks.PrefabHash);
    }

    static void Append(Action<string,string> record, string key, int prefabHash)
    {
        if (!Encyclopedia.Lookup.TryGetValue(key, out var value) ||
            !(value is AircraftDefinition definition) || !definition.unitPrefab)
            throw new InvalidOperationException(key + " prefab is not registered for multiplayer.");
        var prefab = definition.unitPrefab;
        var aircraft = prefab.GetComponent<Aircraft>();
        var identity = prefab.GetComponent<NetworkIdentity>();
        var parts = prefab.GetComponentsInChildren<UnitPart>(true);
        if (!identity || identity.PrefabHash != prefabHash || !aircraft ||
            parts.Length == 0 || parts.Length > byte.MaxValue)
            throw new InvalidOperationException("Invalid " + key + " network prefab or part index range.");

        // The ordered network, damage, seat and hardpoint arrays define the indices.
        // Transform indices also count local-only nodes. Use named ancestry and
        // disambiguate equal names without counting unrelated visual siblings.
        void ComponentRow(string group, int i, Component component)
        {
            var root = prefab.transform;
            if (!component || !component.transform.IsChildOf(root))
                throw new InvalidOperationException(key + " network reference outside the aircraft: " + group + " " + i);
            var path = new StringBuilder(component.GetType().FullName);
            for (var node = component.transform; node != root; node = node.parent)
            {
                int ordinal = 0, index = node.GetSiblingIndex();
                string name = node.name;
                for (int j = 0; j < index; j++)
                    if (node.parent.GetChild(j).name == name) ordinal++;
                path.Append(':').Append(name.Length).Append(':').Append(name).Append('#').Append(ordinal);
            }
            record(key + " " + group + " " + i + " " + component.name, path.ToString());
        }
        for (int i = 0; i < parts.Length; i++) ComponentRow("damage path", i, parts[i]);
        var behaviours = prefab.GetComponentsInChildren<NetworkBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++) ComponentRow("net path", i, behaviours[i]);
        for (int i = 0; i < aircraft.pilots.Length; i++) ComponentRow("seat", i, aircraft.pilots[i]);
        var sets = aircraft.weaponManager.hardpointSets;
        for (int i = 0; i < sets.Length; i++)
        {
            var set = sets[i];
            int j = 0;
            foreach (var point in set.hardpoints) ComponentRow("station " + i + " hardpoint", j++, point.transform);
        }
    }
}


internal sealed class Fs20ENetworkSlats : MonoBehaviour
{
    [SerializeField] internal HighLiftDevice[] devices;
}
