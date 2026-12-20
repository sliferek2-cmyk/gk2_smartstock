using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace GK2.SmartStock
{
    [BepInPlugin(Guid, "GK2 Smart Stock", "0.1.7")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        public const string Guid = "pl.smartstock.gk2";
        private const string ExpectedSha = "7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4";
        private const string FactoryStation = "porter_station_conveyor_storage";
        private static Plugin self;
        private static ConfigEntry<bool> diagnostics;
        private static Harmony harmony;
        private static MethodInfo take, fill, add, countInventory, zoneById, getZombie;
        private static Type mainGame, zombieType, needType, inventoryType, itemType, worldType, zombieSystemType;
        private static readonly Dictionary<string, MemberInfo> members = new Dictionary<string, MemberInfo>();
        private static DateTime nextError = DateTime.MinValue;
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private void Awake()
        {
            self = this;
            stockEnabled = Config.Bind("SmartStock", "Wlaczony", true, "Uzupelnianie drewna, opalu, wegla i marmuru do rzeczywistej wolnej pojemnosci magazynu docelowego.");
            diagnostics = Config.Bind("Ogolne", "Diagnostyka", false, "Zapisuje decyzje o uzupelnianiu drewna, opalu, wegla i marmuru w logu BepInEx.");
            ConfigureRefill();
            try
            {
                Assembly game = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == "Assembly-CSharp") { game = a; break; }
                if (game == null) throw new InvalidOperationException("Nie znaleziono Assembly-CSharp.");
                string sha;
                using (SHA256 h = SHA256.Create())
                using (FileStream f = File.OpenRead(game.Location))
                    sha = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (sha != ExpectedSha)
                {
                    Logger.LogWarning("Smart Stock NIEAKTYWNY: inny plik Assembly-CSharp.dll. SHA256: " + sha);
                    return;
                }
                mainGame = RequireType(game, "MainGame");
                zombieType = RequireType(game, "ZombieWgoData");
                needType = RequireType(game, "NeedItemData");
                inventoryType = RequireType(game, "Inventory");
                itemType = RequireType(game, "Item");
                worldType = RequireType(game, "WorldData");
                zombieSystemType = RequireType(game, "ZombieSystemData");
                Type zoneType = RequireType(game, "WorldZoneData");
                Type wgoType = RequireType(game, "WgoData");
                take = RequireMethod(zombieType, "PorterTryTakeItemFromInventory", typeof(void), inventoryType, needType);
                fill = RequireMethod(zombieType, "PorterTryFillEmptySlotsFromInventory", typeof(void), inventoryType, needType, typeof(int));
                add = RequireMethod(zombieType, "PorterAddTakenItems", typeof(void), inventoryType, typeof(string), typeof(int));
                countInventory = RequireMethod(itemType, "GetTotalCountInInventory", typeof(int), typeof(string), itemType, typeof(bool));
                zoneById = RequireMethod(worldType, "GetWorldZoneDataById", zoneType, typeof(string));
                getZombie = RequireMethod(zombieSystemType, "GetZombie", zombieType, RequireType(game, "SGuid"));
                // Validate all essential member names before patching anything.
                RequireMember(mainGame, "WorldData"); RequireMember(mainGame, "ZombieSystemData");
                RequireMember(zombieType, "AttachedWgoData"); RequireMember(zombieType, "porterInventory");
                RequireMember(wgoType, "id"); RequireMember(inventoryType, "Data"); RequireMember(needType, "id");
                RequireMember(zombieSystemType, "zombieOnSceneWgoIds");
                InitializeStock(game, zoneType, wgoType);
                if (!stockReady) return;
                harmony = new Harmony(Guid);
                MethodInfo transpiler = typeof(Plugin).GetMethod("LimitStockTranspiler", All);
                harmony.Patch(take, transpiler: new HarmonyMethod(transpiler));
                harmony.Patch(fill, transpiler: new HarmonyMethod(transpiler));
                harmony.Patch(add, prefix: new HarmonyMethod(typeof(Plugin).GetMethod("LimitTransferPrefix", All)));
                InitializeMarble(game, zoneType, wgoType);
                try { InitializeLocalStock(game, zoneType, wgoType); }
                catch (Exception ex)
                {
                    RemoveLocalStockPatches();
                    Logger.LogError("Smart Stock Caretaker NIEAKTYWNY: " + ex);
                }
                Logger.LogInfo("Smart Stock 0.1.7: aktywny; zgodny SHA256; 3 poprawki Porter; Caretaker=" +
                    (localReady ? "aktywny (" + localPatches.Count + " metod)" : "NIEAKTYWNY") +
                    "; Klody=" + (logsReady ? "aktywny" : "NIEAKTYWNY") +
                    "; Wegiel=" + (coalReady ? "gotowy do weryfikacji receptury" : "NIEAKTYWNY"));
            }
            catch (Exception ex)
            {
                RemovePatches();
                Logger.LogError("Smart Stock NIEAKTYWNY: " + ex);
            }
        }

        private void OnDestroy() { RemovePatches(); }

        private static void RemovePatches()
        {
            if (harmony == null) return;
            RemoveMarble();
            RemoveLocalStockPatches();
            foreach (MethodInfo m in new MethodInfo[] { take, fill, add })
            {
                if (m == null) continue;
                try { harmony.Unpatch(m, HarmonyPatchType.All, Guid); }
                catch (Exception ex) { if (self != null) self.Logger.LogError("Unpatch: " + ex); }
            }
            harmony = null;
        }

        private static Type RequireType(Assembly a, string name)
        {
            Type t = a.GetType(name, false);
            if (t == null) throw new MissingMemberException(name);
            return t;
        }
        private static MethodInfo RequireMethod(Type t, string name, Type result, params Type[] args)
        {
            MethodInfo m = t.GetMethod(name, All, null, args, null);
            if (m == null || (result != null && m.ReturnType != result)) throw new MissingMethodException(t.FullName, name);
            return m;
        }
        private static MemberInfo RequireMember(Type t, string name)
        {
            string key = t.AssemblyQualifiedName + "|" + name;
            MemberInfo m;
            if (members.TryGetValue(key, out m)) return m;
            for (Type x = t; x != null; x = x.BaseType)
            {
                FieldInfo f = x.GetField(name, All | BindingFlags.DeclaredOnly);
                if (f != null) { members[key] = f; return f; }
                PropertyInfo p = x.GetProperty(name, All | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) { members[key] = p; return p; }
            }
            throw new MissingMemberException(t.FullName, name);
        }
        private static object Read(Type t, object obj, string name)
        {
            MemberInfo m = RequireMember(t, name);
            FieldInfo f = m as FieldInfo;
            return f != null ? f.GetValue(obj) : ((PropertyInfo)m).GetValue(obj, null);
        }
        private static object Read(object obj, string name)
        {
            if (obj == null) throw new InvalidOperationException("Brak obiektu: " + name);
            return Read(obj.GetType(), obj, name);
        }
        private static int Int(object obj) { return Convert.ToInt32(obj); }
        // The large-item path bypasses PorterAddTakenItems. Both native stock reads
        // must be capped before the game's original loop consumes any item.
        public static IEnumerable<CodeInstruction> LimitStockTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            List<CodeInstruction> output = new List<CodeInstruction>();
            MethodInfo cap = typeof(Plugin).GetMethod("CapStock", All);
            int found = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                output.Add(instruction);
                if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) && Object.Equals(instruction.operand, countInventory))
                {
                    // Original int on stack; then this, NeedItemData and source Inventory.
                    output.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    output.Add(new CodeInstruction(OpCodes.Ldarg_2));
                    output.Add(new CodeInstruction(OpCodes.Ldarg_1));
                    output.Add(new CodeInstruction(OpCodes.Call, cap));
                    found++;
                }
            }
            int expected = __originalMethod.Name == "PorterTryTakeItemFromInventory" ? 2 : 1;
            if (found != expected) throw new InvalidOperationException("Niezgodny IL: " + __originalMethod.Name + ": " + found + "/" + expected);
            return output;
        }

        /// <summary>Apply independent stock policies to the actual native source read.</summary>
        public static int CapStock(int stock, object zombie, object need, object source)
        {
            if (stock <= 0 || !AnyLimitEnabled()) return stock;
            string id;
            try { id = Read(need, "id") as string; }
            catch (Exception ex) { Report(ex); return stock; }
            return LimitWoodStock(LimitFactoryMarble(stock, zombie, id, source), zombie, id);
        }
        // Defensive clamp at the common regular-item transfer point.
        // Harmony positional argument __2 is the requested number of items.
        public static void LimitTransferPrefix(object __instance, string __1, ref int __2)
        {
            if (__2 > 0 && AnyLimitEnabled()) __2 = LimitWoodStock(__2, __instance, __1);
        }
        private static void Report(Exception ex)
        {
            DateTime now = DateTime.UtcNow;
            if (now < nextError) return;
            nextError = now.AddSeconds(15);
            if (self != null) self.Logger.LogWarning("Smart Stock: blad odczytu; sprawdz log. " + ex);
        }
    }
}

