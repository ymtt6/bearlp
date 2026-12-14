#Requires -Version 5.1
#Requires -PSEdition Desktop
param(
    [string]$OutDir = $PSScriptRoot,
    [switch]$NoElevate
)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$out = [IO.Path]::GetFullPath($OutDir)
[IO.Directory]::CreateDirectory($out) | Out-Null

$manifest = Join-Path $PSScriptRoot 'app.manifest'
if ($NoElevate) {
    $manifest = Join-Path ([IO.Path]::GetTempPath()) ('bearlp-uninstall-asinvoker-' + [guid]::NewGuid().ToString('N') + '.manifest')
    @'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security><requestedPrivileges><requestedExecutionLevel level="asInvoker" uiAccess="false" /></requestedPrivileges></security>
  </trustInfo>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings><dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware></windowsSettings>
  </application>
</assembly>
'@ | Set-Content -LiteralPath $manifest -Encoding UTF8
}

$icon = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\bearlp-src\assets\bearlp-bear-v1.ico')).Path
$logo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\bearlp-src\assets\bearlp-bear-v1.png')).Path

& $csc /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 `
    "/win32manifest:$manifest" "/win32icon:$icon" `
    "/resource:$icon,bearlp.BrandIcon.ico" "/resource:$logo,bearlp.BrandLogo.png" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
    "/out:$out\bearlp-Uninstall.exe" (Join-Path $PSScriptRoot 'UninstallWizard.cs')
if ($LASTEXITCODE -ne 0) { throw 'Uninstall wizard build failed.' }
Get-Item -LiteralPath (Join-Path $out 'bearlp-Uninstall.exe') | Select-Object FullName, Length
