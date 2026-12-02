param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$unityRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$UnityExe) {
    [xml]$projectXml = Get-Content -LiteralPath "$unityRoot/Assembly-CSharp.csproj" -Raw
    $coreReference = $projectXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($coreReference.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qaRoot = Join-Path $unityRoot 'Temp/PathFarQA'
if (Test-Path -LiteralPath "$qaRoot/Assets") { Remove-Item -LiteralPath "$qaRoot/Assets" -Recurse -Force }
New-Item -ItemType Directory -Path "$qaRoot/Assets/Editor", "$qaRoot/Assets/Models/Paths", "$qaRoot/Assets/Resources/Models/Paths", "$qaRoot/ProjectSettings", "$qaRoot/Packages" -Force | Out-Null
Copy-Item -LiteralPath "$unityRoot/ProjectSettings/ProjectVersion.txt" -Destination "$qaRoot/ProjectSettings/ProjectVersion.txt" -Force
Copy-Item -LiteralPath "$PSScriptRoot/PathFarQA.cs", "$unityRoot/Assets/Editor/ModelPrefabGenerator.cs", "$unityRoot/Assets/Editor/ModelImportSettings.cs" -Destination "$qaRoot/Assets/Editor" -Force
# Distant models checked here; their meta files and mirrors are copied back to the main project after a pass.
$far = Get-ChildItem -Path "$unityRoot/Assets/Models/Paths" -Recurse -Include 'far.fbx', 'far_elevated.fbx' |
    ForEach-Object { $_.FullName.Substring("$unityRoot/Assets/Models/Paths/".Length).Replace('\', '/') -replace '\.fbx$', '' } |
    Where-Object { $_ -notmatch '^p(1101|1102|702)/' }
$support = @('p2/body', 'p241/body', 'p421/body', 'p4/body', 'p104/pillar', 'p104/pillar_cap',
    'p421/pillar', 'p421/pillar_cap', 'p471/pillar', 'p471/pillar_cap', 'p472/pillar', 'p472/pillar_cap',
    'p501/pillar', 'p501/pillar_cap', 'p502/pillar', 'p502/pillar_cap', 'p601/pillar', 'p601/pillar_cap',
    'p602/pillar', 'p602/pillar_cap', 'p12/pillar', 'p12/pillar_cap')
foreach ($entry in $far + $support) {
    $destination = Join-Path "$qaRoot/Assets/Models/Paths" (Split-Path $entry)
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx" -Destination $destination -Force
    if (Test-Path -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx.meta") {
        Copy-Item -LiteralPath "$unityRoot/Assets/Models/Paths/$entry.fbx.meta" -Destination $destination -Force
    }
}
# Seed folder metas and mirrors already in the main project so the generator keeps their GUIDs.
foreach ($entry in $far) {
    $folder = (Split-Path $entry).Replace('\', '/')
    foreach ($root in @('Assets/Models/Paths', 'Assets/Resources/Models/Paths')) {
        if (Test-Path -LiteralPath "$unityRoot/$root/$folder.meta") { Copy-Item -LiteralPath "$unityRoot/$root/$folder.meta" -Destination "$qaRoot/$root" -Force }
    }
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
    '-executeMethod', 'PathFarQA.Run', '-farSourceRoot', ('"' + $unityRoot + '"'),
    '-logFile', ('"' + (Join-Path $qaRoot 'qa.log') + '"')
) -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(300000)) { Stop-Process -Id $process.Id; throw 'Path far QA timed out; inspect Temp/PathFarQA/qa.log' }
$result = Get-Content -LiteralPath $resultPath -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { exit 1 }
foreach ($entry in $far) {
    $folder = (Split-Path $entry).Replace('\', '/')
    foreach ($file in @("Assets/Models/Paths/$folder.meta", "Assets/Resources/Models/Paths/$folder.meta",
            "Assets/Models/Paths/$entry.fbx.meta", "Assets/Resources/Models/Paths/$entry.prefab", "Assets/Resources/Models/Paths/$entry.prefab.meta")) {
        $generated = Join-Path $qaRoot $file
        $target = Join-Path $unityRoot $file
        if (Test-Path -LiteralPath $target) {
            if ($file.EndsWith('.meta') -and (Select-String -LiteralPath $target -Pattern '^guid:').Line -ne (Select-String -LiteralPath $generated -Pattern '^guid:').Line) { throw "GUID mismatch: $target" }
            continue
        }
        New-Item -ItemType Directory -Path (Split-Path $target) -Force | Out-Null
        Copy-Item -LiteralPath $generated -Destination $target
    }
}
