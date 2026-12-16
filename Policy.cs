namespace LethalOptimizer;
internal static class Policy
{
    internal static float Interval(int hz) => 1f / System.Math.Max(10,System.Math.Min(15,hz));
    internal const int MinDistance = 35, MaxDistance = 45, MinDecal = 1, MaxDecal = 100;
    internal static bool Cull(float squared, int range, bool alreadyOff)
    {
        int limit = System.Math.Max(MinDistance, System.Math.Min(range, MaxDistance));
        if (alreadyOff) limit -= 3;
        return squared > limit * limit;
    }
    internal static int Decal(int value) => System.Math.Max(MinDecal, System.Math.Min(MaxDecal, value));
}
