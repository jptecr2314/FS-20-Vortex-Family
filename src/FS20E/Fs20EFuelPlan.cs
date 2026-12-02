// Local candidate fuel policy. No registration or installed-game hooks.
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
namespace FS20EFuelStudy {
 [Serializable] public sealed class Allocation { public string owner; public float capacity_kg; }
 [Serializable] public sealed class FuelPlan { public string schema; public float density_kg_l, capacity_kg; public Allocation[] allocations; }
 public static class Fs20EFuelPlan {
  public static FieldInfo NativeField(string name){for(var t=typeof(FuelTank);t!=null;t=t.BaseType){var f=t.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);if(f!=null)return f;}throw new MissingFieldException(name);}
  static readonly FieldInfo Capacity=NativeField("fuelCapacity");
  public static FuelTank[] Apply(Transform root,FuelPlan plan) {
   if(root.gameObject.activeInHierarchy)throw new InvalidOperationException("Configure inactive prefab only.");
   if(plan.schema!="fs20e-fuel-study-1"||plan.allocations==null||plan.allocations.Length!=10||Capacity==null)throw new InvalidOperationException("Fuel contract mismatch: schema="+plan.schema+" allocations="+(plan.allocations==null?-1:plan.allocations.Length)+" field="+(Capacity!=null));
   if(plan.allocations.Select(x=>x.owner).Distinct().Count()!=10||Math.Abs(plan.allocations.Sum(x=>x.capacity_kg)-plan.capacity_kg)>.01f)throw new InvalidOperationException("Duplicate owners or capacity mismatch.");
   var owners=plan.allocations.Select(x=>x.owner==""?root:root.Find(x.owner)).ToArray();
   if(owners.Any(x=>x==null||x.GetComponent<FuelTank>()==null))throw new InvalidOperationException("Native donor fuel owners missing.");
   if(plan.allocations.Any(x=>float.IsNaN(x.capacity_kg)||float.IsInfinity(x.capacity_kg)||x.capacity_kg<0))throw new InvalidOperationException("Invalid fuel capacity.");
   // Reset all donor tanks, including any extra A/AHS central tank. Never add
   // the original 2,800 kg wholesale on top of the newly measured cells.
   var tanks=root.GetComponentsInChildren<FuelTank>(true);
   foreach(var tank in tanks){Capacity.SetValue(tank,0f);tank.fuelMass=0f;}
   for(int i=0;i<owners.Length;i++)Capacity.SetValue(owners[i].GetComponent<FuelTank>(),plan.allocations[i].capacity_kg);
   return tanks;
  }
  public static void Fill(FuelTank[] tanks,float fraction) {
   if(float.IsNaN(fraction)||float.IsInfinity(fraction)||fraction<0||fraction>1)throw new ArgumentOutOfRangeException("fraction");
   foreach(var tank in tanks)tank.fuelMass=tank.GetCapacity()*fraction;
  }
  // Numerical bench only: native engines retain responsibility for consuming
  // fuel in a future integrated prefab. Do not attach this step to Update.
  public static float ConsumeForStudy(FuelTank[] tanks,float requestedKg) {
   if(float.IsNaN(requestedKg)||float.IsInfinity(requestedKg)||requestedKg<0)throw new ArgumentOutOfRangeException("requestedKg");
   float available=tanks.Sum(t=>t.fuelMass),used=Math.Min(available,requestedKg);
   if(available>0)foreach(var t in tanks)t.fuelMass=Math.Max(0,t.fuelMass*(1-used/available));
   return used;
  }
 }
}
