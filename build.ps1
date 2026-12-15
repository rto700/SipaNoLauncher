#requires -Version 5.1
<#
.SYNOPSIS
    Builds SipaNoLauncher.exe with the .NET Framework csc that ships with Windows.

.EXAMPLE
    .\build.ps1
    .\build.ps1 -OutputDir C:\temp\sipa
#>
[CmdletBinding()]
param(
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutputDir) { $OutputDir = Join-Path $root 'dist' }

$csc = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $csc) {
    throw 'csc.exe not found. This project targets .NET Framework 4.x (built into Windows 10/11).'
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$exe = Join-Path $OutputDir 'SipaNoLauncher.exe'

& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    "/out:$exe" `
    "/win32manifest:$root\src\app.manifest" `
    /codepage:65001 `
    /r:System.dll `
    /r:System.Core.dll `
    "$root\src\Program.cs"

if ($LASTEXITCODE -ne 0) { throw "compilation failed (exit code $LASTEXITCODE)" }
Write-Host "built: $exe"
