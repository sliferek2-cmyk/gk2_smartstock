using System;
using GK2.SmartStock;

internal static class RefillPolicyTests
{
    /// <summary>Fail the standalone executable on a policy regression.</summary>
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    /// <summary>Tests exact boundaries, consecutive shipments, resources and reset.</summary>
    static void Main()
    {
        var p = new RefillPolicy();
        Check(p.Room("wood", 250, 250, 50, 100, 1)==0, "exact half");
        Check(p.Room("wood", 249, 251, 50, 100, 1)==251, "start below half");
        Check(p.Room("wood", 450, 50, 50, 100, 1)==50, "continue after crossing half");
        Check(p.Room("wood", 500, 0, 50, 100, 1)==0, "finish");
        Check(p.Room("wood", 499, 1, 50, 100, 1)==0, "no restart after one consumed");
        Check(p.Room("coal", 480, 20, 50, 100, 20)==0, "independent target");
        Check(p.Room("coal", 240, 260, 50, 100, 20)==260, "coal start");
        Check(p.Room("coal", 490, 10, 50, 100, 20)==0, "no partial coal");
        Check(p.Room("coal", 470, 30, 50, 100, 20)==0, "coal finished");
        Check(p.Room("logs", 4, 6, 50, 100, 1)==6, "logs start");
        for (int n=5;n<10;n++) Check(p.Room("logs",n,10-n,50,100,1)==10-n,"one-log continuation");
        Check(p.Room("logs",10,0,50,100,1)==0 && p.Room("logs",9,1,50,100,1)==0,"logs full then idle");
        Check(p.Room("other",1,2,50,80,1)==2, "odd capacity and rounded goal");
        Check(p.Room("custom",10,90,30,80,1)==70, "configurable goal");
        Check(p.Room("custom",80,20,30,80,1)==0,"goal closes");
        Check(p.Room("bad",-1,10,50,100,1)==0 && p.Room("empty",0,0,50,100,1)==0,"invalid capacities");
        p.Room("reset",1,9,50,100,1); p.Clear();
        Check(p.Room("reset",8,2,50,100,1)==0,"world reset");
        Console.WriteLine("OK: refill policy and multi-shipment cycles.");
    }
}
