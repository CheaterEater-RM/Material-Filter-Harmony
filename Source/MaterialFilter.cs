// Material Filter — Harmony fork of Kami Katze's Material Filter (GPL-3.0)
// Rewritten by CheaterEater: removed HugsLib dependency, eliminated dynamic
// assembly generation, improved performance.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MaterialFilter
{
    /// <summary>
    /// Harmony entry point. Fires after all Defs are loaded.
    /// Generates SpecialThingFilterDefs for every stuff material, then applies patches.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class MaterialFilter_Init
    {
        /// <summary>
        /// All material filter defs we generated, sorted by label. Built once at startup.
        /// </summary>
        internal static List<SpecialThingFilterDef> GeneratedFilterDefs;

        internal static Dictionary<SpecialThingFilterDef, ThingDef> GeneratedFilterMaterials;

        internal static Dictionary<ThingDef, SpecialThingFilterDef> MaterialFilterDefsByThingDef;

        // True when Precision Stockpile Control is loaded. Detected once by type probe (no hard
        // reference, load-order-independent — all assemblies load before any static ctor runs). PSC
        // adds its own controls to the storage tab's top row, so when it is present we shift our
        // "filter>>" button left on that row instead of overlapping its letter box.
        internal static readonly bool PscActive =
            AccessTools.TypeByName("PrecisionStockpileControl.ITab_Storage_FillTab_Patch") != null;

        static MaterialFilter_Init()
        {
            GenerateFilterDefs();

            var harmony = new Harmony("com.cheatereater.materialfilter");
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            Log.Message("[Material Filter] Harmony patches applied — "
                        + GeneratedFilterDefs.Count + " material filters registered.");
        }

        private static void GenerateFilterDefs()
        {
            // Match the original HugsLib mod's generation rules so old saves
            // resolve against the same material-filter def set.
            var seenDefNames = new HashSet<string>();
            var materialDefs = new List<ThingDef>();

            foreach (var td in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (ShouldGenerateMaterialFilter(td) && seenDefNames.Add(td.defName))
                {
                    materialDefs.Add(td);
                }
            }

            GeneratedFilterDefs = new List<SpecialThingFilterDef>(materialDefs.Count);
            GeneratedFilterMaterials = new Dictionary<SpecialThingFilterDef, ThingDef>(materialDefs.Count);
            MaterialFilterDefsByThingDef = new Dictionary<ThingDef, SpecialThingFilterDef>(materialDefs.Count);

            // Get the mod content pack so the defs are associated with this mod.
            var mcp = LoadedModManager.RunningMods
                .FirstOrDefault(m => m.PackageId.ToLower() == "cheatereater.materialfilter");

            foreach (var stuffDef in materialDefs)
            {
                var filterDefName = "MaterialFilter_allow" + stuffDef.defName;

                var filterDef = new SpecialThingFilterDef
                {
                    defName = filterDefName,
                    label = stuffDef.label,
                    description = "Allow " + stuffDef.label,
                    parentCategory = ThingCategoryDefOf.Root,
                    allowedByDefault = true,
                    saveKey = "allow" + stuffDef.defName,
                    configurable = true,
                    workerClass = typeof(MaterialSpecialThingFilterWorker),
                    modContentPack = mcp
                };

                if (filterDef.parentCategory.childSpecialFilters == null)
                    filterDef.parentCategory.childSpecialFilters = new List<SpecialThingFilterDef>();

                filterDef.parentCategory.childSpecialFilters.Add(filterDef);
                DefGenerator.AddImpliedDef(filterDef);

                // Force-instantiate the worker, then register the mapping from
                // that specific worker instance to the target stuff ThingDef.
                // SpecialThingFilterDef.Worker uses Activator.CreateInstance internally
                // and caches the result, so each def gets its own worker instance.
                var worker = filterDef.Worker;
                if (worker is MaterialSpecialThingFilterWorker mw)
                {
                    mw.SetStuffDef(stuffDef);
                }
                else
                {
                    Log.Warning("[Material Filter] Expected "
                                + typeof(MaterialSpecialThingFilterWorker).FullName
                                + " for filter " + filterDef.defName
                                + " (workerClass=" + filterDef.workerClass?.FullName
                                + ", workerType=" + (worker?.GetType().FullName ?? "<null>")
                                + "); SetStuffDef was not called for stuff "
                                + stuffDef.defName + ".");
                }

                GeneratedFilterDefs.Add(filterDef);
                GeneratedFilterMaterials[filterDef] = stuffDef;
                MaterialFilterDefsByThingDef[stuffDef] = filterDef;
            }

            // Sort by label for consistent UI display.
            GeneratedFilterDefs.SortBy(d => d.label);
        }

        private static bool ShouldGenerateMaterialFilter(ThingDef thingDef)
        {
            return thingDef?.stuffProps?.categories != null
                   && thingDef.stuffProps.categories.Count > 0;
        }

        internal static bool TryGetMaterialDef(SpecialThingFilterDef filterDef, out ThingDef materialDef)
        {
            if (filterDef != null && GeneratedFilterMaterials != null)
                return GeneratedFilterMaterials.TryGetValue(filterDef, out materialDef);

            materialDef = null;
            return false;
        }

        internal static bool IsGeneratedMaterialFilter(SpecialThingFilterDef filterDef)
        {
            return filterDef != null
                   && GeneratedFilterMaterials != null
                   && GeneratedFilterMaterials.ContainsKey(filterDef);
        }

        internal static bool TryGetMaterialFilterDef(ThingDef thingDef, out SpecialThingFilterDef filterDef)
        {
            if (thingDef != null && MaterialFilterDefsByThingDef != null)
                return MaterialFilterDefsByThingDef.TryGetValue(thingDef, out filterDef);

            filterDef = null;
            return false;
        }

        internal static bool TryGetRelevantMaterials(Thing t, out List<ThingDef> materialDefs)
        {
            materialDefs = null;
            if (t?.def == null)
                return false;

            if (t.def.apparel == null && t.def.weaponClasses.NullOrEmpty())
                return false;

            HashSet<ThingDef> matches = null;

            if (TryGetMaterialFilterDef(t.Stuff, out _))
            {
                matches = new HashSet<ThingDef> { t.Stuff };
            }

            if (!t.def.costList.NullOrEmpty())
            {
                for (int i = 0; i < t.def.costList.Count; i++)
                {
                    ThingDef materialDef = t.def.costList[i]?.thingDef;
                    if (!TryGetMaterialFilterDef(materialDef, out _))
                        continue;

                    if (matches == null)
                        matches = new HashSet<ThingDef>();

                    matches.Add(materialDef);
                }
            }

            if (matches == null || matches.Count == 0)
                return false;

            materialDefs = matches.ToList();
            return true;
        }
    }

    [HarmonyPatch(typeof(ThingFilter), nameof(ThingFilter.ExposeData))]
    internal static class ThingFilter_ExposeData_Patch
    {
        private const string MaterialFilterDisallowedNode = "materialFilterDisallowed";

        private static readonly AccessTools.FieldRef<ThingFilter, List<SpecialThingFilterDef>>
            DisallowedSpecialFiltersRef =
                AccessTools.FieldRefAccess<ThingFilter, List<SpecialThingFilterDef>>("disallowedSpecialFilters");

        private static readonly Dictionary<ThingFilter, List<SpecialThingFilterDef>>
            SavedDisallowedSpecialFilters = new Dictionary<ThingFilter, List<SpecialThingFilterDef>>();

        [HarmonyPrefix]
        private static void Prefix(ThingFilter __instance)
        {
            if (Scribe.mode != LoadSaveMode.Saving)
            {
                return;
            }

            List<SpecialThingFilterDef> disallowedSpecialFilters = DisallowedSpecialFiltersRef(__instance);
            if (disallowedSpecialFilters == null || disallowedSpecialFilters.Count == 0)
            {
                return;
            }

            disallowedSpecialFilters.RemoveAll(filterDef => filterDef == null);

            List<SpecialThingFilterDef> strippedFilters = disallowedSpecialFilters
                .Where(filterDef => !MaterialFilter_Init.IsGeneratedMaterialFilter(filterDef))
                .ToList();

            if (strippedFilters.Count == disallowedSpecialFilters.Count)
            {
                return;
            }

            SavedDisallowedSpecialFilters[__instance] = disallowedSpecialFilters;
            DisallowedSpecialFiltersRef(__instance) = strippedFilters;
        }

        [HarmonyPostfix]
        private static void Postfix(ThingFilter __instance)
        {
            List<SpecialThingFilterDef> disallowedSpecialFilters = DisallowedSpecialFiltersRef(__instance)
                ?? new List<SpecialThingFilterDef>();
            bool removedNulls = disallowedSpecialFilters.RemoveAll(filterDef => filterDef == null) > 0;
            List<string> materialFilterDefNames = null;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (SavedDisallowedSpecialFilters.TryGetValue(__instance, out List<SpecialThingFilterDef> savedFilters))
                {
                    materialFilterDefNames = GetMaterialFilterDefNames(savedFilters);
                }
                else
                {
                    materialFilterDefNames = GetMaterialFilterDefNames(disallowedSpecialFilters);
                }
            }

            Scribe_Collections.Look(ref materialFilterDefNames, MaterialFilterDisallowedNode, LookMode.Value);

            if (Scribe.mode == LoadSaveMode.LoadingVars && materialFilterDefNames != null)
            {
                for (int i = 0; i < materialFilterDefNames.Count; i++)
                {
                    string filterDefName = materialFilterDefNames[i];
                    SpecialThingFilterDef filterDef = DefDatabase<SpecialThingFilterDef>
                        .GetNamedSilentFail(filterDefName);

                    if (MaterialFilter_Init.IsGeneratedMaterialFilter(filterDef)
                        && !disallowedSpecialFilters.Contains(filterDef))
                    {
                        disallowedSpecialFilters.Add(filterDef);
                    }
                }

                DisallowedSpecialFiltersRef(__instance) = disallowedSpecialFilters;
            }
            else if (removedNulls)
            {
                DisallowedSpecialFiltersRef(__instance) = disallowedSpecialFilters;
            }

            if (Scribe.mode == LoadSaveMode.Saving
                && SavedDisallowedSpecialFilters.TryGetValue(__instance, out List<SpecialThingFilterDef> originalFilters))
            {
                DisallowedSpecialFiltersRef(__instance) = originalFilters;
                SavedDisallowedSpecialFilters.Remove(__instance);
            }
        }

        private static List<string> GetMaterialFilterDefNames(
            List<SpecialThingFilterDef> disallowedSpecialFilters)
        {
            if (disallowedSpecialFilters == null || disallowedSpecialFilters.Count == 0)
            {
                return null;
            }

            return disallowedSpecialFilters
                .Where(MaterialFilter_Init.IsGeneratedMaterialFilter)
                .Select(filterDef => filterDef.defName)
                .Distinct()
                .ToList();
        }
    }

    [HarmonyPatch(typeof(ThingFilter), nameof(ThingFilter.Allows), new[] { typeof(Thing) })]
    internal static class ThingFilter_AllowsThing_Patch
    {
        private sealed class State
        {
            internal List<SpecialThingFilterDef> OriginalDisallowedSpecialFilters;
            internal List<ThingDef> RelevantMaterials;
        }

        private static readonly AccessTools.FieldRef<ThingFilter, List<SpecialThingFilterDef>>
            DisallowedSpecialFiltersRef =
                AccessTools.FieldRefAccess<ThingFilter, List<SpecialThingFilterDef>>("disallowedSpecialFilters");

        [HarmonyPrefix]
        private static void Prefix(ThingFilter __instance, Thing t, ref State __state)
        {
            __state = null;

            if (!MaterialFilter_Init.TryGetRelevantMaterials(t, out List<ThingDef> relevantMaterials))
                return;

            List<SpecialThingFilterDef> disallowedSpecialFilters = DisallowedSpecialFiltersRef(__instance);
            if (disallowedSpecialFilters == null || disallowedSpecialFilters.Count == 0)
                return;

            bool hasDisallowedMaterialFilters = false;
            for (int i = 0; i < disallowedSpecialFilters.Count; i++)
            {
                if (MaterialFilter_Init.IsGeneratedMaterialFilter(disallowedSpecialFilters[i]))
                {
                    hasDisallowedMaterialFilters = true;
                    break;
                }
            }

            if (!hasDisallowedMaterialFilters)
                return;

            __state = new State
            {
                OriginalDisallowedSpecialFilters = disallowedSpecialFilters,
                RelevantMaterials = relevantMaterials
            };

            DisallowedSpecialFiltersRef(__instance) = disallowedSpecialFilters
                .Where(filterDef => !MaterialFilter_Init.IsGeneratedMaterialFilter(filterDef))
                .ToList();
        }

        [HarmonyPostfix]
        private static void Postfix(ThingFilter __instance, ref bool __result, State __state)
        {
            if (__state == null)
                return;

            DisallowedSpecialFiltersRef(__instance) = __state.OriginalDisallowedSpecialFilters;

            if (!__result)
                return;

            for (int i = 0; i < __state.RelevantMaterials.Count; i++)
            {
                ThingDef materialDef = __state.RelevantMaterials[i];
                if (!MaterialFilter_Init.TryGetMaterialFilterDef(materialDef, out SpecialThingFilterDef filterDef))
                    continue;

                if (!__state.OriginalDisallowedSpecialFilters.Contains(filterDef))
                    return;
            }

            __result = false;
        }
    }

    /// <summary>
    /// Single shared worker *class* for all material filters. Each SpecialThingFilterDef
    /// gets its own *instance* (via Activator.CreateInstance), and we call SetStuffDef()
    /// immediately after instantiation to bind it to the correct material.
    ///
    /// This replaces the original mod's approach of dynamically emitting hundreds of IL
    /// classes at startup (one AssemblyBuilder + TypeBuilder per material), which was both
    /// slow and fragile.
    /// </summary>
    public class MaterialSpecialThingFilterWorker : SpecialThingFilterWorker
    {
        private ThingDef stuffDef;

        internal void SetStuffDef(ThingDef def)
        {
            stuffDef = def;
        }

        public override bool Matches(Thing t)
        {
            return t.Stuff != null && t.Stuff == stuffDef;
        }

        public override bool CanEverMatch(ThingDef def)
        {
            return def.MadeFromStuff;
        }
    }
}
