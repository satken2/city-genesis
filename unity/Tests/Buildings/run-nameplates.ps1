param([string]$UnityExe)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
& "$root/Tests/BuildRuntime.ps1"
if (!$UnityExe) {
    [xml]$project = Get-Content "$root/Assembly-CSharp.csproj" -Raw
    $core = $project.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'UnityEngine.CoreModule' } | Select-Object -First 1
    $UnityExe = Join-Path ($core.HintPath -replace '[\\/]Data[\\/].*$', '') 'Unity.exe'
}
$qa = "$root/Temp/FacilityNameplateQA"
foreach ($dir in 'Assets/Editor','Assets/Settings','Assets/Models/Buildings','Assets/Shaders','Packages','ProjectSettings') {
    New-Item -ItemType Directory -Force -Path "$qa/$dir" | Out-Null
}
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$qa/ProjectSettings" -Force
$manifest = Get-Content "$root/Packages/manifest.json" -Raw | ConvertFrom-Json
$manifest.dependencies.PSObject.Properties.Remove('com.rlabrecque.steamworks.net')
$manifest.dependencies.PSObject.Properties.Remove('com.siccity.gltfutility')
[IO.File]::WriteAllText("$qa/Packages/manifest.json", ($manifest | ConvertTo-Json -Depth 10))
foreach ($asset in 'PC_RPAsset','PC_Renderer','UniversalRenderPipelineGlobalSettings','DefaultVolumeProfile') {
    Copy-Item "$root/Assets/Settings/$asset.asset*" "$qa/Assets/Settings" -Force
}
Copy-Item "$root/Assets/Resources/Shaders/DepthOffsetLit.shader*", "$root/Assets/Shaders/RendererFade.hlsl*" "$qa/Assets/Shaders" -Force
Copy-Item "$root/Assets/Shaders/BuildingWear.hlsl", "$root/Assets/Shaders/SurfaceSnow.hlsl", "$root/Assets/Shaders/SnowLitForwardPass.hlsl" "$qa/Assets/Shaders" -Force
$models = 'Assets/Models/Buildings'
foreach ($folder in 'Textures','Materials') {
    Copy-Item -LiteralPath "$root/$models/$folder" -Destination "$qa/$models" -Recurse -Force
}
foreach ($folder in $models, 'Assets/Resources/Models/Buildings') {
    New-Item -ItemType Directory -Force -Path "$qa/$folder" | Out-Null
    Copy-Item -LiteralPath "$root/$folder/a1101" -Destination "$qa/$folder" -Recurse -Force
}
New-Item -ItemType Directory -Force -Path "$qa/Assets/Resources/Config" | Out-Null
Copy-Item "$root/Assets/Resources/Config/model_weights.json*" "$qa/Assets/Resources/Config" -Force
foreach ($part in 'a1103/*/entrance_close','a200/0/mashup-main-base-prebuilt_close','a201/0/mashup-main-base-prebuilt_close') {
    Get-ChildItem "$root/$models/$part.fbx*" | ForEach-Object {
        $dest = "$qa/$models/" + [IO.Path]::GetRelativePath("$root/$models", $_.DirectoryName)
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
    }
}
Copy-Item "$PSScriptRoot/FacilityNameplateQA.cs" "$qa/Assets/Editor" -Force
Set-Content "$qa/result.txt" 'RUNNING'
$process = Start-Process $UnityExe -WindowStyle Hidden -PassThru -ArgumentList @('-batchmode', '-projectPath', ('"' + $qa + '"'),
    '-sourceRoot', ('"' + $root + '"'), '-executeMethod','FacilityNameplateQA.Run', '-logFile', ('"' + "$qa/qa.log" + '"'))
if (!$process.WaitForExit(480000)) { Stop-Process -Id $process.Id; throw 'Nameplate QA timed out' }
$result = Get-Content "$qa/result.txt" -Raw
Write-Output $result
if ($process.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw 'Nameplate QA failed' }
