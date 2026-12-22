param([string]$UnityExe, [switch]$Apartments, [switch]$Offices, [switch]$Retail, [switch]$Resorts)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if (!$UnityExe) {
    [xml]$projectXml = Get-Content -LiteralPath "$unityRoot/Assembly-CSharp.csproj" -Raw
    $core = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\/]Data[\/].*$', '') 'Unity.exe'
}
if (!(Test-Path -LiteralPath $UnityExe)) { throw "Unity.exe not found: $UnityExe" }
$qaRoot = Join-Path $unityRoot $(if ($Resorts) { 'Temp/ResortQA' } elseif ($Retail) { 'Temp/RetailQA' } elseif ($Offices) { 'Temp/OfficeQA' } elseif ($Apartments) { 'Temp/ApartmentQA' } else { 'Temp/RoadsideStoreQA' })
$buildings = 'Assets/Models/Buildings'
foreach ($folder in @('Assets/Editor', $buildings, 'Assets/Settings', 'Assets/Resources/Config', 'Packages', 'ProjectSettings')) {
    New-Item -ItemType Directory -Path (Join-Path $qaRoot $folder) -Force | Out-Null
}
Copy-Item "$PSScriptRoot/RoadsideStoreQA.cs" "$qaRoot/Assets/Editor" -Force
Copy-Item "$PSScriptRoot/ResortQA.cs", "$PSScriptRoot/ApartmentQA.cs", "$PSScriptRoot/OpenSpaceQA.cs" "$qaRoot/Assets/Editor" -Force
# The game resolves parts through the weights table and the mirror prefabs, which the standard generator makes here from the FBXs.
Copy-Item "$unityRoot/Assets/Editor/ModelPrefabGenerator.cs", "$unityRoot/Assets/Editor/ModelImportSettings.cs" "$qaRoot/Assets/Editor" -Force
Copy-Item -LiteralPath "$unityRoot/Assets/Resources/Config/model_weights.json" -Destination "$qaRoot/Assets/Resources/Config" -Force
if ($Resorts) { Copy-Item -LiteralPath "$unityRoot/Assets/Resources/Config/agent_model_config.yaml" -Destination "$qaRoot/Assets/Resources/Config" -Force }
$prefixes = if ($Resorts) { 'a1102','a2022','a3004' } elseif ($Retail) { 'a2003','a2008','a2009','a2017' } elseif ($Offices) { 'a2002','a2010','a2011','a2012' } elseif ($Apartments) { 'a2001','a2006','a2007','a2019' } else { 'a2020' }
foreach ($prefix in $prefixes) {
    $target = Join-Path $qaRoot "$buildings/$prefix"
    if (Test-Path -LiteralPath $target) {
        $resolved = (Resolve-Path -LiteralPath $target).Path
        if ($resolved -ne [IO.Path]::GetFullPath($target) -or !(Split-Path $resolved -Parent).StartsWith($qaRoot + '\')) { throw "Unexpected QA path: $resolved" }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
    Copy-Item -LiteralPath "$unityRoot/$buildings/$prefix" -Destination "$qaRoot/$buildings" -Recurse -Force
}
if ($Apartments -or $Offices -or $Retail -or $Resorts) {
    Copy-Item -LiteralPath "$unityRoot/$buildings/Materials", "$unityRoot/$buildings/Textures" -Destination "$qaRoot/$buildings" -Recurse -Force
}
if ($Apartments -or $Offices) {
    New-Item -ItemType Directory -Path "$qaRoot/$buildings/common" -Force | Out-Null
    Copy-Item "$unityRoot/$buildings/common/roofprop.fbx*" "$qaRoot/$buildings/common" -Force
}
foreach ($name in @('PC_RPAsset.asset', 'PC_Renderer.asset', 'DefaultVolumeProfile.asset', 'UniversalRenderPipelineGlobalSettings.asset')) {
    Copy-Item "$unityRoot/Assets/Settings/$name*" "$qaRoot/Assets/Settings" -Force
}
Copy-Item "$unityRoot/ProjectSettings/ProjectVersion.txt" "$qaRoot/ProjectSettings" -Force
# The foundation's concrete and the fallback building material.
Copy-Item "$unityRoot/Assets/Resources/COMMON_CONCRETE.mat*", "$unityRoot/Assets/Resources/BuildingMaterial.mat*" "$qaRoot/Assets/Resources" -Force
# The shared leaf materials of the planting, with their shader and color texture.
Copy-Item -LiteralPath "$unityRoot/Assets/Models/Materials" -Destination "$qaRoot/Assets/Models" -Recurse -Force
Copy-Item "$unityRoot/Assets/Resources/MAT_BROADLEAF_BARK.mat*" "$qaRoot/Assets/Resources" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Models/Paths/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Models/Paths/Textures/MAT_BROADLEAF_BARK_*.png*" "$qaRoot/Assets/Models/Paths/Textures" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Resources/Shaders" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Resources/Shaders/Foliage.shader*" "$qaRoot/Assets/Resources/Shaders" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Models/Props/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Models/Props/Textures/PROP_LEAF_GREEN_color.png*" "$qaRoot/Assets/Models/Props/Textures" -Force
# The game's depth offsets: buildings use Custom/DepthOffsetLit (-1,-1); the same shader with (1,1) stands in for the terrain shader.
New-Item -ItemType Directory -Path "$qaRoot/Assets/Shaders" -Force | Out-Null
$offsetShader = Get-Content -LiteralPath "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader" -Raw -Encoding UTF8
Copy-Item "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/Foliage.hlsl*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/RendererFade.hlsl*" "$qaRoot/Assets/Shaders" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Resources/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Resources/PATH_ASPHALT.mat*", "$unityRoot/Assets/Resources/BD_GRASS.mat*" "$qaRoot/Assets/Resources" -Force
Copy-Item "$unityRoot/Assets/Resources/Textures/path-asphalt-*", "$unityRoot/Assets/Resources/Textures/site-grass-*" "$qaRoot/Assets/Resources/Textures" -Force
if ($Resorts) {
    Copy-Item "$unityRoot/Assets/Resources/PATH_CONCRETE.mat*" "$qaRoot/Assets/Resources" -Force
    Copy-Item "$unityRoot/Assets/Resources/Textures/path-concrete-*" "$qaRoot/Assets/Resources/Textures" -Force
    Copy-Item "$unityRoot/Assets/Models/Props/Textures/PROP_PINE_GREEN_color.png*" "$qaRoot/Assets/Models/Props/Textures" -Force
}
Copy-Item "$unityRoot/Assets/Resources/Shaders/RoadSurface.shader*", "$unityRoot/Assets/Resources/Shaders/PathTriplanarLit.shader*" "$qaRoot/Assets/Resources/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/RoadSurface.hlsl*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/RoadRain.hlsl", "$unityRoot/Assets/Shaders/BuildingWear.hlsl", "$unityRoot/Assets/Shaders/SurfaceSnow.hlsl", "$unityRoot/Assets/Shaders/SnowLitForwardPass.hlsl" "$qaRoot/Assets/Shaders" -Force
$terrainShader = $offsetShader.Replace('Shader "Custom/DepthOffsetLit"', 'Shader "Tests/DepthOffsetTerrainQA"').Replace('Offset -1, -1', 'Offset 1, 1')
[IO.File]::WriteAllText("$qaRoot/Assets/Shaders/DepthOffsetTerrainQA.shader", $terrainShader)
$manifest = Get-Content "$unityRoot/Packages/manifest.json" -Raw | ConvertFrom-Json
$manifest.dependencies.PSObject.Properties.Remove('com.rlabrecque.steamworks.net')
$manifest.dependencies.PSObject.Properties.Remove('com.siccity.gltfutility')
[IO.File]::WriteAllText("$qaRoot/Packages/manifest.json", ($manifest | ConvertTo-Json -Depth 10))
Set-Content "$qaRoot/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @('-batchmode', '-projectPath', ('"' + $qaRoot + '"'), '-executeMethod', 'RoadsideStoreQA.Run', '-sourceRoot', ('"' + $unityRoot + '"'), '-logFile', ('"' + "$qaRoot/qa.log" + '"')) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(1200000)) { Stop-Process -Id $process.Id; throw 'Roadside store QA timed out' }
$result = Get-Content "$qaRoot/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw 'Roadside store QA failed' }
if ($Apartments -or $Offices -or $Retail -or $Resorts) { return }
# Even while the main editor is running, hand over the import settings and the mirror prefabs the standard generator made here,
# when the main project has neither yet (its own may have been fixed by hand).
$mirror = "$unityRoot/Assets/Resources/Models/Buildings/a2020"
if (!(Test-Path -LiteralPath $mirror) -and !(Get-ChildItem "$unityRoot/$buildings/a2020" -Recurse -Filter '*.meta')) {
    Copy-Item "$qaRoot/Assets/Resources/Models/Buildings/a2020" (Split-Path $mirror) -Recurse
    Copy-Item "$qaRoot/Assets/Resources/Models/Buildings/a2020.meta" (Split-Path $mirror)
    Copy-Item "$qaRoot/$buildings/a2020.meta" "$unityRoot/$buildings"
    Copy-Item "$qaRoot/$buildings/a2020/0.meta" "$unityRoot/$buildings/a2020"
    Copy-Item "$qaRoot/$buildings/a2020/0/*.meta" "$unityRoot/$buildings/a2020/0"
}
