[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PackageZip,
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$OutFile
)
$ErrorActionPreference='Stop'
if($Version -notmatch '^\d{4}\.\d{1,2}\.\d{1,2}\.\d{1,4}$'){throw 'Version must be YYYY.MM.DD.revision'}
$payload=(Resolve-Path -LiteralPath $PackageZip).Path
$out=[IO.Path]::GetFullPath($OutFile)
if(Test-Path -LiteralPath $out){throw 'Select a new bundle output file'}
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))
$hash=(Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash
$metadata=Join-Path ([IO.Path]::GetTempPath()) ('bearlp-bundle-'+[guid]::NewGuid().ToString('N')+'.cs')
$code=@"
using System.Reflection;
[assembly: AssemblyTitle("bearlp 自解包安装程序")]
[assembly: AssemblyProduct("bearlp")]
[assembly: AssemblyFileVersion("$Version")]
internal static class BundleMetadata {
    internal const string PayloadHash = "$hash";
    internal const string Version = "$Version";
}
"@
[IO.File]::WriteAllText($metadata,$code,[Text.UTF8Encoding]::new($false))
try {
    $brandIcon=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../bearlp-src/assets/bearlp-bear-v1.ico')).Path
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    if(!(Test-Path -LiteralPath $compiler)){$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'}
    & $compiler /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/win32icon:$brandIcon" "/resource:$payload,bearlp.Package.zip" "/out:$out" (Join-Path $PSScriptRoot 'SetupBundle.cs') $metadata
    if($LASTEXITCODE -ne 0){throw 'Bundle compilation failed'}
} finally {Remove-Item -LiteralPath $metadata -Force}
[pscustomobject]@{Path=$out;Version=$Version;PayloadSha256=$hash;Sha256=(Get-FileHash -LiteralPath $out).Hash}
