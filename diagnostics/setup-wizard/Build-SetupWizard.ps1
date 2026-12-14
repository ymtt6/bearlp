#Requires -Version 5.1
param([string]$OutDir=$PSScriptRoot,[switch]$NoElevate)
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path -LiteralPath $compiler)){$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'}
$out=[IO.Path]::GetFullPath($OutDir)
[void][IO.Directory]::CreateDirectory($out)
$manifest=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'app.manifest')).Path
$testManifest=$null
if($NoElevate){
    $testManifest=Join-Path ([IO.Path]::GetTempPath()) ('bearlp-setup-preview-'+[guid]::NewGuid().ToString('N')+'.manifest')
    [IO.File]::WriteAllText($testManifest,[IO.File]::ReadAllText($manifest).Replace('requireAdministrator','asInvoker'),[Text.UTF8Encoding]::new($false))
    $manifest=$testManifest
}
$icon=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\bearlp-src\assets\bearlp-bear-v1.ico')).Path
$logo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\bearlp-src\assets\bearlp-bear-v1.png')).Path
try{
    & $compiler /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll `
        "/win32manifest:$manifest" "/win32icon:$icon" `
        "/resource:$icon,bearlp.BrandIcon.ico" "/resource:$logo,bearlp.BrandLogo.png" `
        "/out:$out\bearlp-Setup.exe" (Join-Path $PSScriptRoot 'SetupWizard.cs')
    if($LASTEXITCODE -ne 0){throw 'Setup wizard build failed.'}
}finally{if($testManifest){Remove-Item -LiteralPath $testManifest -Force}}
Get-Item -LiteralPath (Join-Path $out 'bearlp-Setup.exe') | Select-Object FullName,Length
