param([switch]$Capture)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
& "$PSScriptRoot/../BuildRuntime.ps1"
[xml]$project = Get-Content "$root/Assembly-CSharp.csproj" -Raw
$core = $project.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
$editor = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
$qa = "$root/Temp/RunwayQA"
$models = 'Assets/Models/Paths/p801'
$mirror = 'Assets/Resources/Models/Paths/p801'
foreach ($folder in 'Assets/Editor', $models, $mirror, 'Assets/Resources/Shaders', 'Assets/Shaders', 'Assets/Settings', 'Assets/Resources/Textures', 'Packages', 'ProjectSettings', 'Captures') {
    New-Item -ItemType Directory -Path "$qa/$folder" -Force | Out-Null
}
Copy-Item "$root/ProjectSettings/ProjectVersion.txt", "$root/ProjectSettings/TagManager.asset" "$qa/ProjectSettings" -Force
Copy-Item "$root/Packages/manifest.json", "$root/Packages/packages-lock.json" "$qa/Packages" -Force
Copy-Item "$root/Assets/Editor/ModelPrefabGenerator.cs", "$root/Assets/Editor/ModelImportSettings.cs", "$PSScriptRoot/RunwayQA.cs" "$qa/Assets/Editor" -Force
Copy-Item "$root/$models/approach_*.fbx*" "$qa/$models" -Force
Copy-Item "$root/$mirror/approach_*.prefab*" "$qa/$mirror" -Force
Copy-Item "$root/Assets/Settings/*.asset*" "$qa/Assets/Settings" -Force
Copy-Item "$root/Assets/Shaders/*.hlsl" "$qa/Assets/Shaders" -Force
foreach ($shader in 'RoadLights', 'PathTriplanarLit', 'DepthOffsetLit', 'RunwayRubber', 'OverlayLine') {
    Copy-Item "$root/Assets/Resources/Shaders/$shader.shader*" "$qa/Assets/Resources/Shaders" -Force
}
Copy-Item "$root/Assets/Resources/BuildingMaterial.mat*", "$root/Assets/Resources/PATH_CONCRETE.mat*", "$root/Assets/Resources/MAT_STEEL_LIGHT.mat*" "$qa/Assets/Resources" -Force
Copy-Item "$root/Assets/Resources/PATH_ASPHALT.mat*", "$root/Assets/Resources/PATH_RAIL_METAL.mat*" "$qa/Assets/Resources" -Force
Copy-Item "$root/Assets/Resources/Textures/path-concrete-*", "$root/Assets/Resources/Textures/path-asphalt-*" "$qa/Assets/Resources/Textures" -Force
Set-Content "$qa/result.txt" 'RUNNING'
$arguments = @('-batchmode', '-projectPath', ('"' + $qa + '"'), '-executeMethod', 'RunwayQA.Run', '-logFile', ('"' + "$qa/qa.log" + '"'))
if ($Capture) { $arguments += '-captureRunway' }
$process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(420000)) { Stop-Process -Id $process.Id; throw 'Runway QA timed out' }
$result = Get-Content "$qa/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw "See $qa/qa.log" }
