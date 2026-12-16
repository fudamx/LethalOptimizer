namespace LethalOptimizer;
public enum Preset { Balanced, Performance, UltraFPS, Custom }
internal static class Presets
{
    internal static bool Resolve(Preset p,string key,bool manual) => p==Preset.Custom ? manual :
        key=="DisableSSAO" ? p==Preset.UltraFPS :
        key=="ReduceVolumetricFog" ? p!=Preset.Balanced : true;
    internal static float Fog(Preset p) => p==Preset.UltraFPS ? .04f : .10f;
    internal static bool Far(float sq,bool sleeping) => sq>(sleeping?36*36:38*38);
}
