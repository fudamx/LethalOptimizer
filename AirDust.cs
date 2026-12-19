using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    const int MoteLimit=80;
    ConfigEntry<bool> dustMotes;
    ParticleSystem dustCloud;
    Material dustSurface;
    Texture2D dustSprite;
    readonly ParticleSystem.Particle[] motes=new ParticleSystem.Particle[MoteLimit];

    // Called at the existing 5 Hz visual refresh. Simulation stays in world space
    // so turning the camera never rotates the cloud or sticks dust to the visor.
    void UpdateDust(Camera camera)
    {
        var player=round.localPlayerController;
        if(!Presets.DustVisible(Visual(dustMotes),!player.isPlayerDead && camera.isActiveAndEnabled,
            player.isInHangarShipRoom,player.isInsideFactory))
        {
            if(dustCloud && dustCloud.gameObject.activeSelf) dustCloud.gameObject.SetActive(false);
            return;
        }
        if(!dustCloud)
        {
            var shader=Shader.Find("HDRP/Lit");
            if(!shader || !shader.isSupported) return;
            CreateDust(camera,shader);
        }
        if(!dustCloud.gameObject.activeSelf)
        {
            dustCloud.gameObject.SetActive(true);
            dustCloud.Play(false);
            return;
        }
        // Recycle distant particles ahead of the 6.5 m boundary, including after teleports.
        var eye=camera.transform.position;
        int count=dustCloud.GetParticles(motes);
        bool moved=false;
        for(int i=0;i<count;i++)
        {
            var offset=motes[i].position-eye;
            if(offset.sqrMagnitude<=4.25f*4.25f) continue;
            motes[i].position=eye-offset.normalized*3.4f;
            moved=true;
        }
        if(moved) dustCloud.SetParticles(motes,count);
    }

    void CreateDust(Camera camera,Shader shader)
    {
        if(!dustSurface)
        {
            using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("LO.mote.png");
            using var reader=new System.IO.BinaryReader(stream);
            dustSprite=new Texture2D(2,2,TextureFormat.RGBA32,true,true){name="LO mote"};
            ImageConversion.LoadImage(dustSprite,reader.ReadBytes((int)stream.Length),true);
            dustSprite.wrapMode=TextureWrapMode.Clamp;
            dustSurface=new Material(shader){name="LO airborne flecks",renderQueue=3000};
            dustSurface.SetFloat("_SurfaceType",1);
            dustSurface.SetFloat("_BlendMode",0);
            dustSurface.SetFloat("_EnableBlendModePreserveSpecularLighting",0);
            dustSurface.SetFloat("_ReceivesSSRTransparent",0);
            dustSurface.SetFloat("_Smoothness",.05f);
            dustSurface.SetColor("_BaseColor",new Color(.82f,.86f,.91f,.52f));
            dustSurface.SetTexture(BaseMapId,dustSprite);
            HDMaterial.ValidateMaterial(dustSurface);
        }
        var go=new GameObject("LO airborne flecks");
        go.SetActive(false);
        go.transform.SetParent(camera.transform,false);
        dustCloud=go.AddComponent<ParticleSystem>();
        dustCloud.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
        dustCloud.randomSeed=2154;
        var main=dustCloud.main;
        main.playOnAwake=false;
        main.maxParticles=MoteLimit;
        main.simulationSpace=ParticleSystemSimulationSpace.World;
        main.scalingMode=ParticleSystemScalingMode.Shape;
        main.loop=true;
        main.duration=7;
        main.prewarm=true;
        main.startLifetime=new ParticleSystem.MinMaxCurve(5,7);
        main.startSpeed=new ParticleSystem.MinMaxCurve(.025f,.105f);
        main.startSize=new ParticleSystem.MinMaxCurve(.009f,.023f);
        var emission=dustCloud.emission;
        emission.rateOverTime=13;
        var shape=dustCloud.shape;
        shape.enabled=true;
        shape.shapeType=ParticleSystemShapeType.Sphere;
        shape.radius=3.45f;
        shape.radiusThickness=1;
        shape.randomDirectionAmount=1;
        var fade=dustCloud.sizeOverLifetime;
        fade.enabled=true;
        fade.size=new ParticleSystem.MinMaxCurve(1,new AnimationCurve(
            new Keyframe(0,0),new Keyframe(.14f,1),new Keyframe(.83f,1),new Keyframe(1,0)));
        var renderer=go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial=dustSurface;
        renderer.renderMode=ParticleSystemRenderMode.Billboard;
        renderer.maxParticleSize=.009f;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
        renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
    }

    void ReleaseDust()
    {
        if(dustCloud) { dustCloud.gameObject.SetActive(false); Destroy(dustCloud.gameObject); }
        if(dustSurface) Destroy(dustSurface);
        if(dustSprite) Destroy(dustSprite);
        dustCloud=null;
        dustSurface=null;
        dustSprite=null;
    }
}
