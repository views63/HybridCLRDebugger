param(
    [Parameter(Mandatory)][string]$Apk,
    [string]$UnityProject = "$PSScriptRoot/../../UnityProject",
    [string]$Sdk = "C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/PlaybackEngines/AndroidPlayer/SDK"
)
$ErrorActionPreference = 'Stop'
$aapt = "$Sdk/build-tools/34.0.0/aapt.exe"
$info = & $aapt dump badging $Apk
if ($LASTEXITCODE -ne 0 -or !($info -match "^package: name='com\.example\.sampleproject\.development'") -or !($info -match '^application-debuggable')) {
    throw 'Expected a debuggable SampleProject development APK'
}
$json = & dotnet run --file "$PSScriptRoot/Symbols.cs" -- "$UnityProject/HybridCLRData/HotUpdateDlls/SampleOutput/Android" $UnityProject
if ($LASTEXITCODE -ne 0) { throw 'Android symbols failed validation' }
$symbols = ($json -join [Environment]::NewLine) | ConvertFrom-Json
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Apk).Path)
try {
    if (!$zip.GetEntry('lib/arm64-v8a/libil2cpp.so')) { throw 'Missing ARM64 IL2CPP' }
    $reader = [IO.StreamReader]::new($zip.GetEntry('assets/bin/Data/boot.config').Open())
    try { $boot = $reader.ReadToEnd() } finally { $reader.Dispose() }
    foreach ($key in 'wait-for-managed-debugger=1','player-connection-debug=1','managed-debugger-fixed-port=56035') {
        if (($boot -split '\r?\n') -notcontains $key) { throw "Missing $key in boot.config: $boot" }
    }
    foreach ($s in $symbols) {
        $raw = Get-FileHash -LiteralPath "$UnityProject/Assets/SampleData/DLL/$($s.name).dll.bytes" -Algorithm SHA256
        if ($raw.Hash -ne $s.dllSha256) { throw "Staged DLL mismatch: $($s.name)" }
        $path = "assets/HybridDebug/$($s.dllSha256).pdb"
        $entries = @($zip.Entries | Where-Object FullName -CEQ $path)
        if ($entries.Count -ne 1) { throw "Expected one $path" }
        $stream = $entries[0].Open()
        try { $hash = Get-FileHash -InputStream $stream -Algorithm SHA256 } finally { $stream.Dispose() }
        if ($hash.Hash -ne $s.pdbSha256) { throw "APK symbol mismatch: $path" }
    }
    $symbols | Select-Object name,mvid,dllSha256
} finally { $zip.Dispose() }
