using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Mirage;
using UnityEngine;

namespace JpT.NuclearOption.VortexConventional
{
    internal static class Fs20NetworkSignature
    {
        internal static byte[] Create()
        {
            var encyclopedia = Encyclopedia.i;
            if (encyclopedia == null || Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null || encyclopedia.IndexLookup == null ||
                !Encyclopedia.Lookup.ContainsKey("JP_FS20_CHS") || !Encyclopedia.Lookup.ContainsKey("JP_FS20_CTOL") || !Encyclopedia.Lookup.ContainsKey(Fs20AHSAirframe.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20AirframeA.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20TAirframe.Key) || !Encyclopedia.Lookup.ContainsKey(Fs20NAAirframe.Key) ||
                !Encyclopedia.Lookup.ContainsKey(AnBay.Key) || !Encyclopedia.WeaponLookup.ContainsKey(AnBay.Tactical) || !Encyclopedia.WeaponLookup.ContainsKey(AnBay.Payload) || !Encyclopedia.Lookup.ContainsKey(Fq20Airframe.Key) || !Encyclopedia.WeaponLookup.ContainsKey(Fs20AugerMount.Key) ||
                !Encyclopedia.WeaponLookup.ContainsKey(global::Vortex.Buddy.BuddyPlugin.Key))
                throw new InvalidOperationException("FS-20 aircraft and weapon definitions are not ready.");
            // The dedicated server can start between Blueprinter's load and the
            // first periodic Pathfinder scan. Materialize the same mounts before
            // reading any indices. This does not alter or skip signature checks.
            if (Chainloader.PluginInfos.TryGetValue("jp.staged-recon.prototype", out var pathfinder)
                && pathfinder.Instance != null && pathfinder.Instance.GetType().FullName == "JP.StagedRecon.Plugin")
            {
                var register = AccessTools.Method(pathfinder.Instance.GetType(), "RegisterLoadouts", new[] { typeof(Encyclopedia) });
                if (register == null || !register.IsStatic || !Encyclopedia.Lookup.ContainsKey("JP_SR116_PATHFINDER"))
                    throw new InvalidOperationException("SR-116 content is not ready. Check the Pathfinder folder and Blueprinter.");
                register.Invoke(null, new object[] { encyclopedia });
            }
            var text = new StringBuilder("FS20/network/").Append(Fs20NetworkPolicy.Protocol).Append('/')
                .Append(VortexConventionalPlugin.ReleaseVersion).Append('\n');
            text.Append("paint-catalog:").Append(Fs20PreparedLiveries.Signature()).Append("\n");
            using (var hash = SHA256.Create())
            {
                // Resolve providers from the actual catalog, not the entire BepInEx
                // inventory. A private HUD can differ without changing flight state.
                var providers = new HashSet<Assembly> { typeof(VortexConventionalPlugin).Assembly };
                var behaviours = new List<NetworkBehaviour>();
                var weapons = new List<Weapon>();
                var game = typeof(Aircraft).Assembly;
                text.Append(Fs20AssemblyFingerprint.Digest(game, Path.Combine(Paths.ManagedPath, game.GetName().Name + ".dll"), "game assembly " + game.GetName().Name, hash)).Append('\n');
                for (int i = 0; i < encyclopedia.IndexLookup.Count; i++)
                {
                    var definition = encyclopedia.IndexLookup[i];
                    if (definition == null || definition.LookupIndex != i) throw new InvalidOperationException("Network definition indices are inconsistent.");
                    var unit = definition as UnitDefinition;var mount = definition as WeaponMount;
                    string key = unit != null ? unit.jsonKey : mount != null ? mount.jsonKey : ((UnityEngine.Object)definition).name;
                    text.Append(i).Append(':').Append(definition.GetType().FullName).Append(':').Append(key);
                    providers.Add(definition.GetType().Assembly);
                    if (mount && mount.prefab)
                    {
                        mount.prefab.GetComponentsInChildren(true, weapons);
                        foreach (var weapon in weapons)
                            if (weapon) providers.Add(weapon.GetType().Assembly);
                    }
                    if (unit != null && unit.unitPrefab != null)
                    {
                        var identity = unit.unitPrefab.GetComponent<NetworkIdentity>();
                        if (identity != null) text.Append(':').Append(identity.PrefabHash);
                        unit.unitPrefab.GetComponentsInChildren(true, behaviours);
                        foreach (var behaviour in behaviours)
                        {
                            if (!behaviour) continue;
                            providers.Add(behaviour.GetType().Assembly);
                            text.Append("\nnet:").Append(behaviour.GetType().FullName);
                        }
                        if (global::Vortex.Buddy.BuddyPlugin.Family.Contains(unit.jsonKey))
                        {
                            var parts = unit.unitPrefab.GetComponentsInChildren<UnitPart>(true);
                            if (parts.Length > 255) throw new InvalidOperationException("FS-20 exceeds the native byte part-index limit.");
                            foreach (var part in parts)
                            {
                                string path = part.name;
                                for (var p = part.transform.parent; p != null && p != unit.unitPrefab.transform; p = p.parent) path = p.name + "/" + path;
                                text.Append("\npart:").Append(path).Append(':').Append(part.GetType().FullName);
                            }
                            var aircraft = unit.unitPrefab.GetComponent<Aircraft>();
                            foreach (var set in aircraft.weaponManager.hardpointSets)
                            {
                                text.Append("\nstation:").Append(set.name).Append(':').Append(set.hardpoints.Count);
                                foreach (var option in set.weaponOptions)
                                    text.Append("\noption:").Append(option ? option.jsonKey : "");
                            }
                        }
                    }
                    text.Append('\n');
                }
                const string blueprint = "com.nikkorap.blueprinter";
                if (!Chainloader.PluginInfos.ContainsKey(blueprint) || !Chainloader.PluginInfos.ContainsKey(Fs20IdentityMigration.Id))
                    throw new InvalidOperationException("FS-20 Family or Blueprinter is missing.");
                var files = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var plugin in Chainloader.PluginInfos.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (plugin.Value.Instance == null) throw new InvalidOperationException("FS-20 cannot inspect loaded plugin " + plugin.Key + ".");
                    var assembly = plugin.Value.Instance.GetType().Assembly;
                    if (plugin.Key != blueprint && !providers.Contains(assembly)) continue;
                    text.Append(plugin.Key).Append(':').Append(plugin.Value.Metadata.Version).Append(':');
                    var label = "plugin " + plugin.Key;
                    var path = Fs20AssemblyFingerprint.Resolve(assembly, plugin.Value.Location, label);
                    if (!files.TryGetValue(path, out var digest))
                        files.Add(path, digest = Fs20AssemblyFingerprint.DigestFile(path, label, hash));
                    text.Append(digest);
                    text.Append('\n');
                }
                // A failed stock-hook install must not be hidden by a host
                // policy that enables sharing on only one participant.
                text.Append("stock-hooks:").Append(AccessTools.Field(typeof(JpT.NuclearOption.SharedAirframes.SharedAirframeStock), "installed").GetValue(null));
                return Fs20ENetwork.IncludeAircraftContract(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
            }
        }
    }
}
