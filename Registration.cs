using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Clock = System.Diagnostics.Stopwatch;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<float> milliseconds;
    ConfigEntry<bool> animations;
    IEnumerator<int> discovery;
    readonly List<GameObject> roots=new();
    readonly Stack<Transform> pendingNodes=new(1024);
    readonly List<Component> components=new(32);
    readonly List<Renderer> itemMeshes=new();
    readonly List<Light> foundLights=new();
    readonly List<Renderer> foundMeshes=new();
    readonly List<EnemyAI> foundEnemies=new();
    readonly List<DecalProjector> foundDecals=new();
    readonly List<HDAdditionalLightData> foundHdr=new();
    readonly List<SkinnedMeshRenderer> foundSkins=new();
    readonly List<ParticleSystem> foundEffects=new();
    readonly List<(Renderer,GrabbableObject)> foundLoot=new();
    readonly List<(Rigidbody,GrabbableObject,DeadBodyInfo)> foundBodies=new();
    readonly List<Animator> decorative=new();
    readonly Dictionary<Animator,AnimatorCullingMode> culled=new();
    readonly Plane[] planes=new Plane[6];
    int animatorCursor;
    long worstSlice,indexPeak;
    int indexFrames;
    int overruns,roomVisits,roomSkips;
    readonly HashSet<DunGen.Tile> indexedRooms=new();

    void InitRegistration()
    {
        // Compile the CPU-heavy registration methods once in the loading screen.
        try
        {
            foreach(var name in new[]{nameof(EntranceHall),nameof(ProtectSpot),nameof(ProtectedFan),nameof(TrackManual),nameof(IndexCell),nameof(IndexFx),nameof(PreparePart),nameof(AuditBlocks),
                nameof(QueueJoin),nameof(CombineGroup),nameof(Candidate),nameof(DungeonMesh),nameof(TrackGrid),
                nameof(JoinRoom),nameof(MapDoors),nameof(FinishTile)})
            {
                var method=HarmonyLib.AccessTools.Method(typeof(Plugin),name);
                var iterator=System.Attribute.GetCustomAttribute(method,typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute))
                    as System.Runtime.CompilerServices.IteratorStateMachineAttribute;
                if(iterator!=null) method=HarmonyLib.AccessTools.Method(iterator.StateMachineType,"MoveNext");
                method.MethodHandle.GetFunctionPointer();
            }
        }
        catch(System.Exception ex) { Logger.LogDebug(ex.Message); }
        // Force iterator MoveNext compilation outside gameplay without walking the scene.
        using(var warm=Discover(true)) warm.MoveNext();
        using(var warm=IndexRoom(null)) warm.MoveNext();
        using(var warm=RegisterDecorations(null).GetEnumerator()) warm.MoveNext();
        milliseconds=Config.Bind(Sections.Group("CPU","BudgetMs"),"BudgetMs",.35f,new ConfigDescription("Registration time target per frame. An in-flight Unity operation can exceed it.",new AcceptableValueRange<float>(.1f,1f)));
        animations=Config.Bind(Sections.Group("CPU","DecorativeAnimators"),"DecorativeAnimators",true,"Cull distant offscreen cosmetic room animation without animation events.");
    }

    void Register()
    {
        if(rooms==null && master.Value && landed)
        {
            var generator=RoundManager.Instance?.dungeonGenerator;
            if(generator && generator.Generator.CurrentDungeon!=null)
                rooms=generator.Generator.CurrentDungeon.AllTiles;
        }
        bool building=rooms!=null && roomIndex<rooms.Count;
        if(!building && discovery==null && Time.unscaledTime<refresh) return;
        long start=Clock.GetTimestamp();
        long limit=building && sliceGeneration.Value ? Policy.IndexTicks(Clock.Frequency) : Policy.Ticks(milliseconds.Value,Clock.Frequency);
        // Keep headroom for the final indivisible native call.
        long until=start+(building && sliceGeneration.Value ? limit/2 : limit*2/3);
        do
        {
            if(building)
            {
                var tile=rooms[roomIndex];
                if(indexing==null && tile && indexedRooms.Add(tile))
                {
                    roomVisits++;
                    indexing=IndexRoom(tile);
                }
                if(indexing!=null)
                {
                    if(indexing.MoveNext()) continue;
                    indexing.Dispose(); indexing=null;
                }
                else roomSkips++;
                roomIndex++;
                if(roomIndex%16==0 || roomIndex==rooms.Count) sweeping=true;
                if(roomIndex>=rooms.Count || (sliceGeneration.Value && roomIndex%Policy.TileSlice(rooms.Count)==0)) break;
            }
            else
            {
                discovery ??=Discover();
                if(discovery.MoveNext()) continue;
                discovery.Dispose(); discovery=null;
                refresh=Time.unscaledTime+(panel && panel.activeSelf ? 5 : 24);
                break;
            }
        } while(Clock.GetTimestamp()<until);
        long elapsed=Clock.GetTimestamp()-start;
        if(building) { indexFrames++; if(elapsed>indexPeak) indexPeak=elapsed; }
        if(elapsed>limit) overruns++;
        if(elapsed>worstSlice) worstSlice=elapsed;
    }

    void ClearStaging()
    {
        roots.Clear(); pendingNodes.Clear(); components.Clear(); itemMeshes.Clear(); itemBodies.Clear();
        foundHdr.Clear(); foundEffects.Clear(); foundSkins.Clear(); foundBodies.Clear(); foundLoot.Clear();
        foundLights.Clear(); foundMeshes.Clear(); foundDecals.Clear(); foundEnemies.Clear();
    }

    IEnumerator<int> Discover(bool warm=false)
    {
        if(warm) yield break;
        ClearStaging();
        bool show=panel && panel.activeSelf;
        for(int i=0;i<SceneManager.sceneCount;i++)
        {
            var scene=SceneManager.GetSceneAt(i);
            if(!scene.isLoaded) continue;
            scene.GetRootGameObjects(roots);
            foreach(var root in roots)
            {
                yield return 0;
                if(root) pendingNodes.Push(root.transform);
            }
        }
        while(pendingNodes.Count!=0)
        {
            yield return 0;
            var t=pendingNodes.Pop();
            if(!t || !t.gameObject.activeInHierarchy) continue;
            for(int i=t.childCount-1;i>=0;i--)
            {
                if((i&31)==31) yield return 0;
                if(!t) break;
                if(i<t.childCount) pendingNodes.Push(t.GetChild(i));
            }
            if(!t) continue;
            t.GetComponents(components);
            foreach(var c in components)
            {
                if(c && master.Value) PackObject(c);
                if(!c) continue;
                if(master.Value && landed)
                {
                    if(c is Camera ui) SetUi(ui);
                    else if(c is UnityEngine.UI.Graphic layer) WatchLayer(layer);
                }
                if(c is Renderer r)
                {
                    if(show) foundMeshes.Add(r);
                    if(landed && r is MeshRenderer moonMesh) IndexMoonProp(moonMesh);
                    if(Use(exterior) && r.transform.position.y>-90 && !r.GetComponentInParent<DunGen.Tile>() && !r.GetComponentInParent<GrabbableObject>())
                    {
                        var n=r.name.ToLowerInvariant();
                        if(n=="terrainmap" && r is MeshRenderer && r.TryGetComponent<MeshCollider>(out var ground) &&
                           ground.sharedMesh && ground.sharedMesh.name=="Grid") continue;
                        if(n.Contains("tree") || n.Contains("bush") || n.Contains("terrain") || n.Contains("shiphull") ||
                           (r is ParticleSystemRenderer && (n.Contains("rain") || n.Contains("snow") || n.Contains("storm"))))
                            if(!outside.Contains(r)) outside.Add(r);
                    }
                    if(r is SkinnedMeshRenderer sk && (skins.Value || distantSkins.Value || boneLimit.Value))
                    {
                        foundSkins.Add(sk);
                        if(sk.updateWhenOffscreen && (sk.GetComponentInParent<EnemyAI>() || sk.GetComponentInParent<DeadBodyInfo>()))
                            enemySkins.Add(sk);
                    }
                }
                else if(c is MeshCollider surface && master.Value && landed) RegisterSurface(surface);
                else if(c is Animator anim && master.Value && landed) TrackFixture(anim);
                else if(c is AudioReverbFilter filter && filter.GetComponent<AudioSource>() && !filter.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>() && !filters.Contains(filter)) filters.Add(filter);
                else if(c is Light light && (show || budgetLights.Value)) foundLights.Add(light);
                else if(c is EnemyAI enemy && show) foundEnemies.Add(enemy);
                else if(c is HDAdditionalLightData hd && volume.Value) foundHdr.Add(hd);
                else if(c is DecalProjector d)
                {
                    foundDecals.Add(d);
                    if(master.Value && landed && (decals.Value || Strip)) LimitDecal(d,Policy.Decal(fade.Value));
                }
                else if(c is ParticleSystem p && particles.Value && Ambient(p)) foundEffects.Add(p);
                else if(c is GrabbableObject item && item.itemProperties && item.itemProperties.isScrap)
                {
                    item.GetComponentsInChildren(true,itemMeshes);
                    foreach(var mesh in itemMeshes)
                        if((mesh is MeshRenderer || mesh is SkinnedMeshRenderer) && mesh.bounds.size.sqrMagnitude<=2.25f)
                            foundLoot.Add((mesh,item));
                    item.GetComponentsInChildren(false,itemBodies);
                    foreach(var body in itemBodies) foundBodies.Add((body,item,null));
                }
                else if(c is DeadBodyInfo corpse)
                {
                    corpse.GetComponentsInChildren(false,itemBodies);
                    foreach(var body in itemBodies) foundBodies.Add((body,null,corpse));
                }
            }
        }
        while(moonGroups.Count!=0) { yield return 0; FlushMoonGroup(); }
        if(show || budgetLights.Value) { foreach(var light in foundLights) if(light) indexedLights.Add(light);
            PublishLights(); yield return 0; }
        if(show)
        {
            renderers=foundMeshes.ToArray(); yield return 0;
            enemies=foundEnemies.ToArray();
        }
        projectors=foundDecals.ToArray();
        hdr=foundHdr.ToArray(); animated=foundSkins.ToArray();
        ambient.Clear(); ambient.AddRange(foundEffects);
        loot.Clear(); loot.AddRange(foundLoot);
        bodies.Clear(); bodies.AddRange(foundBodies);
        ClearStaging();
    }

    void StopRegistration()
    {
        indexing?.Dispose(); indexing=null;
        discovery?.Dispose(); discovery=null;
        ClearStaging();
        foreach(var pair in culled) if(pair.Key) pair.Key.cullingMode=pair.Value;
        indexedRooms.Clear(); roomVisits=roomSkips=0;
        roomAnimators.Clear(); visualParts.Clear();
        culled.Clear(); decorative.Clear(); animatorCursor=0;
    }
    readonly List<Animator> roomAnimators=new();
    readonly List<Renderer> visualParts=new();
    IEnumerable<int> RegisterDecorations(DunGen.Tile tile)
    {
        if(!tile || (!animations.Value && !cullProps.Value)) yield break;
        foreach(var a in roomAnimators)
        {
            yield return 0;
            if(!tile) yield break;
            if(!a || ProtectedFan(a) || !a.runtimeAnimatorController || a.applyRootMotion ||
               a.GetComponentInParent<EnemyAI>() || a.GetComponentInParent<GrabbableObject>() ||
               a.GetComponentInParent<DoorLock>() || a.GetComponentInParent<AnimatedObjectTrigger>() ||
               a.GetComponentInParent<SteamValveHazard>() || a.GetComponentInParent<GameNetcodeStuff.PlayerControllerB>() ||
               a.GetComponentInChildren<Collider>(true) || a.GetComponentInChildren<MonoBehaviour>(true)) continue;
            bool safe=true;
            foreach(var clip in a.runtimeAnimatorController.animationClips)
                if(clip && clip.events.Length!=0) { safe=false; break; }
            if(safe && a.GetComponentInChildren<Renderer>(true))
            {
                if(Presets.FixedPart(a.runtimeAnimatorController.name) && TrackManual(a)) continue;
                if(animations.Value) decorative.Add(a);
                if(cullProps.Value && Presets.Cosmetic(a.runtimeAnimatorController.name) &&
                   a.cullingMode==AnimatorCullingMode.AlwaysAnimate && a.GetBehaviours<StateMachineBehaviour>().Length==0)
                {
                    culled.TryAdd(a,a.cullingMode);
                    cosmetic.Add(a);
                    a.cullingMode=AnimatorCullingMode.CullCompletely;
                }
            }
        }
        roomAnimators.Clear();
    }

    void CullAnimation(Camera cam)
    {
        if(!cam || decorative.Count==0) return;
        GeometryUtility.CalculateFrustumPlanes(cam,planes);
        for(int i=0;i<Mathf.Min(8,decorative.Count);i++)
        {
            var a=decorative[animatorCursor++%decorative.Count];
            if(!a || cosmetic.Contains(a)) continue;
            bool off=a.isActiveAndEnabled && Policy.Distant((cam.transform.position-a.transform.position).sqrMagnitude,far.Value);
            if(off)
            {
                a.GetComponentsInChildren(false,visualParts);
                if(visualParts.Count==0) off=false;
                foreach(var r in visualParts)
                    if(r.isVisible || GeometryUtility.TestPlanesAABB(planes,r.bounds)) { off=false; break; }
            }
            if(off && a.cullingMode!=AnimatorCullingMode.CullCompletely)
            {
                culled.TryAdd(a,a.cullingMode);
                a.cullingMode=AnimatorCullingMode.CullCompletely;
            }
            else if(!off && culled.TryGetValue(a,out var previous))
            {
                if(a.cullingMode==AnimatorCullingMode.CullCompletely) a.cullingMode=previous;
                culled.Remove(a);
            }
        }
    }
}
