using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace GK2.SmartStock
{
    // Experimental local log restocking. This module does not change the
    // tested firewood conversion, porter routes or conveyor automation.
    public sealed partial class Plugin
    {
        private const string LogId = "wood";
        private const string FactoryLogAccessId = "wood_container_conveyor_TOP";
        private const string FactoryLogStorageId = "wood_container_conveyor";
        private static bool logsReady;
        private static ConfigEntry<bool> logsEnabled, factoryLogsEnabled;
        private static bool factoryLogsReady;
        private static MethodInfo logSceneById, logRemoveDrop, logGraphMask, logStartPath, logForceStop, logArrived;
        private static MethodInfo logGetConst, logEvalTime, logEmptyGuid, logFindView;
        private static ConstructorInfo logExpressionCtor;
        private static object logPositionDestination, logGoing, logFailed, logPicking, logDropItemKind;
        private static readonly Dictionary<string, DateTime> logBlocked = new Dictionary<string, DateTime>();
        private static readonly Dictionary<object, string> logStatus = new Dictionary<object, string>();

        private static void InitializeLocalLogs(Assembly game, Type zoneType, Type wgoType, Type guid)
        {
            logsReady = false;
            logsEnabled = self.Config.Bind("SmartStock", "Klody", true, "Lokalni dostawcy uzupelniaja zwykle sklady na klody po produkcji i opale.");
            Type scene = RequireType(game, "GameSceneData"), drop = RequireType(game, "DropData");
            Type movement = RequireType(game, "MovementComponent");
            Type graph = ((FieldInfo)RequireMember(zoneType, "navigationGraph")).FieldType;
            Type dest = movement.GetNestedType("DestinationType", All);
            Type result = movement.GetNestedType("StartPathResult", All);
            Type state = ((PropertyInfo)RequireMember(zombieType, "CaretakerState")).PropertyType;
            Type dropKind = ((PropertyInfo)RequireMember(drop, "DropType")).PropertyType;
            Type constDef = RequireType(game, "ConstDef"), expr = RequireType(game, "LazyExpression");
            Type dropView = RequireType(game, "DropView");
            logPositionDestination = Enum.Parse(dest, "Position");
            logGoing = Enum.Parse(state, "GoToInventoryToPickUpOrderItem");
            logFailed = Enum.Parse(state, "FailedToFindPath");
            logPicking = Enum.Parse(state, "PickingUpOrderItemFromInventory");
            logDropItemKind = Enum.Parse(dropKind, "Item");
            logSceneById = RequireMethod(worldType, "GetGameSceneDataById", scene, typeof(string));
            logRemoveDrop = RequireMethod(scene, "RemoveDrop", typeof(void), drop);
            logGraphMask = RequireMethod(RequireType(game, "NavigationGraphMaskUtils"), "ToGraphMask", null,
                typeof(IEnumerable<>).MakeGenericType(graph), graph);
            logStartPath = RequireMethod(movement, "StartPath", result, typeof(Vector3), logGraphMask.ReturnType,
                typeof(string), typeof(float), typeof(string), typeof(Action), dest, typeof(bool));
            logForceStop = RequireMethod(movement, "ForceStop", typeof(void));
            logArrived = RequireMethod(zombieType, "CaretakerOnPathSuccess", typeof(void));
            logGetConst = RequireMethod(constDef, "Get", constDef, typeof(string));
            logExpressionCtor = LocalCtor(expr, typeof(string));
            logEvalTime = RequireMethod(expr, "EvaluateFloat", typeof(float), wgoType);
            logEmptyGuid = RequireMethod(guid, "get_Empty", guid);
            logFindView = RequireMethod(RequireType(game, "DropSystem"), "FindDropView", dropView, drop);
            foreach (string n in new string[] { "droppedItems", "WorldZonesByProcessingPriority" }) RequireMember(scene, n);
            foreach (string n in new string[] { "Item", "UniqueId", "WorldId", "Position", "IsRemoving", "DropType" }) RequireMember(drop, n);
            foreach (string n in new string[] { "IsContainer", "IsActive", "wholeZoneRect", "MovementGraphs" }) RequireMember(zoneType, n);
            foreach (string n in new string[] { "WorldId", "Position", "MovementComponent" }) RequireMember(wgoType, n);
            foreach (string n in new string[] { "CaretakerState", "caretakerPreviousState", "caretakerCurrentTargetUniqueId",
                "caretakerCurrentMovementTargetUniqueId", "caretakerPickingUpFromInventoryTime", "caretakerPortableItem" })
                RequireMember(zombieType, n);
            RequireMember(movement, "IsMoving");
            RequireMember(constDef, "StringValue");
            RequireMember(RequireType(game, "ItemDef"), "itemSize");
            foreach (string n in new string[] { "IsDespawning", "IsTimedCollecting", "IsRiverDump" }) RequireMember(dropView, n);
            LocalPatch(RequireMethod(zombieType, "CaretakerTryMoveToCurrentTarget", typeof(void)), "LocalLogMovePrefix", null);
            logsReady = true;
            // Bind the new feature independently; the tested ground pickup
            // and firewood restocking must remain available if it fails.
            factoryLogsReady = false;
            try
            {
                factoryLogsEnabled = self.Config.Bind("SmartStock", "KlodyZFabryki", true,
                    "Po zebraniu luznych klod uzupelniaj sklad na gorze przez powierzchniowy dostep do magazynu fabryki.");
                Type wgoDef = RequireType(game, "WGODef");
                RequireMember(wgoDef, "hasRefToOtherWgoInventory");
                RequireMember(wgoDef, "refToOtherWgoInventory");
                factoryLogsReady = true;
                self.Logger.LogInfo("Smart Stock KlodyZFabryki: gotowy; zrodlo=" + FactoryLogAccessId
                    + "; magazyn=" + FactoryLogStorageId + "; wlaczony=" + factoryLogsEnabled.Value);
            }
            catch (Exception ex) { self.Logger.LogWarning("Smart Stock KlodyZFabryki NIEAKTYWNY: " + ex); }
        }

        private static void ClearLocalLogs()
        {
            logsReady = false;
            factoryLogsReady = false;
            logBlocked.Clear();
            logStatus.Clear();
        }

        private static bool IsLocalLogOrder(object order)
        {
            return order != null && LocalItemId(Read(order, "Item")) == LogId;
        }

        private static object LogDefinition()
        {
            object balance = Read(balanceType, null, "Me");
            object def = balance == null ? null : getItemDefinition.Invoke(balance, new object[] { LogId });
            // Big log cargo must be one actual item, not an arbitrary stack.
            return def != null && Int(Read(def, "stackCount")) == 1
                && Read(def, "itemSize").ToString() == "Big" ? def : null;
        }

        private static bool IsLogTarget(object wgo)
        {
            // Only ordinary local wood stocks are destinations. The shared
            // factory inventory and sawmill are never destinations of this job.
            return wgo != null && (Read(wgo, "id") as string) == "wood_container";
        }

        private static bool ProtectedLogStorage(string id)
        {
            return id != null && (id.StartsWith("wood_container", StringComparison.Ordinal)
                || id.StartsWith("sawmill_wood_container", StringComparison.Ordinal));
        }

        private static List<object> LogZoneObjects(object zone)
        {
            List<object> result = new List<object>();
            object world = Read(mainGame, null, "WorldData");
            IEnumerable ids = Read(zone, "wgoDataList") as IEnumerable;
            if (world != null && ids != null)
                foreach (object id in ids)
                {
                    object wgo = localGetWgo.Invoke(world, new object[] { id });
                    if (LocalUsable(wgo, zone)) result.Add(wgo);
                }
            return result;
        }

        private static List<object> LogProtected(object zone)
        {
            List<object> result = new List<object>();
            foreach (object wgo in LogZoneObjects(zone))
                if (ProtectedLogStorage(Read(wgo, "id") as string)) result.Add(wgo);
            return result;
        }

        // A narrowly scoped exception to the protected-stock rule. The
        // surface WGO must resolve to the real underground inventory via
        // the game's own WgoData.Inventory getter, not a copied Item list.
        private static int FactoryLogSourceCount(object access, object zone, object def, out string status)
        {
            status = "niedostepny";
            if (!factoryLogsReady || factoryLogsEnabled == null || !factoryLogsEnabled.Value)
            { status = "wylaczony"; return 0; }
            if (zone == null || (Read(zone, "id") as string) != "yard" || def == null
                || !LocalUsable(access, zone) || (Read(access, "id") as string) != FactoryLogAccessId)
                return 0;
            object accessDef = Read(access, "Definition");
            if (accessDef == null || !(bool)Read(accessDef, "hasRefToOtherWgoInventory")
                || (Read(accessDef, "refToOtherWgoInventory") as string) != FactoryLogStorageId)
            { status = "brak_poprawnego_polaczenia"; return 0; }
            object world = Read(mainGame, null, "WorldData");
            object storage = world == null ? null : getWgoById.Invoke(world, new object[] { FactoryLogStorageId });
            if (storage == null || (Read(storage, "id") as string) != FactoryLogStorageId
                || System.Object.ReferenceEquals(storage, access)
                || (bool)localLifted.Invoke(null, new object[] { Read(storage, "UniqueId") }))
            { status = "brak_magazynu_fabryki"; return 0; }
            object storageZone = Read(storage, "WorldZoneData");
            if (storageZone == null || System.Object.ReferenceEquals(storageZone, zone))
            { status = "niezgodna_strefa_magazynu"; return 0; }
            object data = LocalData(access), storageData = LocalData(storage);
            if (data == null || !System.Object.ReferenceEquals(data, storageData))
            { status = "brak_wspolnego_ekwipunku"; return 0; }
            // Never withdraw from a local destination through an alias.
            foreach (object wgo in LogZoneObjects(zone))
                if (IsLogTarget(wgo) && System.Object.ReferenceEquals(data, LocalData(wgo)))
                { status = "zrodlo_jest_celem"; return 0; }
            DateTime blocked;
            if (logBlocked.TryGetValue(LocalId(access), out blocked) && blocked > DateTime.UtcNow)
            { status = "oczekuje_na_sciezke"; return 0; }
            // Native delivery orders in both zones get a conservative
            // reservation. No fixed reserve is imposed on the factory.
            int stored = LocalStored(data, LogId);
            long reserve = LocalNormalReserve(zone, LogId) + LocalNormalReserve(storageZone, LogId);
            int available = (int)Math.Max(0L, (long)stored - reserve);
            status = "stan=" + stored + " rezerwacje=" + reserve + " dostepne=" + available;
            return available;
        }

        private static int LogInventorySourceCount(object wgo, object zone, object def, List<object> protectedStocks)
        {
            if (wgo != null && (Read(wgo, "id") as string) == FactoryLogAccessId)
            {
                string status;
                return FactoryLogSourceCount(wgo, zone, def, out status);
            }
            if (!LocalUsable(wgo, zone) || ProtectedLogStorage(Read(wgo, "id") as string)) return 0;
            object inv = Read(wgo, "Inventory");
            if (inv == null || ProtectedLogStorage(Read(inv, "ViewId") as string)) return 0;
            IEnumerable native = Read(zone, "MultiInventoryWgoDatas") as IEnumerable;
            bool present = false;
            if (native != null)
                foreach (object x in native)
                    if (System.Object.ReferenceEquals(x, wgo)) { present = true; break; }
            if (!present) return 0;
            return LocalSourceCount(wgo, zone, def, LocalNormalReserve(zone, LogId), protectedStocks);
        }

        private static object LogScene(object zombie)
        {
            object world = Read(mainGame, null, "WorldData");
            return world == null ? null : logSceneById.Invoke(world, new object[] { Read(zombie, "WorldId") });
        }

        // Match the native world-zone assignment: highest processing
        // priority first, same X/Z rectangle and active-container condition.
        private static bool DropBelongsToZone(object scene, object zone, Vector3 pos)
        {
            IEnumerable sorted = Read(scene, "WorldZonesByProcessingPriority") as IEnumerable;
            if (sorted == null) return false;
            List<object> entries = new List<object>();
            foreach (object entry in sorted) entries.Add(entry);
            Vector2 point = new Vector2(pos.x, pos.z);
            for (int i = entries.Count - 1; i >= 0; --i)
            {
                IEnumerable group = Read(entries[i], "Value") as IEnumerable;
                if (group == null) continue;
                foreach (object candidate in group)
                {
                    if (candidate == null || ((bool)Read(candidate, "IsContainer") && !(bool)Read(candidate, "IsActive"))) continue;
                    if (((Rect)Read(candidate, "wholeZoneRect")).Contains(point))
                        return System.Object.ReferenceEquals(candidate, zone);
                }
            }
            return false;
        }

        private static bool DropEligible(object drop, object scene, object zone, object zombie)
        {
            if (drop == null || scene == null || (bool)Read(drop, "IsRemoving")
                || !System.Object.Equals(Read(drop, "DropType"), logDropItemKind)
                || LocalItemCount(Read(drop, "Item"), LogId) != 1
                || (Read(drop, "WorldId") as string) != (Read(zombie, "WorldId") as string)
                || !DropBelongsToZone(scene, zone, (Vector3)Read(drop, "Position"))) return false;
            DateTime blocked;
            if (logBlocked.TryGetValue(LocalId(drop), out blocked) && blocked > DateTime.UtcNow) return false;
            object view = logFindView.Invoke(null, new object[] { drop });
            UnityEngine.Object unityView = view as UnityEngine.Object;
            if (unityView != null && ((bool)Read(view, "IsDespawning") || (bool)Read(view, "IsTimedCollecting")
                || (bool)Read(view, "IsRiverDump"))) return false;
            return true;
        }

        private static object FindLiveLogDrop(object scene, string id)
        {
            if (scene == null || String.IsNullOrEmpty(id)) return null;
            IEnumerable drops = Read(scene, "droppedItems") as IEnumerable;
            if (drops != null)
                foreach (object d in drops)
                    if (d != null && LocalId(d) == id) return d;
            return null;
        }

        private sealed class LogSource
        {
            public object Drop, Wgo;
        }

        private static LogSource FindLogSource(object zombie, object zone, object def)
        {
            object scene = LogScene(zombie);
            Vector3 from = (Vector3)Read(zombie, "Position");
            object best = null;
            float distance = Single.PositiveInfinity;
            IEnumerable drops = scene == null ? null : Read(scene, "droppedItems") as IEnumerable;
            if (drops != null)
                foreach (object d in drops)
                {
                    if (!DropEligible(d, scene, zone, zombie)) continue;
                    float dist = ((Vector3)Read(d, "Position") - from).sqrMagnitude;
                    if (dist < distance) { best = d; distance = dist; }
                }
            if (best != null) return new LogSource { Drop = best };
            // Ground logs first. Then use only the verified TOP access,
            // even if it is not included in the generic MultiInventory list.
            if (factoryLogsReady && factoryLogsEnabled != null && factoryLogsEnabled.Value
                && (Read(zone, "id") as string) == "yard")
            {
                string factoryStatus = "brak_wejscia";
                float nearest = Single.PositiveInfinity;
                object factoryAccess = null;
                foreach (object access in LogZoneObjects(zone))
                {
                    if ((Read(access, "id") as string) != FactoryLogAccessId) continue;
                    string status;
                    int count = FactoryLogSourceCount(access, zone, def, out status);
                    factoryStatus = status;
                    if (count < 1) continue;
                    float dist = ((Vector3)Read(access, "Position") - from).sqrMagnitude;
                    if (dist < nearest) { factoryAccess = access; nearest = dist; }
                }
                LogsLog(zone, "fabryka=" + factoryStatus, true);
                if (factoryAccess != null) return new LogSource { Wgo = factoryAccess };
            }
            List<object> protectedStocks = LogProtected(zone);
            IEnumerable native = Read(zone, "MultiInventoryWgoDatas") as IEnumerable;
            distance = Single.PositiveInfinity;
            if (native != null)
                foreach (object wgo in native)
                {
                    if (wgo == null || (Read(wgo, "id") as string) == FactoryLogAccessId) continue;
                    if (LogInventorySourceCount(wgo, zone, def, protectedStocks) < 1) continue;
                    float dist = ((Vector3)Read(wgo, "Position") - from).sqrMagnitude;
                    if (dist < distance) { best = wgo; distance = dist; }
                }
            return best == null ? null : new LogSource { Wgo = best };
        }

        private static void LogsLog(object zone, string msg, bool changedOnly)
        {
            if (diagnostics == null || !diagnostics.Value) return;
            if (changedOnly && zone != null)
            {
                if (logStatus.Count > 256) logStatus.Clear();
                string prev;
                if (logStatus.TryGetValue(zone, out prev) && prev == msg) return;
                logStatus[zone] = msg;
            }
            self.Logger.LogInfo("Smart Stock Klody: strefa=" + (zone == null ? "?" : Read(zone, "id") as string) + " " + msg);
        }

        private static bool LogTargetHasRoom(object target, object zone, object def)
        {
            return def != null && IsLogTarget(target) && LocalUsable(target, zone) && LocalFree(LocalData(target), def) > 0;
        }

        // Called only after vanilla jobs and fuel planning, and after the
        // shared one-extra-order-per-zone guard in LocalFindPostfix.
        private static bool TryPlanLocalLogs(object zombie, object zone)
        {
            if (!logsReady || logsEnabled == null || !logsEnabled.Value) return false;
            try
            {
                object def = LogDefinition();
                if (def == null) { LogsLog(zone, "niezgodna_definicja_wood", true); return false; }
                object target = null;
                int free = 0, current = 0;
                double bestRatio = Double.PositiveInfinity;
                List<object> seen = new List<object>();
                foreach (object wgo in LogZoneObjects(zone))
                {
                    if (!IsLogTarget(wgo)) continue;
                    object data = LocalData(wgo);
                    if (data == null || ContainsReference(seen, data)) continue;
                    seen.Add(data);
                    int f = LocalFree(data, def), c = LocalStored(data, LogId);
                    if (RefillRoom(wgo, c, f, LogId) <= 0) continue;
                    double ratio = (double)c / ((long)c + f);
                    if (ratio < bestRatio) { bestRatio = ratio; target = wgo; free = f; current = c; }
                }
                if (target == null)
                {
                    LogsLog(zone, seen.Count == 0 ? "brak_zwyklego_skladu_wood_container" : "sklady_powyzej_progu_lub_pelne", true);
                    return false;
                }
                LogSource source = FindLogSource(zombie, zone, def);
                if (source == null)
                {
                    LogsLog(zone, "brak_dostepnych_klod; wolne=" + free, true);
                    return false;
                }
                object item = localItemCtor.Invoke(new object[] { LogId, 1 });
                object order = localOrderCtor.Invoke(new object[] { Read(target, "UniqueId"), item });
                string marked = OrderMarker + System.Guid.NewGuid().ToString("D").Substring(OrderMarker.Length);
                LocalWrite(order, "uniqueId", localGuidCtor.Invoke(new object[] { marked }));
                localPlace.Invoke(zone, new object[] { order });
                if ((bool)Read(zombie, "HasCaretakerExecutingOrder"))
                {
                    localRemove.Invoke(zone, new object[] { Read(order, "UniqueId") });
                    return false;
                }
                LocalWrite(zombie, "caretakerExecutingOrder", Read(order, "UniqueId"));
                LocalWrite(order, "ExecutorUniqueId", Read(zombie, "UniqueId"));
                LogsLog(zone, "zlecenie; sklad=" + LocalId(target) + " stan=" + current + "/" + ((long)current + free)
                    + " pobierz=1 priorytet=po_produkcji_i_opale", false);
                localStart.Invoke(zombie, null);
                return true;
            }
            catch (Exception ex) { Report(ex); return (bool)Read(zombie, "HasCaretakerExecutingOrder"); }
        }

        private static bool LocalLogSourcePrefix(object zombie, object order)
        {
            try
            {
                object zone = Read(zombie, "WorldZoneData"), target = Read(order, "TargetWgoData");
                object def = logsReady ? LogDefinition() : null;
                LogSource source = zone == null || !LogTargetHasRoom(target, zone, def)
                    || !LocalEmpty(Read(zombie, "CaretakerPortableItem")) ? null : FindLogSource(zombie, zone, def);
                if (source == null) { LocalAbort(zombie); return false; }
                object from = source.Drop ?? source.Wgo;
                LocalWrite(zombie, "caretakerCurrentTargetUniqueId", Read(from, "UniqueId"));
                LogsLog(zone, "zrodlo=" + (source.Drop != null ? "ziemia" : Read(source.Wgo, "id") as string)
                    + " guid=" + LocalId(from), false);
                localMove.Invoke(zombie, null);
            }
            catch (Exception ex) { Report(ex); try { LocalAbort(zombie); } catch (Exception e) { Report(e); } }
            return false;
        }

        private static void BlockLogDrop(string id)
        {
            if (String.IsNullOrEmpty(id)) return;
            if (logBlocked.Count > 512) logBlocked.Clear();
            logBlocked[id] = DateTime.UtcNow.AddSeconds(30);
        }

        // Ground items are DropData, not WgoData. Keep the native caretaker
        // movement state, but route to the drop's real position. No teleport.
        public static bool LocalLogMovePrefix(object __instance)
        {
            object order;
            try { order = Read(__instance, "CaretakerExecutingOrder"); if (!IsLocalOrder(order) || !IsLocalLogOrder(order)) return true; }
            catch (Exception ex) { Report(ex); return true; }
            try
            {
                if (!logsReady) { LocalAbort(__instance); return false; }
                object state = Read(__instance, "CaretakerState");
                bool retry = System.Object.Equals(state, logFailed)
                    && System.Object.Equals(Read(__instance, "caretakerPreviousState"), logGoing);
                if (!System.Object.Equals(state, logGoing) && !retry) return true;
                object zone = Read(__instance, "WorldZoneData");
                object scene = LogScene(__instance);
                object guid = Read(__instance, "caretakerCurrentTargetUniqueId");
                string id = LocalGuid(guid);
                object drop = FindLiveLogDrop(scene, id);
                if (drop == null)
                {
                    // Ordinary inventory source still uses vanilla docking.
                    object world = Read(mainGame, null, "WorldData");
                    object wgo = world == null || guid == null ? null : localGetWgo.Invoke(world, new object[] { guid });
                    if (wgo != null)
                    {
                        if ((Read(wgo, "id") as string) != FactoryLogAccessId) return true;
                        // Native walking/docking is retained for TOP. If the
                        // native path fails, let another source be tried.
                        string factorySourceStatus;
                        if (retry || FactoryLogSourceCount(wgo, zone, LogDefinition(), out factorySourceStatus) < 1
                            || !LogTargetHasRoom(Read(order, "TargetWgoData"), zone, LogDefinition()))
                        {
                            if (retry) { BlockLogDrop(id); LogsLog(zone, "brak_sciezki_do_wejscia_fabryki=" + id, false); }
                            LocalAbort(__instance); return false;
                        }
                        return true;
                    }
                    LocalAbort(__instance); return false;
                }
                if (retry || !DropEligible(drop, scene, zone, __instance)
                    || !LogTargetHasRoom(Read(order, "TargetWgoData"), zone, LogDefinition()))
                {
                    BlockLogDrop(id); LocalAbort(__instance); return false;
                }
                object move = Read(__instance, "MovementComponent");
                if (move == null) { BlockLogDrop(id); LocalAbort(__instance); return false; }
                if ((bool)Read(move, "IsMoving")
                    && LocalGuid(Read(__instance, "caretakerCurrentMovementTargetUniqueId")) == id) return false;
                if ((bool)Read(move, "IsMoving")) logForceStop.Invoke(move, null);
                object mask = logGraphMask.Invoke(null, new object[] { Read(zone, "MovementGraphs"), Read(zone, "navigationGraph") });
                object result = logStartPath.Invoke(move, new object[] { Read(drop, "Position"), mask,
                    Read(__instance, "WorldId"), 1.5f, "", null, logPositionDestination, false });
                string status = result.ToString();
                if (status == "Started")
                {
                    if (System.Object.Equals(Read(__instance, "CaretakerState"), logGoing))
                        LocalWrite(__instance, "caretakerCurrentMovementTargetUniqueId", guid);
                }
                else if (status == "AlreadyAtDestinationPoint")
                {
                    LocalWrite(__instance, "caretakerCurrentMovementTargetUniqueId", logEmptyGuid.Invoke(null, null));
                    logArrived.Invoke(__instance, null);
                }
                else
                {
                    LogsLog(zone, "brak_sciezki_do_klody=" + id, false);
                    BlockLogDrop(id); LocalAbort(__instance);
                }
            }
            catch (Exception ex) { Report(ex); try { LocalAbort(__instance); } catch (Exception e) { Report(e); } }
            return false;
        }

        private static bool LocalLogPickupPrefix(object zombie, object order, float delta)
        {
            try
            {
                object zone = Read(zombie, "WorldZoneData"), target = Read(order, "TargetWgoData");
                object def = logsReady ? LogDefinition() : null;
                if (!LogTargetHasRoom(target, zone, def) || !LocalEmpty(Read(zombie, "CaretakerPortableItem")))
                { LocalAbort(zombie); return false; }
                object scene = LogScene(zombie), guid = Read(zombie, "caretakerCurrentTargetUniqueId");
                string id = LocalGuid(guid);
                object drop = FindLiveLogDrop(scene, id);
                if (drop == null)
                {
                    object world = Read(mainGame, null, "WorldData");
                    object wgo = world == null || guid == null ? null : localGetWgo.Invoke(world, new object[] { guid });
                    if (LogInventorySourceCount(wgo, zone, def, LogProtected(zone)) >= 1)
                        return true; // verified existing source: native pickup
                    LocalAbort(zombie); return false;
                }
                if (!System.Object.Equals(Read(zombie, "CaretakerState"), logPicking) || !DropEligible(drop, scene, zone, zombie))
                { LocalAbort(zombie); return false; }
                Vector3 diff = (Vector3)Read(drop, "Position") - (Vector3)Read(zombie, "Position");
                if (diff.x * diff.x + diff.z * diff.z > 0.81f || Math.Abs(diff.y) > 1.5f)
                { BlockLogDrop(id); LocalAbort(zombie); return false; }
                // Same pickup-time expression as vanilla inventory collection.
                object c = logGetConst.Invoke(null, new object[] { "zombie_caretaker_picking_up_time" });
                object expression = logExpressionCtor.Invoke(new object[] { Read(c, "StringValue") });
                float duration = (float)logEvalTime.Invoke(expression, new object[] { zombie });
                if (Single.IsNaN(duration) || Single.IsInfinity(duration) || duration < 0)
                { LocalAbort(zombie); return false; }
                float elapsed = (float)Read(zombie, "caretakerPickingUpFromInventoryTime") + Math.Max(0f, delta);
                LocalWrite(zombie, "caretakerPickingUpFromInventoryTime", elapsed);
                if (elapsed < duration) return false;
                LocalWrite(zombie, "caretakerPickingUpFromInventoryTime", 0f);

                // Transfer the exact existing one-log Item, not a fabricated
                // copy. Remove from the scene via the game's native API first.
                object cargo = Read(drop, "Item");
                try { logRemoveDrop.Invoke(scene, new object[] { drop }); }
                catch (Exception ex) { Report(ex); }
                if (FindLiveLogDrop(scene, id) != null)
                { LocalAbort(zombie); return false; }
                try { LocalWrite(zombie, "CaretakerPortableItem", cargo); }
                catch (Exception ex)
                {
                    // The native setter invokes visual listeners before
                    // writing the cargo field. Preserve the actual removed item.
                    Report(ex);
                    LocalWrite(zombie, "caretakerPortableItem", cargo);
                }
                LogsLog(zone, "pobrano_klode_z_ziemi=" + id, false);
                localStart.Invoke(zombie, null); // native delivery leg to stock
            }
            catch (Exception ex) { Report(ex); try { LocalAbort(zombie); } catch (Exception e) { Report(e); } }
            return false;
        }

        private static bool LocalLogExecutePrefix(object order, object executor, ref string message, ref bool result)
        {
            result = false;
            message = "Smart Stock: dostawa klody niedostepna";
            try
            {
                if (!logsReady || executor == null || !localExecutorType.IsInstanceOfType(executor)) return false;
                object zombie = Read(executor, "Zombie");
                if (!LocalCaretaker(zombie) || LocalId(zombie) != LocalGuid(Read(order, "ExecutorUniqueId"))
                    || LocalId(Read(zombie, "CaretakerExecutingOrder")) != LocalId(order)) return false;
                object zone = Read(zombie, "WorldZoneData"), target = Read(order, "TargetWgoData");
                if (!LogTargetHasRoom(target, zone, LogDefinition())
                    || LocalId(Read(zombie, "CaretakerCurrentTarget")) != LocalId(target)) return false;
                object cargo = Read(zombie, "CaretakerPortableItem");
                if (LocalItemCount(cargo, LogId) != 1 || LocalItemCount(Read(order, "Item"), LogId) != 1) return false;
                // Native add updates the actual cargo count. Never decrement
                // it a second time; if full, vanilla returns the carried item.
                localAdd.Invoke(Read(target, "Inventory"), new object[] { cargo, null, false });
                int remaining = LocalItemCount(cargo, LogId);
                LocalWrite(zombie, "CaretakerPortableItem", cargo);
                if (remaining != 0) return false;
                object data = LocalData(target);
                RefillRoom(target, LocalStored(data, LogId), LocalFree(data, LogDefinition()), LogId);
                LogsLog(zone, "dostarczono_klode=1 sklad=" + LocalId(target)
                    + " stan=" + LocalStored(LocalData(target), LogId), false);
                message = null;
                result = true;
            }
            catch (Exception ex) { Report(ex); }
            return false;
        }
    }
}
