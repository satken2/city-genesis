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
$qaRoot = Join-Path $unityRoot 'Temp/GasStationQA'
$buildings = 'Assets/Models/Buildings'
foreach ($folder in @('Assets/Editor', $buildings, 'Assets/Settings', 'Packages', 'ProjectSettings')) {
    New-Item -ItemType Directory -Path (Join-Path $qaRoot $folder) -Force | Out-Null
}
Copy-Item "$PSScriptRoot/GasStationQA.cs" "$qaRoot/Assets/Editor" -Force
if (Test-Path -LiteralPath "$qaRoot/$buildings/a1019") { Remove-Item -LiteralPath "$qaRoot/$buildings/a1019" -Recurse -Force }
Copy-Item "$unityRoot/$buildings/a1019" "$qaRoot/$buildings" -Recurse -Force
foreach ($name in @('PC_RPAsset.asset', 'PC_Renderer.asset', 'DefaultVolumeProfile.asset', 'UniversalRenderPipelineGlobalSettings.asset')) {
    Copy-Item "$unityRoot/Assets/Settings/$name*" "$qaRoot/Assets/Settings" -Force
}
Copy-Item "$unityRoot/ProjectSettings/ProjectVersion.txt" "$qaRoot/ProjectSettings" -Force
# The shared leaf materials of the planting, with their shader and color texture.
Copy-Item -LiteralPath "$unityRoot/Assets/Models/Materials" -Destination "$qaRoot/Assets/Models" -Recurse -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Resources/Shaders" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Resources/MAT_BROADLEAF_BARK.mat*" "$qaRoot/Assets/Resources" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Models/Paths/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Models/Paths/Textures/MAT_BROADLEAF_BARK_*.png*" "$qaRoot/Assets/Models/Paths/Textures" -Force
Copy-Item "$unityRoot/Assets/Resources/Shaders/Foliage.shader*" "$qaRoot/Assets/Resources/Shaders" -Force
New-Item -ItemType Directory -Path "$qaRoot/Assets/Models/Props/Textures" -Force | Out-Null
Copy-Item "$unityRoot/Assets/Models/Props/Textures/PROP_LEAF_GREEN_color.png*" "$qaRoot/Assets/Models/Props/Textures" -Force
# The game's depth offsets: buildings use Custom/DepthOffsetLit (-1,-1); the same shader with (1,1) stands in for the terrain shader.
New-Item -ItemType Directory -Path "$qaRoot/Assets/Shaders" -Force | Out-Null
$offsetShader = Get-Content -LiteralPath "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader" -Raw -Encoding UTF8
Copy-Item "$unityRoot/Assets/Resources/Shaders/DepthOffsetLit.shader*" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/RendererFade.hlsl", "$unityRoot/Assets/Shaders/BuildingWear.hlsl", "$unityRoot/Assets/Shaders/SurfaceSnow.hlsl", "$unityRoot/Assets/Shaders/SnowLitForwardPass.hlsl" "$qaRoot/Assets/Shaders" -Force
Copy-Item "$unityRoot/Assets/Shaders/Foliage.hlsl*" "$qaRoot/Assets/Shaders" -Force
$terrainShader = $offsetShader.Replace('Shader "Custom/DepthOffsetLit"', 'Shader "Tests/DepthOffsetTerrainQA"').Replace('Offset -1, -1', 'Offset 1, 1')
Set-Content -LiteralPath "$qaRoot/Assets/Shaders/DepthOffsetTerrainQA.shader" -Value $terrainShader -Encoding UTF8
$manifest = Get-Content "$unityRoot/Packages/manifest.json" -Raw | ConvertFrom-Json
$manifest.dependencies.PSObject.Properties.Remove('com.rlabrecque.steamworks.net')
$manifest.dependencies.PSObject.Properties.Remove('com.siccity.gltfutility')
$manifest | ConvertTo-Json -Depth 10 | Set-Content "$qaRoot/Packages/manifest.json"
Set-Content "$qaRoot/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @('-batchmode', '-projectPath', ('"' + $qaRoot + '"'), '-executeMethod', 'GasStationQA.Run', '-sourceRoot', ('"' + $unityRoot + '"'), '-logFile', ('"' + "$qaRoot/qa.log" + '"')) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(1200000)) { Stop-Process -Id $process.Id; throw 'Gas station QA timed out' }
$result = Get-Content "$qaRoot/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw 'Gas station QA failed' }
$layoutDir = Join-Path $unityRoot '../../genesis-gallery/pipeline/layouts'
if (Test-Path -LiteralPath $layoutDir) { Copy-Item "$qaRoot/a1019.json" "$layoutDir/a1019.json" -Force }
