#Requires -Version 5.1
#Requires -PSEdition Desktop
[CmdletBinding()]
param([string]$RequestFile, [string]$ResultFile, [switch]$LibraryOnly,
    [switch]$Uninstall, [string]$InstallRoot, [switch]$RemoveFiles, [switch]$KeepJobs, [switch]$KeepTemplates, [switch]$Force, [switch]$DryRun)
$ErrorActionPreference = 'Stop'
$script:PackageRoot = $PSScriptRoot
$script:Utf8 = [Text.UTF8Encoding]::new($false)
if (!$LibraryOnly) { [Console]::OutputEncoding = $script:Utf8 }

function Require-Text($Value, [string]$Name, [int]$Limit = 128) {
    if ($Value -isnot [string] -or [string]::IsNullOrWhiteSpace($Value) -or $Value.Length -gt $Limit -or
        $Value -cne $Value.Trim() -or $Value -match '[\x00-\x1f\x7f]') { throw "Invalid $Name." }
    return $Value
}
function Get-IPv4($Value, [string]$Name) {
    $text = Require-Text $Value $Name 15
    $ip = $null
    if ($text -notmatch '^\d{1,3}(\.\d{1,3}){3}$' -or ![Net.IPAddress]::TryParse($text, [ref]$ip) -or
        $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or $ip.ToString() -cne $text -or
        $ip.GetAddressBytes()[0] -in @(0,127) -or $ip.GetAddressBytes()[0] -ge 224 -or $text -eq '255.255.255.255') {
        throw "$Name must be one non-loopback IPv4 address."
    }
    return $ip.ToString()
}
function Assert-NoReparse([string]$Path) {
    for ($p = [IO.Path]::GetFullPath($Path); $p; $p = [IO.Path]::GetDirectoryName($p)) {
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Reparse point is not allowed: $p"
        }
    }
}
function Add-bearlpDesktopShortcut(
    [string]$InstallRoot,
    [string]$DesktopDirectory = [Environment]::GetFolderPath('CommonDesktopDirectory'),
    [string]$Role = 'receiver'
) {
    if (!$DesktopDirectory -or !(Test-Path -LiteralPath $DesktopDirectory -PathType Container)) {
        throw '找不到公共桌面目录。'
    }
    $runtime = Join-Path $InstallRoot 'Runtime'
    $target = Join-Path $runtime 'bearlp.exe'
    if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw "找不到已安装的 bearlp：$target" }

    $path = Join-Path $DesktopDirectory $(if($Role -eq 'sender'){'bearlp 远程打印.lnk'}else{'bearlp.lnk'})
    Assert-NoReparse $path
    $shell = New-Object -ComObject WScript.Shell
    # Compatibility: migrate only an old shortcut that targets this installation.
    $legacyTarget = Join-Path $runtime 'LabelPrint.exe'
    $legacyPath = Join-Path $DesktopDirectory 'LabelPrint.lnk'
    $migrateLegacy = {
        if($Role -eq 'sender'){return}
        if (!(Test-Path -LiteralPath $legacyPath -PathType Leaf)) { return }
        $legacyItem = Get-Item -LiteralPath $legacyPath -Force
        if ($legacyItem.Attributes -band [IO.FileAttributes]::ReparsePoint) { return }
        $legacyShortcut = $shell.CreateShortcut($legacyPath)
        if ($legacyShortcut.TargetPath -in @($target,$legacyTarget) -and !$legacyShortcut.Arguments) {
            Assert-NoReparse $legacyPath
            [IO.File]::Delete($legacyPath)
        }
    }
    if (Test-Path -LiteralPath $path) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $existing = $shell.CreateShortcut($path)
            if ($existing.TargetPath -ieq $target -and !$existing.Arguments) {
                & $migrateLegacy
                return $path
            }
            if ($existing.TargetPath -ieq $legacyTarget -and !$existing.Arguments) {
                $existing.TargetPath=$target
                $existing.WorkingDirectory=$runtime
                $existing.IconLocation="$target,0"
                $existing.Description='bearlp 标签设计与打印'
                $existing.Save()
                & $migrateLegacy
                return $path
            }
        }
        throw "桌面已有同名项目：$path"
    }

    $temporary = Join-Path $DesktopDirectory ('bearlp-' + [guid]::NewGuid().ToString('N') + '.lnk')
    try {
        $shortcut = $shell.CreateShortcut($temporary)
        $shortcut.TargetPath = $target
        $shortcut.WorkingDirectory = $runtime
        $shortcut.IconLocation = "$target,0"
        $shortcut.Description = $(if($Role -eq 'sender'){'bearlp 远程打印客户端'}else{'bearlp 标签设计与打印'})
        $shortcut.Save()
        [IO.File]::Move($temporary, $path)
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
    & $migrateLegacy
    return $path
}
function Get-InstallRole($Request) {
    if($Request -isnot [pscustomobject]){throw 'The setup request must be a JSON object.'}
    if(!$Request.PSObject.Properties['role']){return 'receiver'}
    if($Request.role -isnot [string] -or $Request.role -cnotin @('receiver','sender')){throw 'Choose receiver or sender as the installation role.'}
    return $Request.role
}
function Get-SenderIdentity([string]$Root) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash($script:Utf8.GetBytes([IO.Path]::GetFullPath($Root).TrimEnd('\').ToUpperInvariant()))).Replace('-','')}
    finally{$sha.Dispose()}
    return 'bearlp-Client-'+$hash.Substring(0,16)
}
function Read-SenderOwner([string]$Root) {
    $marker=Join-Path $Root '.setup-owner.json'
    Assert-NoReparse $marker
    $owner=Read-PrivateJson $marker 'Sender owner marker'
    if($owner.role -cne 'sender' -or $owner.root -ine $Root -or $owner.installId -cne (Get-SenderIdentity $Root)) {
        throw 'The sender owner marker does not match this installation folder.'
    }
    if((Test-Path -LiteralPath (Join-Path $Root 'station-agent.json')) -or (Test-Path -LiteralPath (Join-Path $Root 'StationAgent.exe'))){throw 'This folder contains a receiver. Choose its original role or another folder.'}
    return $owner
}
function Get-SenderInstallPlan($Request,[string]$Package=$script:PackageRoot) {
    if((Get-InstallRole $Request) -cne 'sender'){throw 'The sender installer requires role sender.'}
    $root=Assert-UninstallPath $Request.installRoot
    $package=[IO.Path]::GetFullPath($Package).TrimEnd('\')
    if($root -ieq $package -or $root.StartsWith($package+'\',[StringComparison]::OrdinalIgnoreCase) -or $package.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {
        throw 'The installation folder must be outside the extracted setup package.'
    }
    if($env:WINDIR -and $root.StartsWith($env:WINDIR.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Do not install inside Windows.'}
    if($Request.update -isnot [bool]){throw 'update must be a JSON boolean.'}
    Assert-NoReparse $root
    if((Test-Path -LiteralPath (Join-Path $root 'station-agent.json')) -or (Test-Path -LiteralPath (Join-Path $root 'StationAgent.exe'))){throw '该目录已安装打印接收端，请选择原角色或其他安装目录。'}
    $marker=Join-Path $root '.setup-owner.json'
    $existing=Test-Path -LiteralPath $marker -PathType Leaf
    if($existing){
        $null=Read-SenderOwner $root
        if(!$Request.update){throw 'Existing sender installation found. Enable update before proceeding.'}
    } elseif((Test-Path -LiteralPath $root) -and @(Get-ChildItem -LiteralPath $root -Force).Count){
        throw 'The selected non-empty folder is not a bearlp sender installation.'
    }
    return [pscustomobject]@{role='sender';root=$root;installId=(Get-SenderIdentity $root);update=$Request.update;existing=$existing;templateDirectory=(Join-Path $root 'Runtime\template')}
}
function Get-InstallPlan($Request, [string]$Package = $script:PackageRoot) {
    if ($Request -isnot [pscustomobject]) { throw 'The setup request must be a JSON object.' }
    if((Get-InstallRole $Request) -eq 'sender'){return Get-SenderInstallPlan $Request $Package}
    $ip = Get-IPv4 $Request.localIP 'localIP'
    $station = Require-Text $Request.station 'station'
    $backend = Get-IPv4 $Request.cetaHost 'cetaHost'
    $root = Require-Text $Request.installRoot 'installRoot' 240
    if ($root -notmatch '^[A-Za-z]:\\' -or $root.StartsWith('\\') -or $root.Contains('..')) { throw 'Choose an absolute local installation folder.' }
    $root = [IO.Path]::GetFullPath($root).TrimEnd('\')
    $roleMarker=Join-Path $root '.setup-owner.json'
    if(Test-Path -LiteralPath $roleMarker -PathType Leaf){
        Assert-NoReparse $roleMarker
        if((Read-PrivateJson $roleMarker 'Setup owner marker').role -eq 'sender'){throw '该目录已安装远程发送端，请选择原角色或其他安装目录。'}
    }
    $package = [IO.Path]::GetFullPath($Package).TrimEnd('\')
    $denied = @([IO.Path]::GetPathRoot($root).TrimEnd('\'), $env:WINDIR, $env:USERPROFILE,
        [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonApplicationData'),
        [Environment]::GetFolderPath('ProgramFiles'), [Environment]::GetFolderPath('ProgramFilesX86'),
        (Join-Path ([IO.Path]::GetPathRoot($root)) 'Users'))
    if ($denied | Where-Object { $_ -and $root -ieq $_.TrimEnd('\') }) { throw 'Choose a dedicated application subfolder, not a system or personal root folder.' }
    if ($root -ieq $package -or $package.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $root.StartsWith($package + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'The installation folder must be outside the extracted setup package.' }
    if ($env:WINDIR -and $root.StartsWith($env:WINDIR.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Do not install inside Windows.' }
    $user = Require-Text $Request.stationUser 'stationUser' 256
    if ($Request.update -isnot [bool]) { throw 'update must be a JSON boolean.' }
    $maintenance = $false
    if ($Request.PSObject.Properties['maintenanceConfirmed']) {
        if ($Request.maintenanceConfirmed -isnot [bool]) { throw 'maintenanceConfirmed must be a JSON boolean.' }
        $maintenance = $Request.maintenanceConfirmed
    }
    $printers = @($Request.printers)
    if ($printers.Count -lt 1 -or $printers.Count -gt 100) { throw 'Choose at least one printer, up to 100 mappings.' }
    $keys = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $pairs = @()
    foreach ($entry in $printers) {
        $key = Require-Text $entry.key 'printer key'
        $queue = Require-Text $entry.queue 'Windows queue' 256
        if (!$keys.Add($key)) { throw 'Printer keys must be unique, including case variants.' }
        $pairs += [pscustomobject]@{key=$key;queue=$queue}
    }
    $source = $Request.templateSource
    if ($source) {
        $source = Require-Text $source 'templateSource' 240
        if ($source -notmatch '^[A-Za-z]:\\') { throw 'Choose a local template source folder.' }
        $source = [IO.Path]::GetFullPath($source)
    }
    $port=18190
    $existingConfig=Join-Path $root 'station-agent.json'
    if($Request.update -and (Test-Path -LiteralPath $existingConfig -PathType Leaf)) {
        Assert-NoReparse $existingConfig
        $previous=Read-PrivateJson $existingConfig 'Existing receiver configuration'
        $port=(Get-StationEndpoint $previous.listenUrl).port
    }
    if($Request.PSObject.Properties['listenPort']) {
        $requestedPort=0
        if(![int]::TryParse([string]$Request.listenPort,[ref]$requestedPort) -or $requestedPort -lt 1 -or $requestedPort -gt 65535){throw 'The listen port must be between 1 and 65535.'}
        $port=$requestedPort
    }
    $identity=Get-InstallationIdentity $root $ip
    return [pscustomobject]@{localIP=$ip;station=$station;cetaHost=$backend;root=$root;stationUser=$user;
        printers=$pairs;templateSource=$source;update=$Request.update;maintenanceConfirmed=$maintenance;port=$port;endpoint="http://${ip}:$port/";
        taskName=$identity.taskName;ruleName=$identity.ruleName;group=$identity.group;
        exe=(Join-Path $root 'StationAgent.exe');configPath=(Join-Path $root 'station-agent.json');
        routesPath=(Join-Path $root 'routes.json');templateDirectory=(Join-Path $root 'Runtime\template')}
}
function Get-InstallationIdentity([string]$Root, [string]$FallbackIP) {
    $suffix=$FallbackIP.Split('.')[-1]
    $identity=[ordered]@{taskName="CETA-bearlp-$suffix";ruleName="CETA-bearlp-$suffix-18190";group="CETA bearlp $suffix"}
    $marker=Join-Path $Root '.setup-owner.json'
    if(Test-Path -LiteralPath $marker -PathType Leaf) {
        Assert-NoReparse $marker
        $owner=Read-PrivateJson $marker 'Setup owner marker'
        if($owner.root -ine [IO.Path]::GetFullPath($Root).TrimEnd('\')){throw 'The setup owner marker belongs to another installation.'}
        # Compatibility: early owner markers predate explicit resource identity fields.
        if(!$owner.PSObject.Properties['taskName'] -and (Test-Path -LiteralPath (Join-Path $Root 'Runtime\LabelPrint.exe') -PathType Leaf)){
            $oldIP=Get-IPv4 $owner.localIP 'existing installation localIP'
            $oldSuffix=$oldIP.Split('.')[-1]
            $identity=[ordered]@{taskName="CETA-LabelPrint-$oldSuffix";ruleName="CETA-LabelPrint-$oldSuffix-18190";group="CETA LabelPrint $oldSuffix"}
        }
        foreach($name in @('taskName','ruleName','group')) {
            if($owner.PSObject.Properties[$name]) {
                $value=Require-Text $owner.$name "installation $name" 200
                # Compatibility: existing owner resources keep their exact OS identity.
                if($value -notmatch '^CETA[- ](bearlp|LabelPrint)[- ][A-Za-z0-9._-]+$'){throw 'The installation resource identity is invalid.'}
                $identity[$name]=$value
            }
        }
    }
    return [pscustomobject]$identity
}
function Get-SetupMutexName([string]$TaskName) {
    # Compatibility: serialize with older maintenance tools for the same owner.
    $prefix=if($TaskName -like 'CETA-LabelPrint-*'){'Global\CETA-LabelPrint-Setup-'}else{'Global\CETA-bearlp-Setup-'}
    return $prefix+$TaskName
}

function Assert-MaintenanceGate($Plan, $Task) {
    if ($Task -and $Task.State -eq 'Running' -and (!$Plan.update -or !$Plan.maintenanceConfirmed)) {
        throw 'Pause upstream submissions, wait for queued jobs to finish, then confirm maintenance in the wizard.'
    }
}
function Read-PrivateJson([string]$Path, [string]$Description) {
    try { return [IO.File]::ReadAllText($Path, $script:Utf8) | ConvertFrom-Json }
    catch { throw "$Description is not valid JSON. Its contents have not been logged." }
}
function Resolve-UserSid([string]$Account) {
    if ($Account -like 'S-1-*') { return [Security.Principal.SecurityIdentifier]::new($Account).Value }
    return [Security.Principal.NTAccount]::new($Account).Translate([Security.Principal.SecurityIdentifier]).Value
}
function Merge-PrinterRoutes($Routes, $Pairs) {
    if (!$Routes) { $Routes = [pscustomobject]@{printers=[pscustomobject]@{}} }
    if ($Routes.printers -isnot [pscustomobject]) { throw 'Existing routes.json has no valid printers object.' }
    foreach ($pair in $Pairs) {
        $found = @($Routes.printers.PSObject.Properties | Where-Object { $_.Name -ieq $pair.key })
        if ($found.Count -gt 1 -or ($found.Count -eq 1 -and $found[0].Name -cne $pair.key)) {
            throw 'An existing printer key differs only by case. Use its exact spelling.'
        }
        if ($found.Count) { $found[0].Value = $pair.queue }
        else { $Routes.printers | Add-Member -MemberType NoteProperty -Name $pair.key -Value $pair.queue }
    }
    return $Routes
}
function Invoke-Netsh([string[]]$Arguments) {
    $netsh = Join-Path ([Environment]::SystemDirectory) 'netsh.exe'
    $output = & $netsh @Arguments
    if ($LASTEXITCODE -ne 0) { throw "netsh failed with exit code $LASTEXITCODE." }
    return $output
}
function Test-UrlReservation([string]$Url, [string]$Sddl) {
    $all = @(Invoke-Netsh @('http','show','urlacl'))
    if (!($all | Where-Object { $_.Trim().EndsWith($Url,[StringComparison]::OrdinalIgnoreCase) })) { return $false }
    $entry = (Invoke-Netsh @('http','show','urlacl',"url=$Url")) -join "`n"
    $match = [regex]::Match($entry,'(?im)^[ \t]*SDDL[ \t]*[:\uFF1A][ \t]*(?<acl>[^\r\n]+)$')
    if (!$match.Success -or
        [Security.AccessControl.RawSecurityDescriptor]::new($match.Groups['acl'].Value.Trim()).GetSddlForm('All') -cne
        [Security.AccessControl.RawSecurityDescriptor]::new($Sddl).GetSddlForm('All')) { throw "Another HTTP reservation owns $Url. No reservation has been changed." }
    return $true
}
function Protect-Directory([string]$Path, [string]$Sid, [string]$Rights) {
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    $entries = @(@('S-1-5-18','FullControl'),@('S-1-5-32-544','FullControl'))
    if ($Sid -and $Rights) { $entries += ,@($Sid,$Rights) }
    foreach ($e in $entries) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($e[0]),$e[1],'ContainerInherit,ObjectInherit','None','Allow'))
    }
    $info = [IO.DirectoryInfo]::new($Path)
    if ($info.Exists) { $info.SetAccessControl($acl) } else { $info.Create($acl) }
}
function Protect-File([string]$Path, [string]$Sid, [string]$Rights='Read') {
    $acl = [Security.AccessControl.FileSecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    foreach ($e in @(@('S-1-5-18','FullControl'),@('S-1-5-32-544','FullControl'),@($Sid,$Rights))) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($e[0]),$e[1],'Allow'))
    }
    [IO.File]::SetAccessControl($Path,$acl)
}
function Save-Atomic([string]$Source,[string]$Destination) {
    $tmp = Join-Path ([IO.Path]::GetDirectoryName($Destination)) ([guid]::NewGuid().ToString('N')+'.tmp')
    try {
        [IO.File]::Copy($Source,$tmp,$false)
        if ([IO.File]::Exists($Destination)) { [IO.File]::Replace($tmp,$Destination,[System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($tmp,$Destination) }
    } finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
}
function Invoke-AgentRead([string]$Url,[string]$Key,[string]$Action,[int]$Timeout=18000) {
    $request = [Net.HttpWebRequest]::Create($Url+$Action)
    $request.Proxy=$null; $request.Timeout=$Timeout; $request.Method='GET'
    $request.Headers.Add('X-bearlp-Key',$Key)
    $response=$null; $reader=$null
    try {
        $response=$request.GetResponse()
        $reader=[IO.StreamReader]::new($response.GetResponseStream(),$script:Utf8)
        return $reader.ReadToEnd() | ConvertFrom-Json
    } catch { throw 'The local receiver did not return a valid authenticated response.' }
    finally { if($reader){$reader.Dispose()};if($response){$response.Dispose()} }
}
function Invoke-PreviousAgentRead([string]$Url,[string]$Key,[string]$Action,[int]$Timeout=18000) {
    # Compatibility: read-only preflight against an installed receiver predating bearlp.
    try { return Invoke-AgentRead $Url $Key $Action $Timeout }
    catch {
        if(!$Action.StartsWith('bearlp/v2/',[StringComparison]::Ordinal)){throw}
        $legacyAction='labelprint/v2/'+$Action.Substring('bearlp/v2/'.Length)
        $request=[Net.HttpWebRequest]::Create($Url+$legacyAction)
        $request.Proxy=$null;$request.Timeout=$Timeout;$request.Method='GET'
        $request.Headers.Add('X-LabelPrint-Key',$Key)
        $response=$null;$reader=$null
        try {
            $response=$request.GetResponse()
            $reader=[IO.StreamReader]::new($response.GetResponseStream(),$script:Utf8)
            return $reader.ReadToEnd()|ConvertFrom-Json
        } catch { throw 'The installed receiver did not return a valid authenticated response.' }
        finally {if($reader){$reader.Dispose()};if($response){$response.Dispose()}}
    }
}
function Get-EngineCatalog([string]$Engine) {
    $start=[Diagnostics.ProcessStartInfo]::new($Engine,'--list-templates')
    $start.WorkingDirectory=[IO.Path]::GetDirectoryName($Engine)
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $start.StandardOutputEncoding=$script:Utf8
    $process=[Diagnostics.Process]::Start($start)
    try {
        $output=$process.StandardOutput.ReadToEndAsync(); $errorText=$process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(20000)) { $process.Kill(); throw 'Template validation timed out.' }
        if ($process.ExitCode -ne 0) { throw 'bearlp rejected the template directory. No printing was attempted.' }
        try {
            $parsed=$output.Result | ConvertFrom-Json
            foreach($item in $parsed) {
                if($item -isnot [string]){throw 'Invalid catalog item.'}
                Write-Output $item
            }
        } catch { throw 'The template list response is invalid.' }
    } finally { $process.Dispose() }
}
function Assert-FileOwner([string]$Path) {
    if (!(Test-Path -LiteralPath $Path)) { return }
    $owner=(Get-Acl -LiteralPath $Path).GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin @('S-1-5-18','S-1-5-32-544',[Security.Principal.WindowsIdentity]::GetCurrent().User.Value)) {
        throw "Unexpected owner of $Path. Inspect this folder before installing."
    }
}
function Add-UninstallShortcut([string]$Root,[string]$ProgramsDirectory=[Environment]::GetFolderPath('CommonPrograms'),[string]$Role='receiver') {
    $programs=$ProgramsDirectory
    if(!$programs -or !(Test-Path -LiteralPath $programs -PathType Container)){return $null}
    $path=Join-Path $programs $(if($Role -eq 'sender'){'卸载 bearlp 远程端.lnk'}else{'卸载 bearlp.lnk'})
    $shell=New-Object -ComObject WScript.Shell
    $uninstaller=Join-Path $Root 'Uninstall-Station.ps1'
    $wizard=Join-Path $Root 'bearlp-Uninstall.exe'
    # Compatibility: both historical shortcut spellings may refer to the old wizard.
    $legacyWizard=Join-Path $Root 'LabelPrint-Uninstall.exe'
    $legacyPath=Join-Path $programs '卸载 LabelPrint.lnk'
    $scriptArguments=@("-NoProfile -ExecutionPolicy Bypass -File `"$uninstaller`" -InstallRoot `"$Root`"", "-NoProfile -File `"$uninstaller`" -InstallRoot `"$Root`"")
    $migrateLegacy={
        if($Role -eq 'sender'){return}
        if(!(Test-Path -LiteralPath $legacyPath -PathType Leaf)){return}
        Assert-NoReparse $legacyPath
        $old=$shell.CreateShortcut($legacyPath)
        if(($old.TargetPath -in @($wizard,$legacyWizard) -and !$old.Arguments) -or
           ($old.TargetPath -ieq (Join-Path $PSHOME 'powershell.exe') -and $old.Arguments -cin $scriptArguments)){
            [IO.File]::Delete($legacyPath)
        }
    }
    Assert-NoReparse $path
    if(Test-Path -LiteralPath $path){
        $existing=$shell.CreateShortcut($path)
        if($existing.TargetPath -ieq $wizard -and !$existing.Arguments){& $migrateLegacy;return $path}
        $ownLegacy=$existing.TargetPath -ieq $legacyWizard -and !$existing.Arguments
        $ownScript=$existing.TargetPath -ieq (Join-Path $PSHOME 'powershell.exe') -and $existing.Arguments -cin $scriptArguments
        if($ownLegacy -or $ownScript){
            if(Test-Path -LiteralPath $wizard -PathType Leaf){$existing.TargetPath=$wizard;$existing.Arguments=''}
            $existing.IconLocation=(Join-Path $Root 'Runtime\bearlp.exe')+',0'
            $existing.Save();& $migrateLegacy;return $path
        }
        throw "开始菜单已有同名项目：$path"
    }
    $temporary=Join-Path $programs ('卸载 bearlp-'+[guid]::NewGuid().ToString('N')+'.lnk')
    try{
        $shortcut=$shell.CreateShortcut($temporary)
        if(Test-Path -LiteralPath $wizard -PathType Leaf){
            $shortcut.TargetPath=$wizard
            $shortcut.Arguments=''
        } else {
            $shortcut.TargetPath=(Join-Path $PSHOME 'powershell.exe')
            $shortcut.Arguments="-NoProfile -ExecutionPolicy Bypass -File `"$uninstaller`" -InstallRoot `"$Root`""
        }
        $shortcut.WorkingDirectory=$Root
        $shortcut.IconLocation=(Join-Path $Root 'Runtime\bearlp.exe')+',0'
        $shortcut.Description='卸载 bearlp 站端'
        $shortcut.Save()
        [IO.File]::Move($temporary,$path)
    } finally { if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary -Force} }
    & $migrateLegacy
    return $path
}function Get-StationEndpoint([string]$Url) {
    $text = Require-Text $Url 'listenUrl' 200
    $m = [regex]::Match($text,'^http://(?<ip>\d{1,3}(\.\d{1,3}){3}):(?<port>\d{1,5})/$')
    if(!$m.Success){throw 'The installation listenUrl is not a fixed http://IPv4:port/ endpoint.'}
    $ip=$m.Groups['ip'].Value; $port=[int]$m.Groups['port'].Value
    if($port -lt 1 -or $port -gt 65535){throw 'The installation listen port is invalid.'}
    return [pscustomobject]@{ip=$ip;port=$port;suffix=$ip.Split('.')[-1];url="http://$ip`:$port/"}
}
function Assert-UninstallPath([string]$Root) {
    $text = Require-Text $Root 'installRoot' 240
    if($text -notmatch '^[A-Za-z]:\\' -or $text.StartsWith('\\') -or $text.Contains('..')){throw 'Choose an absolute local installation folder.'}
    $full=[IO.Path]::GetFullPath($text).TrimEnd('\')
    $denied=@([IO.Path]::GetPathRoot($full).TrimEnd('\'),$env:WINDIR,$env:USERPROFILE,
        [Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('CommonApplicationData'),
        [Environment]::GetFolderPath('ProgramFiles'),[Environment]::GetFolderPath('ProgramFilesX86'),
        (Join-Path ([IO.Path]::GetPathRoot($full)) 'Users'))
    if($denied | Where-Object { $_ -and $full -ieq $_.TrimEnd('\') }) { throw 'Refuse to uninstall from a system or personal root folder.' }
    return $full
}
function Add-UninstallRegistration([string]$Root,[string]$Station,[string]$Version,[string]$Role='receiver') {
    if($Role -eq 'sender'){$owner=Read-SenderOwner $Root;$identity=[pscustomobject]@{taskName=$owner.installId}}
    else{
        $endpoint=Get-StationEndpoint (Read-PrivateJson (Join-Path $Root 'station-agent.json') 'Station configuration').listenUrl
        $identity=Get-InstallationIdentity $Root $endpoint.ip
    }
    $key="HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$($identity.taskName)"
    $uninstaller=Join-Path $Root 'Uninstall-Station.ps1'
    $wizard=Join-Path $Root 'bearlp-Uninstall.exe'
    $command=$(if(Test-Path -LiteralPath $wizard -PathType Leaf){"`"$wizard`""}else{"powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$uninstaller`" -InstallRoot `"$Root`""})
    $quiet="powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$uninstaller`" -InstallRoot `"$Root`" -Quiet -RemoveFiles -KeepJobs"
    if(!(Test-Path -LiteralPath $key)){New-Item -Path $key -Force|Out-Null}
    $values=[ordered]@{
        DisplayName=$(if($Role -eq 'sender'){'bearlp 远程打印客户端'}else{"bearlp 站端（$Station）"});
        DisplayVersion=$(if($Version){$Version}else{'1.0'});
        Publisher='bearlp';
        InstallLocation=$Root;
        DisplayIcon=(Join-Path $Root 'Runtime\bearlp.exe');
        UninstallString=$command;
        QuietUninstallString=$quiet;
        NoModify=1;NoRepair=1;
        EstimatedSize=[int]((Get-ChildItem -LiteralPath $Root -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum/1KB)
    }
    foreach($name in $values.Keys){
        $type=if($name -in @('NoModify','NoRepair','EstimatedSize')){'DWord'}else{'String'}
        New-ItemProperty -Path $key -Name $name -Value $values[$name] -PropertyType $type -Force|Out-Null
    }
    return $key
}
function Uninstall-Station($Request) {
    $root=Assert-UninstallPath $Request.installRoot
    Assert-NoReparse $root
    $configPath=Join-Path $root 'station-agent.json'
    Assert-NoReparse $configPath
    $marker=Join-Path $root '.setup-owner.json'
    $owner=$null
    if(Test-Path -LiteralPath $marker -PathType Leaf){Assert-NoReparse $marker;$owner=Read-PrivateJson $marker 'Setup owner marker'}
    if($owner -and $owner.role -ceq 'sender'){$owner=Read-SenderOwner $root;$identity=[pscustomobject]@{taskName=$owner.installId}}
    else{
        $endpoint=Get-StationEndpoint (Read-PrivateJson $configPath 'Station configuration').listenUrl
        $identity=Get-InstallationIdentity $root $endpoint.ip
    }
    $mutex=[Threading.Mutex]::new($false,(Get-SetupMutexName $identity.taskName))
    $owned=$false
    try {
        try{$owned=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$owned=$true}
        if(!$owned){throw 'Another setup or settings operation is in progress. Finish it before uninstalling.'}
        return Uninstall-StationCore $Request
    } finally {if($owned){$mutex.ReleaseMutex()};$mutex.Dispose()}
}
function Uninstall-StationCore($Request) {
    $root=Assert-UninstallPath $Request.installRoot
    $configPath=Join-Path $root 'station-agent.json'
    Assert-NoReparse $root
    Assert-NoReparse $configPath
    $marker=Join-Path $root '.setup-owner.json'
    $sender=$false
    if(Test-Path -LiteralPath $marker -PathType Leaf){
        Assert-NoReparse $marker
        $owner=Read-PrivateJson $marker 'Setup owner marker'
        if($owner.root -ine $root){throw 'The setup owner marker belongs to a different folder.'}
        if($owner.role -ceq 'sender'){$owner=Read-SenderOwner $root;$sender=$true}
    } elseif(!$Request.force){throw 'This folder has no setup-owner marker. Use Force only after verifying it is a bearlp installation.'}
    if($sender){
        $config=[pscustomobject]@{station=''};$endpoint=[pscustomobject]@{url=''}
        $identity=[pscustomobject]@{taskName=$owner.installId;ruleName='';group=''}
    }else{
        if(!(Test-Path -LiteralPath $configPath -PathType Leaf)){throw 'Not a bearlp installation: station-agent.json is missing.'}
        $config=Read-PrivateJson $configPath 'Station configuration'
        if($Request.station -and $Request.station -cne $config.station){throw 'The station name does not match this installation.'}
        $endpoint=Get-StationEndpoint $config.listenUrl
        $identity=Get-InstallationIdentity $root $endpoint.ip
    }
    $taskName=$identity.taskName
    $ruleName=$identity.ruleName
    $group=$identity.group
    $dry=[bool]$Request.dryRun
    if(!$dry){Assert-Administrator}
    $removed=[Collections.Generic.List[string]]::new()
    $warnings=[Collections.Generic.List[string]]::new()
    $kept=[Collections.Generic.List[string]]::new()

    if(!$sender){
    $task=Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
    if($task){
        $expected=Join-Path $root 'StationAgent.exe'
        if($task.Actions.Count -ne 1 -or $task.Actions[0].Execute -ine $expected){
            throw "Scheduled task $taskName belongs to another installation. Nothing has been removed."
        }
        if(!$dry){
            if($task.State -eq 'Running'){Stop-ScheduledTask -TaskName $taskName -TaskPath '\'}
            Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false
        }
        $removed.Add("计划任务：$taskName")
    } else {
        $warnings.Add("没有找到该地址对应的计划任务：$taskName")
    }

    foreach($proc in @(Get-Process -Name StationAgent -ErrorAction SilentlyContinue)){
        $path=$null
        try{$path=$proc.Path}catch{}
        if($path -and $path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){
            if(!$dry){Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue}
            $removed.Add("接收端进程：$($proc.Id)")
        }
    }
    if(!$dry){
        for($i=0;$i -lt 20;$i++){
            if(-not (@(Get-LocalTcpListeners)|Where-Object{$_.Port -eq $endpoint.port})){break}
            Start-Sleep -Milliseconds 250
        }
    }

    $firewall=Get-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if($firewall){
        if($firewall.Group -cne $group){throw "Firewall rule $ruleName belongs to another installation. Nothing has been removed."}
        if(!$dry){Remove-NetFirewallRule -Name $ruleName}
        $removed.Add("防火墙规则：$ruleName")
    }

    $hasAcl=$false
    try{
        $all=@(Invoke-Netsh @('http','show','urlacl'))
        $hasAcl=[bool](@($all|Where-Object{$_.Trim().EndsWith($endpoint.url,[StringComparison]::OrdinalIgnoreCase)}).Count)
    }catch{}
    if($hasAcl){
        if(!$dry){Invoke-Netsh @('http','delete','urlacl',"url=$($endpoint.url)")|Out-Null}
        $removed.Add("HTTP 保留：$($endpoint.url)")
    }
    }

    $shell=$null
    try{$shell=New-Object -ComObject WScript.Shell}catch{}
    if($shell){
        foreach($dir in @([Environment]::GetFolderPath('CommonDesktopDirectory'),[Environment]::GetFolderPath('CommonPrograms'))){
            if(!$dir -or !(Test-Path -LiteralPath $dir -PathType Container)){continue}
            # Compatibility: remove old shortcuts only when their targets belong here.
            foreach($name in @('LabelPrint.lnk','卸载 LabelPrint.lnk','bearlp.lnk','卸载 bearlp.lnk','bearlp 远程打印.lnk','卸载 bearlp 远程端.lnk')){
                $shortcut=Join-Path $dir $name
                if(!(Test-Path -LiteralPath $shortcut -PathType Leaf)){continue}
                try{
                    $item=$shell.CreateShortcut($shortcut)
                    $target=$item.TargetPath; $arguments=$item.Arguments
                    if(($target -and $target.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) -or
                       ($arguments -and $arguments -like "*$root*")){
                        if(!$dry){[IO.File]::Delete($shortcut)}
                        $removed.Add("快捷方式：$shortcut")
                    }
                }catch{$warnings.Add("无法检查快捷方式：$shortcut")}
            }
        }
    }

    $uninstallKey="HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$taskName"
    if(Test-Path -LiteralPath $uninstallKey){
        if($sender -and (Get-ItemProperty -LiteralPath $uninstallKey).InstallLocation -ine $root){throw 'The uninstall registration belongs to another folder.'}
        if(!$dry){Remove-Item -LiteralPath $uninstallKey -Recurse -Force}
        $removed.Add("卸载登记：$uninstallKey")
    }

    if([bool]$Request.removeFiles){
        $stamp=[DateTime]::Now.ToString('yyyyMMdd-HHmmss')
        $parent=[IO.Path]::GetDirectoryName($root)
        $leaf=Split-Path $root -Leaf
        $jobs=Join-Path $root 'jobs'
        if([bool]$Request.keepJobs -and (Test-Path -LiteralPath $jobs -PathType Container)){
            $destination=Join-Path $parent ($leaf+'-jobs-'+$stamp)
            if(!$dry){Copy-Item -LiteralPath $jobs -Destination $destination -Recurse -Force}
            $kept.Add("打印记录：$destination")
        }
        $templates=Join-Path $root 'Runtime\template'
        if([bool]$Request.keepTemplates -and (Test-Path -LiteralPath $templates -PathType Container)){
            $templateDestination=Join-Path $parent ($leaf+'-template-'+$stamp)
            if(!$dry){Copy-Item -LiteralPath $templates -Destination $templateDestination -Recurse -Force}
            $kept.Add("模板目录：$templateDestination")
        }
        if(!$dry){
            for($i=0;$i -lt 12;$i++){
                try{Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction Stop;break}catch{Start-Sleep -Milliseconds 400}
            }
            if(Test-Path -LiteralPath $root){throw 'Some installed files are still in use. Close the receiver and retry.'}
        }
        $removed.Add("安装目录：$root")
    } else {
        $kept.Add("程序文件：$root")
    }

    $message=$(if($dry){'演练完成：以下项目本应被移除，实际未做任何改动。'}else{'卸载完成。'})
    return [pscustomobject]@{ok=$true;message=$message;role=$(if($sender){'sender'}else{'receiver'});installRoot=$root;endpoint=$endpoint.url;station=$config.station;
        dryRun=$dry;removed=@($removed);warnings=@($warnings);kept=@($kept)}
}
function Assert-Administrator {
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
    if (![Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run the setup wizard as administrator.'
    }
}
function Get-LocalTcpListeners {
    return [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
}
function Assert-LegacyCompatibility($Config,$Plan) {
    if($Config.legacyEnabled -eq $false){return}
    $engine=$Config.enginePath
    if(!$engine -or ![IO.Path]::IsPathRooted($engine) -or !(Test-Path -LiteralPath $engine -PathType Leaf)) {
        throw '旧接口使用的 bearlp.exe 不存在，请先恢复原兼容程序后再升级。'
    }
    Assert-NoReparse $engine
    $known=@('7EC40EDA6038BB8D5A8B451FEC987FC7D5BFBB906FB6C4C5C0E02339E9134B1A','B5854F00A8B44FA831B15FF430A87EBE4DE8ABFF5EDD8FFF4418697FD35CA111')
    if((Get-FileHash -LiteralPath $engine).Hash -notin $known){throw '旧接口兼容程序的版本不匹配，未替换任何程序。'}
    $xmlPath=Join-Path $Plan.templateDirectory '标准厂内码.xml'
    if(!(Test-Path -LiteralPath $xmlPath -PathType Leaf)){throw '旧接口所需的标准厂内码.xml 不存在，请先恢复原模板。'}
    Assert-NoReparse $xmlPath
    $settings=[Xml.XmlReaderSettings]::new();$settings.DtdProcessing='Prohibit';$settings.XmlResolver=$null
    $reader=$null
    try {
        $reader=[Xml.XmlReader]::Create($xmlPath,$settings)
        $xml=[xml]::new();$xml.XmlResolver=$null;$xml.Load($reader)
        $layout=$xml.DocumentElement
        $generic=$layout.SelectSingleNode('GenericLayout')
        $migratedFactory=$generic -and $generic.HasAttribute('LegacyFactoryCompatibility') -and [Xml.XmlConvert]::ToBoolean($generic.GetAttribute('LegacyFactoryCompatibility'))
        if($layout.Name -cne 'LabelSpec' -or $layout.NamespaceURI -or $layout.SelectSingleNode('AfterSalesQr') -or ($generic -and !$migratedFactory)) {
            throw '旧接口模板须为原厂内码布局或明确标记的厂内码迁移模板。'
        }
    } catch {throw '旧接口厂内码 XML 无效或缺少厂内码兼容标记。请先核对模板，再升级。'}
    finally{if($reader){$reader.Dispose()}}
}
function Stage-PreviousProductEngine($Config,$Plan,[string]$Stage) {
    # Compatibility: retain a pinned v1-only engine using canonical product filenames.
    $names=@()
    $oldEngine=Join-Path $Plan.root 'Runtime\LabelPrint.exe'
    if($Config.legacyEnabled -ne $false -and $Config.enginePath -ieq $oldEngine){
        Assert-NoReparse $oldEngine
        $legacyName='Runtime\bearlp-legacy-engine.exe'
        [IO.File]::Copy($oldEngine,(Join-Path $Stage $legacyName),$false)
        $names+=@($legacyName)
        if(Test-Path -LiteralPath ($oldEngine+'.config') -PathType Leaf){
            Assert-NoReparse ($oldEngine+'.config')
            [IO.File]::Copy(($oldEngine+'.config'),(Join-Path $Stage ($legacyName+'.config')),$false)
            $names+=@($legacyName+'.config')
        }
        $Config.enginePath=Join-Path $Plan.root $legacyName
    }
    return $names
}
function Install-SenderCore($Request) {
    Assert-Administrator
    $p=Get-SenderInstallPlan $Request
    Assert-FileOwner $p.root
    $manifest=Read-PrivateJson (Join-Path $script:PackageRoot 'package-manifest.json') 'Package manifest'
    # The sender has no station executable/configuration, listener or printer mapping.
    $names=@('Runtime\bearlp.exe','Runtime\bearlp.exe.config','Runtime\THIRD-PARTY-NOTICES.txt','Install-Station.ps1','Uninstall-Station.ps1','bearlp-Uninstall.exe')
    foreach($name in $names){
        $entry=@($manifest.files.PSObject.Properties|Where-Object{$_.Name.Replace('/','\') -ceq $name})
        if($entry.Count -ne 1 -or $entry[0].Value -cnotmatch '^[A-Fa-f0-9]{64}$'){throw "Missing package hash: $name"}
        $file=Join-Path $script:PackageRoot $name;Assert-NoReparse $file
        if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ine $entry[0].Value){throw "Package file mismatch: $name"}
    }
    $marker=Join-Path $p.root '.setup-owner.json'
    $changed=$names+@('.setup-owner.json')
    foreach($name in $changed){Assert-NoReparse (Join-Path $p.root $name)}
    Assert-NoReparse $p.templateDirectory
    $stage=Join-Path ([IO.Path]::GetTempPath()) ('bearlp-Sender-Setup-'+[guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory((Join-Path $stage 'Runtime'))
    $backup=Join-Path $p.root ('setup-backup-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,8))
    $oldFiles=@{};$mutating=$false
    $createdDirectories=[Collections.Generic.List[string]]::new()
    try{
        foreach($name in $names){
            $target=Join-Path $stage $name
            [IO.File]::Copy((Join-Path $script:PackageRoot $name),$target,$false)
            $entry=@($manifest.files.PSObject.Properties|Where-Object{$_.Name.Replace('/','\') -ceq $name})
            if((Get-FileHash -LiteralPath $target).Hash -ine $entry[0].Value){throw 'Package changed during sender validation.'}
        }
        [IO.File]::WriteAllText((Join-Path $stage '.setup-owner.json'),([ordered]@{role='sender';root=$p.root;installId=$p.installId;packageVersion=$manifest.version}|ConvertTo-Json),$script:Utf8)
        # Recheck ownership after staging and before touching any installed byte.
        $null=Get-SenderInstallPlan $Request
        Write-Host 'Installing the remote printing client. No receiver or network configuration will be created.'
        foreach($dir in @($p.root,$backup)){
            if(![IO.Directory]::Exists($dir)){$createdDirectories.Add($dir);[void][IO.Directory]::CreateDirectory($dir)}
        }
        foreach($name in $changed){
            $dest=Join-Path $p.root $name
            if(Test-Path -LiteralPath $dest -PathType Leaf){
                $saved=Join-Path $backup $name
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved))
                [IO.File]::Copy($dest,$saved,$false);$oldFiles[$name]=$saved
            }else{$oldFiles[$name]=$null}
        }
        $mutating=$true
        foreach($dir in @((Join-Path $p.root 'Runtime'),$p.templateDirectory)){
            if(![IO.Directory]::Exists($dir)){$createdDirectories.Add($dir);[void][IO.Directory]::CreateDirectory($dir)}
        }
        foreach($name in $changed){Save-Atomic (Join-Path $stage $name) (Join-Path $p.root $name)}
        $warnings=[Collections.Generic.List[string]]::new()
        $desktopShortcut=$null;$uninstallShortcut=$null;$uninstallEntry=$null
        try{$desktopShortcut=Add-bearlpDesktopShortcut -InstallRoot $p.root -Role sender}catch{$warnings.Add('未能创建远程打印快捷方式：'+$_.Exception.Message)}
        try{$uninstallShortcut=Add-UninstallShortcut -Root $p.root -Role sender}catch{$warnings.Add('未能创建卸载快捷方式：'+$_.Exception.Message)}
        try{$uninstallEntry=Add-UninstallRegistration $p.root '' $manifest.version 'sender'}catch{$warnings.Add('卸载登记未完整写入：'+$_.Exception.Message)}
        return [pscustomobject]@{ok=$true;role='sender';message='远程打印客户端已安装。打开 bearlp 后选择“远程打印”，填写打印电脑地址和密钥。';
            installRoot=$p.root;templateDirectory=$p.templateDirectory;warnings=@($warnings);backupDirectory=$backup;
            desktopShortcut=$desktopShortcut;uninstallShortcut=$uninstallShortcut;uninstallEntry=$uninstallEntry;cetaSetupRequired=$false}
    }catch{
        $failure=$_.Exception.Message
        if($mutating){
            $restoreErrors=[Collections.Generic.List[string]]::new()
            foreach($name in $changed){
                try{
                    $dest=Join-Path $p.root $name
                    if($oldFiles[$name]){Save-Atomic $oldFiles[$name] $dest}
                    elseif([IO.File]::Exists($dest)){[IO.File]::Delete($dest)}
                }catch{$restoreErrors.Add("Could not restore $name.")}
            }
            # A completely rolled-back first install must remain retryable. Remove
            # only our explicitly created, empty directories; never recurse here.
            if(!$p.existing -and !$restoreErrors.Count){
                for($i=$createdDirectories.Count-1;$i -ge 0;$i--){
                    $dir=$createdDirectories[$i]
                    if([IO.Directory]::Exists($dir) -and [IO.Directory]::GetFileSystemEntries($dir).Length -eq 0){[IO.Directory]::Delete($dir,$false)}
                }
            }
            if($restoreErrors.Count){$failure+=' Recovery requires inspection: '+($restoreErrors -join ' ')}
        }
        $problem=[InvalidOperationException]::new($failure)
        if($mutating){$problem.Data['BackupDirectory']=$backup}
        throw $problem
    }finally{
        # Only delete the exact staging files created by this invocation.
        foreach($name in $changed){$file=Join-Path $stage $name;if([IO.File]::Exists($file)){[IO.File]::Delete($file)}}
        [IO.Directory]::Delete((Join-Path $stage 'Runtime'),$false)
        [IO.Directory]::Delete($stage,$false)
    }
}
function Install-Station($Request) {
    Assert-Administrator
    $plan=Get-InstallPlan $Request
    $mutexIdentity=$(if($plan.role -eq 'sender'){$plan.installId}else{$plan.taskName})
    $mutex=[Threading.Mutex]::new($false,(Get-SetupMutexName $mutexIdentity))
    $owned=$false
    try {
        try{$owned=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$owned=$true}
        if(!$owned){throw '另一个安装向导正在操作此工控机，请等待它完成后再试。'}
        return Install-StationCore $Request
    } finally {if($owned){$mutex.ReleaseMutex()};$mutex.Dispose()}
}
function Install-StationCore($Request) {
    if((Get-InstallRole $Request) -eq 'sender'){return Install-SenderCore $Request}
    Assert-Administrator
    $p=Get-InstallPlan $Request
    Write-Host 'Checking local address, account, package and existing installation...'
    Assert-NoReparse $p.root
    if (!(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $p.localIP -ErrorAction SilentlyContinue)) { throw 'The selected IPv4 address is not assigned to this computer.' }
    $sid=Resolve-UserSid $p.stationUser
    $interactive=(Get-CimInstance Win32_ComputerSystem).UserName
    if (!$interactive -or (Resolve-UserSid $interactive) -ne $sid) { throw 'Choose the currently logged-on interactive Windows account.' }
    $installed=@(Get-Printer | Select-Object -ExpandProperty Name)
    foreach($pair in $p.printers) { if(!($installed -icontains $pair.queue)){throw "Windows printer not found: $($pair.queue)"} }
    $task=Get-ScheduledTask -TaskName $p.taskName -TaskPath '\' -ErrorAction SilentlyContinue
    if($task -and ($task.Actions.Count -ne 1 -or $task.Actions[0].Execute -ine $p.exe -or $task.Actions[0].Arguments -or
        (Resolve-UserSid $task.Principal.UserId) -ne $sid -or $task.Principal.LogonType.ToString() -notin @('Interactive','InteractiveToken'))) {
        throw 'An unrelated scheduled task or a different account uses this installation identity.'
    }
    Assert-MaintenanceGate $p $task
    $config=$null;$routes=$null;$marker=Join-Path $p.root '.setup-owner.json'
    if(Test-Path -LiteralPath $p.configPath -PathType Leaf) {
        Assert-NoReparse $p.configPath
        $config=Read-PrivateJson $p.configPath 'Existing receiver configuration'
        if($config.listenUrl -cne $p.endpoint -or $config.station -cne $p.station -or $config.apiKey -cnotmatch '^[!-~]{32,}$') {
            throw 'Existing address, station or key is incompatible. Use the existing identity or choose a new dedicated folder.'
        }
        if(!$p.update) { throw 'Existing installation found. Confirm maintenance and enable update in the wizard.' }
        Assert-LegacyCompatibility $config $p
    } elseif(Test-Path -LiteralPath $p.root) {
        $contents=@(Get-ChildItem -LiteralPath $p.root -Force)
        if($contents.Count) {
            if(!(Test-Path -LiteralPath $marker -PathType Leaf)){throw 'The selected non-empty folder is not a bearlp installation.'}
            Assert-NoReparse $marker
            $owner=Read-PrivateJson $marker 'Setup owner marker'
            if($owner.root -ine $p.root -or $owner.station -cne $p.station -or $owner.localIP -cne $p.localIP) {throw 'The setup folder belongs to a different installation.'}
        }
    }
    if($task -and !$config){throw 'An existing task has no valid receiver configuration. Inspect it before proceeding.'}
    if(Test-Path -LiteralPath $p.routesPath -PathType Leaf){Assert-NoReparse $p.routesPath;$routes=Read-PrivateJson $p.routesPath 'Printer routes'}
    $routes=Merge-PrinterRoutes $routes $p.printers
    Assert-FileOwner $p.root
    $sddl="D:(A;;GX;;;$sid)"
    $reservation=Test-UrlReservation $p.endpoint $sddl
    if($reservation -and !$task){throw 'An HTTP reservation exists without this installation task. No reservation has been taken over.'}
    $firewall=Get-NetFirewallRule -Name $p.ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if($firewall -and ($firewall.Group -cne $p.group -or !$config)){throw 'An unrelated firewall rule uses the requested name.'}
    $portUsers=@(Get-LocalTcpListeners | Where-Object {
        $_.Port -eq $p.port -and $_.Address.ToString() -in @($p.localIP,'0.0.0.0','::',"::ffff:$($p.localIP)") })
    if($portUsers.Count) {
        if(!$task -or $task.State -ne 'Running'){throw 'Another listener uses the selected port. No process has been stopped.'}
        $oldReply=Invoke-PreviousAgentRead $p.endpoint $config.apiKey 'bearlp/v2/templates'
        if($oldReply.code -ne '0' -or $oldReply.station -cne $p.station){throw 'The active listener does not match this installation.'}
    }
    $runtime=Join-Path $p.root 'Runtime';$jobs=Join-Path $p.root 'jobs'
    $names=@('StationAgent.exe','Runtime\bearlp.exe','Runtime\bearlp.exe.config','Uninstall-Station.ps1','bearlp-Uninstall.exe','Configure-Station.ps1','Install-Station.ps1')
    foreach($path in @($runtime,$jobs,$p.templateDirectory,$p.routesPath,$marker)+@($names|ForEach-Object{Join-Path $p.root $_})) {Assert-NoReparse $path}
    $manifest=Read-PrivateJson (Join-Path $script:PackageRoot 'package-manifest.json') 'Package manifest'
    foreach($name in $names) {
        $entry=@($manifest.files.PSObject.Properties | Where-Object { $_.Name.Replace('/','\') -ceq $name })
        if($entry.Count -ne 1 -or $entry[0].Value -notmatch '^[A-Fa-f0-9]{64}$'){throw "Missing package hash: $name"}
        $source=Join-Path $script:PackageRoot $name;Assert-NoReparse $source
        if((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ine $entry[0].Value){throw "Package file mismatch: $name"}
    }
    if($p.templateSource) {
        if(!(Test-Path -LiteralPath $p.templateSource -PathType Container)){throw 'Template source folder does not exist.'}
        Assert-NoReparse $p.templateSource
    }
    $stage=Join-Path ([IO.Path]::GetTempPath()) ('CETA-Setup-'+[guid]::NewGuid().ToString('N'))
    $stageRuntime=Join-Path $stage 'Runtime';$stageTemplates=Join-Path $stageRuntime 'template'
    [IO.Directory]::CreateDirectory($stageTemplates)|Out-Null
    $warnings=[Collections.Generic.List[string]]::new()
    try {
        foreach($name in $names) {
            $target=Join-Path $stage $name
            [IO.File]::Copy((Join-Path $script:PackageRoot $name),$target,$false)
            $entry=@($manifest.files.PSObject.Properties|Where-Object{$_.Name.Replace('/','\') -ceq $name})
            if((Get-FileHash -LiteralPath $target).Hash -ine $entry[0].Value){throw 'Package changed during validation.'}
        }
        $sourceTemplates=@()
        if($p.templateSource){$sourceTemplates=@(Get-ChildItem -LiteralPath $p.templateSource -File -Filter '*.xml')}
        foreach($file in $sourceTemplates) {Assert-NoReparse $file.FullName;[IO.File]::Copy($file.FullName,(Join-Path $stageTemplates $file.Name),$false)}
        $valid=@(Get-EngineCatalog (Join-Path $stageRuntime 'bearlp.exe'))
        foreach($file in $sourceTemplates) {if(!($valid -ccontains $file.BaseName)){throw "Invalid or unsupported bearlp XML: $($file.Name)"}}
        if(!$config) {
            $bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
            try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
            $config=[pscustomobject]@{listenUrl=$p.endpoint;apiKey=[Convert]::ToBase64String($bytes);station=$p.station;
                legacyEnabled=$false;templateCode='';enginePath='';templatePath='';printerName=''}
        }
        # Compatibility: a v1 station can explicitly depend on a pinned historical
        # factory engine. Keep its bytes/config under the new private engine name.
        $migratedLegacyNames=@(Stage-PreviousProductEngine $config $p $stage)
        # The wizard reloads this value on the next upgrade; preserve non-default MES hosts.
        $config | Add-Member -MemberType NoteProperty -Name cetaHost -Value $p.cetaHost -Force
        $legacy=$config.legacyEnabled -ne $false
        [IO.File]::WriteAllText((Join-Path $stage 'station-agent.json'),($config|ConvertTo-Json -Depth 20),$script:Utf8)
        [IO.File]::WriteAllText((Join-Path $stage 'routes.json'),($routes|ConvertTo-Json -Depth 20),$script:Utf8)
        $changedNames=$names+@('station-agent.json','routes.json')+$migratedLegacyNames
        # Compatibility: back up obsolete product entries before retiring them.
        $retiredNames=@('Runtime\LabelPrint.exe','Runtime\LabelPrint.exe.config','LabelPrint-Uninstall.exe','LabelPrint-Setup.exe','卸载 LabelPrint.cmd')
        foreach($name in $retiredNames+$migratedLegacyNames){Assert-NoReparse (Join-Path $p.root $name)}
        $backup=Join-Path $p.root ('setup-backup-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,8))
        $wasRunning=$task -and $task.State -eq 'Running';$wasEnabled=$task -and $task.Settings.Enabled
        $newTask=$false;$newReservation=$false;$newFirewall=$false;$mutating=$false
        $oldFiles=@{};$aclBefore=@{};$firewallBefore=$null
        foreach($dir in @($p.root,$runtime,$jobs,$p.templateDirectory)) {
            if(Test-Path -LiteralPath $dir -PathType Container){Assert-FileOwner $dir;$aclBefore[$dir]=(Get-Acl -LiteralPath $dir).Sddl}
        }
        if($firewall){
            $addr=$firewall|Get-NetFirewallAddressFilter;$port=$firewall|Get-NetFirewallPortFilter
            $firewallBefore=@{Direction=$firewall.Direction;Action=$firewall.Action;Profile=$firewall.Profile;Enabled=$firewall.Enabled;
                LocalAddress=$addr.LocalAddress;RemoteAddress=$addr.RemoteAddress;Protocol=$port.Protocol;LocalPort=$port.LocalPort;RemotePort=$port.RemotePort}
        }
        try {
            # The UI confirmation and the first probe may be old by the time staging is complete.
            $freshTask=Get-ScheduledTask -TaskName $p.taskName -TaskPath '\' -ErrorAction SilentlyContinue
            if([bool]$freshTask -ne [bool]$task){throw 'The installation task changed during validation. Refresh the wizard and try again.'}
            if($freshTask -and ($freshTask.Actions.Count -ne 1 -or $freshTask.Actions[0].Execute -ine $p.exe -or $freshTask.Actions[0].Arguments -or
                (Resolve-UserSid $freshTask.Principal.UserId) -ne $sid)){throw 'The scheduled task changed during validation.'}
            Assert-MaintenanceGate $p $freshTask
            $task=$freshTask;$wasRunning=$task -and $task.State -eq 'Running';$wasEnabled=$task -and $task.Settings.Enabled
            Write-Host 'Preflight passed. Saving recovery files and installing the receiver...'
            $mutating=$true
            Protect-Directory $p.root $sid 'ReadAndExecute'
            [IO.File]::WriteAllText($marker,([ordered]@{root=$p.root;localIP=$p.localIP;station=$p.station;taskName=$p.taskName;ruleName=$p.ruleName;group=$p.group}|ConvertTo-Json),$script:Utf8)
            Protect-File $marker $sid
            Protect-Directory $backup '' ''
            foreach($name in $changedNames+$retiredNames) {
                $dest=Join-Path $p.root $name
                if(Test-Path -LiteralPath $dest -PathType Leaf) {
                    $save=Join-Path $backup $name
                    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($save))|Out-Null
                    [IO.File]::Copy($dest,$save,$false);$oldFiles[$name]=$save
                } else {$oldFiles[$name]=$null}
            }
            if($task){Disable-ScheduledTask -InputObject $task|Out-Null;if($wasRunning){Stop-ScheduledTask -TaskName $p.taskName -TaskPath '\'}}
            # Refuse to replace files while an old receiver still owns its job-history lock.
            $ownerLock=Join-Path $jobs '.owner.lock'
            if(Test-Path -LiteralPath $ownerLock){
                $free=$false
                for($i=0;$i -lt 20;$i++) {try{$handle=[IO.File]::Open($ownerLock,'Open','ReadWrite','None');$handle.Dispose();$free=$true;break}catch{Start-Sleep -Milliseconds 250}}
                if(!$free){throw 'The prior receiver is still running; no executable has been replaced.'}
            }
            Protect-Directory $runtime $sid 'ReadAndExecute';Protect-Directory $jobs $sid 'Modify';Protect-Directory $p.templateDirectory $sid 'Modify'
            foreach($name in $changedNames){Save-Atomic (Join-Path $stage $name) (Join-Path $p.root $name);Protect-File (Join-Path $p.root $name) $sid $(if($name -like '*.exe*'){'ReadAndExecute'}else{'Read'})}
            foreach($file in $sourceTemplates) {
                $dest=Join-Path $p.templateDirectory $file.Name;Assert-NoReparse $dest
                if(Test-Path -LiteralPath $dest) {
                    if((Get-FileHash -LiteralPath $dest).Hash -ne (Get-FileHash -LiteralPath (Join-Path $stageTemplates $file.Name)).Hash){$warnings.Add("Kept existing template without overwrite: $($file.Name)")}
                } else {[IO.File]::Copy((Join-Path $stageTemplates $file.Name),$dest,$false)}
            }
            if(!$reservation){Invoke-Netsh @('http','add','urlacl',"url=$($p.endpoint)","sddl=$sddl")|Out-Null;$newReservation=$true}
            if(!$task){
                $principal=New-ScheduledTaskPrincipal -UserId $sid -LogonType Interactive -RunLevel Limited
                $action=New-ScheduledTaskAction -Execute $p.exe -WorkingDirectory $p.root
                $trigger=New-ScheduledTaskTrigger -AtLogOn -User $p.stationUser
                $settings=New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -StartWhenAvailable -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
                Register-ScheduledTask -TaskName $p.taskName -TaskPath '\' -Action $action -Principal $principal -Trigger $trigger -Settings $settings|Out-Null
                $newTask=$true
            } else {Enable-ScheduledTask -TaskName $p.taskName -TaskPath '\'|Out-Null}
            Start-ScheduledTask -TaskName $p.taskName -TaskPath '\'
            Write-Host 'Checking the receiver and selected queues under the logged-on account. No print job will be sent.'
            $status=$null;$catalog=$null
            for($i=0;$i -lt 15;$i++) {
                try {
                    $status=Invoke-AgentRead $p.endpoint $config.apiKey 'bearlp/v2/status' 3000
                    if($status.code -eq '0' -and $status.station -ceq $p.station){break}
                } catch {$status=$null}
                Start-Sleep -Seconds 1
            }
            if(!$status -or $status.code -ne '0' -or $status.station -cne $p.station){throw 'The receiver did not start. Confirm that the selected account remains logged on.'}
            foreach($pair in $p.printers){
                $match=@($status.printers|Where-Object{$_.printerKey -ceq $pair.key -and $_.printerName -ceq $pair.queue -and $_.available -eq $true})
                if($match.Count -ne 1){throw "The receiver account cannot use the selected queue: $($pair.queue)"}
            }
            $catalog=Invoke-AgentRead $p.endpoint $config.apiKey 'bearlp/v2/templates'
            if($catalog.code -ne '0' -or $catalog.station -cne $p.station){throw 'The receiver could not list the installed templates.'}
            foreach($name in $retiredNames){
                $obsolete=Join-Path $p.root $name
                if([IO.File]::Exists($obsolete)){[IO.File]::Delete($obsolete)}
            }
            $filters=@{Direction='Inbound';Action='Allow';Protocol='TCP';LocalAddress=$p.localIP;LocalPort=$p.port;RemoteAddress=$p.cetaHost;RemotePort='Any';Profile='Any';Enabled='True';PolicyStore='PersistentStore'}
            if($firewall){Set-NetFirewallRule -Name $p.ruleName @filters|Out-Null}
            else{New-NetFirewallRule -Name $p.ruleName -DisplayName $p.ruleName -Group $p.group @filters|Out-Null;$newFirewall=$true}
            if(@($catalog.templates).Count -eq 0){$warnings.Add('No usable XML templates are installed yet. Add templates before production use.')}
            $uninstallEntry=$null;$uninstallShortcut=$null
            try {
                if(!(Test-Path -LiteralPath (Join-Path $p.root 'Uninstall-Station.ps1') -PathType Leaf)){throw 'Uninstall-Station.ps1 is missing from the installation.'}
                if(!(Test-Path -LiteralPath (Join-Path $p.root 'bearlp-Uninstall.exe') -PathType Leaf)){throw 'bearlp-Uninstall.exe is missing from the installation.'}
                $launcher=Join-Path $p.root '卸载 bearlp.cmd'
                [IO.File]::WriteAllText($launcher,("@echo off`r`nif exist `"%~dp0bearlp-Uninstall.exe`" (start `"`" `"%~dp0bearlp-Uninstall.exe`") else (powershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0Uninstall-Station.ps1`" %*)`r`n"),[Text.Encoding]::Default)
                $uninstallShortcut=Add-UninstallShortcut $p.root
                $uninstallEntry=Add-UninstallRegistration $p.root $p.station $manifest.version
            } catch { $warnings.Add('卸载入口未完整写入：'+$_.Exception.Message) }
            $desktopShortcut=$null
            try { $desktopShortcut=Add-bearlpDesktopShortcut $p.root }
            catch { $warnings.Add('未能创建 bearlp 桌面快捷方式：'+$_.Exception.Message) }
            Write-Host 'Local installation complete. Open the station endpoint in a browser from the allowed caller computer, or connect your business system.'
            return [pscustomobject]@{ok=$true;role='receiver';message='本机接收端已安装，模板目录和所选 Windows 打印队列检查通过。本次没有实际打印。';
                endpoint=$p.endpoint;station=$p.station;installRoot=$p.root;templateDirectory=$p.templateDirectory;taskName=$p.taskName;
                legacyEnabled=$legacy;templates=@($catalog.templates);cetaSetupRequired=$true;warnings=@($warnings);backupDirectory=$backup;
                desktopShortcut=$desktopShortcut;uninstallEntry=$uninstallEntry;uninstallShortcut=$uninstallShortcut}
        } catch {
            $failure=$_.Exception.Message
            if($mutating){
                Write-Host 'Installation failed. Restoring this installation from its recovery files...'
                $restoreErrors=[Collections.Generic.List[string]]::new()
                try{if($newTask -or $task){Disable-ScheduledTask -TaskName $p.taskName -ErrorAction SilentlyContinue|Out-Null}}catch{$restoreErrors.Add('Could not disable the receiver task.')}
                try{if($newTask -or $task){Stop-ScheduledTask -TaskName $p.taskName -TaskPath '\' -ErrorAction SilentlyContinue}}catch{$restoreErrors.Add('Could not stop the receiver.')}
                try{if($newFirewall -or $firewall){Disable-NetFirewallRule -Name $p.ruleName -ErrorAction SilentlyContinue|Out-Null}}catch{$restoreErrors.Add('Could not disable the receiver firewall rule.')}
                $ownerLock=Join-Path $jobs '.owner.lock'
                $canRestore=$true
                if(Test-Path -LiteralPath $ownerLock){
                    $canRestore=$false
                    for($i=0;$i -lt 20;$i++){try{$handle=[IO.File]::Open($ownerLock,'Open','ReadWrite','None');$handle.Dispose();$canRestore=$true;break}catch{Start-Sleep -Milliseconds 250}}
                }
                if(!$canRestore){
                    $restoreErrors.Add('接收程序仍占用任务锁，未恢复或混合替换运行文件，也未重启旧任务。请检查恢复目录：'+$backup)
                    try{Disable-ScheduledTask -TaskName $p.taskName -ErrorAction SilentlyContinue|Out-Null}catch{}
                    try{Disable-NetFirewallRule -Name $p.ruleName -ErrorAction SilentlyContinue|Out-Null}catch{}
                }
                $filesRestoredAll=$canRestore
                if($canRestore){foreach($name in $oldFiles.Keys){
                    try{
                        $dest=Join-Path $p.root $name
                        if($oldFiles[$name]){Save-Atomic $oldFiles[$name] $dest;Protect-File $dest $sid $(if($name -like '*.exe*'){'ReadAndExecute'}else{'Read'})}
                        elseif([IO.File]::Exists($dest)){[IO.File]::Delete($dest)}
                    }catch{$filesRestoredAll=$false;$restoreErrors.Add("Could not restore $name.")}
                }}
                if($canRestore -and !$filesRestoredAll){
                    $restoreErrors.Add('运行文件或配置未全部恢复，保持任务和防火墙停用，不启动旧接收程序。请检查恢复目录：'+$backup)
                    try{Disable-ScheduledTask -TaskName $p.taskName -ErrorAction SilentlyContinue|Out-Null}catch{}
                    try{Disable-NetFirewallRule -Name $p.ruleName -ErrorAction SilentlyContinue|Out-Null}catch{}
                }
                if($canRestore -and $filesRestoredAll){
                    try{if($newTask){Unregister-ScheduledTask -TaskName $p.taskName -TaskPath '\' -Confirm:$false}}catch{$restoreErrors.Add('Could not remove the newly created task.')}
                    try{if($newFirewall){Remove-NetFirewallRule -Name $p.ruleName}elseif($firewallBefore){Set-NetFirewallRule -Name $p.ruleName @firewallBefore|Out-Null}}catch{$restoreErrors.Add('Could not restore the firewall rule.')}
                    try{if($newReservation){Invoke-Netsh @('http','delete','urlacl',"url=$($p.endpoint)")|Out-Null}}catch{$restoreErrors.Add('Could not remove the newly created URL reservation.')}
                    foreach($dir in $aclBefore.Keys){try{if((Get-Acl -LiteralPath $dir).Sddl -cne $aclBefore[$dir]){$acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetSecurityDescriptorSddlForm($aclBefore[$dir]);[IO.Directory]::SetAccessControl($dir,$acl)}}catch{$restoreErrors.Add('Could not restore folder permissions.')}}
                    if($task -and $restoreErrors.Count -eq 0){try{if($wasEnabled){Enable-ScheduledTask -TaskName $p.taskName|Out-Null}else{Disable-ScheduledTask -TaskName $p.taskName|Out-Null};if($wasRunning){Start-ScheduledTask -TaskName $p.taskName}}catch{$restoreErrors.Add('Could not restore the previous task state.')}}
                    if($restoreErrors.Count){
                        try{Disable-ScheduledTask -TaskName $p.taskName -ErrorAction SilentlyContinue|Out-Null;Stop-ScheduledTask -TaskName $p.taskName -ErrorAction SilentlyContinue}catch{}
                        try{Disable-NetFirewallRule -Name $p.ruleName -ErrorAction SilentlyContinue|Out-Null}catch{}
                        $restoreErrors.Add('自动恢复未全部完成，任务和防火墙保持停用。恢复目录：'+$backup)
                    }
                }
                if($restoreErrors.Count){$failure += ' Recovery requires inspection: '+($restoreErrors -join ' ')}
            }
            $problem=[InvalidOperationException]::new($failure)
            if($mutating){$problem.Data['BackupDirectory']=$backup}
            throw $problem
        }
    } finally {
        # Delete only this invocation's known staging files. Never recursively delete an arbitrary path.
        $resolved=[IO.Path]::GetFullPath($stage)
        $tempParent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
        if([IO.Path]::GetDirectoryName($resolved) -ieq $tempParent -and [IO.Path]::GetFileName($resolved) -match '^CETA-Setup-[0-9a-f]{32}$') {
            try{
                foreach($dir in @($stageTemplates,$stageRuntime,$stage)) {
                    if(Test-Path -LiteralPath $dir){foreach($file in @(Get-ChildItem -LiteralPath $dir -File -Force)){[IO.File]::Delete($file.FullName)};[IO.Directory]::Delete($dir,$false)}
                }
            }catch{Write-Host 'Temporary validation files were retained for inspection.'}
        }
    }
}

if($LibraryOnly){return}
$exitCode=0
if($Uninstall){
    try {
        if(!$InstallRoot){throw 'InstallRoot is required for uninstall.'}
        $request=[pscustomobject]@{action='uninstall';installRoot=$InstallRoot;removeFiles=[bool]$RemoveFiles;
            keepJobs=[bool]$KeepJobs;keepTemplates=[bool]$KeepTemplates;force=[bool]$Force;dryRun=[bool]$DryRun}
        $result=Uninstall-Station $request
    } catch {
        $exitCode=1
        $result=[pscustomobject]@{ok=$false;message=('卸载未完成。'+$_.Exception.Message)}
        Write-Output ('Uninstall failed: '+$result.message)
    }
    if($ResultFile){[IO.File]::WriteAllText([IO.Path]::GetFullPath($ResultFile),($result|ConvertTo-Json -Depth 20),$script:Utf8)}
    else{ $result | ConvertTo-Json -Depth 20 }
    exit $exitCode
}
try {
    if(!$RequestFile -or !$ResultFile){throw 'RequestFile and ResultFile are required.'}
    $request=Read-PrivateJson $RequestFile 'Setup request'
    if($request.PSObject.Properties['action'] -and $request.action -eq 'uninstall'){
        $result=Uninstall-Station $request
    } else {
        # Capture progress separately so the result always remains one structured object.
        $all=@(Install-Station $request)
        $result=@($all|Where-Object{$_ -is [pscustomobject] -and $_.PSObject.Properties['ok']})|Select-Object -Last 1
        foreach($line in $all){if($line -is [string]){Write-Output $line}}
        if(!$result){throw 'The installer did not return a completion record.'}
    }
} catch {
    $exitCode=1
    $result=[pscustomobject]@{ok=$false;message=('安装未完成。'+$_.Exception.Message);cetaSetupRequired=$true;backupDirectory=$_.Exception.Data['BackupDirectory']}
    Write-Output ('Setup failed: '+$result.message)
}
if($ResultFile){[IO.File]::WriteAllText([IO.Path]::GetFullPath($ResultFile),($result|ConvertTo-Json -Depth 20),$script:Utf8)}
exit $exitCode
