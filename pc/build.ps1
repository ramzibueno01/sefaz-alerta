param(
    [string]$OutputDir = ""
)

# Compila o app de PC (Windows Forms, .NET Framework 4.8) em um unico .exe.
# Nao precisa de SDK, Visual Studio, Node nem instalador: usa o csc do proprio Windows.

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) { $OutputDir = Join-Path $root "dist" }

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) { throw "csc.exe (compilador do .NET Framework) nao encontrado." }

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$source = Join-Path $PSScriptRoot "SefazAlertaPC.cs"
$icon = Join-Path $PSScriptRoot "alibem.ico"
$output = Join-Path $OutputDir "alerta-sefaz-pc.exe"

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/codepage:65001",
    "/out:$output",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll"
)
if (Test-Path $icon) { $argsList += "/win32icon:$icon" }
$argsList += $source

& $csc $argsList
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar (csc retornou $LASTEXITCODE)." }

Get-Item $output | Select-Object FullName, @{ n = "KB"; e = { [math]::Round($_.Length / 1KB) } }
