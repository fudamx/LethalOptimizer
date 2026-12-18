using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using GameNetcodeStuff;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> keepShadows,cullProps,terrainView,terrainPhysics,trimPhysics,guardRadar,guardSlots;
    Preset lastPreset;
    readonly HashSet<Animator> cosmetic=new();
    void InitPacing()
    {
        ConfigEntry<bool> Switch(string name,string help,bool enabled=true) =>
            Config.Bind(Sections.Group("Pacing",name),name,enabled,help);
        keepShadows=Switch("PreserveShadowBudget","Keep the light index during configuration changes.");
        cullProps=Switch("CullCosmeticAnimators","Cull verified event-free facility fan controllers offscreen.");
        terrainView=Switch("CullExteriorTerrain","Hide the exterior terrain mesh inside the facility.");
        terrainPhysics=Switch("CullExteriorTerrainCollider","Experimental. Non-host clients only, while everyone is inside.",false);
        trimPhysics=Switch("CullDistantTrimColliders","Experimental. Static non-interactive trim only, non-host clients.",false);
        guardRadar=Switch("GuardRadarText","Ignore duplicate vanilla map target name writes.");
        guardSlots=Switch("GuardInventoryFrames","Limit cosmetic border changes of empty unselected vanilla inventory slots.");
        lastPreset=preset.Value;
    }

    void ApplySetting(ConfigEntryBase entry)
    {
        bool preserve=keepShadows.Value && master.Value && landed && budgetLights.Value;
        bool fast=preserve && Presets.RetainIndex(lastPreset,preset.Value);
        if(fast && entry==preset && !stripPasses.Value && ultraStrip.Value && (lastPreset==Preset.UltraFPS)!=(preset.Value==Preset.UltraFPS))
        {
            foreach(var pair in marks)
                if(pair.Key) pair.Key.drawDistance=System.Math.Min(pair.Value.distance,Strip ? 20 : Policy.Decal(fade.Value));
            refresh=0;
        }
        lastPreset=preset.Value;
        if(entry==guardSlots || entry==guardRadar) { slotFrames.Clear(); FlushRadar(true); return; }
        if(entry==keepShadows) return;
        if(entry==terrainView || entry==terrainPhysics || entry==trimPhysics)
        {
            WakeSurface();
            return;
        }
        if(fast && entry==preset)
        {
            RestoreCamera();
            ResetFog();
            if(round && round.activeCamera)
            {
                var cam=round.activeCamera;
                bool inside=Inside(cam);
                AdjustCamera(cam,inside);
                FogBudget(cam,inside);
            }
        }
        else if(!preserve || (entry!=shadowLimit && entry!=motion))
            ResetScene(preserve);
        nextBudget=0;
        if(preserve && round && round.activeCamera) RenderTick(round.activeCamera);
    }

    readonly Status radarText=new();
    bool flushingRadar;
    void FlushRadar(bool reset)
    {
        flushingRadar=true;
        try { radarText.Flush(round ? round.mapScreenPlayerName : null,reset); }
        finally { flushingRadar=false; }
    }

    // Only the vanilla inventory border animation. Never patch Graphic dirty flags.
    readonly struct FrameState
    {
        readonly Color color;
        readonly Sprite sprite;
        readonly Material material;
        readonly float fill;
        readonly Rect rect;
        readonly bool raycast;
        readonly bool center;
        readonly float multiplier;
        readonly Image.Type type;
        readonly float next;
        readonly bool border;
        public FrameState(Image image)
        {
            color=image.color; sprite=image.overrideSprite; material=image.material;
            fill=image.fillAmount; rect=image.rectTransform.rect; raycast=image.raycastTarget;
            next=Time.unscaledTime+.2f;
            border=sprite && sprite.name.StartsWith("DialogueBox1Frame ",System.StringComparison.Ordinal);
            type=image.type; center=image.fillCenter; multiplier=image.pixelsPerUnitMultiplier;
        }
        public bool Skip(FrameState old,PlayerControllerB player,int index,Animator anim) =>
            type==old.type && center==old.center && multiplier==old.multiplier &&
            color.Equals(old.color) &&
            material==old.material && fill==old.fill && rect.Equals(old.rect) && raycast==old.raycast &&
            (sprite==old.sprite || (old.border && border && player && player.ItemSlots!=null &&
             index<player.ItemSlots.Length && Presets.IdleBorder(index==player.currentItemSlot,
                 !player.ItemSlots[index],anim.GetCurrentAnimatorStateInfo(0).loop,
                 player.isPlayerDead || player.isGrabbingObjectAnimation || player.inSpecialInteractAnimation,
                 Time.unscaledTime,old.next)));
    }
    readonly Dictionary<Image,FrameState> slotFrames=new();
    static bool SlotAnimation(Image __instance)
    {
        var p=current;
        if(!p || !p.enabled || !p.master.Value || !p.guardSlots.Value || !__instance || !__instance.isActiveAndEnabled) return true;
        var hud=HUDManager.Instance;
        if(!hud || hud.itemSlotIconFrames==null) return true;
        for(int index=0;index<hud.itemSlotIconFrames.Length;index++)
        {
            if(!ReferenceEquals(hud.itemSlotIconFrames[index],__instance)) continue;
            if(__instance.type!=Image.Type.Sliced || !__instance.TryGetComponent<Animator>(out var anim) ||
               !anim.runtimeAnimatorController || anim.runtimeAnimatorController.name!="Image (1)" || !anim.isActiveAndEnabled || !anim.isInitialized || anim.IsInTransition(0))
            {
                p.slotFrames.Remove(__instance);
                return true;
            }
            var state=new FrameState(__instance);
            if(p.slotFrames.TryGetValue(__instance,out var before) &&
               state.Skip(before,GameNetworkManager.Instance?.localPlayerController,index,anim)) return false;
            p.slotFrames[__instance]=state;
            return true;
        }
        return true;
    }
    void InstallPacingHooks()
    {
        try
        {
            var apply=AccessTools.DeclaredMethod(typeof(Image),"OnDidApplyAnimationProperties");
            if(apply!=null) hooks.Patch(apply,prefix:new HarmonyMethod(typeof(Plugin),nameof(SlotAnimation)));
            var teleport=AccessTools.Method(typeof(PlayerControllerB),"TeleportPlayer");
            if(teleport!=null) hooks.Patch(teleport,prefix:new HarmonyMethod(typeof(Plugin),nameof(BeforeMove)));
        }
        catch(System.Exception e){ Logger.LogWarning(e.Message); }
    }

    MeshCollider grid;
    MeshRenderer terrainMesh;
    bool ownsGrid,ownsTerrain;
    readonly List<(MeshCollider collider,Bounds bounds)> trim=new();
    readonly HashSet<MeshCollider> pausedTrim=new();
    int resumeFrame;
    void RegisterSurface(MeshCollider c)
    {
        if(!c.enabled || c.attachedRigidbody || c.isTrigger || !c.sharedMesh) return;
        if(c.name=="terrainMap" && c.sharedMesh.name=="Grid" && c.gameObject.layer==8 &&
           !c.GetComponentInParent<DunGen.Tile>() && c.TryGetComponent<MeshRenderer>(out var mesh))
        {
            if(!grid) { grid=c; terrainMesh=mesh; }
            return;
        }
        if(!c.gameObject.isStatic || c.gameObject.layer!=0 || !Presets.TrimCollision(c.name.ToLowerInvariant()) ||
           !c.GetComponentInParent<DunGen.Tile>() || c.GetComponentInParent<Unity.Netcode.NetworkObject>() ||
           c.GetComponentInParent<Animator>() || c.GetComponentInParent<InteractTrigger>() ||
           c.GetComponentInParent<DoorLock>() || c.GetComponentInParent<GrabbableObject>() ||
           c.GetComponentInParent<UnityEngine.AI.NavMeshObstacle>() || c.GetComponentInParent<AnimatedObjectTrigger>()) return;
        foreach(var part in trim) if(part.collider==c) return;
        trim.Add((c,c.bounds));
    }
    static void BeforeMove()
    {
        if(!current || !current.enabled) return;
        current.WakeSurface();
        current.resumeFrame=Time.frameCount+2;
    }
    void WakeSurface()
    {
        if(ownsTerrain && terrainMesh) terrainMesh.forceRenderingOff=false;
        if(ownsGrid && grid) grid.enabled=true;
        ownsTerrain=ownsGrid=false;
        foreach(var c in pausedTrim) if(c) c.enabled=true;
        pausedTrim.Clear();
    }
    void RestoreCollision()
    {
        WakeSurface();
        trim.Clear(); grid=null; terrainMesh=null;
    }
    void CheckCollision()
    {
        var cam=round ? round.activeCamera : null;
        bool inside=master.Value && landed && cam && Inside(cam) && Time.frameCount>resumeFrame &&
            cam.transform.position.y < -90;
        if(!inside)
        {
            if(ownsTerrain || ownsGrid || pausedTrim.Count!=0) WakeSurface();
            return;
        }
        if(terrainView.Value && terrainMesh && !terrainMesh.forceRenderingOff && Idle())
        { terrainMesh.forceRenderingOff=true; ownsTerrain=true; }
        else if(ownsTerrain && !Idle()) { if(terrainMesh) terrainMesh.forceRenderingOff=false; ownsTerrain=false; }
        if(!terrainPhysics.Value && !trimPhysics.Value) return;
        bool occupied=false;
        foreach(var pl in round.allPlayerScripts)
            if(pl && pl.isPlayerControlled && !pl.isPlayerDead && !pl.isInsideFactory) { occupied=true; break; }
        // Never remove the ground under server-authoritative physics.
        if(!Presets.LocalPhysics(round.IsServer,inside,occupied,Time.frameCount<=resumeFrame))
        {
            if(ownsGrid || pausedTrim.Count!=0) WakeSurface();
            return;
        }
        if(terrainPhysics.Value && grid && grid.enabled && !ownsGrid) { grid.enabled=false; ownsGrid=true; }
        if(!trimPhysics.Value) return;
        foreach(var part in trim)
        {
            var c=part.collider;
            if(!c) continue;
            bool far=true;
            foreach(var pl in round.allPlayerScripts)
                if(pl && pl.isPlayerControlled && !pl.isPlayerDead &&
                   part.bounds.SqrDistance(pl.transform.position)<2500) { far=false; break; }
            if(far && c.enabled)
            { pausedTrim.Add(c); c.enabled=false; }
            else if(!far && pausedTrim.Remove(c)) c.enabled=true;
        }
    }
}
