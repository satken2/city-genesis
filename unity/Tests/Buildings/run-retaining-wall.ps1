param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if (!$UnityExe) {
    [xml]$projectXml = Get-Content -LiteralPath "$unityRoot/Assembly-CSharp.csproj" -Raw
    $core = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
if (!(Test-Path -LiteralPath $UnityExe)) { throw "Unity.exe not found: $UnityExe" }
$qaRoot = Join-Path $unityRoot 'Temp/RetainingWallQA'
$textures = 'Assets/Models/Buildings/Textures'
foreach ($folder in @('Assets/Editor', 'Assets/Resources/Textures', $textures, 'Assets/Settings', 'Assets/Shaders', 'Packages', 'ProjectSettings')) {
    New-Item -ItemType Directory -Path (Join-Path $qaRoot $folder) -Force | Out-Null
}
Copy-Item "$PSScriptRoot/RetainingWallQA.cs" "$qaRoot/Assets/Editor" -Force
Copy-Item "$unityRoot/Assets/Resources/RETAINING_WALL.mat*" "$qaRoot/Assets/Resources" -Force
Copy-Item "$unityRoot/Assets/Resources/Shaders/PathTriplanarLit.shader*", "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Resources/Textures/path-concrete-normal.png*", "$unityRoot/Assets/Resources/Textures/path-dirt-detail.png*" "$qaRoot/Assets/Resources/Textures" -Force
Copy-Item "$unityRoot/$textures/BD_RETAINING_WALL.png*" "$qaRoot/$textures" -Force
foreach ($name in @('PC_RPAsset.asset', 'PC_Renderer.asset', 'DefaultVolumeProfile.asset', 'UniversalRenderPipelineGlobalSettings.asset')) {
    Copy-Item "$unityRoot/Assets/Settings/$name*" "$qaRoot/Assets/Settings" -Force
}
Copy-Item "$unityRoot/ProjectSettings/ProjectVersion.txt" "$qaRoot/ProjectSettings" -Force
# The wall is drawn with its own material as in the game; the game's terrain shader pushes the terrain back with "Offset 1, 1".
$offsetShader = Get-Content -LiteralPath "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader" -Raw -Encoding UTF8
Copy-Item "$unityRoot/Assets/Shaders/RendererFade.hlsl", "$unityRoot/Assets/Shaders/BuildingWear.hlsl", "$unityRoot/Assets/Shaders/SurfaceSnow.hlsl", "$unityRoot/Assets/Shaders/SnowLitForwardPass.hlsl" "$qaRoot/Assets/Shaders" -Force
$terrainShader = $offsetShader.Replace('Shader "Custom/DepthOffsetLit"', 'Shader "Tests/DepthOffsetTerrainQA"').Replace('Offset -1, -1', 'Offset 1, 1')
Set-Content -LiteralPath "$qaRoot/Assets/Shaders/DepthOffsetTerrainQA.shader" -Value $terrainShader -Encoding UTF8
$manifest = Get-Content "$unityRoot/Packages/manifest.json" -Raw | ConvertFrom-Json
$manifest.dependencies.PSObject.Properties.Remove('com.rlabrecque.steamworks.net')
$manifest.dependencies.PSObject.Properties.Remove('com.siccity.gltfutility')
$manifest | ConvertTo-Json -Depth 10 | Set-Content "$qaRoot/Packages/manifest.json"
Set-Content "$qaRoot/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @('-batchmode', '-projectPath', ('"' + $qaRoot + '"'), '-executeMethod', 'RetainingWallQA.Run', '-sourceRoot', ('"' + $unityRoot + '"'), '-logFile', ('"' + "$qaRoot/qa.log" + '"')) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(1200000)) { Stop-Process -Id $process.Id; throw 'Retaining wall QA timed out' }
$result = Get-Content "$qaRoot/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw 'Retaining wall QA failed' }
