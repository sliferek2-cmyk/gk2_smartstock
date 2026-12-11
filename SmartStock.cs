using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;

namespace GK2.SmartStock
{
    // Independent stock-control plugin; no order calculation or dependency on Smart Porters.
    public sealed partial class Plugin
    {
        private static ConfigEntry<bool> stockEnabled;
        private static bool stockReady;
        private static Type balanceType;
        private static MethodInfo getStationDefinition, getItemDefinition, getWgoById, capacity;
        private static ConstructorInfo multiInventoryCtor;
        private static readonly Dictionary<string, string> lastStockDecision = new Dictionary<string, string>();

        private static bool AnyLimitEnabled()
        {
            return stockReady && stockEnabled != null && stockEnabled.Value;
        }

        // Match the native unloading path: resolve the same PorterStationDef and
        // either its customTargets or the same zone MultiInventory constructor.
        private static void InitializeStock(Assembly game, Type zoneType, Type wgoType)
        {
            stockReady = false;
            try
            {
                balanceType = RequireType(game, "GameBalance");
                Type stationDefType = RequireType(game, "PorterStationDef");
                Type itemDefType = RequireType(game, "ItemDef");
                Type multiType = RequireType(game, "MultiInventory");
                RequireMember(balanceType, "Me");
                RequireMember(stationDefType, "targetWorldZone");
                RequireMember(stationDefType, "customTargets");
                RequireMember(wgoType, "Inventory");
                RequireMember(inventoryType, "ViewId");
                RequireMember(multiType, "inventoryList");

                MethodInfo definitionLookup = null;
                for (Type t = balanceType; t != null && definitionLookup == null; t = t.BaseType)
                {
                    foreach (MethodInfo m in t.GetMethods(All | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name != "GetData" || m.IsStatic || !m.IsGenericMethodDefinition ||
                            m.GetGenericArguments().Length != 1) continue;
                        ParameterInfo[] p = m.GetParameters();
                        if (p.Length == 1 && p[0].ParameterType == typeof(string) &&
                            m.ReturnType == m.GetGenericArguments()[0])
                        {
                            definitionLookup = m;
                            break;
                        }
                    }
                }
                if (definitionLookup == null) throw new MissingMethodException("GameBalanceBase.GetData<T>(string)");
                getStationDefinition = definitionLookup.MakeGenericMethod(stationDefType);
                getItemDefinition = definitionLookup.MakeGenericMethod(itemDefType);
                getWgoById = RequireMethod(worldType, "GetWgoData", wgoType, typeof(string));
                capacity = RequireMethod(itemType, "CanAddItemCountToInventory", typeof(int),
                                         itemDefType, typeof(int), typeof(bool), itemType, typeof(bool));
                multiInventoryCtor = multiType.GetConstructor(All, null,
                    new Type[] { zoneType, wgoType, typeof(bool) }, null);
                if (multiInventoryCtor == null) throw new MissingMethodException("MultiInventory(WorldZoneData,WgoData,bool)");
                stockReady = true;
            }
            catch (Exception ex)
            {
                // Disable only this plugin when the expected game API is unavailable.
                self.Logger.LogWarning("Smart Stock NIEAKTYWNY: " + ex);
            }
        }

        private sealed class StockRoute
        {
            public readonly List<object> Inventories = new List<object>();
            public bool HasFirewoodShed;
        }

        private static bool ContainsReference(List<object> list, object item)
        {
            foreach (object x in list) if (Object.ReferenceEquals(x, item)) return true;
            return false;
        }

        private static void AddStockInventory(StockRoute route, object inv, string targetId)
        {
            if (inv == null) return;
            object data = Read(inv, "Data");
            if (data == null) return;
            string view = Read(inv, "ViewId") as string;
            if ((view != null && view.StartsWith("firewood_shed", StringComparison.Ordinal)) ||
                (targetId != null && targetId.StartsWith("firewood_shed", StringComparison.Ordinal)))
                route.HasFirewoodShed = true;
            // A linked WGO can refer to the same Item inventory (e.g. top access
            // to a factory storage). Never count that capacity twice.
            if (!ContainsReference(route.Inventories, data)) route.Inventories.Add(data);
        }

        private static StockRoute ResolveStockRoute(object world, object balance, string stationId)
        {
            if (String.IsNullOrEmpty(stationId)) return null;
            object def = getStationDefinition.Invoke(balance, new object[] { stationId });
            if (def == null) return null;
            StockRoute route = new StockRoute();
            IList targets = Read(def, "customTargets") as IList;
            if (targets == null) throw new InvalidOperationException("Brak customTargets.");
            if (targets.Count > 0)
            {
                foreach (string target in targets)
                {
                    object wgo = getWgoById.Invoke(world, new object[] { target });
                    if (wgo != null) AddStockInventory(route, Read(wgo, "Inventory"), target);
                }
            }
            else
            {
                string zoneId = Read(def, "targetWorldZone") as string;
                if (String.IsNullOrEmpty(zoneId)) return route;
                object zone = zoneById.Invoke(world, new object[] { zoneId });
                if (zone == null) return route;
                object multi = multiInventoryCtor.Invoke(new object[] { zone, null, false });
                IEnumerable list = Read(multi, "inventoryList") as IEnumerable;
                if (list == null) throw new InvalidOperationException("Brak inventoryList.");
                foreach (object inv in list) AddStockInventory(route, inv, null);
            }
            return route;
        }

        private static string StockStationId(object zombie)
        {
            if (zombie == null) return null;
            object station = Read(zombie, "AttachedWgoData");
            return station == null ? null : Read(station, "id") as string;
        }

        private static bool Overlaps(StockRoute a, StockRoute b)
        {
            if (a == null || b == null) return false;
            foreach (object inv in a.Inventories)
                if (ContainsReference(b.Inventories, inv)) return true;
            return false;
        }

        private static long CarriedCount(object zombie, string id)
        {
            if (zombie == null) return 0;
            object inv = Read(zombie, "porterInventory");
            if (inv == null) return 0;
            object data = Read(inv, "Data");
            return data == null ? 0 : Math.Max(0, Int(countInventory.Invoke(data, new object[] { id, null, false })));
        }

        private static long ReservedStock(object zombie, object world, object balance, string id, StockRoute target)
        {
            // Include the current porter even if absent from the scene list:
            // the game may call us repeatedly while filling its backpack.
            long reserved = CarriedCount(zombie, id);
            List<object> seen = new List<object>();
            seen.Add(zombie);
            object system = Read(mainGame, null, "ZombieSystemData");
            if (system == null) throw new InvalidOperationException("Brak danych zombie.");
            IEnumerable ids = Read(system, "zombieOnSceneWgoIds") as IEnumerable;
            if (ids == null) throw new InvalidOperationException("Brak listy zombie.");
            foreach (object guid in ids)
            {
                object other = getZombie.Invoke(system, new object[] { guid });
                if (other == null || ContainsReference(seen, other)) continue;
                seen.Add(other);
                long carried = CarriedCount(other, id);
                if (carried <= 0) continue;
                string otherStation = StockStationId(other);
                // Only real porter stations have a native PorterStationDef.
                if (String.IsNullOrEmpty(otherStation) ||
                    !otherStation.StartsWith("porter_station", StringComparison.Ordinal)) continue;
                StockRoute otherRoute = ResolveStockRoute(world, balance, otherStation);
                // Conservatively reserve the entire cargo when target sets
                // overlap; separate yard and factory destinations do not compete.
                if (Overlaps(target, otherRoute)) reserved += carried;
            }
            return reserved;
        }

        private static int StockAllowance(int available, long free, long reserved)
        {
            return (int)Math.Min(Math.Max(0, available), Math.Max(0L, free - Math.Max(0L, reserved)));
        }

        private static int LimitWoodStock(int original, object zombie, string id)
        {
            if (!stockReady || stockEnabled == null || !stockEnabled.Value || original <= 0 ||
                (id != "wood" && id != "fire")) return original;
            string stationId = null;
            bool scoped = false;
            try
            {
                stationId = StockStationId(zombie);
                if (String.IsNullOrEmpty(stationId) || stationId == FactoryStation ||
                    !stationId.StartsWith("porter_station", StringComparison.Ordinal))
                    return original;
                // The inspected save has two native wood routes from the sawmill.
                // Firewood is a distinct item; only an existing route to a shed
                // is eligible. We do not invent a delivery route or create fuel.
                bool sawmillWood = id == "wood" && (stationId == "porter_station_sawmill" || stationId == "porter_station_sawmill_2");
                if (id == "wood" && !sawmillWood) return original;
                scoped = sawmillWood;
                object world = Read(mainGame, null, "WorldData");
                object balance = Read(balanceType, null, "Me");
                if (world == null || balance == null) return scoped ? 0 : original;
                StockRoute target = ResolveStockRoute(world, balance, stationId);
                if (id == "fire")
                {
                    if (target == null || !target.HasFirewoodShed) return original;
                    scoped = true;
                }
                if (target == null) throw new InvalidOperationException("Brak definicji trasy " + stationId);
                object itemDef = getItemDefinition.Invoke(balance, new object[] { id });
                if (itemDef == null) throw new InvalidOperationException("Brak definicji " + id);

                long free = 0;
                foreach (object inv in target.Inventories)
                {
                    // Same native capacity query as unloading. Accounts for item
                    // stack size, filters, partial stacks, occupied/empty slots.
                    // Read-only: no real item is created, moved, or inserted.
                    free += Math.Max(0, Int(capacity.Invoke(inv, new object[] { itemDef, Int32.MaxValue, true, null, false })));
                }
                long reserved = free > 0 ? ReservedStock(zombie, world, balance, id, target) : 0;
                int send = StockAllowance(original, free, reserved);
                if (diagnostics != null && diagnostics.Value)
                {
                    string key = stationId + "|" + id;
                    string msg = "Smart Stock: stacja=" + stationId + " towar=" + id +
                        " wolne=" + free + " w_drodze=" + reserved + " dostepne=" + original + " wyslij=" + send;
                    string prev;
                    if (!lastStockDecision.TryGetValue(key, out prev) || prev != msg)
                    {
                        lastStockDecision[key] = msg;
                        self.Logger.LogInfo(msg);
                    }
                }
                return send;
            }
            catch (Exception ex)
            {
                Report(ex);
                // Do not change unrelated routes; a known stock route waits
                // instead of collecting excess cargo when its capacity is unknown.
                return scoped ? 0 : original;
            }
        }
    }
}
