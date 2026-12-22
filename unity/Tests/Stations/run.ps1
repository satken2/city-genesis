param([switch]$Capture)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
& "$PSScriptRoot/../BuildRuntime.ps1"
[xml]$project = Get-Content "$root/Assembly-CSharp.csproj" -Raw
$core = $project.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
$editor = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
$qa = "$root/Temp/StationsQA"
foreach ($folder in 'Assets/Editor', 'Assets/Models/Buildings/Materials', 'Assets/Models/Buildings/Textures', 'Assets/Resources/Models', 'Assets/Resources/Shaders', 'Assets/Settings', 'Packages', 'ProjectSettings', 'Captures') {
    New-Item -ItemType Directory -Path "$qa/$folder" -Force | Out-Null
}
Copy-Item "$root/ProjectSettings/ProjectVersion.txt", "$root/ProjectSettings/TagManager.asset" "$qa/ProjectSettings" -Force
Copy-Item "$root/Packages/manifest.json", "$root/Packages/packages-lock.json" "$qa/Packages" -Force
Copy-Item "$root/Assets/Editor/ModelPrefabGenerator.cs", "$root/Assets/Editor/ModelImportSettings.cs", "$PSScriptRoot/StationsQA.cs" "$qa/Assets/Editor" -Force
foreach ($folder in 'Assets/Models', 'Assets/Resources/Models') {
    Copy-Item "$root/$folder/Stations" "$qa/$folder" -Recurse -Force
    New-Item -ItemType Directory -Path "$qa/$folder/Props" -Force | Out-Null
    Copy-Item "$root/$folder/Props/pedestrian_[0-9].*" "$qa/$folder/Props" -Force
}
foreach ($part in 'MAT_LIMESTONE_CREAM','MAT_GLASS_CURTAIN','MAT_COPPER_PATINA','MAT_ZINC_ROOF','MAT_GRANITE_PAVER','BD_LABEL_ATLAS') {
    foreach ($folder in 'Materials','Textures') {
        Copy-Item "$root/Assets/Models/Buildings/$folder/$part.*" "$qa/Assets/Models/Buildings/$folder" -Force
    }
}
Copy-Item "$root/Assets/Settings/*.asset*" "$qa/Assets/Settings" -Force
Copy-Item "$root/Assets/Resources/Shaders/RoadLights.shader*" "$qa/Assets/Resources/Shaders" -Force
Copy-Item "$root/Assets/Resources/Shaders/Pedestrian.shader*" "$qa/Assets/Resources/Shaders" -Force
Set-Content "$qa/result.txt" 'RUNNING'
$arguments = @('-batchmode', '-projectPath', ('"' + $qa + '"'), '-executeMethod', 'StationsQA.Run', '-logFile', ('"' + "$qa/qa.log" + '"'))
if ($Capture) { $arguments += '-captureStations' }
$process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(420000)) { Stop-Process -Id $process.Id; throw 'Stations QA timed out' }
$result = Get-Content "$qa/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw "See $qa/qa.log" }
