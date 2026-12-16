using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace LethalOptimizer.Release110;

public sealed partial class Plugin
{
    ConfigEntry<bool> foliage;
    // Vanilla compares the first material with a shared asset. Reading material
    // clones the asset, so the comparison then fails even for the correct LOD.
    static Material ReadFoliage(Renderer renderer) =>
        current && current.enabled && current.master.Value && current.foliage.Value
            ? renderer.sharedMaterial : renderer.material;

    static IEnumerable<CodeInstruction> ShareLeaves(IEnumerable<CodeInstruction> instructions)
    {
        var getter = AccessTools.PropertyGetter(typeof(Renderer),nameof(Renderer.material));
        var read = AccessTools.Method(typeof(Plugin),nameof(ReadFoliage));
        foreach(var instruction in instructions)
        {
            if(instruction.Calls(getter))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = read;
            }
            yield return instruction;
        }
    }
}
