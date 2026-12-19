using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace LethalOptimizer.V1110;

public sealed partial class Plugin
{
    sealed partial class SettingsView
    {
        readonly Dictionary<CanvasGroup,(float alpha,bool blocks,bool added)> covered=new();
        void Cover(bool hide)
        {
            if(!hide)
            {
                foreach(var pair in covered)
                {
                    if(!pair.Key) continue;
                    pair.Key.alpha=pair.Value.alpha;
                    pair.Key.blocksRaycasts=pair.Value.blocks;
                    if(pair.Value.added) Destroy(pair.Key);
                }
                covered.Clear();
                return;
            }
            foreach(Transform child in Parent)
            {
                if(!child.GetComponent<SettingsOption>() && child.name is not
                    ("Headers" or "MicSettings" or "BrightnessSetting" or "JoinACrew" or "BackButton" or
                     "Confirm" or "KeybindingsButton" or "SetToDefault" or "ControlsOptions" or "JoinCode" or "FramerateCounter")) continue;
                bool added=!child.TryGetComponent<CanvasGroup>(out var group);
                if(added) group=child.gameObject.AddComponent<CanvasGroup>();
                if(covered.ContainsKey(group)) continue;
                covered.Add(group,(group.alpha,group.blocksRaycasts,added));
                group.alpha=0;
                group.blocksRaycasts=false;
            }
        }

        static readonly Dictionary<string,Texture2D> images=new();
        static Texture2D Load(string key)
        {
            if(images.TryGetValue(key,out var tex) && tex) return tex;
            using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("Preview."+key+".jpg");
            if(stream==null) return null;
            using var bytes=new MemoryStream();
            stream.CopyTo(bytes);
            tex=new Texture2D(2,2,TextureFormat.RGB24,false) {name="LO "+key,wrapMode=TextureWrapMode.Clamp};
            if(!tex.LoadImage(bytes.ToArray(),true)){ Destroy(tex); return null; }
            return images[key]=tex;
        }
        internal static void ReleaseImages()
        {
            foreach(var tex in images.Values) if(tex) Destroy(tex);
            images.Clear();
        }
        RectTransform split;
        readonly RawImage[] photos=new RawImage[2];
        readonly TMP_Text[] tags=new TMP_Text[2];
        void BuildComparison(RectTransform view)
        {
            split=Box(view,"Comparison",0,-13,332,162);
            for(int i=0;i<2;i++)
            {
                int side=i*2-1;
                var img=Box(split,"Capture"+i,83*side,0,166,162).gameObject.AddComponent<RawImage>();
                img.raycastTarget=false;
                img.uvRect=new Rect(i*.5f,.066f,.5f,.868f);
                photos[i]=img;
                var tag=Box(split,"Tag"+i,123*side,-64,74,23);
                Paint(tag,new Color32(17,5,4,236));
                tags[i]=TextAt(tag,"",0,0,70,16,true);
                tags[i].color=i==0?cream:orange;
            }
            Paint(Box(split,"Divider",0,0,1.5f,162),cream);
        }
        void Comparison(string key)
        {
            string photo=key switch
            {
                "EnableAmbientOcclusionGTAO"=>"gtao","EnableScreenSpaceReflections"=>"ssr",
                "PatchyVolumetricSmoke"=>"smoke","HighQualityVolumetricFog"=>"fog","EnableFilmicLightBloom"=>"filmic",
                "SwayingCeilingLamps"=>"sway","ReflectiveShipWalls"=>"panels","ReflectiveBloodDecals"=>"wet","FacilityFloorStyle"=>"paving",
                "GraphicsPreset"=>"quality","AntiAliasingMode"=>"edges","ForceAnisotropic16x"=>"angle",
                "DarkDoorGlass"=>"glass","EnableContactShadows"=>"contact","EnhanceFlatMaterialsWithDetailMap"=>"grain",
                "ResolutionPreset"=>"res","EnableFSR1"=>"fsr","FSRSharpness"=>"sharp",
                "EnablePortalRoomCulling"=>"portal","MaxActiveShadowLights"=>"shadow",
                "PreserveEntranceFanAtmosphere"=>"fan","OptimizeShipMonitorCameras"=>"ship",
                "CullMicroFoliageShadows"=>"outside",_=>null
            };
            bool show=photo!=null;
            if(show)
            {
                photos[0].texture=Load(photo+"0");
                photos[1].texture=Load(photo+"1");
                show=photos[0].texture && photos[1].texture;
                (tags[0].text,tags[1].text)=photo switch
                {
                    "res"=>("720p","1080p"),"sharp"=>("0%","100%"),"shadow"=>("12","2"),
                    _=>(L("ВЫКЛ"),L("ВКЛ"))
                };
            }
            split.gameObject.SetActive(show);
            preview.gameObject.SetActive(!show);
        }
    }
}
