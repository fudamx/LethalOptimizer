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
$p=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList "-batchmode -nographics -quit -projectPath `"$d`" -executeMethod MakeSSR.Run -logFile `"$d/build.log`"" -PassThru -Wait
if($p.ExitCode -ne 0){throw "Unity build failed. See $d/build.log"}
Copy-Item "$d/Output/lo211ssr" $PSScriptRoot -Force
Copy-Item "$pk/com.unity.render-pipelines.high-definition/LICENSE.md" $PSScriptRoot -Force
