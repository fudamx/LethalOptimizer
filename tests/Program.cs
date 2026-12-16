using LethalOptimizer;
var checks = new[] {
    !Policy.Cull(1600,40,false), Policy.Cull(1601,40,false),
    Policy.Cull(1444,40,true), !Policy.Cull(1369,40,true),
    !Policy.Cull(1225,-1,false), Policy.Cull(2026,999,false),
    Policy.Decal(0)==1, Policy.Decal(200)==100, Policy.Decal(25)==25
};
for(int i=0;i<checks.Length;i++) if(!checks[i]) throw new System.Exception($"Failed {i}");
System.Console.WriteLine($"{checks.Length} passed");
