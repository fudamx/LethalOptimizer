param([Parameter(Mandatory)][string]$Editor)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path $Editor).Path
$d=Join-Path $env:TEMP ('LO-SSR-'+[guid]::NewGuid())
$pk=Join-Path (Split-Path $exe) 'Data/Resources/PackageManager/BuiltInPackages'
New-Item -ItemType Directory -Force "$d/Assets/Editor","$d/Packages","$d/ProjectSettings"|Out-Null
Set-Content "$d/Packages/manifest.json" '{"dependencies":{"com.unity.modules.assetbundle":"1.0.0"}}'
Set-Content "$d/ProjectSettings/ProjectVersion.txt" 'm_EditorVersion: 2022.3.62f2'
Set-Content "$d/Assets/Editor/MakeSSR.cs" @'
using UnityEditor;
using System.IO;
public static class MakeSSR
{
    public static void Run()
    {
        const string path="Assets/com.unity.render-pipelines.high-definition/Runtime/Lighting/ScreenSpaceLighting/ScreenSpaceReflections.compute";
        Directory.CreateDirectory("Output");
        var build=new AssetBundleBuild{assetBundleName="lo211ssr",assetNames=new[]{path}};
        if(!BuildPipeline.BuildAssetBundles("Output",new[]{build},BuildAssetBundleOptions.ForceRebuildAssetBundle|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64))
            throw new System.Exception("SSR build failed");
    }
}
'@
foreach($name in 'com.unity.render-pipelines.high-definition','com.unity.render-pipelines.high-definition-config','com.unity.render-pipelines.core'){
Get-ChildItem "$pk/$name" -Recurse -File -Include '*.hlsl','ScreenSpaceReflections.compute' |ForEach-Object {
 $target="$d/Assets/"+$_.FullName.Substring($pk.Length+1)
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
 [IO.File]::WriteAllText($target,[IO.File]::ReadAllText($_.FullName).Replace('Packages/com.unity.render-pipelines.','Assets/com.unity.render-pipelines.'))
}}
$shader="$d/Assets/com.unity.render-pipelines.high-definition/Runtime/Lighting/ScreenSpaceLighting/ScreenSpaceReflections.compute"
$src=[IO.File]::ReadAllText($shader)
$anchor='hit  = hit && !miss;'
if($src.IndexOf($anchor) -lt 0 -or $src.IndexOf($anchor) -ne $src.LastIndexOf($anchor)){throw 'Unexpected HDRP SSR source'}
$guard=@'
    hit = hit && rayPos.z > 0 && all(rayPos.xy >= 0) && all(rayPos.xy < _ScreenSize.xy);
    if (hit)
    {
        int2 pixel = int2(floor(rayPos.xy));
        int2 edge = int2(_ScreenSize.xy) - 1;
        float rawDepth = LOAD_TEXTURE2D_X(_CameraDepthTexture, pixel).r;
        float z = LinearEyeDepth(rawDepth, _ZBufferParams);
        float dz = LinearEyeDepth(rayPos.z, _ZBufferParams) - z;
        hit = rawDepth > 0 && (_LOIndoorSSR < 0.5 || z <= 25.0) && abs(dz) <= clamp(0.007 * z, 0.015, 0.065);
        // Avoid fetching filtered colour across a one-pixel crack or silhouette.
        [unroll] for (int axis = 0; axis < 2; ++axis)
        {
            int2 stepXY = axis == 0 ? int2(1,0) : int2(0,1);
            float a = LinearEyeDepth(LOAD_TEXTURE2D_X(_CameraDepthTexture, max(pixel-stepXY, int2(0,0))).r, _ZBufferParams);
            float b = LinearEyeDepth(LOAD_TEXTURE2D_X(_CameraDepthTexture, min(pixel+stepXY, edge)).r, _ZBufferParams);
            hit = hit && max(abs(a-z),abs(b-z)) < max(0.065, z*0.035);
        }
    }
'@
$src="float _LOIndoorSSR;`n"+$src
$src=$src.Replace($anchor,$anchor+"`n"+$guard)
$resolve='opacity = isPosFin ? opacity : 0;'
if($src.IndexOf($resolve) -lt 0 -or $src.IndexOf($resolve) -ne $src.LastIndexOf($resolve)){throw 'Unexpected HDRP SSR resolve'}
$filter=@'
    // At grazing angles isolated hits on planar seams sample the full lamp.
    // Reject isolated floor hits too, with a gentler grazing fade on floors.
    {
        int2 px = int2(positionSS0);
        int2 last = int2(_ScreenSize.xy) - 1;
        float confidence = 1;
        [unroll] for (int axis = 0; axis < 2; ++axis)
        {
            int2 offset = axis == 0 ? int2(1,0) : int2(0,1);
            float2 h0 = LOAD_TEXTURE2D_X(_SsrHitPointTexture, max(px-offset,int2(0,0))).xy;
            float2 h1 = LOAD_TEXTURE2D_X(_SsrHitPointTexture, min(px+offset,last)).xy;
            float support = (any(h0 > 0) ? 0.5 : 0.0) + (any(h1 > 0) ? 0.5 : 0.0);
            confidence *= support * support;
        }
        float3 eyeDir = GetWorldSpaceNormalizeViewDir(posInputOrigin.positionWS);
        opacity *= confidence * smoothstep(0.06, N.y > 0.45 ? 0.20 : 0.40, abs(dot(N,eyeDir)));
    }
'@
[IO.File]::WriteAllText($shader,$src.Replace($resolve,$resolve+"`n"+$filter))
$p=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList "-batchmode -nographics -quit -projectPath `"$d`" -executeMethod MakeSSR.Run -logFile `"$d/build.log`"" -PassThru -Wait
if($p.ExitCode -ne 0){throw "Unity build failed. See $d/build.log"}
Copy-Item "$d/Output/lo211ssr" $PSScriptRoot -Force
Copy-Item "$pk/com.unity.render-pipelines.high-definition/LICENSE.md" $PSScriptRoot -Force
