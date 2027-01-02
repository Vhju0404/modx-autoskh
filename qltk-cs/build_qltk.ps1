param(
    [string]$OutExe = "ModX_HTeam_AutoSKH.exe"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path "$fxDir\mscorlib.dll")) {
    throw "Missing .NET Framework 4.x reference assemblies at $fxDir"
}
$roslyn = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName

$csFiles = Get-ChildItem -Recurse (Join-Path $root 'qltk-cs') -Filter '*.cs' | Select-Object -ExpandProperty FullName
$refs = @(
    "$fxDir\mscorlib.dll",
    "$fxDir\System.dll",
    "$fxDir\System.Core.dll",
    "$fxDir\System.Drawing.dll",
    "$fxDir\System.Windows.Forms.dll",
    "$fxDir\System.Runtime.Serialization.dll",
    "$fxDir\System.Web.Extensions.dll",
    "$fxDir\System.Xml.dll"
)

$argsList = @(
    '-nologo',
    '-langversion:7.3',
    '-target:winexe',
    '-platform:x64',
    '-optimize+',
    '-nostdlib+',
    '-utf8output',
    "-out:$OutExe",
    "-win32manifest:$(Join-Path $root 'qltk-cs\app.manifest')"
)
$ico = Join-Path $root 'build\windows\icon.ico'
if (Test-Path $ico) { $argsList += "-win32icon:$ico" }
foreach ($r in $refs) { $argsList += "-reference:$r" }
$argsList += $csFiles

if ($roslyn) {
    & dotnet $roslyn @argsList
} else {
    & "$fxDir\csc.exe" @argsList
}
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$kb = [math]::Round((Get-Item $OutExe).Length / 1KB, 1)
Write-Host "[OK] Built $OutExe ($kb KB, pure .NET 4.x x64 WinGUI)"
