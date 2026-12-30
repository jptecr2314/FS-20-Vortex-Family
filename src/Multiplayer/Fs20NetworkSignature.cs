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
        internal static Fs20Manifest Create()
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
            var rows = new List<KeyValuePair<string,string>>();
            var catalog = new List<KeyValuePair<string,string>>();
            void Add(string key, string value) => rows.Add(new KeyValuePair<string,string>(key, value));
            void Entry(string key, string value) => catalog.Add(new KeyValuePair<string,string>(key, value));
            Add("FS-20 " + VortexConventionalPlugin.ReleaseVersion, "FS20/network/" + Fs20NetworkPolicy.Protocol);
            var paints = Fs20PreparedLiveries.Signature().Split('\n');
            var providers = new HashSet<Assembly> { typeof(VortexConventionalPlugin).Assembly };
            var behaviours = new List<NetworkBehaviour>();
            var weapons = new List<Weapon>();
            using (var hash = SHA256.Create())
            {
                var game = typeof(Aircraft).Assembly;
                Add("Game Assembly-CSharp", Fs20AssemblyFingerprint.Digest(game, Path.Combine(Paths.ManagedPath, game.GetName().Name + ".dll"), "game assembly " + game.GetName().Name, hash));
                for (int i = 0; i < encyclopedia.IndexLookup.Count; i++)
                {
                    var definition = encyclopedia.IndexLookup[i];
                    if (definition == null || definition.LookupIndex != i) throw new InvalidOperationException("Inconsistent network definition at index " + i);
                    var unit = definition as UnitDefinition;
                    var mount = definition as WeaponMount;
                    string key = unit != null ? unit.jsonKey : mount != null ? mount.jsonKey : ((UnityEngine.Object)definition).name;
                    string id = (unit != null ? "Unit " : mount != null ? "Mount " : "Catalog ") + i + " " + key;
                    Entry(id, definition.GetType().FullName);
                    providers.Add(definition.GetType().Assembly);
                    if (mount && mount.prefab)
                    {
                        mount.prefab.GetComponentsInChildren(true, weapons);
                        foreach (var weapon in weapons)
                            if (weapon) providers.Add(weapon.GetType().Assembly);
                    }
                    if (unit == null || unit.unitPrefab == null) continue;
                    var identity = unit.unitPrefab.GetComponent<NetworkIdentity>();
                    if (identity != null) Entry(id + " prefab " + identity.PrefabHash.ToString("X8"), "");
                    unit.unitPrefab.GetComponentsInChildren(true, behaviours);
                    int networkIndex = 0;
                    foreach (var behaviour in behaviours)
                    {
                        if (!behaviour) continue;
                        providers.Add(behaviour.GetType().Assembly);
                        Entry(id + " net " + networkIndex++ + " " + behaviour.GetType().Name, behaviour.GetType().FullName);
                    }
                    if (!global::Vortex.Buddy.BuddyPlugin.Family.Contains(unit.jsonKey)) continue;
                    var parts = unit.unitPrefab.GetComponentsInChildren<UnitPart>(true);
                    if (parts.Length > 255) throw new InvalidOperationException(key + " exceeds the native byte part-index limit.");
                    for (int j = 0; j < parts.Length; j++)
                    {
                        var part = parts[j];
                        string path = part.name;
                        for (var p = part.transform.parent; p != null && p != unit.unitPrefab.transform; p = p.parent) path = p.name + "/" + path;
                        Entry(key + " part " + j + " " + part.name, path + ":" + part.GetType().FullName);
                    }
                    var aircraft = unit.unitPrefab.GetComponent<Aircraft>();
                    int slot = 0;
                    foreach (var set in aircraft.weaponManager.hardpointSets)
                    {
                        var station = key + " station " + slot++;
                        Entry(station + " " + set.name + " x" + set.hardpoints.Count, "");
                        int optionIndex = 0;
                        foreach (var option in set.weaponOptions)
                            Entry(station + " option " + optionIndex++ + " " + (option ? option.jsonKey : "(empty)"), "");
                    }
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
                    var label = "Plugin " + plugin.Key;
                    var path = Fs20AssemblyFingerprint.Resolve(assembly, plugin.Value.Location, label);
                    if (!files.TryGetValue(path, out var digest))
                        files.Add(path, digest = Fs20AssemblyFingerprint.DigestFile(path, label, hash));
                    Add(label + " " + plugin.Value.Metadata.Version, digest);
                }
                foreach (var paint in paints) Add("Paint " + paint.Split(':')[0], paint);
                rows.AddRange(catalog);
                Add("Stock hooks " + AccessTools.Field(typeof(JpT.NuclearOption.SharedAirframes.SharedAirframeStock), "installed").GetValue(null), "");
                Fs20ENetwork.AppendAircraftContracts(Add);
                return new Fs20Manifest(rows);
            }
        }
    }
}

