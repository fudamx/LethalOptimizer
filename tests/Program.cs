using LethalOptimizer;
var checks = new[] {
    Policy.End(0,147,192)==147, Policy.End(12,300,192)==204,
    Policy.End(300,300,192)==300, Policy.End(0,0,192)==0,
    !Policy.Hide(1089,33,false), Policy.Hide(1090,33,false),
    Policy.Hide(1024,33,true), !Policy.Hide(961,33,true),
    !Policy.Hide(900,-1,false), Policy.Hide(1226,99,false),
    Policy.Interval(0)==.1f, Policy.Interval(12)==1f/12, Policy.Interval(99)==1f/15,
    Policy.Cull(1445,38,false), !Policy.Cull(1225,38,true),
    !Policy.Cull(1600,40,false), Policy.Cull(1601,40,false),
    Policy.Cull(1444,40,true), !Policy.Cull(1369,40,true),
    !Policy.Cull(1225,-1,false), Policy.Cull(2026,999,false),
    Policy.Decal(0)==1, Policy.Decal(200)==100, Policy.Decal(25)==25
};
for(int i=0;i<checks.Length;i++) if(!checks[i]) throw new System.Exception($"Failed {i}");
System.Console.WriteLine($"{checks.Length} passed");
