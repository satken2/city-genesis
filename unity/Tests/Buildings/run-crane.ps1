param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if (!$UnityExe) {
    [xml]$projectXml = Get-Content "$unityRoot/Assembly-CSharp.csproj"
    $core = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qaRoot = Join-Path $unityRoot 'Temp/ConstructionCraneQA'
foreach ($folder in @('Assets/Editor', 'Assets/Crane', 'Assets/Tower', 'Assets/Resources/Config', 'Assets/Resources/Shaders', 'Assets/Shaders', 'Assets/Settings', 'Packages', 'ProjectSettings')) {
    New-Item -ItemType Directory -Path (Join-Path $qaRoot $folder) -Force | Out-Null
}
foreach ($name in @('PC_RPAsset.asset', 'PC_Renderer.asset', 'DefaultVolumeProfile.asset', 'UniversalRenderPipelineGlobalSettings.asset')) {
    Copy-Item "$unityRoot/Assets/Settings/$name*" "$qaRoot/Assets/Settings" -Force
}
$manifest = Get-Content "$unityRoot/Packages/manifest.json" -Raw | ConvertFrom-Json
$manifest.dependencies.PSObject.Properties.Remove('com.rlabrecque.steamworks.net')
$manifest.dependencies.PSObject.Properties.Remove('com.siccity.gltfutility')
$manifest | ConvertTo-Json -Depth 10 | Set-Content "$qaRoot/Packages/manifest.json"
Copy-Item "$unityRoot/Assets/Shaders/RendererFade.hlsl*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/BuildingWear.hlsl", "$unityRoot/Assets/Shaders/SurfaceSnow.hlsl", "$unityRoot/Assets/Shaders/SnowLitForwardPass.hlsl" "$qaRoot/Assets/Shaders" -Force
foreach ($name in @('DepthOffsetLit','TowerSafety','RoadLights','PathTriplanarLit')) {
    Copy-Item "$unityRoot/Assets/Resources/Shaders/$name.shader*" "$qaRoot/Assets/Resources/Shaders" -Force
}
New-Item -ItemType Directory -Path "$qaRoot/Assets/Resources/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Resources/PATH_CONCRETE.mat*" "$qaRoot/Assets/Resources" -Force
Copy-Item "$unityRoot/Assets/Resources/Textures/path-concrete-*" "$qaRoot/Assets/Resources/Textures" -Force
Copy-Item "$unityRoot/ProjectSettings/ProjectVersion.txt" "$qaRoot/ProjectSettings/ProjectVersion.txt" -Force
Copy-Item "$PSScriptRoot/ConstructionCraneQA.cs" "$qaRoot/Assets/Editor/ConstructionCraneQA.cs" -Force
Copy-Item "$unityRoot/Assets/Resources/Config/model_weights.json", "$unityRoot/Assets/Resources/Config/agent_model_config.yaml" "$qaRoot/Assets/Resources/Config" -Force
Copy-Item "$unityRoot/Assets/Resources/ConstructionDirt.mat*", "$unityRoot/Assets/Resources/BuildingMaterial.mat*", "$unityRoot/Assets/Resources/COMMON_CONCRETE.mat*" "$qaRoot/Assets/Resources" -Force
Get-ChildItem "$unityRoot/Assets/Models/Buildings/common/*" -Include 'crane-*.fbx*', 'city-crane-*.fbx*', 'scaffold-wall.fbx*', 'frame-*.fbx*' -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination "$qaRoot/Assets/Crane/$($_.Name)" -Force
}
Get-ChildItem "$unityRoot/Assets/Models/Buildings/a2012/0/*" -Include 'base-*.fbx*', 'mid-*.fbx*', 'top-*.fbx*', 'entrance*.fbx*', 'ceil.fbx*', 'far.fbx*' -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination "$qaRoot/Assets/Tower/$($_.Name)" -Force
}
Set-Content "$qaRoot/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @(
    '-batchmode', '-projectPath', ('"' + $qaRoot + '"'),
    '-executeMethod', 'ConstructionCraneQA.Run', '-sourceRoot', ('"' + $unityRoot + '"'),
    '-logFile', ('"' + "$qaRoot/qa.log" + '"')
) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(1200000)) { Stop-Process -Id $process.Id; throw 'Construction crane QA timed out' }
$result = Get-Content "$qaRoot/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw 'Construction crane QA failed' }
