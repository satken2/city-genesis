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
$qaRoot = Join-Path $unityRoot 'Temp/PierQA'
$pier = 'Assets/Models/Paths/p702'
$ferry = 'Assets/Models/Vehicles/30'
foreach ($folder in @('Assets/Editor', $pier, $ferry, 'Packages', 'ProjectSettings')) {
    New-Item -ItemType Directory -Path (Join-Path $qaRoot $folder) -Force | Out-Null
}
Copy-Item "$unityRoot/Assets/Editor/ModelPrefabGenerator.cs", "$unityRoot/Assets/Editor/ModelImportSettings.cs", "$PSScriptRoot/PierQA.cs" "$qaRoot/Assets/Editor" -Force
Remove-Item "$qaRoot/$pier/*" -Force
Copy-Item "$unityRoot/$pier/*.fbx*" "$qaRoot/$pier" -Force
Copy-Item "$unityRoot/$ferry/0.fbx*" "$qaRoot/$ferry" -Force
Copy-Item "$unityRoot/ProjectSettings/ProjectVersion.txt" "$qaRoot/ProjectSettings" -Force
Set-Content "$qaRoot/Packages/manifest.json" '{"dependencies":{"com.unity.render-pipelines.universal":"17.4.0","com.unity.nuget.newtonsoft-json":"3.2.2"}}'
Set-Content "$qaRoot/result.txt" 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @('-batchmode', '-projectPath', ('"' + $qaRoot + '"'), '-executeMethod', 'PierQA.Run', '-sourceRoot', ('"' + $unityRoot + '"'), '-logFile', ('"' + "$qaRoot/qa.log" + '"')) -WindowStyle Hidden -PassThru
$null = $process.Handle
if (!$process.WaitForExit(600000)) { Stop-Process -Id $process.Id; throw 'Pier QA timed out' }
$result = Get-Content "$qaRoot/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { exit 1 }
# Bring the meta files and mirror prefabs the standard generator made for new parts into the main project, keeping existing GUIDs.
foreach ($meta in Get-ChildItem "$qaRoot/$pier" -Filter '*.fbx.meta') {
    $target = "$unityRoot/$pier/$($meta.Name)"
    if (Test-Path $target) {
        if ((Select-String $target -Pattern '^guid:').Line -ne (Select-String $meta.FullName -Pattern '^guid:').Line) { throw "GUID mismatch: $target" }
    } else { Copy-Item $meta.FullName $target }
}
$mirror = 'Assets/Resources/Models/Paths/p702'
foreach ($file in Get-ChildItem "$qaRoot/$mirror" -Filter '*.prefab*') {
    $target = Join-Path "$unityRoot/$mirror" $file.Name
    if (!(Test-Path $target)) { Copy-Item $file.FullName $target }
}
