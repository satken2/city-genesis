param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& (Join-Path $PSScriptRoot '../BuildRuntime.ps1')
if (!$UnityExe) {
    [xml]$project = Get-Content "$root/Assembly-CSharp.csproj"
    $core = $project.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qa = Join-Path $root 'Temp/EmergencyServicesQA'
New-Item -ItemType Directory -Path "$qa/Assets/Editor", "$qa/ProjectSettings" -Force | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$qa/ProjectSettings" -Force
Copy-Item "$PSScriptRoot/EmergencyServicesQA.cs" "$qa/Assets/Editor" -Force
$process = Start-Process -FilePath $UnityExe -ArgumentList @(
    '-batchmode', '-nographics', '-quit', '-projectPath', ('"' + $qa + '"'),
    '-executeMethod', 'EmergencyServicesQA.Run', '-sourceRoot', ('"' + $root + '"'),
    '-logFile', ('"' + "$qa/qa.log" + '"')
) -WindowStyle Hidden -PassThru -Wait
$result = Select-String -LiteralPath "$qa/qa.log" -Pattern '^PASS EmergencyServicesQA'
if ($process.ExitCode -ne 0 -or !$result) { throw "EmergencyServicesQA failed. See $qa/qa.log" }
Write-Output $result.Line
