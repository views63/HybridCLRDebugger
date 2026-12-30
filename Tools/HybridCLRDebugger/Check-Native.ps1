#requires -Version 7.0
[CmdletBinding()]
param([switch]$Compile, [switch]$CheckPlayerTools)
$ErrorActionPreference = 'Stop'
$unityProject = (Resolve-Path "$PSScriptRoot/../../UnityProject").Path

function Invoke-Editor($name, $parameters = @{}) {
    $data = $parameters | ConvertTo-Json -Compress
    $raw = unity-cli tool call $name --project-path $unityProject --timeout-ms 240000 --json $data
    if ($LASTEXITCODE) { throw "Unity bridge failed: $name. Check pending requests before retrying." }
    $raw | ConvertFrom-Json
}

function Invoke-Snippet($mode, $code) {
    $result = Invoke-Editor eval_csharp @{mode=$mode; code=$code}
    $errors = @($result.logs | Where-Object type -in Error,Exception,Assert)
    if ($result.state -ne 'completed' -or $result.exception -or $errors.Count) {
        $errors | Select-Object -First 4 | ForEach-Object { Write-Warning $_.message.Split("`n")[0] }
        throw "Unity evaluation failed: $($result.requestId) $($result.exception)"
    }
    $result.value
}

$bridge = Invoke-Editor ping
if ([IO.Path]::GetFullPath($bridge.projectPath) -ne $unityProject) { throw 'Wrong Unity project' }
$editor = (Invoke-Editor get_editor_state).state
if (!$editor -or $editor.isPlaying -or $editor.isCompiling -or $editor.isUpdating) {
    throw 'Open UnityProject in an idle Unity Editor first.'
}
$target = Invoke-Snippet expression 'UnityEngine.Application.unityVersion + "/" + UnityEditor.PlayerSettings.GetScriptingBackend(UnityEditor.BuildTargetGroup.Standalone) + "/" + UnityEditor.EditorUserBuildSettings.activeBuildTarget'
Write-Host "Editor: $target"
if ($target -ne '2022.3.62f3/IL2CPP/StandaloneWindows64') { throw 'Unexpected Editor, backend or active target' }
$variations = Join-Path $editor.applicationContentsPath 'PlaybackEngines/WindowsStandaloneSupport/Variations'
if (!(Test-Path "$variations/win64_player_development_il2cpp" -PathType Container)) {
    throw 'Missing win64_player_development_il2cpp. Install Windows Build Support (IL2CPP) for Unity 2022.3.62f3.'
}
if ($CheckPlayerTools) {
    # Check the x64 compiler and SDK independently of the managed script probe.
    $locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $roots = if (Test-Path $locator) {
        & $locator -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    }
    $tools = @($env:VCToolsInstallDir) + @($roots | Where-Object { $_ } | ForEach-Object { "$_/VC/Tools/MSVC/*" })
    $compiler = $tools | Where-Object { $_ } | ForEach-Object {
        Get-Item "$_/bin/Hostx64/x64/cl.exe" -ErrorAction SilentlyContinue
    } | Where-Object { Test-Path "$($_.DirectoryName)/link.exe" } | Select-Object -First 1
    $sdkRoots = @($env:WindowsSdkDir, "${env:ProgramFiles(x86)}/Windows Kits/10")
    foreach ($key in 'HKLM:/SOFTWARE/Microsoft/Windows Kits/Installed Roots',
                     'HKLM:/SOFTWARE/WOW6432Node/Microsoft/Windows Kits/Installed Roots') {
        $sdkRoots += (Get-ItemProperty $key -ErrorAction SilentlyContinue).KitsRoot10
    }
    $sdk = foreach ($root in ($sdkRoots | Where-Object { $_ } | Select-Object -Unique)) {
        foreach ($version in (Get-ChildItem "$root/Include" -Directory -ErrorAction SilentlyContinue)) {
            $v = $version.Name
            if ((Test-Path "$root/Include/$v/um/Windows.h") -and
                (Test-Path "$root/Include/$v/ucrt/stdio.h") -and
                (Test-Path "$root/Lib/$v/um/x64/kernel32.lib") -and
                (Test-Path "$root/Lib/$v/ucrt/x64/ucrt.lib")) { $v }
        }
    }
    if (!$compiler) { Write-Warning 'MSVC x64 cl.exe and link.exe not detected.' }
    if (!$sdk) { Write-Warning 'Windows SDK x64 headers and libraries not detected.' }
    if (!$compiler -or !$sdk) { throw 'Player prerequisites missing. Install Desktop development with C++ and Windows SDK.' }
    Write-Host "Compiler: $compiler; SDK: $sdk"
}
if (!$Compile) { Write-Host 'Requested checks passed. Use -Compile for Player scripts only.'; return }

$id = [guid]::NewGuid().ToString('N')
$relative = "Temp/HybridProbe/$id/StandaloneWindows64"
$folder = Join-Path $unityProject $relative
$code = 'HybridCLR.Editor.Commands.CompileDllCommand.CompileDll("' + $relative + '", UnityEditor.BuildTarget.StandaloneWindows64, true);'
Invoke-Snippet statements $code
foreach ($file in 'SampleLogic.dll','SampleLogic.pdb','SampleProtocol.dll') {
    if (!(Test-Path "$folder/$file" -PathType Leaf)) { throw "Missing $file in $relative" }
}
$report = dotnet run --file "$PSScriptRoot/Symbols.cs" -- $folder $unityProject
if ($LASTEXITCODE) { throw 'Symbol check failed' }
$archive = "$PSScriptRoot/out/$id/StandaloneWindows64"
New-Item -ItemType Directory -Path $archive | Out-Null
Copy-Item "$folder/SampleLogic.dll","$folder/SampleLogic.pdb","$folder/SampleProtocol.dll","$folder/SampleProtocol.pdb" $archive
$report | Set-Content "$archive/symbols.json" -Encoding utf8NoBOM
Write-Host "Verified script sample: $archive (not a built Player)"
