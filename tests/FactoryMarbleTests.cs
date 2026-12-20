using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

// Standalone doubles for the version-specific reflection surface. No game assets.
namespace BepInEx.Configuration { internal sealed class ConfigEntry<T> { public T Value; } }
namespace UnityEngine { public class Object {} public struct Vector3 { public int x; } }
namespace HarmonyLib {
    public enum HarmonyPatchType { All }
    public sealed class HarmonyMethod { public HarmonyMethod(MethodInfo m) {} }
    public sealed class Harmony { public void Patch(MethodInfo m,HarmonyMethod prefix=null,HarmonyMethod transpiler=null) {} public void Unpatch(MethodInfo m,HarmonyPatchType t,string id) {} }
    public sealed class CodeInstruction { public OpCode opcode; public object operand; public CodeInstruction(OpCode op,object value=null){opcode=op;operand=value;} }
}
internal sealed class SGuid { public string Id; public SGuid(string id){Id=id;} }
internal sealed class ItemDef { public string id; public string itemSize="Big"; public int stackCount=1; }
internal sealed class NeedItemData { public string id; public NeedItemData(string key){id=key;} }
internal sealed class ItemFilter { public string id; public bool Contains(ItemDef item){return item.id==id;} }
internal sealed class Item {
    public string id; public int Count; public int Slots; public readonly List<Item> Inventory=new List<Item>();
    public int GetTotalCountInInventory(string id,Item ignored,bool deep){int total=0;foreach(Item item in Inventory)if(item.id==id)total+=item.Count;return total;}
    public int CanAddItemCountToInventory(ItemDef def,int n,bool slots,Item ignored,bool deep){int count=0;foreach(Item item in Inventory)count+=item.Count;return Math.Min(n,Math.Max(0,Slots-count));}
}
internal sealed class Inventory { public Item Data=new Item(); }
internal sealed class WGODef { public bool hasRefToOtherWgoInventory; public string refToOtherWgoInventory; public ItemFilter inventoryWhiteList=new ItemFilter(); public ItemFilter inventoryBlackList=new ItemFilter(); }
internal sealed class WorldZoneDef { public string porterEndPoint="point"; }
internal sealed class WorldZoneData { public string id; public bool IsContainer=true, IsActive=true; public List<SGuid> wgoDataList=new List<SGuid>(); public WorldZoneDef Definition=new WorldZoneDef(); }
internal class WgoData {
    public string id; public SGuid UniqueId; public WorldZoneData WorldZoneData; public bool IsHidden,isTempObject,lifted; public string WorldId="surface";
    public WGODef Definition=new WGODef(); public Inventory Inventory=new Inventory(); public MovementComponent MovementComponent=new MovementComponent();
    public readonly Dictionary<string,int> Flags=new Dictionary<string,int>(); public int GetGameResInt(string id){int n;return Flags.TryGetValue(id,out n)?n:0;}
}
internal sealed class BuildMoveHelper { public static bool IsLifted(SGuid id){WgoData data=MainGame.WorldData.GetWgoData(id);return data!=null&&data.lifted;} }
internal enum MovementType { GDGraph }
internal sealed class MovementComponent {
    public enum DestinationType { Position } public enum StartPathResult { Started,AlreadyAtDestinationPoint,FailedToFindPath }
    public string status="None",Completion="None"; public StartPathResult Result=StartPathResult.Started; public int Calls; public bool Teleport;
    public StartPathResult StartPath(UnityEngine.Vector3 position,string start,string end,MovementType type,float speed,string anim,Action done,object seeker,DestinationType dest,bool teleport){Calls++;Teleport=teleport;return Result;}
}
internal sealed class GDPointData { public UnityEngine.Vector3 Position; public string GameSceneDataId="surface"; }
internal sealed class GdPointsData { public GDPointData GetGDPointDataById(string id){return new GDPointData();} }
internal sealed class MultiInventory { public List<Inventory> inventoryList=new List<Inventory>(); }
internal sealed class PorterStationDef { public List<NeedItemData> items=new List<NeedItemData>(); public string targetWorldZone; public List<string> customTargets=new List<string>(); }
internal sealed class ZombieWgoData:WgoData {
    public string ZombieType="Porter"; public WgoData AttachedWgoData; public Inventory porterInventory=new Inventory(); public int Arrivals;
    public bool PorterCheckDeliveryStart(){return false;} public void PorterOnCameToTargetWorldZone(){Arrivals++;}
    public int TryAddItemPreferringSameItem(List<Inventory> inv,Item item){if(inv.Count==0)return 0;int n=Math.Min(item.Count,inv[0].Data.CanAddItemCountToInventory(null,item.Count,true,null,false));if(n>0){inv[0].Data.Inventory.Add(new Item{id=item.id,Count=n});item.Count-=n;}return n;}
}
internal sealed class WorldData {
    public Dictionary<string,WgoData> Objects=new Dictionary<string,WgoData>(); public Dictionary<string,WorldZoneData> Zones=new Dictionary<string,WorldZoneData>(); public GdPointsData gdPointsData=new GdPointsData();
    public WgoData GetWgoData(string id){WgoData x;return Objects.TryGetValue(id,out x)?x:null;}
    public WgoData GetWgoData(SGuid id){return GetWgoData(id.Id);}
    public WorldZoneData GetWorldZoneDataById(string id){WorldZoneData x;return Zones.TryGetValue(id,out x)?x:null;}
}
internal sealed class GameBalance {
    public static GameBalance Me; public Dictionary<string,PorterStationDef> Stations=new Dictionary<string,PorterStationDef>(); public Dictionary<string,ItemDef> Items=new Dictionary<string,ItemDef>();
    public PorterStationDef GetStation(string id){PorterStationDef x;return Stations.TryGetValue(id,out x)?x:null;} public ItemDef GetItem(string id){ItemDef x;return Items.TryGetValue(id,out x)?x:null;}
}
internal sealed class ZombieSystemData { public List<SGuid> zombieOnSceneWgoIds=new List<SGuid>(); public ZombieWgoData GetZombie(SGuid id){return MainGame.WorldData.GetWgoData(id) as ZombieWgoData;} }
internal static class MainGame { public static WorldData WorldData; public static ZombieSystemData ZombieSystemData; }

namespace GK2.SmartStock
{
    public sealed partial class Plugin
    {
        // Minimal adapter used only by tests. Production uses the corresponding real SmartStock methods.
        private const string Guid="test",FactoryStation="porter_station_conveyor_storage";
        private const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        private static readonly Plugin self=new Plugin(); private static readonly Harmony harmony=new Harmony();
        private static readonly Type mainGame=typeof(MainGame),worldType=typeof(WorldData),balanceType=typeof(GameBalance),zombieType=typeof(ZombieWgoData),itemType=typeof(Item),inventoryType=typeof(Inventory);
        private static readonly MethodInfo getWgoById=typeof(WorldData).GetMethod("GetWgoData",new[]{typeof(string)}),getStationDefinition=typeof(GameBalance).GetMethod("GetStation"),getItemDefinition=typeof(GameBalance).GetMethod("GetItem"),getZombie=typeof(ZombieSystemData).GetMethod("GetZombie"),zoneById=typeof(WorldData).GetMethod("GetWorldZoneDataById");
        private static readonly ConfigEntry<bool> diagnostics=new ConfigEntry<bool>{Value=true};
        private readonly FakeConfig Config=new FakeConfig();private readonly FakeLogger Logger=new FakeLogger();
        private sealed class FakeConfig { public ConfigEntry<T> Bind<T>(string s,string k,T v,string d){return new ConfigEntry<T>{Value=v};} }
        private sealed class FakeLogger { public void LogInfo(string m){} public void LogWarning(string m){throw new Exception(m);} }
        private static bool AnyLimitEnabled(){return true;} private static void Report(Exception ex){throw new Exception("Unexpected hook exception",ex);}
        private static Type RequireType(Assembly a,string name){return a.GetType(name,true);}
        private static MethodInfo RequireMethod(Type t,string n,Type result,params Type[] args){MethodInfo m=t.GetMethod(n,All,null,args,null);if(m==null||m.ReturnType!=result)throw new MissingMethodException(t.Name,n);return m;}
        private static MemberInfo RequireMember(Type t,string n){for(;t!=null;t=t.BaseType){MemberInfo m=(MemberInfo)t.GetField(n,All)??t.GetProperty(n,All);if(m!=null)return m;}throw new MissingMemberException(n);}
        private static object Read(Type t,object instance,string n){MemberInfo m=RequireMember(t,n);return m is FieldInfo?((FieldInfo)m).GetValue(instance):((PropertyInfo)m).GetValue(instance,null);}
        private static object Read(object instance,string n){return Read(instance.GetType(),instance,n);} private static int Int(object n){return Convert.ToInt32(n);}
        private static string StockStationId(object z){return ((ZombieWgoData)z).AttachedWgoData.id;} private static long CarriedCount(object z,string id){return ((ZombieWgoData)z).porterInventory.Data.GetTotalCountInInventory(id,null,false);}
        private static bool ContainsReference(List<object> l,object x){foreach(object o in l)if(Object.ReferenceEquals(o,x))return true;return false;}
        private static string LocalId(object o){return ((WgoData)o).UniqueId.Id;} private static int LocalStored(object d,string id){return ((Item)d).GetTotalCountInInventory(id,null,false);}
        private static int LocalFree(object d,object def){return ((Item)d).CanAddItemCountToInventory((ItemDef)def,Int32.MaxValue,true,null,false);}

        /// <summary>Fail the executable on any integration or policy regression.</summary>
        private static void Check(bool condition,string name){if(!condition)throw new Exception("FAIL: "+name);Console.WriteLine("OK: "+name);}
        /// <summary>Construct an object with a native zone index and unique inventory.</summary>
        private static WgoData NewObject(string id,WorldZoneData zone,int slots)
        {
            var w=new WgoData{id=id,UniqueId=new SGuid(id),WorldZoneData=zone};w.Inventory.Data.Slots=slots;
            MainGame.WorldData.Objects.Add(id,w);zone.wgoDataList.Add(w.UniqueId);return w;
        }
        /// <summary>Build a native station-bound porter, preserving its real backpack across trips.</summary>
        private static ZombieWgoData NewPorter(string id,WgoData home)
        {
            var z=new ZombieWgoData{id=id,UniqueId=new SGuid(id),WorldZoneData=home.WorldZoneData,AttachedWgoData=home};z.porterInventory.Data.Slots=4;
            MainGame.WorldData.Objects.Add(id,z);MainGame.ZombieSystemData.zombieOnSceneWgoIds.Add(z.UniqueId);return z;
        }
        /// <summary>Simulate native arrival: remove only the quantity the original unload routine reports.</summary>
        private static int Arrive(ZombieWgoData z,List<Inventory> ordinary,string id,int amount)
        {
            var copy=new Item{id=id,Count=amount};int moved=MarbleUnload(z,ordinary,copy);
            foreach(Item cargo in z.porterInventory.Data.Inventory)if(cargo.id==id){cargo.Count-=moved;break;}return moved;
        }
        /// <summary>Exercise the actual production marble controller over a complete two-porter cycle.</summary>
        public static void Main()
        {
            Check(MarblePolicy.IsCargo("marble","Big",1)&&!MarblePolicy.IsCargo("stone","Big",1)&&!MarblePolicy.IsCargo("marble_piece","Small",20),"only raw large marble");
            Check(MarblePolicy.IsStock("marble_container_conveyor")&&!MarblePolicy.IsStock("marble_cutter"),"stock not workbench");
            Check(MarblePolicy.IsFactory("conveyor_storage")&&MarblePolicy.IsFactory("conveyor")&&!MarblePolicy.IsFactory("yard"),"factory zones only");
            Check(MarblePolicy.Allowance(10,5,4)==1&&MarblePolicy.Allowance(10,5,6)==0&&MarblePolicy.Allowance(-1,5,0)==0,"reservation and bounds");
            MainGame.WorldData=new WorldData();MainGame.ZombieSystemData=new ZombieSystemData();GameBalance.Me=new GameBalance();
            GameBalance.Me.Items.Add("marble",new ItemDef{id="marble"});GameBalance.Me.Items.Add("stone",new ItemDef{id="stone"});
            var quarry=new WorldZoneData{id="quarry"};var yard=new WorldZoneData{id="yard"};var factory=new WorldZoneData{id="conveyor_storage"};
            foreach(WorldZoneData zone in new[]{quarry,yard,factory})MainGame.WorldData.Zones.Add(zone.id,zone);
            var home=NewObject("porter_station_quarry",quarry,0); var native=NewObject("marble_container",yard,10);
            var store=NewObject("marble_container_conveyor",factory,10);store.Definition.inventoryWhiteList.id="marble";
            var access=NewObject("marble_container_conveyor_TOP",yard,0);access.Definition.hasRefToOtherWgoInventory=true;access.Definition.refToOtherWgoInventory=store.id;access.Inventory=store.Inventory;
            var source=NewObject("quarry_marble",quarry,100);var stationDef=new PorterStationDef{targetWorldZone=yard.id};stationDef.items.Add(new NeedItemData("marble"));stationDef.customTargets.Add(native.id);GameBalance.Me.Stations.Add(home.id,stationDef);
            var z=NewPorter("z",home);var other=NewPorter("other",home);
            InitializeMarble(typeof(Plugin).Assembly,typeof(WorldZoneData),typeof(WgoData));Check(marbleReady,"runtime contract initialized");
            var stock=new Item{id="marble",Count=5};store.Inventory.Data.Inventory.Add(stock);
            Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==0,"exactly 50% does not start");
            stock.Count=4;Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==6,"40% starts full refill");
            Check(LimitFactoryMarble(100,z,"marble",store.Inventory)==0,"no self withdrawal");
            z.porterInventory.Data.Inventory.Add(new Item{id="marble",Count=3});other.porterInventory.Data.Inventory.Add(new Item{id="marble",Count=2});
            Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==1,"both backpacks reserved");
            Check(MarbleUnloadCount(0,z)==1&&MarbleUnloadCount(0,NewPorter("empty",home))==0,"empty native target list enters loop only for marble cargo");
            Check(Arrive(z,new List<Inventory>{native.Inventory},"marble",3)==3&&LocalStored(store.Inventory.Data,"marble")==7&&LocalStored(native.Inventory.Data,"marble")==0,"factory receives native arrival; original yard stock untouched");
            Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==1,"active cycle continues above 50%");
            Check(Arrive(other,new List<Inventory>(),"marble",2)==2,"empty target list also unloads");
            z.porterInventory.Data.Inventory[0].Count=1;
            Check(Arrive(z,new List<Inventory>(),"marble",1)==1&&LocalStored(store.Inventory.Data,"marble")==10,"refilled to full");
            Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==0,"full stops");
            z.porterInventory.Data.Inventory[0].Count=1;Check(Arrive(z,new List<Inventory>(),"marble",1)==0&&CarriedCount(z,"marble")==1,"full destination preserves cargo");z.porterInventory.Data.Inventory[0].Count=0;stock.Count=3;
            Check(LimitFactoryMarble(100,z,"marble",source.Inventory)==0,"90% does not restart");
            Check(MarbleUnload(z,new List<Inventory>{native.Inventory},new Item{id="stone",Count=1})==1&&LocalStored(native.Inventory.Data,"stone")==1,"other cargo stays native");
            marbleEnabled.Value=false;Check(LimitFactoryMarble(17,z,"marble",source.Inventory)==17,"switch restores native pickup");
            Check(MarbleUnload(z,new List<Inventory>{native.Inventory},new Item{id="marble",Count=1})==1&&LocalStored(native.Inventory.Data,"marble")==1,"switch restores native unload");marbleEnabled.Value=true;
            access.Inventory=new Inventory();Check(MarbleDestination(MainGame.WorldData,GameBalance.Me,z,"marble")==null,"broken linked inventory rejected");access.Inventory=store.Inventory;
            store.Definition.inventoryBlackList.id="marble";Check(MarbleDestination(MainGame.WorldData,GameBalance.Me,z,"marble")==null,"native blacklist honored");store.Definition.inventoryBlackList.id=null;
            stationDef.customTargets.Clear();stationDef.customTargets.Add(store.id);yard.IsActive=false;
            Check(MarbleDestination(MainGame.WorldData,GameBalance.Me,z,"marble")!=null,"native explicit factory target works independently of fallback zone");yard.IsActive=true;
            z.Flags["is_staying_at_porter_station"]=0;z.Flags["is_moving_to_target_world_zone"]=1;z.MovementComponent.Completion="Fail";z.porterInventory.Data.Inventory.Add(new Item{id="marble",Count=1});
            RetryMarblePath(z);RetryMarblePath(z);Check(z.MovementComponent.Calls==1&&!z.MovementComponent.Teleport,"failed path retries once per cooldown without teleport");
            other.MovementComponent.Completion="Canceled";other.Flags["is_moving_to_target_world_zone"]=1;other.porterInventory.Data.Inventory.Add(new Item{id="marble",Count=1});RetryMarblePath(other);Check(other.MovementComponent.Calls==0,"canceled movement not overridden");
            var il=new List<CodeInstruction>{new CodeInstruction(OpCodes.Ldfld,marbleInventoryList),new CodeInstruction(OpCodes.Callvirt,typeof(List<Inventory>).GetProperty("Count").GetGetMethod()),new CodeInstruction(OpCodes.Call,marbleNativeUnload)};
            var patched=new List<CodeInstruction>(MarbleArrivalTranspiler(il));Check(patched.Count==5&&((MethodInfo)patched[4].operand).Name=="MarbleUnload","exact IL hooks inserted");
            bool rejected=false;try{MarbleArrivalTranspiler(new CodeInstruction[0]);}catch(InvalidOperationException){rejected=true;}Check(rejected,"unexpected IL rejected");
            RemoveMarble();Check(!marbleReady,"feature teardown");
        }
    }
}
