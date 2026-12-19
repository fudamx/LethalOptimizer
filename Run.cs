using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.HighDefinition;
using System.Collections.Generic;
using System.Reflection.Emit;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> disableSync, recordHitches, occludedChecks, sliceWake;
    ConfigEntry<int> maxFps;
    bool ownsRate,departed;
    int savedSync,savedRate,writtenRate,writtenSync;
    int shadowNow,peakShadows,losHits,audioHits,wakeOverruns;
    readonly HashSet<Light> indexedLights=new();
    readonly Dictionary<OccludeAudio,float> audioUntil=new();
    struct Wall
    {
        public Vector3 From,To;
        public Collider Blocker;
        public Matrix4x4 Matrix;
        public int Mask,Layer;
        public QueryTriggerInteraction Query;
        public float Until;
        public bool Unchanged()=>Blocker && Blocker.enabled && Blocker.gameObject.activeInHierarchy &&
            !Blocker.isTrigger && Blocker.gameObject.layer==Layer && Matrix.Equals(Blocker.transform.localToWorldMatrix);
    }
    readonly Wall[] walls=new Wall[64];

    void InitRun()
    {
        disableSync=Config.Bind(Sections.Group("Engine","DisableVSync"),"DisableVSync",true,"Off enables VSync in play. Main menu uses a software cap of at most 120 FPS.");
        maxFps=Config.Bind(Sections.Group("Engine","MaxFPS"),"MaxFPS",0,new ConfigDescription("0 = uncapped when DisableVSync is on.",new AcceptableValueRange<int>(0,1000)));
        recordHitches=Config.Bind(Sections.Group("Run","RecordHitches"),"RecordHitches",true,"Keep 300 frame samples. F10 shows the latest frame above 14 ms.");
        occludedChecks=Config.Bind(Sections.Group("Run","ThrottleOccludedChecks"),"ThrottleOccludedChecks",true,"Reuse distant blocked vision rays and throttle occluded 3D audio.");
        sliceWake=Config.Bind(Sections.Group("Run","BudgetRoomWake"),"BudgetRoomWake",true,"Spread detail visibility work over frames with a 0.4 ms target.");
        SceneManager.sceneUnloaded+=OnLevelUnload;
        Hook(typeof(StartOfRound),"ShipHasLeft",nameof(Leaving));
        Hook(typeof(HDAdditionalLightData),"OnEnable",nameof(LightStarted));
        try
        {
            var set=AccessTools.Method(typeof(IngamePlayerSettings),"SetFramerateCap");
            if(set!=null) hooks.Patch(set,postfix:new HarmonyMethod(typeof(Plugin),nameof(RateChanged)));
        }
        catch(System.Exception e) { Logger.LogWarning(e.Message); }
        try { hooks.Patch(AccessTools.Method(typeof(EnemyAI),"Update"),prefix:new HarmonyMethod(typeof(Plugin),nameof(PhasePatrol)),transpiler:new HarmonyMethod(typeof(Plugin),nameof(PatrolCalls))); }
        catch(System.Exception e) { Logger.LogWarning(e.Message); }
        foreach(var method in AccessTools.GetDeclaredMethods(typeof(EnemyAI)))
            if(method.Name is "GetAllPlayersInLineOfSight" or "GetAllPlayersInLineOfSightNonAlloc" or
                "CheckLineOfSightForPlayer" or "CheckLineOfSightForClosestPlayer")
                try { hooks.Patch(method,transpiler:new HarmonyMethod(typeof(Plugin),nameof(ReplaceRays))); }
                catch(System.Exception e) { Logger.LogWarning(method.Name+" "+e.Message); }
    }

    static void RateChanged()
    {
        if(!current || !current.master.Value) return;
        current.ownsRate=false;
        current.ApplyRate();
    }
    static void LightStarted(HDAdditionalLightData __instance)
    {
        if(current && current.landed && current.master.Value && __instance.TryGetComponent<Light>(out var light))
            { current.indexedLights.Add(light); current.nextLightAudit=0; }
    }
    void PublishLights()
    {
        indexedLights.RemoveWhere(l=>!l);
        allLights=new Light[indexedLights.Count];
        indexedLights.CopyTo(allLights);
        nextBudget=0;
    }
    void ApplyRate()
    {
        if(!master.Value) { RestoreRate(); return; }
        if(!ownsRate || QualitySettings.vSyncCount!=writtenSync) savedSync=QualitySettings.vSyncCount;
        if(!ownsRate || Application.targetFrameRate!=writtenRate) savedRate=Application.targetFrameRate;
        ownsRate=true;
        bool menu=!StartOfRound.Instance;
        writtenSync=Policy.SyncCount(disableSync.Value,menu);
        writtenRate=Policy.MenuRate(maxFps.Value,menu);
        if(QualitySettings.vSyncCount!=writtenSync) QualitySettings.vSyncCount=writtenSync;
        if(Application.targetFrameRate!=writtenRate) Application.targetFrameRate=writtenRate;
    }
    void RestoreRate()
    {
        if(!ownsRate) return;
        if(QualitySettings.vSyncCount==writtenSync) QualitySettings.vSyncCount=savedSync;
        if(Application.targetFrameRate==writtenRate) Application.targetFrameRate=savedRate;
        ownsRate=false;
    }
    void StopRun()
    {
        SceneManager.sceneUnloaded-=OnLevelUnload;
        RestoreRate();
        SetProbes(false);
    }
    static void Leaving(StartOfRound __instance)
    {
        if(current && current.round==__instance) current.Depart();
    }
    void OnLevelUnload(Scene scene)
    {
        if((landed || preIndex) && (!round || Policy.Departure(round.inShipPhase,round.shipIsLeaving))) Depart();
    }
    void Depart()
    {
        RestoreGenerator();
        departed=true;
        landed=false;
        ResetCache();
    }
    void ResetRun(bool keep)
    {
        RestoreOutsideLights();
        indexedOutside=null;
        lightCandidates.Clear();
        audioUntil.Clear();
        System.Array.Clear(walls,0,walls.Length);
        if(!keep)
        {
            indexedLights.Clear();
            shadowNow=peakShadows=0;
        }
        losHits=audioHits=wakeOverruns=0;
        lightRefresh=0;
    }
    void IndexLights()
    {
        indexedLights.Clear();
        allLights=Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        foreach(var l in allLights) indexedLights.Add(l);
        nextBudget=0;
    }
    float nextLightAudit;
    void CapLights()
    {
        if((!landed && (!preIndex || HoldIndex())) || !master.Value || !round) return;
        var cam=round.activeCamera;
        bool cap=cam && budgetLights.Value;
        if(!cap && !recordHitches.Value) return;
        if(allLights.Length==0) IndexLights();
        else if(indexedLights.Count!=allLights.Length) PublishLights();
        nextLightAudit=Time.unscaledTime+.15f;
        int n=0;
        foreach(var l in allLights)
            if(l && l.isActiveAndEnabled && l.shadows!=LightShadows.None) n++;
        int max=Presets.ShadowLimit(preset.Value,shadowLimit.Value);
        if(cap && n>max)
        {
            BudgetShadows(cam,true);
            n=Mathf.Min(max,ranked.Count);
        }
        shadowNow=n;
        if(cap) peakShadows=Mathf.Max(peakShadows,n);
    }

    // Only the boolean overload. Never suppress target selection, hearing or damage.
    static IEnumerable<CodeInstruction> ReplaceRays(IEnumerable<CodeInstruction> code)
    {
        var cast=AccessTools.Method(typeof(Physics),"Linecast",new[]{typeof(Vector3),typeof(Vector3),typeof(int),typeof(QueryTriggerInteraction)});
        var replacement=AccessTools.Method(typeof(Plugin),nameof(VisionRay));
        foreach(var op in code)
        {
            if(op.Calls(cast))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                op.opcode=OpCodes.Call; op.operand=replacement;
            }
            yield return op;
        }
    }
    static bool VisionRay(Vector3 a,Vector3 b,int mask,QueryTriggerInteraction query,EnemyAI enemy)
    {
        var p=current;
        if(!p || !p.landed || !p.master.Value || (!p.occludedChecks.Value && !p.portalAI.Value) || (a-b).sqrMagnitude<=625)
            return Physics.Linecast(a,b,mask,query);
        ref var w=ref p.walls[(a.GetHashCode()^b.GetHashCode())&63];
        float now=Time.unscaledTime;
        if(w.Until>now && w.Mask==mask && w.Query==query && w.From.Equals(a) && w.To.Equals(b) && w.Unchanged())
        {
            if(p.portalAI.Value)
            {
                if(!p.SafePatrol(enemy)) return Physics.Linecast(a,b,mask,query);
                p.blockedRays++;
            }
            p.losHits++; return true;
        }
        if(!Physics.Linecast(a,b,out var hit,mask,query)) return false;
        // Generated walls use the Room layer even when Unity's static flag is unset.
        var block=hit.collider;
        if(block && !hit.rigidbody && !block.isTrigger && (block is MeshCollider || block is BoxCollider) &&
            (block.gameObject.isStatic || block.gameObject.layer==8))
            w=new Wall{From=a,To=b,Mask=mask,Query=query,Until=now+(p.portalAI.Value?PatrolStep:.075f),Blocker=block,
                Layer=block.gameObject.layer,Matrix=block.transform.localToWorldMatrix};
        return true;
    }
}
