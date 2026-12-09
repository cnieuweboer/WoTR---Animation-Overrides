param(
    [Parameter(Mandatory=$true)][string]$GameDir,
    [string]$ModManagerDir = "$env:USERPROFILE\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\UnityModManager",
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path (Join-Path $GameDir 'WH40KRT_Data\Managed')).Path
$umm = (Resolve-Path $ModManagerDir).Path
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
Push-Location $PSScriptRoot
try {
    $info = Get-Content Info.json -Raw | ConvertFrom-Json
    $out = "build/$($info.Id)"
    New-Item -ItemType Directory -Force -Path $out,'build/ref' | Out-Null
    # Relative paths avoid the comma in the Steam installation directory being
    # interpreted as a reference separator by the C# compiler.
    $names = '0Harmony','Code','Kingmaker.Blueprints.Base','Kingmaker.Enums',
        'Kingmaker.PubSubSystem.Core.Interfaces','mscorlib','netstandard',
        'Newtonsoft.Json','Owlcat.Runtime.Core','Owlcat.Runtime.UniRx',
        'RogueTrader.GameCore','RogueTrader.SharedTypes','System.Core','System',
        'System.Xml','UniRx','UnityEngine.AnimationModule','UnityEngine.AssetBundleModule',
        'UnityEngine.CoreModule','UnityEngine','UnityEngine.IMGUIModule'
    $refs = foreach ($name in $names) {
        Copy-Item -LiteralPath "$managed/$name.dll" -Destination build/ref -Force
        "/r:build/ref/$name.dll"
    }
    Copy-Item -LiteralPath "$umm/UnityModManager.dll" -Destination build/ref -Force
    $refs += '/r:build/ref/UnityModManager.dll'
    $dll = "$out/$($info.AssemblyName)"
    dotnet $compiler /nologo /nostdlib /optimize+ /target:library "/out:$dll" @refs Main.cs
    if ($LASTEXITCODE) { throw 'Compilation failed.' }
    Copy-Item Info.json,Readme.txt -Destination $out -Force
    if ($Test) {
        dotnet $compiler /nologo /nostdlib /out:build/Test.exe @refs "/r:$dll" Test.cs
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        & ./build/Test.exe (Resolve-Path $out).Path $managed $umm
        if ($LASTEXITCODE) { throw 'Offline checks failed.' }
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $PWD "build/AnimationOverrides-$($info.Version).zip"
    $stream = [IO.File]::Create($zip)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in 'Info.json','Readme.txt',$info.AssemblyName) {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive,(Resolve-Path "$out/$file").Path,"$($info.Id)/$file")
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    Write-Output $zip
} finally { Pop-Location }

