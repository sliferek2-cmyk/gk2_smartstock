using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace GK2.SmartStock
{
    public sealed partial class Plugin
    {
        private static ConfigEntry<bool> marbleEnabled;
        private static ConfigEntry<int> marbleThreshold;
        private static bool marbleReady;
        private static MethodInfo marbleArrival, marbleNativeUnload, marbleGetWgo, marbleLifted, marbleFilter;
        private static MethodInfo marbleGetFlag, marbleStartPath, marbleGetPoint, marbleCheckDeparture;
        private static FieldInfo marbleInventoryList;
        private static object marbleGraph, marblePosition, marbleWorld;
        private static readonly RefillPolicy marbleRefill = new RefillPolicy();
        private static readonly Dictionary<string, DateTime> marbleRetry = new Dictionary<string, DateTime>();
        private static readonly Dictionary<string, string> marbleMessages = new Dictionary<string, string>();

        /// <summary>Read-only view of a verified factory inventory and its access in the native destination zone.</summary>
        private sealed class MarbleTarget
        {
            internal object Storage, Inventory, Data, Definition;
            internal string Key, Item;
        }

        /// <summary>Resolve all version-specific APIs before installing the independent marble hooks.</summary>
        private static void InitializeMarble(Assembly game, Type zoneType, Type wgoType)
        {
            marbleEnabled = self.Config.Bind("SmartStock", "MarmurFabryka", true, "Uzupelnianie skladu marmuru fabryki natywnymi tragarzami.");
            marbleThreshold = self.Config.Bind("Optymalizacja", "ProgMarmuru", 50, "Rozpocznij uzupelnianie marmuru ponizej tego procentu; zakoncz przy pelnym skladzie.");
            try
            {
                Type guid = RequireType(game, "SGuid"), itemDef = RequireType(game, "ItemDef");
                Type movement = RequireType(game, "MovementComponent"), multi = RequireType(game, "MultiInventory");
                Type wgoDef = RequireType(game, "WGODef"), stationDef = RequireType(game, "PorterStationDef");
                Type movementType = RequireType(game, "MovementType");
                Type dest = movement.GetNestedType("DestinationType", All), result = movement.GetNestedType("StartPathResult", All);
                Type invList = typeof(List<>).MakeGenericType(inventoryType);
                marbleNativeUnload = RequireMethod(zombieType, "TryAddItemPreferringSameItem", typeof(int), invList, itemType);
                marbleArrival = RequireMethod(zombieType, "PorterOnCameToTargetWorldZone", typeof(void));
                marbleCheckDeparture = RequireMethod(zombieType, "PorterCheckDeliveryStart", typeof(bool));
                marbleInventoryList = (FieldInfo)RequireMember(multi, "inventoryList");
                marbleGetWgo = RequireMethod(worldType, "GetWgoData", wgoType, guid);
                marbleLifted = RequireMethod(RequireType(game, "BuildMoveHelper"), "IsLifted", typeof(bool), guid);
                marbleFilter = RequireMethod(RequireType(game, "ItemFilter"), "Contains", typeof(bool), itemDef);
                marbleGetFlag = RequireMethod(wgoType, "GetGameResInt", typeof(int), typeof(string));
                marbleGetPoint = RequireMethod(RequireType(game, "GdPointsData"), "GetGDPointDataById", RequireType(game, "GDPointData"), typeof(string));
                marbleGraph = Enum.Parse(movementType, "GDGraph");
                marblePosition = Enum.Parse(dest, "Position");
                foreach (MethodInfo m in movement.GetMethods(All))
                {
                    ParameterInfo[] p = m.GetParameters();
                    if (m.Name == "StartPath" && m.ReturnType == result && p.Length == 10
                        && p[0].ParameterType == typeof(Vector3) && p[1].ParameterType == typeof(string)
                        && p[2].ParameterType == typeof(string) && p[3].ParameterType == movementType
                        && p[8].ParameterType == dest && p[9].ParameterType == typeof(bool)) marbleStartPath = m;
                }
                if (marbleStartPath == null) throw new MissingMethodException("MovementComponent.StartPath GDGraph");
                foreach (string n in new[] {"WorldZoneData", "UniqueId", "IsHidden", "isTempObject", "WorldId", "MovementComponent", "Definition"}) RequireMember(wgoType, n);
                foreach (string n in new[] {"id", "wgoDataList", "IsContainer", "IsActive"}) RequireMember(zoneType, n);
                foreach (string n in new[] {"inventoryWhiteList", "inventoryBlackList", "hasRefToOtherWgoInventory", "refToOtherWgoInventory"}) RequireMember(wgoDef, n);
                foreach (string n in new[] {"items", "targetWorldZone", "customTargets"}) RequireMember(stationDef, n);
                RequireMember(itemDef, "itemSize"); RequireMember(itemDef, "stackCount");
                RequireMember(itemType, "Inventory"); RequireMember(itemType, "Count"); RequireMember(itemType, "id");
                RequireMember(guid, "Id"); RequireMember(zombieType, "ZombieType");
                RequireMember(movement, "status"); RequireMember(movement, "Completion");
                RequireMember(worldType, "gdPointsData");
                RequireMember(RequireType(game, "WorldZoneDef"), "porterEndPoint");
                Type point = RequireType(game, "GDPointData"); RequireMember(point, "Position"); RequireMember(point, "GameSceneDataId");
                harmony.Patch(marbleArrival, transpiler: new HarmonyMethod(typeof(Plugin).GetMethod("MarbleArrivalTranspiler", All)));
                harmony.Patch(marbleCheckDeparture, prefix: new HarmonyMethod(typeof(Plugin).GetMethod("RetryMarblePath", All)));
                marbleReady = true;
                self.Logger.LogInfo("Smart Stock MarmurFabryka: gotowy; prog=" + marbleThreshold.Value + "%; cel=100%; wlaczony=" + marbleEnabled.Value);
            }
            catch (Exception ex)
            {
                RemoveMarble();
                self.Logger.LogWarning("Smart Stock MarmurFabryka NIEAKTYWNY: " + ex);
            }
        }

        /// <summary>Remove only this feature's hooks and transient state.</summary>
        private static void RemoveMarble()
        {
            marbleReady = false;
            foreach (MethodInfo m in new[] {marbleArrival, marbleCheckDeparture})
                if (harmony != null && m != null)
                    try { harmony.Unpatch(m, HarmonyPatchType.All, Guid); }
                    catch (Exception ex) { Report(ex); }
            marbleWorld = null; marbleRefill.Clear(); marbleRetry.Clear(); marbleMessages.Clear();
        }

        /// <summary>Do not carry refill or retry decisions across loaded worlds.</summary>
        private static void MarbleSession(object world)
        {
            if (System.Object.ReferenceEquals(world, marbleWorld)) return;
            marbleWorld = world; marbleRefill.Clear(); marbleRetry.Clear(); marbleMessages.Clear();
        }

        /// <summary>Feature and master switch, with no side effects on disabled transport.</summary>
        private static bool MarbleActive()
        {
            return AnyLimitEnabled() && marbleReady && marbleEnabled != null && marbleEnabled.Value;
        }

        /// <summary>Limit repeated diagnostics while exposing the actual runtime resource and destination IDs.</summary>
        private static void MarbleLog(string key, string message)
        {
            string previous;
            if (marbleMessages.TryGetValue(key, out previous) && previous == message) return;
            if (marbleMessages.Count >= 256) marbleMessages.Clear();
            marbleMessages[key] = message;
            self.Logger.LogInfo("Smart Stock MarmurFabryka: " + message);
        }

        /// <summary>True only for a live, stationary storage object in its expected world zone.</summary>
        private static bool MarbleUsable(object wgo, object zone)
        {
            return wgo != null && zone != null && System.Object.ReferenceEquals(Read(wgo, "WorldZoneData"), zone)
                && !(bool)Read(wgo, "IsHidden") && !(bool)Read(wgo, "isTempObject")
                && !(bool)marbleLifted.Invoke(null, new[] {Read(wgo, "UniqueId")});
        }

        /// <summary>Check the native station item list; never commandeer an unrelated route.</summary>
        private static bool MarbleStationAllows(object stationDef, string id)
        {
            if (stationDef == null) return false;
            IEnumerable items = Read(stationDef, "items") as IEnumerable;
            if (items == null) return false;
            foreach (object need in items)
                if (need != null && (Read(need, "id") as string) == id) return true;
            return false;
        }

        /// <summary>Validate the real factory storage or its native surface-linked access.</summary>
        private static MarbleTarget MarbleAccess(object world, object zone, object access, object itemDef, string id)
        {
            if (access == null || !MarblePolicy.IsStock(Read(access, "id") as string) || !MarbleUsable(access, zone)) return null;
            object accessDef = Read(access, "Definition"), storage = access;
            if (accessDef == null) return null;
            if ((bool)Read(accessDef, "hasRefToOtherWgoInventory"))
            {
                string reference = Read(accessDef, "refToOtherWgoInventory") as string;
                if (!MarblePolicy.IsStock(reference) || (Read(access, "id") as string) != reference + "_TOP") return null;
                storage = getWgoById.Invoke(world, new object[] {reference});
                if (storage == null || (Read(storage, "id") as string) != reference || System.Object.ReferenceEquals(storage, access)) return null;
            }
            if (!MarblePolicy.IsStock(Read(storage, "id") as string)) return null;
            object factory = Read(storage, "WorldZoneData");
            if (factory == null || !MarblePolicy.IsFactory(Read(factory, "id") as string)
                || (bool)Read(storage, "isTempObject")
                || (bool)marbleLifted.Invoke(null, new[] {Read(storage, "UniqueId")})) return null;
            object def = Read(storage, "Definition");
            if (def == null || (bool)Read(def, "hasRefToOtherWgoInventory")) return null;
            object white = Read(def, "inventoryWhiteList"), black = Read(def, "inventoryBlackList");
            if (white == null || !(bool)marbleFilter.Invoke(white, new[] {itemDef})
                || (black != null && (bool)marbleFilter.Invoke(black, new[] {itemDef}))) return null;
            object inv = Read(access, "Inventory"), actual = Read(storage, "Inventory");
            if (inv == null || actual == null) return null;
            object data = Read(inv, "Data");
            if (data == null || !System.Object.ReferenceEquals(data, Read(actual, "Data"))) return null;
            string guid = LocalId(storage);
            if (String.IsNullOrEmpty(guid)) return null;
            return new MarbleTarget {Storage=storage, Inventory=inv, Data=data, Definition=itemDef, Item=id, Key=guid+"|"+id};
        }

        /// <summary>Find one unambiguous factory root physically reachable by this station's native destination.</summary>
        private static MarbleTarget MarbleDestination(object world, object balance, object zombie, string id)
        {
            if (world == null || balance == null || zombie == null || String.IsNullOrEmpty(id)
                || id.IndexOf("marble", StringComparison.OrdinalIgnoreCase) < 0 || Read(zombie, "ZombieType").ToString() != "Porter") return null;
            string stationId = StockStationId(zombie);
            if (String.IsNullOrEmpty(stationId) || stationId == FactoryStation || !stationId.StartsWith("porter_station", StringComparison.Ordinal)) return null;
            object station = Read(zombie, "AttachedWgoData"), stationDef = getStationDefinition.Invoke(balance, new object[] {stationId});
            if (!MarbleStationAllows(stationDef, id)) return null;
            object itemDef = getItemDefinition.Invoke(balance, new object[] {id});
            if (itemDef == null || !MarblePolicy.IsCargo(id, Read(itemDef, "itemSize").ToString(), Int(Read(itemDef, "stackCount")))) return null;
            string zoneId = Read(stationDef, "targetWorldZone") as string;
            // Explicit custom targets are native-authorized even if the linked root
            // belongs to another zone. Prefer them over implicit fallback access.
            MarbleTarget target = null;
            IEnumerable explicitTargets = Read(stationDef, "customTargets") as IEnumerable;
            if (explicitTargets != null)
                foreach (string targetId in explicitTargets)
                {
                    if (String.IsNullOrEmpty(targetId)) continue;
                    object access = getWgoById.Invoke(world, new object[] {targetId});
                    if (access == null) continue;
                    MarbleTarget candidate = MarbleAccess(world, Read(access,"WorldZoneData"), access, itemDef, id);
                    if (candidate == null) continue;
                    if (target != null && !System.Object.ReferenceEquals(target.Data, candidate.Data)) return null;
                    target = candidate;
                }
            if (target != null) return target;
            object zone = String.IsNullOrEmpty(zoneId) ? null : zoneById.Invoke(world, new object[] {zoneId});
            // Fallback is strictly a physical access in the existing destination
            // zone: no routing to an unrelated map or delivery before arrival.
            if (zone != null && (bool)Read(zone, "IsContainer") && (bool)Read(zone, "IsActive")
                && !System.Object.ReferenceEquals(zone, Read(station, "WorldZoneData")))
            {
                IEnumerable ids = Read(zone, "wgoDataList") as IEnumerable;
                if (ids != null)
                    foreach (object guid in ids)
                    {
                        object access = marbleGetWgo.Invoke(world, new[] {guid});
                        MarbleTarget candidate = MarbleAccess(world, zone, access, itemDef, id);
                        if (candidate == null) continue;
                        if (target != null && !System.Object.ReferenceEquals(target.Data, candidate.Data))
                        {
                            MarbleLog(stationId+"|"+id, "niejednoznaczny sklad; stacja="+stationId+" strefa="+zoneId);
                            return null;
                        }
                        target = candidate;
                    }
            }
            if (target == null) MarbleLog(stationId+"|"+id, "brak zweryfikowanego skladu; stacja="+stationId+" towar="+id+" strefa="+zoneId);
            return target;
        }

        /// <summary>Measure real incoming cargo reserved by every native porter serving the same factory root.</summary>
        private static long MarbleReserved(object world, object balance, object zombie, MarbleTarget target)
        {
            long reserved = CarriedCount(zombie, target.Item);
            List<object> seen = new List<object>(); seen.Add(zombie);
            object system = Read(mainGame, null, "ZombieSystemData");
            IEnumerable ids = Read(system, "zombieOnSceneWgoIds") as IEnumerable;
            if (ids == null) throw new InvalidOperationException("Brak listy zombie.");
            foreach (object guid in ids)
            {
                object other = getZombie.Invoke(system, new[] {guid});
                if (other == null || ContainsReference(seen, other) || Read(other, "ZombieType").ToString() != "Porter") continue;
                seen.Add(other);
                long cargo = CarriedCount(other, target.Item);
                if (cargo <= 0) continue;
                MarbleTarget otherTarget = MarbleDestination(world, balance, other, target.Item);
                if (otherTarget != null && System.Object.ReferenceEquals(otherTarget.Data, target.Data)) reserved += cargo;
            }
            return reserved;
        }

        /// <summary>Cap native pickup using the destination threshold and reserved capacity; never pull from the destination itself.</summary>
        private static int LimitFactoryMarble(int original, object zombie, string id, object source)
        {
            if (!MarbleActive() || original <= 0 || String.IsNullOrEmpty(id) || id.IndexOf("marble", StringComparison.OrdinalIgnoreCase) < 0) return original;
            bool scoped = false;
            try
            {
                object world = Read(mainGame, null, "WorldData"), balance = Read(balanceType, null, "Me");
                MarbleSession(world);
                MarbleTarget target = MarbleDestination(world, balance, zombie, id);
                if (target == null) return original;
                scoped = true;
                if (source == null || System.Object.ReferenceEquals(Read(source, "Data"), target.Data)) return 0;
                int current = LocalStored(target.Data, id), free = LocalFree(target.Data, target.Definition);
                int room = marbleRefill.Room(target.Key, current, free, marbleThreshold.Value, 100, 1);
                long reserved = room > 0 ? MarbleReserved(world, balance, zombie, target) : 0;
                int allowed = MarblePolicy.Allowance(original, room, reserved);
                if (diagnostics.Value) MarbleLog(StockStationId(zombie)+"|"+id, "stacja="+StockStationId(zombie)+" cel="+Read(target.Storage,"id")+" towar="+id+" stan="+current+" wolne="+free+" w_drodze="+reserved+" pobierz="+allowed);
                return allowed;
            }
            catch (Exception ex) { Report(ex); return scoped ? 0 : original; }
        }

        /// <summary>Find a real marble cargo already carried; do not treat the fake big-item filler as cargo.</summary>
        private static MarbleTarget CarriedMarbleTarget(object zombie)
        {
            if (!MarbleActive() || zombie == null || Read(zombie, "ZombieType").ToString() != "Porter") return null;
            object bag = Read(zombie, "porterInventory");
            object data = bag == null ? null : Read(bag, "Data");
            IEnumerable items = data == null ? null : Read(data, "Inventory") as IEnumerable;
            if (items == null) return null;
            object world = Read(mainGame, null, "WorldData"), balance = Read(balanceType, null, "Me");
            MarbleSession(world);
            foreach (object item in items)
            {
                if (item == null || Int(Read(item, "Count")) <= 0) continue;
                MarbleTarget target = MarbleDestination(world, balance, zombie, Read(item, "id") as string);
                if (target != null) return target;
            }
            return null;
        }

        /// <summary>Allow the original unload loop to run even when its native target list is empty, only for verified carried marble.</summary>
        public static int MarbleUnloadCount(int count, object zombie)
        {
            if (count > 0 || !MarbleActive()) return count;
            try { return CarriedMarbleTarget(zombie) != null ? 1 : count; }
            catch (Exception ex) { Report(ex); return count; }
        }

        /// <summary>Replace only the target list for marble; let the native unload method account for real cargo and its filler slots.</summary>
        public static int MarbleUnload<T>(object zombie, List<T> original, object item)
        {
            List<T> selected = original;
            if (MarbleActive())
            {
                try
                {
                    object world = Read(mainGame, null, "WorldData"), balance = Read(balanceType, null, "Me");
                    MarbleSession(world);
                    MarbleTarget target = MarbleDestination(world, balance, zombie, Read(item, "id") as string);
                    if (target != null)
                    {
                        selected = new List<T> { (T)target.Inventory };
                        MarbleLog(StockStationId(zombie)+"|unload|"+target.Item, "rozladunek; stacja="+StockStationId(zombie)+" cel="+Read(target.Storage,"id")+" towar="+target.Item);
                    }
                }
                catch (Exception ex) { Report(ex); selected = original; }
            }
            // Exactly one call. Never repeat an insertion after an exception.
            return (int)marbleNativeUnload.Invoke(zombie, new object[] {selected, item});
        }

        /// <summary>Modify the exact two native arrival instructions; reject unknown IL before installing.</summary>
        public static IEnumerable<CodeInstruction> MarbleArrivalTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> input = new List<CodeInstruction>(instructions), output = new List<CodeInstruction>();
            MethodInfo wrapper = typeof(Plugin).GetMethod("MarbleUnload", All).MakeGenericMethod(inventoryType);
            MethodInfo countHook = typeof(Plugin).GetMethod("MarbleUnloadCount", All);
            int counts = 0, unloads = 0;
            for (int i=0; i<input.Count; i++)
            {
                CodeInstruction c = input[i];
                if ((c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && System.Object.Equals(c.operand, marbleNativeUnload))
                { c.opcode = OpCodes.Call; c.operand = wrapper; unloads++; }
                output.Add(c);
                MethodInfo called = c.operand as MethodInfo;
                if (i>0 && input[i-1].opcode == OpCodes.Ldfld && System.Object.Equals(input[i-1].operand, marbleInventoryList)
                    && called != null && called.Name == "get_Count" && called.ReturnType == typeof(int))
                { output.Add(new CodeInstruction(OpCodes.Ldarg_0)); output.Add(new CodeInstruction(OpCodes.Call, countHook)); counts++; }
            }
            if (counts != 1 || unloads != 1) throw new InvalidOperationException("MarmurFabryka: niezgodne IL rozladunku " + counts + "/" + unloads);
            return output;
        }

        /// <summary>Retry a failed outgoing native route with its existing cargo; do not move or teleport the zombie.</summary>
        public static void RetryMarblePath(object __instance)
        {
            if (!MarbleActive()) return;
            try
            {
                if (Read(__instance, "ZombieType").ToString() != "Porter"
                    || Int(marbleGetFlag.Invoke(__instance,new object[]{"is_staying_at_porter_station"})) != 0
                    || Int(marbleGetFlag.Invoke(__instance,new object[]{"is_moving_to_target_world_zone"})) != 1) return;
                object movement = Read(__instance, "MovementComponent");
                if (movement == null || Read(movement, "status").ToString() != "None" || Read(movement, "Completion").ToString() != "Fail") return;
                MarbleTarget target = CarriedMarbleTarget(__instance);
                if (target == null) return;
                string key = LocalId(__instance); if (String.IsNullOrEmpty(key)) return;
                DateTime due;
                if (marbleRetry.TryGetValue(key, out due) && DateTime.UtcNow < due) return;
                if (marbleRetry.Count >= 4096) marbleRetry.Clear();
                marbleRetry[key] = DateTime.UtcNow.AddSeconds(5);
                object home = Read(__instance,"AttachedWgoData"), zone = home == null ? null : Read(home,"WorldZoneData");
                if (zone == null || !MarbleUsable(home, zone)) return;
                string scene = Read(__instance,"WorldId") as string;
                if (String.IsNullOrEmpty(scene) || (Read(home,"WorldId") as string) != scene) return;
                string pointId = Read(Read(zone,"Definition"),"porterEndPoint") as string;
                if (String.IsNullOrEmpty(pointId)) return;
                object point = marbleGetPoint.Invoke(Read(marbleWorld,"gdPointsData"),new object[]{pointId});
                if (point == null || (Read(point,"GameSceneDataId") as string) != scene) return;
                string result = marbleStartPath.Invoke(movement,new object[]{Read(point,"Position"),scene,scene,marbleGraph,1.5f,"",null,null,marblePosition,false}).ToString();
                MarbleLog(key+"|retry", "ponowienie drogi; zombie="+key+" wynik="+result);
                if (result == "AlreadyAtDestinationPoint") marbleArrival.Invoke(__instance,null);
            }
            catch (Exception ex) { Report(ex); }
        }
    }
}
