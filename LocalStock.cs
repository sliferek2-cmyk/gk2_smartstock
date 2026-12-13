using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BepInEx.Configuration;

namespace GK2.SmartStock
{
    // Use real native DeliveryOrder objects and normal movement/pickup timing.
    // Marked orders are special only when assigned by this plugin.
    public sealed partial class Plugin
    {
        // firewood is the actual stack in a chest; fire is the shed's fuel unit.
        // Confirmed in-game ratio for 1.013.6: 2 firewood -> 20 fire.
        private const string FuelId = "fire";
        private const string FirewoodId = "firewood";
        private const int FirePerWood = 10;
        private const string OrderMarker = "53544f43-4b32-";
        private static bool localReady;
        private static Type localDeliveryType, localExecutorType;
        private static object localCaretakerKind;
        private static MethodInfo localFindNormal, localPlace, localRemove, localGetWgo;
        private static MethodInfo localMove, localAbortPickup, localStart, localLifted;
        private static MethodInfo localFilterContains, localAdd, localRemoveItem;
        private static ConstructorInfo localOrderCtor, localItemCtor, localGuidCtor;
        private static readonly List<MethodInfo> localPatches = new List<MethodInfo>();
        private static readonly Dictionary<object, DateTime> localNextScan = new Dictionary<object, DateTime>();
        private static readonly Dictionary<object, string> localLastStatus = new Dictionary<object, string>();
        private static readonly RefillPolicy refill = new RefillPolicy();
        private static ConfigEntry<int> fireStart, coalStart, logsStart, refillTarget;
        private static object refillWorld;

        /// <summary>Separate configurable start thresholds; shared target defaults to full.</summary>
        private static void ConfigureRefill()
        {
            fireStart = self.Config.Bind("Optymalizacja", "ProgOpalu", 50, "Rozpocznij uzupelnianie opalu ponizej tego procentu pojemnosci (1-100).");
            coalStart = self.Config.Bind("Optymalizacja", "ProgWegla", 50, "Rozpocznij uzupelnianie szopy weglowej ponizej tego procentu (1-100).");
            logsStart = self.Config.Bind("Optymalizacja", "ProgKlod", 50, "Rozpocznij uzupelnianie skladu klod ponizej tego procentu (1-100).");
            refillTarget = self.Config.Bind("Optymalizacja", "CelUzupelniania", 100, "Kontynuuj rozpoczety cykl do tej czesci pojemnosci (nie mniej niz prog).");
        }

        /// <summary>Clear per-destination decisions when loading another world.</summary>
        private static void EnsureRefillWorld()
        {
            object current = Read(mainGame, null, "WorldData");
            if (ReferenceEquals(current, refillWorld)) return;
            refillWorld = current;
            refill.Clear();
            localNextScan.Clear();
            localLastStatus.Clear();
        }

        /// <summary>Measure demand against native capacity, in destination item units.</summary>
        private static int RefillRoom(object target, int current, int free, string product)
        {
            int start = product == LogId ? logsStart.Value : product == CoalId ? coalStart.Value : fireStart.Value;
            int minimum = product == CoalId ? FirePerCoal : 1;
            return refill.Room(LocalId(target) + "|" + product, current, free, start, refillTarget.Value, minimum);
        }

        /// <summary>Store a measured destination so source discovery occurs only once it needs material.</summary>
        private sealed class FuelNeed
        {
            internal object Target;
            internal bool Coal;
            internal int Current, Room;
        }

        private static ConstructorInfo LocalCtor(Type type, params Type[] args)
        {
            ConstructorInfo c = type.GetConstructor(All, null, args, null);
            if (c == null) throw new MissingMethodException(type.FullName, ".ctor");
            return c;
        }

        private static void LocalPatch(MethodInfo original, string prefix, string postfix)
        {
            localPatches.Add(original);
            harmony.Patch(original,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(Plugin).GetMethod(prefix, All)),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(Plugin).GetMethod(postfix, All)));
        }

        private static void InitializeLocalStock(Assembly game, Type zoneType, Type wgoType)
        {
            localReady = false;
            Type guid = RequireType(game, "SGuid");
            Type order = RequireType(game, "OrderBase");
            Type executor = RequireType(game, "IOrderExecutor");
            Type itemDef = RequireType(game, "ItemDef");
            Type filter = RequireType(game, "ItemFilter");
            Type wgoDef = RequireType(game, "WGODef");
            localDeliveryType = RequireType(game, "DeliveryOrder");
            localExecutorType = RequireType(game, "ZombieCaretakerOrderExecutor");
            localCaretakerKind = Enum.Parse(RequireType(game, "ZombieType"), "Caretaker");
            localOrderCtor = LocalCtor(localDeliveryType, guid, itemType);
            localItemCtor = LocalCtor(itemType, typeof(string), typeof(int));
            localGuidCtor = LocalCtor(guid, typeof(string));
            localFindNormal = RequireMethod(zoneType, "GetOrderForCaretaker", order, zombieType);
            localPlace = RequireMethod(zoneType, "PlaceNewOrder", typeof(void), order);
            localRemove = RequireMethod(zoneType, "RemoveOrder", typeof(void), guid);
            localGetWgo = RequireMethod(worldType, "GetWgoData", wgoType, guid);
            localMove = RequireMethod(zombieType, "CaretakerTryMoveToCurrentTarget", typeof(void));
            localAbortPickup = RequireMethod(zombieType, "CaretakerAbortPickUpFromMissingInventory", typeof(void));
            localStart = RequireMethod(zombieType, "CaretakerTryStartOrderExecutionOrGoToStation", typeof(void));
            localLifted = RequireMethod(RequireType(game, "BuildMoveHelper"), "IsLifted", typeof(bool), guid);
            localFilterContains = RequireMethod(filter, "Contains", typeof(bool), itemDef);
            localAdd = RequireMethod(inventoryType, "AddItemToInventory", typeof(bool), itemType, itemType, typeof(bool));
            localRemoveItem = RequireMethod(inventoryType, "RemoveItemById", typeof(List<>).MakeGenericType(itemType),
                typeof(string), typeof(int), itemType, itemType, typeof(bool));
            RequireMember(zoneType, "id");
            RequireMember(itemDef, "id");
            foreach (string name in new string[] { "Orders", "wgoDataList", "MultiInventoryWgoDatas" })
                RequireMember(zoneType, name);
            foreach (string name in new string[] { "WorldZoneData", "UniqueId", "IsHidden", "Inventory", "Definition" })
                RequireMember(wgoType, name);
            foreach (string name in new string[] { "ZombieType", "HasCaretakerExecutingOrder", "CaretakerExecutingOrder",
                "CaretakerPortableItem", "CaretakerCurrentTarget", "caretakerExecutingOrder", "caretakerCurrentTargetUniqueId" })
                RequireMember(zombieType, name);
            foreach (string name in new string[] { "UniqueId", "uniqueId", "ExecutorUniqueId", "TargetWgoData", "Item" })
                RequireMember(order, name);
            RequireMember(guid, "Id"); RequireMember(guid, "IsEmpty");
            RequireMember(itemDef, "stackCount");
            RequireMember(itemType, "id"); RequireMember(itemType, "Count"); RequireMember(itemType, "IsEmpty");
            RequireMember(wgoDef, "inventoryWhiteList"); RequireMember(wgoDef, "inventoryBlackList");
            RequireMember(localExecutorType, "Zombie");

            // Native selection runs first; only idle local caretakers get our job.
            LocalPatch(RequireMethod(zombieType, "CaretakerTryGetNewOrder", typeof(void)), null, "LocalFindPostfix");
            LocalPatch(RequireMethod(localDeliveryType, "CanBeTakenBy", typeof(bool), zombieType), "LocalCanTakePrefix", null);
            LocalPatch(RequireMethod(localDeliveryType, "GetPriority", typeof(int)), "LocalPriorityPrefix", null);
            LocalPatch(RequireMethod(localDeliveryType, "IsStaleWorkbenchDelivery", typeof(bool)), "LocalStalePrefix", null);
            LocalPatch(RequireMethod(zombieType, "CaretakerTryMoveToNearestInventoryWithRequiredItemCountToPickUp", typeof(void)), "LocalSourcePrefix", null);
            LocalPatch(RequireMethod(zombieType, "CaretakerTryPickUpFromInventory", typeof(void), typeof(float)), "LocalPickupPrefix", null);
            LocalPatch(RequireMethod(order, "TryExecuteOrder", typeof(bool), executor, typeof(string).MakeByRefType()), "LocalExecutePrefix", null);
            LocalPatch(RequireMethod(zombieType, "CaretakerTryStopOrderExecution", typeof(void)), "LocalStopPrefix", "LocalStopPostfix");
            localReady = true;
            // Keep the tested fuel feature usable even if the new log
            // bindings cannot be resolved.
            try { InitializeLocalLogs(game, zoneType, wgoType, guid); }
            catch (Exception ex) { logsReady = false; self.Logger.LogWarning("Smart Stock Klody NIEAKTYWNY: " + ex); }
            try { InitializeLocalCoal(game, wgoType); }
            catch (Exception ex) { coalReady = false; self.Logger.LogWarning("Smart Stock Wegiel NIEAKTYWNY: " + ex); }
        }

        private static void RemoveLocalStockPatches()
        {
            localReady = false;
            foreach (MethodInfo m in localPatches)
                try { harmony.Unpatch(m, HarmonyPatchType.All, Guid); }
                catch (Exception ex) { Report(ex); }
            localPatches.Clear();
            localNextScan.Clear();
            localLastStatus.Clear();
            refill.Clear();
            refillWorld = null;
            ClearLocalLogs();
            ClearLocalCoal();
        }

        private static void LocalWrite(object obj, string name, object value)
        {
            MemberInfo m = RequireMember(obj.GetType(), name);
            FieldInfo f = m as FieldInfo;
            if (f != null) f.SetValue(obj, value);
            else ((PropertyInfo)m).SetValue(obj, value, null);
        }

        private static string LocalGuid(object guid)
        {
            return guid == null ? "" : (Read(guid, "Id") as string ?? "");
        }

        private static string LocalId(object obj)
        {
            return obj == null ? "" : LocalGuid(Read(obj, "UniqueId"));
        }

        private static bool IsLocalOrder(object order)
        {
            return order != null && localDeliveryType != null && localDeliveryType.IsInstanceOfType(order)
                && LocalId(order).StartsWith(OrderMarker, StringComparison.OrdinalIgnoreCase);
        }

        private static bool LocalUnassigned(object order)
        {
            object g = Read(order, "ExecutorUniqueId");
            return g == null || (bool)Read(g, "IsEmpty");
        }

        private static bool LocalCaretaker(object z)
        {
            return z != null && Object.Equals(Read(z, "ZombieType"), localCaretakerKind);
        }

        private static bool LocalEmpty(object item)
        {
            return item == null || (bool)Read(item, "IsEmpty");
        }

        private static string LocalItemId(object item)
        {
            return LocalEmpty(item) ? null : Read(item, "id") as string;
        }

        private static int LocalItemCount(object item, string id)
        {
            return id == null || LocalItemId(item) != id ? 0 : Math.Max(0, Int(Read(item, "Count")));
        }

        private static int LocalFactor(string id)
        {
            return id == FirewoodId ? FirePerWood : id == CoalId ? FirePerCoal : id == FuelId ? 1 : 0;
        }

        // All arithmetic is in source-item units until reaching the shed.
        // Integer division prevents spending a whole piece for a partial 10 fire.
        private static int LocalShipment(int freeFire, int available, int stack, int factor)
        {
            return factor <= 0 ? 0 : Math.Max(0, Math.Min(Math.Min(freeFire / factor, available), stack));
        }

        private static object LocalData(object wgo)
        {
            object inventory = wgo == null ? null : Read(wgo, "Inventory");
            return inventory == null ? null : Read(inventory, "Data");
        }

        private static int LocalStored(object data, string id)
        {
            return data == null || id == null ? 0 : Math.Max(0, Int(countInventory.Invoke(data, new object[] { id, null, false })));
        }

        private static int LocalStored(object data) { return LocalStored(data, FuelId); }

        private static int LocalFree(object data, object def)
        {
            return data == null || def == null ? 0 : Math.Max(0, Int(capacity.Invoke(data,
                new object[] { def, Int32.MaxValue, true, null, false })));
        }

        private static object LocalDefinition(string id)
        {
            object balance = Read(balanceType, null, "Me");
            return balance == null || LocalFactor(id) == 0 ? null : getItemDefinition.Invoke(balance, new object[] { id });
        }

        private static object LocalFuelDef() { return LocalDefinition(FuelId); }

        private static bool LocalShed(object wgo)
        {
            string id = wgo == null ? null : Read(wgo, "id") as string;
            return id != null && id.StartsWith("firewood_shed", StringComparison.Ordinal)
                && id.IndexOf("coal", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static bool LocalUsable(object wgo, object zone)
        {
            return wgo != null && zone != null
                && Object.ReferenceEquals(Read(wgo, "WorldZoneData"), zone)
                && !(bool)Read(wgo, "IsHidden")
                && !(bool)localLifted.Invoke(null, new object[] { Read(wgo, "UniqueId") });
        }

        private static List<object> LocalSheds(object zone)
        {
            List<object> sheds = new List<object>();
            object world = Read(mainGame, null, "WorldData");
            if (world == null) return sheds;
            IEnumerable ids = Read(zone, "wgoDataList") as IEnumerable;
            if (ids == null) return sheds;
            List<object> inventories = new List<object>();
            foreach (object id in ids)
            {
                object wgo = localGetWgo.Invoke(world, new object[] { id });
                if (!LocalFuelShed(wgo) || !LocalUsable(wgo, zone)) continue;
                object data = LocalData(wgo);
                if (data == null || ContainsReference(inventories, data)) continue;
                inventories.Add(data);
                sheds.Add(wgo);
            }
            return sheds;
        }

        // Reserve normal fuel orders conservatively, including those not yet claimed.
        private static long LocalNormalReserve(object zone, string id)
        {
            long sum = 0;
            IEnumerable orders = Read(zone, "Orders") as IEnumerable;
            if (orders == null) return 0;
            foreach (object o in orders)
                if (o != null && localDeliveryType.IsInstanceOfType(o) && !IsLocalOrder(o))
                    sum += LocalItemCount(Read(o, "Item"), id);
            return sum;
        }

        private static int LocalSourceCount(object wgo, object zone, object def, long reserve, List<object> sheds)
        {
            if (!LocalUsable(wgo, zone) || LocalFuelShed(wgo)) return 0;
            object inv = Read(wgo, "Inventory");
            if (inv == null) return 0;
            string view = Read(inv, "ViewId") as string;
            if (view != null && view.StartsWith("firewood_shed", StringComparison.Ordinal)) return 0;
            object data = Read(inv, "Data");
            if (data == null) return 0;
            if (sheds != null)
                foreach (object shed in sheds)
                    if (Object.ReferenceEquals(data, LocalData(shed))) return 0;
            object wgoDef = Read(wgo, "Definition");
            if (wgoDef == null) return 0;
            object white = Read(wgoDef, "inventoryWhiteList"), black = Read(wgoDef, "inventoryBlackList");
            if (white == null || black == null
                || !(bool)localFilterContains.Invoke(white, new object[] { def })
                || (bool)localFilterContains.Invoke(black, new object[] { def })) return 0;
            return (int)Math.Max(0L, (long)LocalStored(data, Read(def, "id") as string) - reserve);
        }

        private static object LocalBestSource(object zone, object def, List<object> sheds, int required, out int available)
        {
            available = 0;
            object best = null;
            IEnumerable sources = Read(zone, "MultiInventoryWgoDatas") as IEnumerable;
            if (sources == null || def == null) return null;
            string id = Read(def, "id") as string;
            long reserve = LocalNormalReserve(zone, id);
            foreach (object source in sources)
            {
                if (id == CoalId && CoalSurfaceCandidate(source, zone)) continue;
                int count = LocalDeliverySourceCount(source, zone, def, reserve, sheds, true);
                if (count < required || count <= available) continue;
                best = source;
                available = count;
            }
            // Prefer ordinary local chests. A verified surface access is a fallback,
            // just as for logs; never open a distant factory inventory directly.
            if (best == null && id == CoalId)
                foreach (object source in LogZoneObjects(zone))
                {
                    if (!CoalSurfaceCandidate(source, zone)) continue;
                    int count = FactoryCoalSourceCount(source, zone, def, reserve, sheds);
                    if (count < required || count <= available) continue;
                    best = source; available = count;
                }
            return best;
        }

        private static void LocalLog(object zone, string msg, bool changedOnly)
        {
            if (diagnostics == null || !diagnostics.Value) return;
            if (changedOnly && zone != null)
            {
                string prev;
                if (localLastStatus.TryGetValue(zone, out prev) && prev == msg) return;
                localLastStatus[zone] = msg;
            }
            self.Logger.LogInfo("Smart Stock Caretaker: strefa=" + (zone == null ? "?" : Read(zone, "id") as string) + " " + msg);
        }

        // Diagnostics also inspect chest objects not exposed by the native
        // MultiInventory list, but never override the game's accessibility rules.
        private static string LocalSourceSummary(object zone, List<object> sheds)
        {
            List<object> seen = new List<object>();
            List<string> lines = new List<string>();
            List<object> native = new List<object>();
            IEnumerable list = Read(zone, "MultiInventoryWgoDatas") as IEnumerable;
            if (list != null) foreach (object wgo in list) if (wgo != null) native.Add(wgo);
            List<object> all = new List<object>(native);
            object world = Read(mainGame, null, "WorldData");
            IEnumerable ids = Read(zone, "wgoDataList") as IEnumerable;
            if (world != null && ids != null)
                foreach (object id in ids)
                {
                    object wgo = localGetWgo.Invoke(world, new object[] { id });
                    string name = wgo == null ? null : Read(wgo, "id") as string;
                    if (name != null && name.StartsWith("chest", StringComparison.Ordinal)
                        && !ContainsReference(all, wgo)) all.Add(wgo);
                }
            foreach (object wgo in all)
            {
                if (wgo == null || LocalFuelShed(wgo)) continue;
                object data = LocalData(wgo);
                if (data == null || ContainsReference(seen, data)) continue;
                bool shedAlias = false;
                foreach (object shed in sheds) if (Object.ReferenceEquals(data, LocalData(shed))) shedAlias = true;
                if (shedAlias) continue;
                seen.Add(data);
                lines.Add((Read(wgo, "id") as string) + "[" + LocalId(wgo) + "]:firewood="
                    + LocalStored(data, FirewoodId) + ",fire=" + LocalStored(data, FuelId)
                    + ",coal=" + LocalStored(data, CoalId)
                    + ",wspolny=" + (ContainsReference(native, wgo) ? "tak" : "nie"));
            }
            return String.Join("; ", lines.ToArray());
        }

        // One custom job per zone in this test build. Native orders themselves
        // reserve the shipment; stale assignments are removed before new work.
        private static bool LocalZoneBusy(object zone)
        {
            bool busy = false;
            List<object> abandoned = new List<object>();
            IEnumerable orders = Read(zone, "Orders") as IEnumerable;
            if (orders == null) return true;
            object system = Read(mainGame, null, "ZombieSystemData");
            if (system == null) return true;
            foreach (object o in orders)
            {
                if (!IsLocalOrder(o)) continue;
                object owner = LocalUnassigned(o) ? null : getZombie.Invoke(system, new object[] { Read(o, "ExecutorUniqueId") });
                if (owner == null || LocalId(Read(owner, "CaretakerExecutingOrder")) != LocalId(o))
                    abandoned.Add(Read(o, "UniqueId"));
                else busy = true;
            }
            foreach (object id in abandoned) localRemove.Invoke(zone, new object[] { id });
            return busy;
        }

        public static void LocalFindPostfix(object __instance)
        {
            if (!localReady || !AnyLimitEnabled()) return;
            try
            {
                if (!LocalCaretaker(__instance) || Read(__instance, "AttachedWgoData") == null) return;
                object zone = Read(__instance, "WorldZoneData");
                if (zone == null) return;
                if ((bool)Read(__instance, "HasCaretakerExecutingOrder"))
                {
                    if (AnyLimitEnabled() && !IsLocalOrder(Read(__instance, "CaretakerExecutingOrder")))
                        LocalLog(zone, "priorytet=produkcja; zwykle_zlecenie", true);
                    return;
                }
                EnsureRefillWorld();
                DateTime now = DateTime.UtcNow, next;
                if (localNextScan.TryGetValue(zone, out next) && now < next) return;
                if (localNextScan.Count > 256) { localNextScan.Clear(); localLastStatus.Clear(); }
                localNextScan[zone] = now.AddSeconds(3);
                if (LocalZoneBusy(zone) || !AnyLimitEnabled()) return;
                if (!LocalEmpty(Read(__instance, "CaretakerPortableItem"))) return;
                // The original method already searched; avoid stealing any job
                // which was assigned and immediately released during that call.
                if (localFindNormal.Invoke(zone, new object[] { __instance }) != null)
                {
                    LocalLog(zone, "oczekuje_na_zlecenia_produkcyjne", true);
                    return;
                }
                object def = LocalFuelDef(), woodDef = LocalDefinition(FirewoodId);
                if (def == null || woodDef == null) return;
                List<object> sheds = LocalSheds(zone);
                // Measure destination demand before scanning sources. Preserve all sheds
                // in the protected-source list, even those above the refill threshold.
                var needs = new List<FuelNeed>();
                bool needsWood = false, needsCoal = false;
                int maxFree = 0;
                foreach (object shed in sheds)
                {
                    object data = LocalData(shed);
                    int f = LocalFree(data, def), c = LocalStored(data);
                    maxFree = Math.Max(maxFree, f);
                    bool coal = LocalCoalShed(shed);
                    if (coal && !CoalEnabled()) continue;
                    int room = RefillRoom(shed, c, f, coal ? CoalId : FuelId);
                    if (room <= 0) continue;
                    needs.Add(new FuelNeed { Target = shed, Coal = coal, Current = c, Room = room });
                    if (coal) needsCoal = true; else needsWood = true;
                }
                int woodAvailable = 0, fireAvailable = 0;
                object woodSource = null, fireSource = null;
                int woodStack = 0, fireStack = 0;
                if (needsWood)
                {
                    woodSource = LocalBestSource(zone, woodDef, sheds, 1, out woodAvailable);
                    fireSource = LocalBestSource(zone, def, sheds, 1, out fireAvailable);
                    woodStack = Int(Read(woodDef, "stackCount"));
                    fireStack = Int(Read(def, "stackCount"));
                }
                object coalSource = null;
                int coalAvailable = 0, coalStack = 0;
                if (needsCoal)
                {
                    object coalDef = LocalDefinition(CoalId);
                    if (coalDef != null)
                    {
                        coalStack = Int(Read(coalDef, "stackCount"));
                        coalSource = LocalBestSource(zone, coalDef, sheds, 1, out coalAvailable);
                    }
                }
                object target = null;
                string inputId = null;
                int free = 0, current = 0, amount = 0, factor = 0;
                double ratio = Double.PositiveInfinity;
                foreach (FuelNeed need in needs)
                {
                    object shed = need.Target;
                    int f = need.Room, c = need.Current;
                    bool coalShed = need.Coal;
                    int woodAmount = coalShed || woodSource == null ? 0 : LocalShipment(f, woodAvailable, woodStack, FirePerWood);
                    int fireAmount = coalShed || fireSource == null ? 0 : LocalShipment(f, fireAvailable, fireStack, 1);
                    int coalAmount = !coalShed || coalSource == null ? 0 : LocalShipment(f, coalAvailable, coalStack, FirePerCoal);
                    if (woodAmount <= 0 && fireAmount <= 0 && coalAmount <= 0) continue;
                    double fillRatio = (double)c / ((long)c + LocalFree(LocalData(shed), def));
                    if (fillRatio >= ratio) continue;
                    ratio = fillRatio; target = shed; free = f; current = c;
                    inputId = coalShed ? CoalId : woodAmount > 0 ? FirewoodId : FuelId;
                    amount = coalShed ? coalAmount : woodAmount > 0 ? woodAmount : fireAmount;
                    factor = LocalTargetFactor(shed, inputId);
                }
                if (target == null)
                {
                    // Production is already checked above. Keep the existing
                    // firewood priority, then offer a log shipment.
                    if (TryPlanLocalLogs(__instance, zone)) return;
                    // A quiet zone or one without a usable source needs no 3 s source retry.
                    localNextScan[zone] = now.AddSeconds(10);
                    if (needs.Count == 0 && sheds.Count > 0) LocalLog(zone, "szopy_powyzej_progu_lub_pelne", true);
                    else if (sheds.Count == 0) LocalLog(zone, "brak_szop_w_strefie", true);
                    else if (maxFree == 0) LocalLog(zone, "szopy_pelne", true);
                    else if (woodSource != null && maxFree < FirePerWood && fireSource == null)
                        LocalLog(zone, "za_malo_miejsca_na_jedna_sztuke_opalu; wolne=" + maxFree, true);
                    else if (diagnostics != null && diagnostics.Value)
                        LocalLog(zone, "brak_dostepnego_opalu; wolne=" + maxFree
                            + " rezerwacje_firewood=" + LocalNormalReserve(zone, FirewoodId)
                            + " rezerwacje_fire=" + LocalNormalReserve(zone, FuelId)
                            + " rezerwacje_coal=" + LocalNormalReserve(zone, CoalId)
                            + " magazyny: " + LocalSourceSummary(zone, sheds), true);
                    return;
                }
                object item = localItemCtor.Invoke(new object[] { inputId, amount });
                object order = localOrderCtor.Invoke(new object[] { Read(target, "UniqueId"), item });
                string marked = OrderMarker + System.Guid.NewGuid().ToString("D").Substring(OrderMarker.Length);
                LocalWrite(order, "uniqueId", localGuidCtor.Invoke(new object[] { marked }));
                localPlace.Invoke(zone, new object[] { order });
                if ((bool)Read(__instance, "HasCaretakerExecutingOrder"))
                {
                    localRemove.Invoke(zone, new object[] { Read(order, "UniqueId") });
                    return;
                }
                // Same field/property assignment and start method as vanilla.
                LocalWrite(__instance, "caretakerExecutingOrder", Read(order, "UniqueId"));
                LocalWrite(order, "ExecutorUniqueId", Read(__instance, "UniqueId"));
                LocalLog(zone, "zlecenie; zombie=" + LocalId(__instance) + " szopa=" + LocalId(target)
                    + " stan=" + current + "/" + ((long)current + free) + " wolne=" + free
                    + " towar=" + inputId + " pobierz=" + amount + " uzupelnij_fire=" + ((long)amount * factor)
                    + " priorytet=po_produkcji", false);
                localStart.Invoke(__instance, null);
            }
            catch (Exception ex) { Report(ex); }
        }

        public static bool LocalCanTakePrefix(object __instance, ref bool __result)
        {
            if (!IsLocalOrder(__instance)) return true;
            __result = false;
            return false;
        }

        public static bool LocalPriorityPrefix(object __instance, ref int __result)
        {
            if (!IsLocalOrder(__instance)) return true;
            __result = Int32.MinValue;
            return false;
        }

        public static bool LocalStalePrefix(object __instance, ref bool __result)
        {
            if (!IsLocalOrder(__instance)) return true;
            __result = LocalUnassigned(__instance);
            return false;
        }

        private static void LocalAbort(object zombie)
        {
            // Original abort returns carried goods through the native inventory path.
            localAbortPickup.Invoke(zombie, null);
        }

        // Select an eligible real source. The native pickup timer and native
        // RemoveItemById remain responsible for collecting the shipment.
        public static bool LocalSourcePrefix(object __instance)
        {
            object order;
            try { order = Read(__instance, "CaretakerExecutingOrder"); if (!IsLocalOrder(order)) return true; }
            catch (Exception ex) { Report(ex); return true; }
            if (IsLocalLogOrder(order)) return LocalLogSourcePrefix(__instance, order);
            try
            {
                object zone = Read(__instance, "WorldZoneData"), target = Read(order, "TargetWgoData"), def = LocalFuelDef();
                object requestedItem = Read(order, "Item");
                string id = LocalItemId(requestedItem);
                int factor = LocalTargetFactor(target, id), requested = LocalItemCount(requestedItem, id);
                object sourceDef = LocalDefinition(id);
                int need = requested - LocalItemCount(Read(__instance, "CaretakerPortableItem"), id);
                int available;
                object source = zone == null || def == null || sourceDef == null || factor <= 0 || need <= 0
                    || !LocalUsable(target, zone)
                    || LocalFree(LocalData(target), def) < (long)requested * factor
                    ? null : LocalBestSource(zone, sourceDef, LocalSheds(zone), need, out available);
                if (source == null)
                {
                    LocalLog(zone, "anulowano: brak zrodla lub miejsca w szopie", false);
                    LocalAbort(__instance);
                    return false;
                }
                LocalWrite(__instance, "caretakerCurrentTargetUniqueId", Read(source, "UniqueId"));
                LocalLog(zone, "zrodlo=" + (Read(source, "id") as string) + " guid=" + LocalId(source) + " towar=" + id + " pobierz=" + need, false);
                localMove.Invoke(__instance, null);
            }
            catch (Exception ex)
            {
                Report(ex);
                try { LocalAbort(__instance); } catch (Exception abortEx) { Report(abortEx); }
            }
            return false;
        }

        // Recheck at pickup, so a player or production job may consume the
        // reserved material or fill/remove the target while the zombie walks.
        public static bool LocalPickupPrefix(object __instance, float __0)
        {
            object order;
            try { order = Read(__instance, "CaretakerExecutingOrder"); if (!IsLocalOrder(order)) return true; }
            catch (Exception ex) { Report(ex); return true; }
            if (IsLocalLogOrder(order)) return LocalLogPickupPrefix(__instance, order, __0);
            try
            {
                object zone = Read(__instance, "WorldZoneData"), target = Read(order, "TargetWgoData"), def = LocalFuelDef();
                object source = Read(__instance, "CaretakerCurrentTarget"), cargo = Read(__instance, "CaretakerPortableItem");
                object requestedItem = Read(order, "Item");
                string id = LocalItemId(requestedItem);
                int factor = LocalTargetFactor(target, id), requested = LocalItemCount(requestedItem, id);
                object sourceDef = LocalDefinition(id);
                int need = requested - LocalItemCount(cargo, id);
                if (zone != null && def != null && sourceDef != null && factor > 0 && requested > 0 && need > 0
                    && (LocalEmpty(cargo) || LocalItemCount(cargo, id) > 0)
                    && LocalUsable(target, zone)
                    && LocalFree(LocalData(target), def) >= (long)requested * factor
                    && source != null && !Object.ReferenceEquals(LocalData(source), LocalData(target))
                    && LocalDeliverySourceCount(source, zone, sourceDef, LocalNormalReserve(zone, id), LocalSheds(zone), false) >= need)
                    return true; // actual native pickup, not an instant transfer
                LocalLog(zone, "anulowano_pobranie: stan zrodla lub celu zmienil sie", false);
                LocalAbort(__instance);
            }
            catch (Exception ex)
            {
                Report(ex);
                try { LocalAbort(__instance); } catch (Exception abortEx) { Report(abortEx); }
            }
            return false;
        }

        // Convert only a real carried piece, at the actual destination.
        // Debit it before the native insertion, so an exception cannot create
        // fuel without consuming the piece. Capacity is checked per piece.
        // If native insertion is unexpectedly partial, undo the partial fire
        // and refund the piece only after confirming the rollback.
        private static int LocalConvertFuel(object inv, object data, object cargo, object fireDef, string inputId, int factor)
        {
            int converted = 0;
            while (LocalItemCount(cargo, inputId) > 0 && LocalFree(data, fireDef) >= factor)
            {
                int before = LocalItemCount(cargo, inputId);
                int storedBefore = LocalStored(data);
                object output = localItemCtor.Invoke(new object[] { FuelId, factor });
                LocalWrite(cargo, "Count", before - 1);
                bool threw = false;
                try { localAdd.Invoke(inv, new object[] { output, null, false }); }
                catch (Exception ex) { threw = true; Report(ex); }
                int added;
                try
                {
                    int remaining = Math.Max(0, Math.Min(factor, Int(Read(output, "Count"))));
                    int delta = Math.Max(0, Math.Min(factor, LocalStored(data) - storedBefore));
                    // Native AddItemToInventory updates output.Count before
                    // notifying inventory listeners. For an exception, the
                    // destination delta may be the only indication of progress.
                    added = threw ? Math.Max(factor - remaining, delta) : factor - remaining;
                    if (added == factor)
                    {
                        converted += factor;
                        if (threw) break;
                        continue;
                    }
                    if (added > 0)
                    {
                        localRemoveItem.Invoke(inv, new object[] { FuelId, added, null, null, false });
                    }
                    if (LocalStored(data) == storedBefore && (!threw || added > 0))
                    {
                        LocalWrite(cargo, "Count", before);
                    }
                    else
                    {
                        self.Logger.LogError("Smart Stock: niepewny rozladunek; zatrzymano konwersje bez zwrotu sztuki, aby nie dublowac opalu.");
                    }
                }
                catch (Exception ex) { Report(ex); }
                break;
            }
            return converted;
        }

        // Native delivery completion calls OrderBase.TryExecuteOrder, then
        // releases the order and returns leftover cargo to inventory.
        public static bool LocalExecutePrefix(object __instance, object __0, ref string __1, ref bool __result)
        {
            if (!IsLocalOrder(__instance)) return true;
            if (IsLocalLogOrder(__instance)) return LocalLogExecutePrefix(__instance, __0, ref __1, ref __result);
            __result = false;
            __1 = "Smart Stock: dostawa niedostepna";
            try
            {
                if (__0 == null || !localExecutorType.IsInstanceOfType(__0)) return false;
                object zombie = Read(__0, "Zombie");
                if (!LocalCaretaker(zombie) || LocalId(zombie) != LocalGuid(Read(__instance, "ExecutorUniqueId"))
                    || LocalId(Read(zombie, "CaretakerExecutingOrder")) != LocalId(__instance)) return false;
                object zone = Read(zombie, "WorldZoneData"), target = Read(__instance, "TargetWgoData"), def = LocalFuelDef();
                if (!LocalFuelShed(target) || !LocalUsable(target, zone) || def == null
                    || LocalId(Read(zombie, "CaretakerCurrentTarget")) != LocalId(target)) return false;
                object cargo = Read(zombie, "CaretakerPortableItem"), requestedItem = Read(__instance, "Item");
                string id = LocalItemId(requestedItem);
                int factor = LocalTargetFactor(target, id), before = LocalItemCount(cargo, id), requested = LocalItemCount(requestedItem, id);
                object data = LocalData(target);
                if (factor <= 0 || before <= 0 || before != requested || LocalFree(data, def) < factor) return false;
                object inv = Read(target, "Inventory");
                if (inv == null || data == null) return false;
                int moved;
                if (id == FirewoodId || id == CoalId)
                {
                    // Use the exact same debit, insert and rollback path for both fuels.
                    moved = LocalConvertFuel(inv, data, cargo, def, id, factor);
                }
                else
                {
                    // Direct fire uses the same native transfer as v0.1.1.
                    localAdd.Invoke(inv, new object[] { cargo, null, false });
                    moved = before - LocalItemCount(cargo, id);
                }
                int after = LocalItemCount(cargo, id);
                LocalWrite(zombie, "CaretakerPortableItem", cargo);
                if (moved <= 0) return false;
                // Close the cycle immediately after the final physical delivery.
                RefillRoom(target, LocalStored(data), LocalFree(data, def), id == CoalId ? CoalId : FuelId);
                LocalLog(zone, "dostarczono_fire=" + moved + " towar=" + id + " zuzyto=" + (before - after)
                    + " pozostalo_w_ladunku=" + after + " szopa=" + LocalId(target) + " stan=" + LocalStored(data), false);
                __1 = null;
                __result = true;
            }
            catch (Exception ex) { Report(ex); }
            return false;
        }

        public static void LocalStopPrefix(object __instance, out object __state)
        {
            __state = null;
            try
            {
                object o = Read(__instance, "CaretakerExecutingOrder");
                if (IsLocalOrder(o)) __state = o;
            }
            catch (Exception ex) { Report(ex); }
        }

        public static void LocalStopPostfix(object __instance, object __state)
        {
            if (__state == null) return;
            try
            {
                object zone = Read(__instance, "WorldZoneData");
                if (zone != null) localRemove.Invoke(zone, new object[] { Read(__state, "UniqueId") });
            }
            catch (Exception ex) { Report(ex); }
        }
    }
}
