using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Mirage;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    internal static class Fs20NetworkSignature
    {
        internal static byte[] Create()
        {
            var encyclopedia = Encyclopedia.i;
            if (encyclopedia == null || Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null || encyclopedia.IndexLookup == null ||
                !Encyclopedia.Lookup.ContainsKey("JP_FS20_CHS") || !Encyclopedia.Lookup.ContainsKey("JP_FS20_CTOL") || !Encyclopedia.Lookup.ContainsKey(Fs20AHSAirframe.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20AirframeA.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20TAirframe.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20NAAirframe.Key) ||
                !Encyclopedia.Lookup.ContainsKey(Fq20Airframe.Key) || !Encyclopedia.WeaponLookup.ContainsKey(Fs20AugerMount.Key))
                throw new InvalidOperationException("FS-20 aircraft and weapon definitions are not ready.");
            var text = new StringBuilder("FS20/network/5/").Append(VortexConventionalPlugin.ReleaseVersion)
                .Append("/A AHS B C CHS T NA E FQ-20A\n");
            text.Append("paint-catalog:").Append(Fs20PreparedLiveries.Signature()).Append("\n");
            using (var hash = SHA256.Create())
            {
                // The family has multiple BepInEx identities in one DLL. Keep every GUID
                // and version in the contract, but read each file once per attempt.
                var files = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var plugin in Chainloader.PluginInfos.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (plugin.Value.Instance == null) throw new InvalidOperationException("FS-20 cannot inspect loaded plugin " + plugin.Key + ".");
                    var assembly = plugin.Value.Instance.GetType().Assembly;
                    text.Append(plugin.Key).Append(':').Append(plugin.Value.Metadata.Version).Append(':');
                    var label = "plugin " + plugin.Key;
                    var path = Fs20AssemblyFingerprint.Resolve(assembly, plugin.Value.Location, label);
                    if (!files.TryGetValue(path, out var digest))
                        files.Add(path, digest = Fs20AssemblyFingerprint.DigestFile(path, label, hash));
                    text.Append(digest);
                    text.Append('\n');
                }
                var game = typeof(Aircraft).Assembly;
                text.Append(Fs20AssemblyFingerprint.Digest(game, Path.Combine(Paths.ManagedPath, game.GetName().Name + ".dll"), "game assembly " + game.GetName().Name, hash)).Append('\n');
                for (int i = 0; i < encyclopedia.IndexLookup.Count; i++)
                {
                    var definition = encyclopedia.IndexLookup[i];
                    if (definition == null || definition.LookupIndex != i) throw new InvalidOperationException("Network definition indices are inconsistent.");
                    var unit = definition as UnitDefinition;var mount = definition as WeaponMount;
                    string key = unit != null ? unit.jsonKey : mount != null ? mount.jsonKey : ((UnityEngine.Object)definition).name;
                    text.Append(i).Append(':').Append(definition.GetType().FullName).Append(':').Append(key);
                    if (unit != null && unit.unitPrefab != null)
                    {
                        var identity = unit.unitPrefab.GetComponent<NetworkIdentity>();
                        if (identity != null) text.Append(':').Append(identity.PrefabHash);
                        if (unit.jsonKey == "JP_FS20_CTOL" || unit.jsonKey == "JP_FS20_CHS" || unit.jsonKey == Fs20AirframeA.Key || unit.jsonKey == Fs20AHSAirframe.Key || unit.jsonKey == Fs20TAirframe.Key || unit.jsonKey == Fs20NAAirframe.Key || unit.jsonKey == Fq20Airframe.Key)
                        {
                            var parts = unit.unitPrefab.GetComponentsInChildren<UnitPart>(true);
                            if (parts.Length > 255) throw new InvalidOperationException("FS-20 exceeds the native byte part-index limit.");
                            foreach (var part in parts)
                            {
                                string path = part.name;
                                for (var p = part.transform.parent; p != null && p != unit.unitPrefab.transform; p = p.parent) path = p.name + "/" + path;
                                text.Append("\npart:").Append(path).Append(':').Append(part.GetType().FullName);
                            }
                            foreach (var behaviour in unit.unitPrefab.GetComponentsInChildren<NetworkBehaviour>(true))
                                text.Append("\nnet:").Append(behaviour.GetType().FullName);
                        }
                    }
                    text.Append('\n');
                }
                // A failed stock-hook install must not be hidden by a host
                // policy that enables sharing on only one participant.
                text.Append("stock-hooks:").Append(AccessTools.Field(typeof(Japensou.NuclearOption.SharedAirframes.SharedAirframeStock), "installed").GetValue(null));
                return Fs20ENetwork.IncludeAircraftContract(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
            }
        }
    }
}
