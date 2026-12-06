<#
.SYNOPSIS
  Publishes ShotForge and compiles the Windows installer.
.DESCRIPTION
  1. dotnet publish (Release, win-x64, single file) into artifacts\publish
  2. Inno Setup compiles installer\ShotForge.iss into installer\output\ShotForge-Setup-<version>.exe
  Needs the .NET 8 SDK and Inno Setup 6 (https://jrsoftware.org/isinfo.php), per-user or system-wide.
.PARAMETER ExtraDefine
  Extra Inno preprocessor defines, e.g. "/DNoMutex" for an installer used in automated tests.
#>
[CmdletBinding()]
param(
    [string[]]$ExtraDefine = @(),
    [string]$OutputName
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $root 'artifacts\publish'

function Find-Iscc {
    $onPath = Get-Command iscc -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    throw "Inno Setup 6 não encontrado. Instale em https://jrsoftware.org/isdl.php e rode de novo."
}

Write-Host "==> Publicando (Release, win-x64, arquivo único)"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish (Join-Path $root 'src\ShotForge.App\ShotForge.App.csproj') `
    -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $publishDir -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou (código $LASTEXITCODE)" }

$exe = Join-Path $publishDir 'ShotForge.exe'
$version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''   # drop the "+commit" suffix .NET appends
Write-Host "    versão $version, $([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB"

Write-Host "==> Compilando o instalador"
$iscc = Find-Iscc
$args = @("/DAppVersion=$version", "/DPublishDir=$publishDir") + $ExtraDefine
if ($OutputName) { $args += "/DOutputName=$OutputName" }
$args += (Join-Path $PSScriptRoot 'ShotForge.iss')

& $iscc @args
if ($LASTEXITCODE -ne 0) { throw "ISCC falhou (código $LASTEXITCODE)" }

$name = if ($OutputName) { $OutputName } else { "ShotForge-Setup-$version" }
$setup = Join-Path $PSScriptRoot "output\$name.exe"
Write-Host "==> Pronto: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
