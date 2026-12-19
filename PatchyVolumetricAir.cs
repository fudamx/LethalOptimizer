using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    ConfigEntry<bool> smoke;
    Texture3D wisps;
    LocalVolumetricFog patchyAir;

    void BakeAir()
    {
        if(!SystemInfo.supports3DTextures || !SystemInfo.SupportsTextureFormat(TextureFormat.Alpha8)) return;
        // HDRP uses the alpha-only branch of DefaultFogVolume for this format.
        const int n=SmokeNoise.Size;
        wisps=new Texture3D(n,n,n,TextureFormat.Alpha8,false)
        {
            name="LO Wisps",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear
        };
        wisps.SetPixelData(SmokeNoise.Bake(),0);
        wisps.Apply(false,true);
    }

    void UpdateAir(Camera camera)
    {
        var player=round.localPlayerController;
        if(!wisps || !Presets.DustVisible(allowFog && Visual(smoke),
            !player.isPlayerDead && camera.isActiveAndEnabled,player.isInHangarShipRoom,player.isInsideFactory))
        {
            if(patchyAir && patchyAir.enabled) patchyAir.enabled=false;
            return;
        }
        if(!patchyAir)
        {
            var go=new GameObject("LO PatchyVolumetricAir");
            go.SetActive(false);
            patchyAir=go.AddComponent<LocalVolumetricFog>();
            ref var f=ref patchyAir.parameters;
            f.maskMode=LocalVolumetricFogMaskMode.Texture;
            f.volumeMask=wisps;
            f.blendingMode=LocalVolumetricFogBlendingMode.Additive;
            f.textureScrollingSpeed=new Vector3(.035f,.018f,-.025f);
            f.size=new Vector3(15,9,15);
            f.textureTiling=new Vector3(5,3,5);
            f.positiveFade=f.negativeFade=new Vector3(.22f,.19f,.22f);
            f.distanceFadeStart=4;
            f.distanceFadeEnd=7;
            f.albedo=new Color(.64f,.68f,.72f,1);
            f.meanFreePath=34f;
            // Apply after the stock ship's FogExclusionZone (Overwrite, priority 5).
            f.priority=6;
        }
        // Snap by whole texture periods. The interior noise stays fixed in world
        // space while HDRP scrolls it continuously, even between 5 Hz updates.
        var pos=camera.transform.position;
        var center=new Vector3(3*Mathf.Round(pos.x/3),3*Mathf.Round((pos.y+.6f)/3),3*Mathf.Round(pos.z/3));
        if(patchyAir.transform.position!=center) patchyAir.transform.position=center;
        if(!patchyAir.gameObject.activeSelf) patchyAir.gameObject.SetActive(true);
        if(!patchyAir.enabled) patchyAir.enabled=true;
    }

    void ReleaseAir()
    {
        if(!patchyAir) return;
        patchyAir.gameObject.SetActive(false);
        Destroy(patchyAir.gameObject);
        patchyAir=null;
    }
}
