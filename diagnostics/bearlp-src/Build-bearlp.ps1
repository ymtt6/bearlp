#Requires -PSEdition Core
param([string]$OutDir=(Join-Path $PSScriptRoot 'app'),[string]$SourceDir=$PSScriptRoot)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
$refdir=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$refs=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach($name in 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Xml.Linq','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem','System.Security','Microsoft.CSharp') {
  $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $refdir ($name+'.dll'))))
}
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
$barcodeLibrary=Join-Path $SourceDir 'third-party/zxing.dll'
$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($barcodeLibrary))
$parse=[Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp7_3)
$files=@(Get-ChildItem -LiteralPath $SourceDir -File -Filter '*.cs')+@(Get-ChildItem -LiteralPath (Join-Path $SourceDir 'build-metadata') -File -Force -Filter '*.cs.txt')
foreach($file in $files) { $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName),$parse,$file.FullName,[Text.Encoding]::UTF8)) }
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::WindowsApplication).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$comp=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('bearlp',$trees,$refs,$options)
[void][IO.Directory]::CreateDirectory($OutDir)
$exe=[IO.File]::Create((Join-Path $OutDir 'bearlp.exe'))
$resources=[Collections.Generic.List[Microsoft.CodeAnalysis.ResourceDescription]]::new()
foreach($document in @('user-manual','api-reference','user-manual.en','api-reference.en')) {
    $helpFile=Join-Path $SourceDir ('help/'+$document+'.txt')
    $helpFactory=[Func[IO.Stream]]{[IO.File]::OpenRead($helpFile)}.GetNewClosure()
    $resources.Add([Microsoft.CodeAnalysis.ResourceDescription]::new(('bearlp.Help.'+$document+'.txt'),$helpFactory,$false))
}
$provenanceFile=Join-Path $SourceDir 'assets/bearlp-provenance-v1.json'
$provenanceFactory=[Func[IO.Stream]]{[IO.File]::OpenRead($provenanceFile)}.GetNewClosure()
$resources.Add([Microsoft.CodeAnalysis.ResourceDescription]::new('bearlp.Provenance.v1.json',$provenanceFactory,$false))
$barcodeFactory=[Func[IO.Stream]]{[IO.File]::OpenRead($barcodeLibrary)}.GetNewClosure()
$resources.Add([Microsoft.CodeAnalysis.ResourceDescription]::new('bearlp.ThirdParty.zxing.dll',$barcodeFactory,$false))
foreach($kind in @('png','ico')) {
    $resourceFile=Join-Path $SourceDir ('assets/bearlp-bear-v1.'+$kind)
    $factory=[Func[IO.Stream]]{[IO.File]::OpenRead($resourceFile)}.GetNewClosure()
    $resources.Add([Microsoft.CodeAnalysis.ResourceDescription]::new(('bearlp.Brand.logo.'+$kind),$factory,$false))
}
$iconStream=[IO.File]::OpenRead((Join-Path $SourceDir 'assets/bearlp-bear-v1.ico'))
$win32=$null
try {
    # Preserve the existing DPI/bootstrap behavior: add icon/version, no new manifest.
    $win32=$comp.CreateDefaultWin32Resources($true,$true,$null,$iconStream)
    $result=$comp.Emit($exe,$null,$null,$win32,$resources,$null,[Threading.CancellationToken]::None)
    if(!$result.Success){throw ($result.Diagnostics -join [Environment]::NewLine)}
} finally {if($win32){$win32.Dispose()};$iconStream.Dispose();$exe.Dispose()}
Get-Item -LiteralPath (Join-Path $OutDir 'bearlp.exe') | Select-Object FullName,Length

Copy-Item -LiteralPath (Join-Path $SourceDir 'App.config') -Destination (Join-Path $OutDir 'bearlp.exe.config') -Force
$notice=Join-Path $SourceDir 'third-party/THIRD-PARTY-NOTICES.txt'
Copy-Item -LiteralPath $notice -Destination (Join-Path $OutDir 'THIRD-PARTY-NOTICES.txt') -Force
$td=Join-Path $OutDir 'template'
[void][IO.Directory]::CreateDirectory($td)
foreach($file in Get-ChildItem -LiteralPath (Join-Path $SourceDir 'template') -Filter '*.xml' -File){
    $target=Join-Path $td $file.Name
    if (!(Test-Path -LiteralPath $target)){[IO.File]::Copy($file.FullName,$target,$false)}
}
