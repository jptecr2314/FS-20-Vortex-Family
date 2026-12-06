using System;
using System.IO;
using System.Security.Cryptography;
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

    // The family already fingerprints the running binaries and catalog indices.
    // Extend the handshake with the ordered E prefab that those binaries produced.
    internal static byte[] IncludeAircraftContract(byte[] familySignature)
    {
        familySignature = IncludeAircraftContract(familySignature, Fs20EPlugin.Key, Fs20EPlugin.Hash);
        familySignature = IncludeAircraftContract(familySignature, Fs20EPlugin.ExKey, Fs20EPlugin.ExHash);
        return IncludeAircraftContract(familySignature, Japensou.NuclearOption.Fs20EEscort.Ef20gTanks.AircraftKey,
            Japensou.NuclearOption.Fs20EEscort.Ef20gTanks.PrefabHash);
    }

    static byte[] IncludeAircraftContract(byte[] familySignature, string key, int prefabHash)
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
            throw new InvalidOperationException("Invalid FS-20E network prefab or part index range.");

        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        using (var hash = SHA256.Create())
        {
            writer.Write(familySignature);
            writer.Write(key);
            writer.Write(parts.Length);
            foreach (var part in parts) WriteComponent(writer, prefab.transform, part);
            var behaviours = prefab.GetComponentsInChildren<NetworkBehaviour>(true);
            writer.Write(behaviours.Length);
            foreach (var behaviour in behaviours) WriteComponent(writer, prefab.transform, behaviour);
            writer.Write(aircraft.pilots.Length);
            foreach (var pilot in aircraft.pilots) WriteComponent(writer, prefab.transform, pilot);
            var sets = aircraft.weaponManager.hardpointSets;
            writer.Write(sets.Length);
            foreach (var set in sets)
            {
                writer.Write(set.name ?? "");
                writer.Write(set.hardpoints.Count);
                foreach (var point in set.hardpoints) WriteComponent(writer, prefab.transform, point.transform);
                writer.Write(set.weaponOptions.Count);
                foreach (var option in set.weaponOptions) writer.Write(option ? option.jsonKey : "");
            }
            writer.Flush();
            stream.Position = 0;
            return hash.ComputeHash(stream);
        }
    }

    static void WriteComponent(BinaryWriter writer, Transform root, Component component)
    {
        if (!component || !component.transform.IsChildOf(root))
            throw new InvalidOperationException("FS-20E network reference points outside the aircraft.");
        writer.Write(component.GetType().FullName);
        for (var node = component.transform; node != root; node = node.parent)
        {
            writer.Write(node.GetSiblingIndex());
            writer.Write(node.name);
        }
        writer.Write(-1);
    }
}

internal sealed class Fs20ENetworkSlats : MonoBehaviour
{
    [SerializeField] internal HighLiftDevice[] devices;
}
