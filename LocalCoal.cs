using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;

namespace GK2.SmartStock
{
    // Coal uses the existing local fuel DeliveryOrder and unloading pipeline.
    // No new Harmony patches, movement logic, remote porter route or world scan.
    public sealed partial class Plugin
    {
        private const string CoalId = "coal";
        // Current Coal Shed recipe: one real coal -> 20 fire.
        // Confirm this against the loaded game balance before creating a job.
        private const int FirePerCoal = 20;
        private static bool coalReady;
        private static ConfigEntry<bool> coalEnabled;
        private static MethodInfo coalEvalInt, coalEvalFloat;
        private static object coalBalance;
        private static readonly HashSet<string> coalShedIds = new HashSet<string>(StringComparer.Ordinal);

        private static void InitializeLocalCoal(Assembly game, Type wgoType)
        {
            coalReady = false;
            coalEnabled = self.Config.Bind("SmartStock", "Wegiel", true,
                "Lokalni dostawcy uzupelniaja szope na wegiel, korzystajac z tej samej logiki co opal.");
            Type recipe = RequireType(game, "CraftDefBase");
            Type need = RequireType(game, "NeedItemData");
            Type output = RequireType(game, "OutputItems");
            Type chance = RequireType(game, "ChanceOutputItem");
            Type expr = RequireType(game, "LazyExpression");
            Type wgoDef = RequireType(game, "WGODef");
            RequireMember(balanceType, "craftDefs");
            foreach (string n in new[]{"isFuelCraft","fuelItemDefId","craftsIn","needItems","needItemsFromWgo","addItemsToWgoOnFinish"})
                RequireMember(recipe, n);
            RequireMember(need, "id"); RequireMember(need, "count"); RequireMember(need, "IsGroup");
            RequireMember(output, "chanceOutputItems"); RequireMember(output, "groupChanceOutputItems");
            foreach (string n in new[]{"id","count","minValue","maxValue","chance","isStarGroup"})
                RequireMember(chance, n);
            RequireMember(expr, "HasExpression");
            RequireMember(wgoDef, "isFuelContainer");
            RequireMember(wgoDef, "hasRefToOtherWgoInventory");
            RequireMember(wgoDef, "refToOtherWgoInventory");
            coalEvalInt = RequireMethod(expr, "EvaluateInt", typeof(int));
            coalEvalFloat = RequireMethod(expr, "EvaluateFloat", typeof(float));
            coalReady = true;
        }

        private static void ClearLocalCoal()
        {
            coalReady = false; coalBalance = null; coalShedIds.Clear();
        }

        private static bool CoalEnabled()
        {
            return coalReady && coalEnabled != null && coalEnabled.Value;
        }

        private static bool CoalHasExpression(object expr)
        {
            return expr != null && (bool)Read(expr, "HasExpression");
        }

        private static int CoalExpressionInt(object expr)
        {
            return expr == null ? 0 : Int(coalEvalInt.Invoke(expr, null));
        }

        private static bool CoalEmptyList(object value)
        {
            IList list = value as IList;
            return value == null || (list != null && list.Count == 0);
        }

        private static bool CoalRecipe(object recipe)
        {
            if (recipe == null || !(bool)Read(recipe, "isFuelCraft") ||
                (Read(recipe, "fuelItemDefId") as string) != FuelId ||
                !CoalEmptyList(Read(recipe, "needItemsFromWgo"))) return false;
            IList needs = Read(recipe, "needItems") as IList;
            if (needs == null || needs.Count != 1 || needs[0] == null) return false;
            object need = needs[0];
            if ((Read(need, "id") as string) != CoalId || (bool)Read(need, "IsGroup") ||
                CoalExpressionInt(Read(need, "count")) != 1) return false;
            object output = Read(recipe, "addItemsToWgoOnFinish");
            if (output == null || !CoalEmptyList(Read(output, "groupChanceOutputItems"))) return false;
            IList entries = Read(output, "chanceOutputItems") as IList;
            if (entries == null || entries.Count != 1 || entries[0] == null) return false;
            object entry = entries[0];
            if ((Read(entry, "id") as string) != FuelId || (bool)Read(entry, "isStarGroup")) return false;
            object probability = Read(entry, "chance");
            if (CoalHasExpression(probability) && Convert.ToSingle(coalEvalFloat.Invoke(probability, null)) != 1f)
                return false;
            object min = Read(entry, "minValue");
            if (CoalHasExpression(min))
                return CoalExpressionInt(min) == FirePerCoal && CoalExpressionInt(Read(entry, "maxValue")) == FirePerCoal;
            return CoalExpressionInt(Read(entry, "count")) == FirePerCoal;
        }

        private static void EnsureCoalShedIds()
        {
            if (!coalReady) return;
            object balance = Read(balanceType, null, "Me");
            if (balance == null || Object.ReferenceEquals(balance, coalBalance)) return;
            coalBalance = balance; coalShedIds.Clear();
            try
            {
                IEnumerable recipes = Read(balance, "craftDefs") as IEnumerable;
                if (recipes == null) throw new InvalidOperationException("Brak craftDefs.");
                foreach (object recipe in recipes)
                {
                    if (!CoalRecipe(recipe)) continue;
                    IEnumerable ids = Read(recipe, "craftsIn") as IEnumerable;
                    if (ids == null) continue;
                    foreach (string id in ids)
                        if (!String.IsNullOrEmpty(id)) coalShedIds.Add(id);
                }
                if (coalShedIds.Count == 0)
                    self.Logger.LogWarning("Smart Stock Wegiel: nie znaleziono receptury 1 coal -> 20 fire; dostawy wegla wstrzymane.");
                else self.Logger.LogInfo("Smart Stock Wegiel: 1 coal -> 20 fire; szopy=" +
                    String.Join(",", new List<string>(coalShedIds).ToArray()));
            }
            catch (Exception ex) { coalShedIds.Clear(); Report(ex); }
        }

        private static bool LocalCoalShed(object wgo)
        {
            if (!coalReady || wgo == null) return false;
            try
            {
                EnsureCoalShedIds();
                string id = Read(wgo, "id") as string;
                if (id == null || !coalShedIds.Contains(id)) return false;
                object def = Read(wgo, "Definition");
                return def != null && (bool)Read(def, "isFuelContainer");
            }
            catch (Exception ex) { Report(ex); return false; }
        }

        private static bool LocalFuelShed(object wgo)
        {
            return LocalShed(wgo) || LocalCoalShed(wgo);
        }

        private static int LocalTargetFactor(object target, string id)
        {
            if (LocalCoalShed(target)) return id == CoalId ? FirePerCoal : 0;
            return LocalShed(target) && (id == FirewoodId || id == FuelId) ? LocalFactor(id) : 0;
        }

        private static bool CoalSurfaceCandidate(object access, object zone)
        {
            if (!coalReady || zone == null || (Read(zone, "id") as string) != "yard" || access == null) return false;
            string id = Read(access, "id") as string;
            return id != null && id.EndsWith("_TOP", StringComparison.Ordinal)
                && id.IndexOf("coal", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Match the native surface alias pattern used by the proven log path.
        // The linked storage must actually exist in the factory, be allowed to
        // hold coal, and share the exact same Item inventory root.
        private static int FactoryCoalSourceCount(object access, object zone, object coalDef, long reserve, List<object> sheds)
        {
            if (!CoalSurfaceCandidate(access, zone) || !LocalUsable(access, zone) || coalDef == null) return 0;
            object accessDef = Read(access, "Definition");
            if (accessDef == null || !(bool)Read(accessDef, "hasRefToOtherWgoInventory")) return 0;
            string reference = Read(accessDef, "refToOtherWgoInventory") as string;
            if (String.IsNullOrEmpty(reference) || (Read(access, "id") as string) != reference + "_TOP") return 0;
            object world = Read(mainGame, null, "WorldData");
            object storage = world == null ? null : getWgoById.Invoke(world, new object[]{reference});
            if (storage == null || Object.ReferenceEquals(storage, access) || (Read(storage, "id") as string) != reference ||
                (bool)localLifted.Invoke(null, new object[]{Read(storage, "UniqueId")})) return 0;
            object storageZone = Read(storage, "WorldZoneData");
            if (storageZone == null || Object.ReferenceEquals(storageZone, zone)) return 0;
            string zoneId = Read(storageZone, "id") as string;
            if (zoneId != "conveyor" && zoneId != "conveyor_storage") return 0;
            object def = Read(storage, "Definition");
            if (def == null || (bool)Read(def, "isFuelContainer")) return 0;
            object white = Read(def, "inventoryWhiteList"), black = Read(def, "inventoryBlackList");
            if (white == null || black == null || !(bool)localFilterContains.Invoke(white, new[]{coalDef}) ||
                (bool)localFilterContains.Invoke(black, new[]{coalDef})) return 0;
            object data = LocalData(access);
            if (data == null || !Object.ReferenceEquals(data, LocalData(storage))) return 0;
            if (sheds != null)
                foreach (object shed in sheds)
                    if (Object.ReferenceEquals(data, LocalData(shed))) return 0;
            return (int)Math.Max(0L, (long)LocalStored(data, CoalId) - reserve - LocalNormalReserve(storageZone, CoalId));
        }

        private static int LocalDeliverySourceCount(object wgo, object zone, object def, long reserve, List<object> sheds, bool nativeMember)
        {
            if (def == null) return 0;
            if ((Read(def, "id") as string) != CoalId)
                return LocalSourceCount(wgo, zone, def, reserve, sheds);
            if (!LocalUsable(wgo, zone)) return 0;
            if (CoalSurfaceCandidate(wgo, zone)) return FactoryCoalSourceCount(wgo, zone, def, reserve, sheds);
            object wgoDef = Read(wgo, "Definition");
            if (wgoDef == null || (bool)Read(wgoDef, "isFuelContainer")) return 0;
            // Do not bypass the native whitelist or admit a storage that has
            // become inaccessible during the walk.
            if (!nativeMember)
            {
                IEnumerable sources = Read(zone, "MultiInventoryWgoDatas") as IEnumerable;
                bool present = false;
                if (sources != null) foreach (object x in sources)
                    if (Object.ReferenceEquals(x, wgo)) { present = true; break; }
                if (!present) return 0;
            }
            return LocalSourceCount(wgo, zone, def, reserve, sheds);
        }
    }
}
