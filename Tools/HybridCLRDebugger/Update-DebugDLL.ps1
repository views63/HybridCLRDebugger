param([string]$Player = "$PSScriptRoot/out/sample/Win64")
$ErrorActionPreference = 'Stop'
$unityProject = (Resolve-Path "$PSScriptRoot/../../UnityProject").Path
$target = (Resolve-Path "$Player/DebugDLL").Path
$unity = "$env:ProgramFiles\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe"
$entry = "$unityProject/Assets/SampleFramework/Editor/HybridCLR/LocalDebugCompile.cs"
function CheckPlayer {
    if (Get-Process SamplePlayer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path (Split-Path $target) 'SamplePlayer.exe') }) {
        throw 'Close this debug Player before replacing DLLs.'
    }
}
CheckPlayer
if ((Test-Path "$unityProject/Temp/UnityLockfile") -or (Test-Path "$entry*")) { throw "Close the UnityProject editor and check $entry before running." }
$job = Join-Path $PSScriptRoot "out/dll-$([guid]::NewGuid())"
New-Item $job -ItemType Directory | Out-Null
$env:SAMPLE_DLL_STAGE = "$job/scripts"
try {
    Copy-Item "$PSScriptRoot/LocalDebugCompile.cs" $entry
    $p = Start-Process $unity -WindowStyle Hidden -PassThru -ArgumentList "-batchmode -quit -projectPath `"$unityProject`" -executeMethod LocalDebugCompile.Run -logFile `"$job/editor.log`""
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "Unity failed: $job/editor.log" }
    $report = dotnet run --file "$PSScriptRoot/Symbols.cs" -- "$job/scripts" $unityProject
    if ($LASTEXITCODE) { throw 'Symbol validation failed. Player files were not replaced.' }
    $report | Set-Content "$job/symbols.json" -Encoding utf8NoBOM
    $names = 'SampleProtocol.dll','SampleProtocol.pdb','SampleLogic.dll','SampleLogic.pdb'
    foreach ($name in $names) {
        if ((Get-Item "$job/scripts/$name").Length -eq 0) { throw "Empty output: $name" }
        Copy-Item "$target/$name" $job
    }
    CheckPlayer
    try {
        foreach ($name in $names) { Copy-Item "$job/scripts/$name" $target -Force }
    } catch {
        foreach ($name in $names) { Copy-Item "$job/$name" $target -Force }
        throw
    }
    Write-Output "Updated $target; previous RuntimeModules files: $job"
} finally {
    Remove-Item Env:SAMPLE_DLL_STAGE
    if ((Test-Path $entry) -and (Get-FileHash $entry).Hash -eq (Get-FileHash "$PSScriptRoot/LocalDebugCompile.cs").Hash) {
        Remove-Item -LiteralPath $entry,"$entry.meta" -ErrorAction SilentlyContinue
    }
}


