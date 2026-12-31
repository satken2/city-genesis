param([string]$UnityExe, [switch]$PedestrianModelsOnly, [switch]$TransitOnly, [switch]$DriveOnly, [switch]$ParkingOnly, [switch]$TrafficOnly)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $unityRoot 'Assembly-CSharp.csproj'
& (Join-Path $unityRoot 'Tests/BuildRuntime.ps1')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$UnityExe) {
    [xml]$projectXml = Get-Content -LiteralPath $project -Raw
    $core = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qaRoot = Join-Path $unityRoot 'Temp/VehicleUnityQA'
$editorAssets = Join-Path $qaRoot 'Assets/Editor'
New-Item -ItemType Directory -Path $editorAssets -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'VehicleQA.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'StreetParkingQA.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TrafficQA.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TransitConsistQA.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TransitLiveryQA.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Editor/ModelPrefabGenerator.cs') -Destination $editorAssets -Force
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Editor/ModelImportSettings.cs') -Destination $editorAssets -Force
foreach ($vehicleType in @('10','11','12','13','14','15','20','21','22','23','24','30')) {
    foreach ($relativeRoot in @('Assets/Models/Vehicles','Assets/Resources/Models/Vehicles')) {
        $destination = Join-Path $qaRoot $relativeRoot
        New-Item -ItemType Directory -Path $destination -Force | Out-Null
        $modelSource = Join-Path $unityRoot "$relativeRoot/$vehicleType"
        if (Test-Path -LiteralPath $modelSource) { Copy-Item -LiteralPath $modelSource -Destination $destination -Recurse -Force }
    }
}
foreach ($relativeRoot in @('Assets/Models/Interiors','Assets/Resources/Models/Interiors')) {
    $destination = Join-Path $qaRoot $relativeRoot
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $unityRoot "$relativeRoot/vehicle") -Destination $destination -Recurse -Force
}
foreach ($relativeRoot in @('Assets/Models/Props','Assets/Resources/Models/Props')) {
    $destination = Join-Path $qaRoot $relativeRoot
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    foreach ($filter in @('pedestrian_*', 'construction_*')) {
        Get-ChildItem -LiteralPath (Join-Path $unityRoot $relativeRoot) -Filter $filter -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
        }
    }
    foreach($id in @((308..333)+(350..367)+(370..395))) {
        Get-ChildItem -LiteralPath (Join-Path $unityRoot $relativeRoot) -Filter "$id*" -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
        }
    }
}
# 車両FBXが外部参照する塗装と窓は、自由配置の別名も同じGUIDで参照する。
$materials = 'Assets/Models/Materials'
$destination = Join-Path $qaRoot $materials
New-Item -ItemType Directory -Path $destination -Force | Out-Null
foreach ($filter in 'SLOT_CAR_PAINT_*.mat*', 'MAT_CAR_GLASS.mat*', 'MAT_CAR_GLOSS_*.mat*') {
    Get-ChildItem -LiteralPath (Join-Path $unityRoot $materials) -Filter $filter -File |
        Copy-Item -Destination $destination -Force
}
$configDestination = Join-Path $qaRoot 'Assets/Resources/Config'
New-Item -ItemType Directory -Path $configDestination -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Resources/Config/transit_vehicle_models.json') -Destination $configDestination -Force
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Resources/Config/model_weights.json') -Destination $configDestination -Force
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Resources/Config/transit_vehicle_livery.json') -Destination $configDestination -Force
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Resources/Config/vehicle_paint.json') -Destination $configDestination -Force
$shaderDestination = Join-Path $qaRoot 'Assets/Resources/Shaders'
New-Item -ItemType Directory -Path $shaderDestination -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $unityRoot 'Assets/Resources/Shaders/Pedestrian.shader') -Destination $shaderDestination -Force
$resultPath = Join-Path $qaRoot 'result.txt' 
Set-Content -LiteralPath $resultPath -Value 'RUNNING'
$qaArguments = @(
    '-batchmode', '-projectPath', ('"' + $qaRoot + '"'),
    '-executeMethod', 'VehicleQA.Run', '-vehicleSourceRoot', ('"' + $unityRoot + '"'),
    '-logFile', ('"' + (Join-Path $qaRoot 'qa.log') + '"')
)
if ($PedestrianModelsOnly) { $qaArguments += '-pedestrianModelsOnly' }
if ($TransitOnly) { $qaArguments += '-transitOnly' }
if ($DriveOnly) { $qaArguments += '-driveOnly' }
if ($ParkingOnly) { $qaArguments += '-parkingOnly' }
if ($TrafficOnly) { $qaArguments += '-trafficOnly' }
$process = Start-Process -FilePath $UnityExe -ArgumentList $qaArguments -WindowStyle Hidden -PassThru
$process.WaitForExit()
$result = Get-Content -LiteralPath $resultPath -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { exit 1 }
