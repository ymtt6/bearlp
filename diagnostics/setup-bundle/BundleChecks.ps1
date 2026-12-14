[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Bundle,
    [string]$OutDir,
    [switch]$LaunchCancel
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bundlePath=(Resolve-Path -LiteralPath $Bundle).Path
if(!$OutDir){$OutDir=Join-Path $PSScriptRoot ('check-'+[guid]::NewGuid().ToString('N'))}
$out=[IO.Path]::GetFullPath($OutDir)
if(Test-Path -LiteralPath $out){throw 'Select a new check output directory'}
[void][IO.Directory]::CreateDirectory($out)
function Run-Bundle([string]$exe,[string[]]$arguments,[string]$name,[int]$expected) {
    $stdout=Join-Path $out ($name+'.out')
    $stderr=Join-Path $out ($name+'.err')
    $p=Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    if(!$p.WaitForExit(20000)){$p.Kill();throw "$name timed out"}
    $json=Get-Content -LiteralPath $stdout -Raw -Encoding UTF8 | ConvertFrom-Json
    if($p.ExitCode -ne $expected){throw "$name exit $($p.ExitCode): $($json.error)"}
    Write-Host "PASS $name"
    return $json
}
$meta=Run-Bundle $bundlePath @('--selftest') 'payload-selftest' 0
$extract=Join-Path $out 'extracted'
$verified=Run-Bundle $bundlePath @('--verify-only',('"'+$extract+'"')) 'extract-and-manifest' 0
if(!$verified.verified -or $verified.version -ne $meta.version){throw 'Version or manifest mismatch'}
[void](Run-Bundle $bundlePath @('--verify-only',('"'+$extract+'"')) 'existing-directory-rejected' 2)
$manifest=Get-Content -LiteralPath (Join-Path $extract 'package-manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$engine=Join-Path $extract 'Runtime/bearlp.exe'
$bytes=[IO.File]::ReadAllBytes($engine);$bytes[$bytes.Length-1]=$bytes[$bytes.Length-1] -bxor 1
[IO.File]::WriteAllBytes($engine,$bytes)
[void](Run-Bundle $bundlePath @('--check-extracted',('"'+$extract+'"')) 'modified-engine-rejected' 2)
$maliciousZip=Join-Path $out 'traversal.zip'
$zip=[IO.Compression.ZipFile]::Open($maliciousZip,[IO.Compression.ZipArchiveMode]::Create)
try {
    $entry=$zip.CreateEntry('../escape.txt')
    $writer=[IO.StreamWriter]::new($entry.Open())
    try{$writer.Write('must not be extracted')}finally{$writer.Dispose()}
}finally{$zip.Dispose()}
$maliciousBundle=Join-Path $out 'traversal.exe'
& pwsh -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Build-Bundle.ps1') -PackageZip $maliciousZip -Version $meta.version -OutFile $maliciousBundle
if($LASTEXITCODE -ne 0){throw 'Traversal test bundle build failed'}
$blocked=Join-Path $out 'blocked'
[void](Run-Bundle $maliciousBundle @('--verify-only',('"'+$blocked+'"')) 'zip-traversal-rejected' 2)
if((Test-Path -LiteralPath (Join-Path $out 'escape.txt')) -or (Test-Path -LiteralPath $blocked)){throw 'Traversal extraction wrote files'}
'PASS traversal wrote no files'
if($LaunchCancel) {
    $log=Join-Path $out 'launch.json'
    $wrapper=Start-Process -FilePath $bundlePath -ArgumentList @('--launch-log',('"'+$log+'"')) -WindowStyle Hidden -PassThru
    $child=$null
    try {
        $until=[DateTime]::UtcNow.AddSeconds(20)
        $identity=$null
        do {
            if(Test-Path -LiteralPath $log) {
                try{$identity=Get-Content -LiteralPath $log -Raw -Encoding UTF8 | ConvertFrom-Json}catch{}
            }
            if($identity){break}
            if($wrapper.HasExited){throw "Wrapper exited before launching installer: $($wrapper.ExitCode)"}
            Start-Sleep -Milliseconds 200
        }while([DateTime]::UtcNow -lt $until)
        if(!$identity -or $identity.wrapperId -ne $wrapper.Id){throw 'Current wrapper launch identity unavailable'}
        $expected=Join-Path $identity.directory 'bearlp-Setup.exe'
        $child=Get-Process -Id $identity.installerId -ErrorAction Stop
        if($child.Path -ne $expected){$child=$null;throw 'Installer process path does not match current extraction'}
        $childPath=$child.Path
        do {
            $child.Refresh()
            if($child.MainWindowHandle -ne 0){break}
            Start-Sleep -Milliseconds 200
        }while(!$child.HasExited -and [DateTime]::UtcNow -lt $until)
        if(!$child.CloseMainWindow()){throw 'Current installer window unavailable for cancel'}
        if(!$wrapper.WaitForExit(10000)){throw 'Wrapper did not finish after cancelling installer'}
        if(Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($childPath))){throw 'Owned temporary extraction was not cleaned'}
        'PASS installer launched and cancelled with temporary directory cleanup'
    }finally{
        if($child -and !$child.HasExited){$child.Kill()}
        if(!$wrapper.HasExited){$wrapper.Kill()}
    }
}
"Checks complete $out"