param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (!$UnityExe) {
    [xml]$project = Get-Content -LiteralPath "$root/Assembly-CSharp.csproj" -Raw
    $core = $project.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qa = Join-Path $root 'Temp/GroundGrassQA'
foreach ($folder in @('Assets/Resources/Shaders','Assets/Models/Paths/p201','Assets/Models/Paths/p1','Assets/Models/Paths/Textures','Packages','ProjectSettings')) {
    New-Item -ItemType Directory -Path "$qa/$folder" -Force | Out-Null
}
foreach ($folder in @('Scripts','Plugins','Shaders','Settings','Resources/Textures','Resources/Terrain','Resources/Config')) {
    Copy-Item -LiteralPath "$root/Assets/$folder" -Destination "$qa/Assets/$(Split-Path $folder -Parent)" -Recurse -Force
}
foreach ($name in @('GroundGrass','PathDirt','PathPaving','PathTriplanarLit','RoadSurface','DepthOffsetTerrainLit','DepthOffsetSimpleLitFar','OverlayLine')) {
    Copy-Item "$root/Assets/Resources/Shaders/$name.shader*" "$qa/Assets/Resources/Shaders" -Force
}
foreach ($name in @('PATH_SAND.mat','PATH_ASPHALT.mat','PATH_CONCRETE.mat','PATH_PAVING_STONE.mat','grass-2500-mm-architextures.jpg')) {
    Copy-Item "$root/Assets/Resources/$name*" "$qa/Assets/Resources" -Force
}
Copy-Item "$root/Assets/Models/Paths/p201/body.fbx*" "$qa/Assets/Models/Paths/p201" -Force
Copy-Item "$root/Assets/Models/Paths/p1/body.fbx*", "$root/Assets/Models/Paths/p1/sidewalk.fbx*" "$qa/Assets/Models/Paths/p1" -Force
Copy-Item "$root/Assets/Models/Paths/Textures/PATH_PAVING_STONE_*.png*", "$root/Assets/Models/Paths/Textures/PATH_SAND_*" "$qa/Assets/Models/Paths/Textures" -Force
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$qa/ProjectSettings" -Force
$manifest = Get-Content "$root/Packages/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($key in @('com.rlabrecque.steamworks.net','com.siccity.gltfutility')) {
    $local = Get-ChildItem "$root/Library/PackageCache/$key@*" -Directory | Select-Object -First 1
    if ($local) { $manifest.dependencies[$key] = 'file:' + $local.FullName.Replace('\','/') }
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content "$qa/Packages/manifest.json"
Copy-Item "$PSScriptRoot/GroundGrassQA.cs" "$qa/Assets" -Force
Set-Content "$qa/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @('-batchmode','-projectPath',('"' + $qa + '"'),'-executeMethod','GroundGrassQA.Run','-logFile',('"' + $qa + '/qa.log"')) -WindowStyle Hidden -PassThru
$process.WaitForExit()
$result = Get-Content "$qa/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { exit 1 }
