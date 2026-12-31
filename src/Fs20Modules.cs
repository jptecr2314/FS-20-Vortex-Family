using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace JpT.NuclearOption.VortexConventional
{
    // Startup only. This ledger describes hook installation and catalog registration,
    // never an assertion that a flight, weapon or network session has been tested.
    internal sealed class Fs20Modules
    {
        internal const string Catalog = "Catalog", Hangar = "Hangar", Policy = "Availability",
            Network = "Multiplayer", Stock = "Stock", Controls = "Flight", Strike = "Strike",
            Drone = "Drone", Vtol = "VTOL", Night = "Night attack", Crew = "Crew",
            Buddy = "Buddy", Stores = "Stores", Ew = "Electronic warfare",
            Ai = "AI", Hud = "Avionics", Visual = "Visuals", Legacy = "Legacy lookup";

        private sealed class Group
        {
            internal int Installed;
            internal readonly List<string> Failed = new List<string>();
            internal readonly List<string> Adapted = new List<string>();
        }

        private readonly Dictionary<string, Group> groups = new Dictionary<string, Group>();
        private readonly Action<string> info, warning, error;
        private readonly HashSet<string> blocked = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<MethodInfo, string> watched = new Dictionary<MethodInfo, string>();
        private string networkFailure;
        private bool installed;
        private string roster = "waiting for Blueprinter";
        private bool catalogReady;
        internal string NetworkProblem => networkFailure ?? (!installed ? "startup incomplete" :
            !catalogReady ? "aircraft catalog incomplete" : null);

        internal Fs20Modules(Action<string> info, Action<string> warning, Action<string> error)
        {
            this.info = info;
            this.warning = warning;
            this.error = error;
        }

        private Group Get(string name)
        {
            if (!groups.TryGetValue(name, out var group)) groups.Add(name, group = new Group());
            return group;
        }

        // A failed patch may still have been recorded by HarmonyX. Never retry it
        // or remove another owner's patches. Independent steps must still run.
        internal bool Run(string group, string step, Action install, bool required = false)
        {
            var state = Get(group);
            try
            {
                install();
                state.Installed++;
                return true;
            }
            catch (Exception ex)
            {
                Fail(group, step, ex, required);
                return false;
            }
        }

        internal void Fail(string group, string step, Exception ex, bool required)
        {
            var state = Get(group);
            if (!state.Failed.Contains(step)) state.Failed.Add(step);
            if (required && networkFailure == null) networkFailure = group + " / " + step;
            error("[FS-20] " + group + " / " + step + " unavailable. " + ex);
        }

        internal void Adapt(string group, string step, string reason)
        {
            var state = Get(group);
            if (state.Adapted.Contains(step)) return;
            state.Adapted.Add(step);
            warning("[FS-20] " + group + " / " + step + " compatibility mode. " + reason);
        }

        internal void Block(params string[] keys)
        {
            foreach (var key in keys)
                if (key != "SmallFighter1" && Array.IndexOf(Fs20VariantPolicy.Keys, key) >= 0) blocked.Add(key);
        }
        internal bool Usable(string key) => key == null || !blocked.Contains(key);

        internal void Watch(string group, MethodInfo method)
        {
            watched[method] = group;
            Fs20SharedMethods.Describe(this, group, method);
        }

        internal void Loaded(IEnumerable<string> definitions)
        {
            // Catch a stale hook added later in the loader, without polling during flight.
            foreach (var item in watched) Fs20SharedMethods.Describe(this, item.Value, item.Key);
            var counts = definitions.Where(k => k != null).GroupBy(k => k)
                .ToDictionary(g => g.Key, g => g.Count());
            var bad = Fs20VariantPolicy.Keys.Where(k => !counts.ContainsKey(k) || counts[k] != 1).ToArray();
            int n = Fs20VariantPolicy.Keys.Count(k => k != "SmallFighter1" && !bad.Contains(k));
            catalogReady = bad.Length == 0;
            roster = n + "/" + (Fs20VariantPolicy.Keys.Length - 1) + " variants" +
                (catalogReady ? " + stock B" : " (missing or duplicate: " + string.Join(", ", bad) + ")");
            if (!catalogReady) error("[FS-20] " + roster);
            Report();
        }

        internal void Finish()
        {
            installed = true;
            Report();
        }

        internal void Report()
        {
            var lines = groups.Select(pair => {
                var g = pair.Value;
                string status = g.Failed.Count > 0 ? "INCOMPLETE" : g.Adapted.Count > 0 ? "COMPATIBILITY" : "OK";
                return pair.Key + " " + status + " (" + g.Installed + " steps)" +
                    (g.Adapted.Count > 0 ? " via " + string.Join(", ", g.Adapted) : "") +
                    (g.Failed.Count > 0 ? " failed: " + string.Join(", ", g.Failed) : "");
            });
            info("[FS-20] Compatibility report (startup) | " + roster + " | " + string.Join(" | ", lines) +
                (blocked.Count > 0 ? " | restricted: " + string.Join(", ", blocked.OrderBy(k => k)) : "") +
                (NetworkProblem == null ? " | session checks enabled" :
                    networkFailure == null && (!installed || roster == "waiting for Blueprinter") ? " | awaiting startup" :
                    " | online blocked: " + NetworkProblem));
        }
    }

    internal static class Fs20SharedMethods
    {
        // A stale parameter can throw when a totally unrelated owner asks Harmony
        // to rebuild the wrapper. Explicit argument aliases remain authoritative.
        internal static string InvalidBinding(MethodBase method, params string[] aliases)
        {
            var patches = Harmony.GetPatchInfo(method);
            if (patches == null) return null;
            var names = method.GetParameters().Select(p => p.Name).ToArray();
            foreach (var patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Finalizers))
            {
                var entry = patch.PatchMethod;
                if (entry == null || entry.IsDefined(typeof(HarmonyArgument), false) ||
                    entry.DeclaringType?.IsDefined(typeof(HarmonyArgument), false) == true) continue;
                foreach (var arg in entry.GetParameters())
                {
                    if (arg.Name == null || arg.Name.StartsWith("__", StringComparison.Ordinal) ||
                        names.Contains(arg.Name) || arg.IsDefined(typeof(HarmonyArgument), false) ||
                        (aliases.Length != 0 && !aliases.Contains(arg.Name))) continue;
                    return patch.owner + " expects " + arg.Name + ", runtime has " + string.Join(", ", names);
                }
            }
            return null;
        }

        internal static string Risk(MethodBase method)
        {
            var stale = InvalidBinding(method);
            if (stale != null) return stale;
            var patches = Harmony.GetPatchInfo(method);
            if (patches == null || patches.Transpilers.Count == 0) return null;
            return "existing transpiler: " + string.Join(", ", patches.Transpilers.Select(p => p.owner).Distinct());
        }

        // A diagnostic cannot invalidate a working hook, including during a loader refresh.
        internal static void Describe(Fs20Modules report, string group, MethodInfo method)
        {
            string reason;
            try { reason = Risk(method); }
            catch (Exception ex) { reason = "Cannot read other patches: " + ex; }
            if (reason != null) report.Adapt(group, method.DeclaringType.Name + "." + method.Name, reason);
        }

        internal static IDisposable Wrap(MethodInfo original, MethodInfo handler)
        {
            if (original == null || handler == null) throw new MissingMethodException("Missing FS-20 binding for " + (original ?? handler));
            var type = Type.GetType("MonoMod.RuntimeDetour.Hook, MonoMod.RuntimeDetour", true);
            var ctor = type.GetConstructor(new[] { typeof(MethodBase), typeof(MethodInfo) });
            if (ctor == null) throw new MissingMethodException(type.FullName, ".ctor");
            return (IDisposable)ctor.Invoke(new object[] { original, handler });
        }
    }
}
