param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$UnityExe) {
    [xml]$projectXml = Get-Content -LiteralPath "$unityRoot/Assembly-CSharp.csproj" -Raw
    $coreReference = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $editorRoot = $coreReference.HintPath -replace '[\\/]Data[\\/].*$', ''
    $UnityExe = Join-Path $editorRoot 'Unity.exe'
}
$qaRoot = Join-Path $unityRoot 'Temp/PillarUnityQA'
New-Item -ItemType Directory -Path "$qaRoot/Assets/Editor", "$qaRoot/ProjectSettings", "$qaRoot/Packages" -Force | Out-Null
Copy-Item -LiteralPath "$unityRoot/ProjectSettings/ProjectVersion.txt" -Destination "$qaRoot/ProjectSettings/ProjectVersion.txt" -Force
Copy-Item -LiteralPath "$PSScriptRoot/Unity/PillarQA.cs", "$unityRoot/Assets/Editor/ModelPrefabGenerator.cs", "$unityRoot/Assets/Editor/ModelImportSettings.cs" -Destination "$qaRoot/Assets/Editor" -Force
# Assembled-pier components produced by the standard generator: portal frames (p4) and ropeway arm piers (p601).
$synced = @('p4/pillar_leg', 'p4/pillar_crossbeam', 'p601/pillar_leg', 'p601/pillar_arm')
foreach ($entry in $synced + @('p2/body', 'p2/pillar', 'p421/pillar', 'p421/pillar_cap', 'p601/pillar', 'p601/pillar_cap')) {
    $destination = Join-Path "$qaRoot/Assets/Models/Paths" (Split-Path $entry)
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx" -Destination $destination -Force
    if (Test-Path -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx.meta") {
        Copy-Item -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx.meta" -Destination $destination -Force
    }
}
# Seed the existing mirrors of these components so the generator keeps their GUIDs
# (a new QA project would otherwise assign new ones, which are copied back to the main project below).
foreach ($entry in $synced) {
    $mirrorRoot = Join-Path "$qaRoot/Assets/Resources/Models/Paths" (Split-Path $entry)
    New-Item -ItemType Directory -Path $mirrorRoot -Force | Out-Null
    foreach ($extension in @('prefab', 'prefab.meta')) {
        $mirror = "$unityRoot/Assets/Resources/Models/Paths/$entry.$extension"
        if (Test-Path -LiteralPath $mirror) { Copy-Item -LiteralPath $mirror -Destination $mirrorRoot -Force }
    }
}
Set-Content -LiteralPath "$qaRoot/Packages/manifest.json" -Value '{"dependencies":{}}'
$resultPath = Join-Path $qaRoot 'result.txt'
Set-Content -LiteralPath $resultPath -Value 'RUNNING'
$process = Start-Process -FilePath $UnityExe -ArgumentList @(
    '-batchmode', '-projectPath', ('"' + $qaRoot + '"'),
    '-executeMethod', 'PillarQA.Run', '-pillarSourceRoot', ('"' + $unityRoot + '"'),
    '-logFile', ('"' + (Join-Path $qaRoot 'qa.log') + '"')
) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(240000)) { Stop-Process -Id $process.Id; throw 'Pillar QA timed out; inspect Temp/PillarUnityQA/qa.log' }
$result = Get-Content -LiteralPath $resultPath -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { exit 1 }
# Copy the meta files and mirrors of these components produced by the standard generator to the main project.
foreach ($part in $synced) {
    foreach ($entry in @("Assets/Models/Paths/$part.fbx.meta", "Assets/Resources/Models/Paths/$part.prefab", "Assets/Resources/Models/Paths/$part.prefab.meta")) {
        Copy-Item -LiteralPath "$qaRoot/$entry" -Destination "$unityRoot/$entry" -Force
    }
}
