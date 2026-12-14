[CmdletBinding()]
param([string]$OutDir)
$ErrorActionPreference = 'Stop'
if (!$OutDir) { $OutDir = Join-Path $PSScriptRoot '../Windows' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutDir)).FullName
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$webRoot=Join-Path $PSScriptRoot '../station-web'
$resources=@('index.html','app.js','site.css')|ForEach-Object {
    $source=[IO.Path]::GetFullPath((Join-Path $webRoot $_))
    if(!(Test-Path -LiteralPath $source -PathType Leaf)){throw "Missing station webpage resource: $_"}
    "/resource:$source,bearlp.StationWeb.$_"
}
$brandRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../bearlp-src/assets'))
$icon=Join-Path $brandRoot 'bearlp-bear-v1.ico'
$resources+=@("/resource:$(Join-Path $brandRoot 'bearlp-bear-v1.png'),bearlp.Brand.logo.png","/resource:$icon,bearlp.Brand.logo.ico")
$resources+=@("/resource:$(Join-Path $brandRoot 'bearlp-provenance-v1.json'),bearlp.Provenance.v1.json")
$ownershipSources=@('ProductOwnership.cs','OwnershipMetadata.cs')|ForEach-Object{[IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('../bearlp-src/'+$_)))}
& $csc /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 /r:System.Drawing.dll /r:System.Web.Extensions.dll "/win32icon:$icon" "/out:$out\StationAgent.exe" $resources (Join-Path $PSScriptRoot 'StationAgent.cs') $ownershipSources
if ($LASTEXITCODE -ne 0) { throw 'Station agent build failed.' }
