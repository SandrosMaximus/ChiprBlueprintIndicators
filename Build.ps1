[CmdletBinding()]
param([string] $RetubedDir = 'E:\Games\RETUBED')

$ErrorActionPreference = 'Stop'
$RetubedDir = (Resolve-Path -LiteralPath $RetubedDir).Path
$managed = Join-Path $RetubedDir 'recompdata\game\RETUBED_Data\Managed'
$core = Join-Path $RetubedDir 'recompdata\mods\BepInEx\core'
$runtime = Join-Path $RetubedDir 'app\dotnet'
$compiler = Join-Path $RetubedDir 'app\tools\roslyn\tasks\net6.0\bincore\csc.dll'
$output = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$buildDir = Join-Path $PSScriptRoot 'obj'
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
$dll = Join-Path $buildDir 'ChiprBlueprintIndicators.dll'
$response = Join-Path $buildDir 'compiler.rsp'
$refs = (Get-ChildItem -LiteralPath $managed -Filter '*.dll').FullName
$refs += (Get-Item -LiteralPath (Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll')).FullName
$sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
@(
    '-nologo'
    '-nostdlib+'
    '-target:library'
    '-langversion:9.0'
    '-optimize+'
    '-deterministic+'
    '-warnaserror+'
    '-nowarn:CS1701,CS1702'
    ('-out:"' + $dll + '"')
    $refs | ForEach-Object { '-r:"' + $_ + '"' }
    $sources | ForEach-Object { '"' + $_ + '"' }
) | Set-Content -LiteralPath $response -Encoding UTF8

$env:DOTNET_ROOT = $runtime
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_ROLL_FORWARD = 'Major'
& (Join-Path $runtime 'dotnet.exe') $compiler '-noconfig' "@$response"
if ($LASTEXITCODE -ne 0) { throw "Roslyn returned exit code $LASTEXITCODE." }
Copy-Item -LiteralPath $dll -Destination $output -Force
Get-FileHash -LiteralPath (Join-Path $output 'ChiprBlueprintIndicators.dll')
