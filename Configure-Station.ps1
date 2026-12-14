#Requires -Version 5.1
#Requires -PSEdition Desktop
[CmdletBinding()]
param([string]$RequestFile,[string]$ResultFile,[switch]$LibraryOnly)
$ErrorActionPreference='Stop'
$configureRequestFile=$RequestFile
$configureResultFile=$ResultFile
$configureLibraryOnly=[bool]$LibraryOnly
. (Join-Path $PSScriptRoot 'Install-Station.ps1') -LibraryOnly

function Get-ConfigurationHash([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}
function Assert-ConfigurationTask($Task,[string]$Root,[string]$Sid) {
    $expected=Join-Path $Root 'StationAgent.exe'
    if(!$Task -or $Task.Actions.Count -ne 1 -or $Task.Actions[0].Execute -ine $expected -or $Task.Actions[0].Arguments -or
        (Resolve-UserSid $Task.Principal.UserId) -ne $Sid -or $Task.Principal.LogonType.ToString() -notin @('Interactive','InteractiveToken')) {
        throw '接收任务不属于此安装，未修改配置。'
    }
}
function Get-ConfigurationPlan($Request) {
    if($Request -isnot [pscustomobject]){throw '配置请求必须是 JSON 对象。'}
    $root=Assert-UninstallPath $Request.installRoot
    foreach($name in @('station-agent.json','routes.json','.setup-owner.json','StationAgent.exe','Runtime\bearlp.exe')) {
        $file=Join-Path $root $name
        Assert-NoReparse $file
        if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw '此目录尚未完整安装工位接收服务，请先运行安装包。'}
    }
    if($Request.maintenanceConfirmed -isnot [bool] -or !$Request.maintenanceConfirmed){throw '请先暂停上游派发并确认当前打印已结束。'}
    foreach($name in @('expectedConfigHash','expectedRoutesHash')) {
        if($Request.$name -isnot [string] -or $Request.$name -notmatch '^[A-Fa-f0-9]{64}$'){throw '缺少配置版本，请刷新设置后重试。'}
    }
    $endpoint=Get-StationEndpoint $Request.listenUrl
    [void](Get-IPv4 $endpoint.ip 'listen IPv4')
    if($endpoint.url -cne $Request.listenUrl){throw '监听地址格式无效，请使用 http://本机IPv4:端口/。'}
    $station=Require-Text $Request.station 'station' 128
    $remote=Get-IPv4 $Request.remoteHost 'remoteHost'
    $key=Require-Text $Request.apiKey 'apiKey' 4096
    if($key -cnotmatch '^[!-~]{32,}$'){throw 'API Key 需至少 32 个可见 ASCII 字符。'}
    if($Request.printers -isnot [array]){throw '打印机映射应为列表。'}
    $entries=@($Request.printers)
    if($entries.Count -lt 1 -or $entries.Count -gt 100){throw '请设置 1～100 条打印机映射。'}
    $keys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $printers=[ordered]@{}
    foreach($entry in $entries) {
        $printerKey=Require-Text $entry.key 'printer key'
        $queue=Require-Text $entry.queue 'Windows queue' 256
        if(!$keys.Add($printerKey)){throw '打印机标识不能重复，包括大小写变体。'}
        $printers[$printerKey]=$queue
    }
    return [pscustomobject]@{root=$root;endpoint=$endpoint;station=$station;remoteHost=$remote;apiKey=$key;
        printers=[pscustomobject]$printers;expectedConfigHash=$Request.expectedConfigHash;expectedRoutesHash=$Request.expectedRoutesHash}
}
function Wait-ConfigurationLock([string]$Root) {
    $file=Join-Path $Root 'jobs\.owner.lock'
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){return}
    for($i=0;$i -lt 20;$i++) {
        try {$handle=[IO.File]::Open($file,'Open','ReadWrite','None');$handle.Dispose();return}
        catch [IO.IOException] {Start-Sleep -Milliseconds 250}
    }
    throw '本安装的接收程序仍在运行，未替换配置。'
}
function Set-ConfigurationTaskState($Task,[bool]$Running,[bool]$Enabled) {
    if($Running) {
        Enable-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'|Out-Null
        Start-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'
        if(!$Enabled){Disable-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'|Out-Null}
    } else {
        Stop-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'
        if($Enabled){Enable-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'|Out-Null}
        else{Disable-ScheduledTask -TaskName $Task.TaskName -TaskPath '\'|Out-Null}
    }
}
function Assert-ConfigurationUnchanged($Plan,[string]$MarkerHash) {
    if((Get-ConfigurationHash (Join-Path $Plan.root 'station-agent.json')) -ine $Plan.expectedConfigHash -or
        (Get-ConfigurationHash (Join-Path $Plan.root 'routes.json')) -ine $Plan.expectedRoutesHash -or
        (Get-ConfigurationHash (Join-Path $Plan.root '.setup-owner.json')) -ine $MarkerHash) {
        throw '配置已被其它操作修改，请刷新后重试。'
    }
}
function Get-ConfigurationFirewallSnapshot($Rule) {
    if(!$Rule){return $null}
    $address=$Rule|Get-NetFirewallAddressFilter
    $port=$Rule|Get-NetFirewallPortFilter
    return @{Direction=$Rule.Direction;Action=$Rule.Action;Profile=$Rule.Profile;Enabled=$Rule.Enabled;
        LocalAddress=$address.LocalAddress;RemoteAddress=$address.RemoteAddress;Protocol=$port.Protocol;LocalPort=$port.LocalPort;RemotePort=$port.RemotePort}
}
function Invoke-ConfigurationHealth($Plan) {
    for($i=0;$i -lt 15;$i++) {
        try {
            $status=Invoke-AgentRead $Plan.endpoint.url $Plan.apiKey 'bearlp/v2/status' 3000
            if($status.code -eq '0' -and $status.station -ceq $Plan.station) {
                foreach($pair in $Plan.printers.PSObject.Properties) {
                    $match=@($status.printers|Where-Object{$_.printerKey -ceq $pair.Name -and $_.printerName -ceq $pair.Value -and $_.available -eq $true})
                    if($match.Count -ne 1){throw '映射打印机不可用。'}
                }
                $catalog=Invoke-AgentRead $Plan.endpoint.url $Plan.apiKey 'bearlp/v2/templates' 3000
                if($catalog.code -eq '0' -and $catalog.station -ceq $Plan.station){return}
            }
        } catch { }
        Start-Sleep -Seconds 1
    }
    throw '接收服务未通过新配置的状态与目录检查。'
}
function Set-StationConfiguration($Request) {
    Assert-Administrator
    $plan=Get-ConfigurationPlan $Request
    $configPath=Join-Path $plan.root 'station-agent.json'
    $routesPath=Join-Path $plan.root 'routes.json'
    $markerPath=Join-Path $plan.root '.setup-owner.json'
    $config=Read-PrivateJson $configPath 'Station configuration'
    $routes=Read-PrivateJson $routesPath 'Printer routes'
    $owner=Read-PrivateJson $markerPath 'Setup owner marker'
    if($owner.root -ine $plan.root -or $owner.station -cne $config.station){throw '安装归属标记与当前配置不一致。'}
    $oldEndpoint=Get-StationEndpoint $config.listenUrl
    $identity=Get-InstallationIdentity $plan.root $oldEndpoint.ip
    $mutex=[Threading.Mutex]::new($false,(Get-SetupMutexName $identity.taskName))
    $owned=$false
    try {
        try{$owned=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$owned=$true}
        if(!$owned){throw '另一项安装或设置操作正在进行，请完成后刷新。'}
        $markerHash=Get-ConfigurationHash $markerPath
        Assert-ConfigurationUnchanged $plan $markerHash
        # Re-read under the shared setup mutex, then recheck the snapshot before use.
        $config=Read-PrivateJson $configPath 'Station configuration'
        $routes=Read-PrivateJson $routesPath 'Printer routes'
        $owner=Read-PrivateJson $markerPath 'Setup owner marker'
        Assert-ConfigurationUnchanged $plan $markerHash
        if($owner.root -ine $plan.root -or $owner.station -cne $config.station){throw '安装归属标记与当前配置不一致。'}
        $oldEndpoint=Get-StationEndpoint $config.listenUrl
        $currentIdentity=Get-InstallationIdentity $plan.root $oldEndpoint.ip
        foreach($name in @('taskName','ruleName','group')) {
            if($currentIdentity.$name -cne $identity.$name){throw '安装身份已变化，请刷新后重试。'}
        }
        foreach($path in @($plan.root,$configPath,$routesPath,$markerPath)){Assert-FileOwner $path}
        if(!(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $plan.endpoint.ip -ErrorAction SilentlyContinue)){throw '监听 IPv4 不属于本机。'}
        $installed=@(Get-Printer|Select-Object -ExpandProperty Name)
        foreach($pair in $plan.printers.PSObject.Properties){if(!($installed -icontains $pair.Value)){throw '选择的 Windows 打印队列不存在。'}}
        $task=Get-ScheduledTask -TaskName $identity.taskName -TaskPath '\' -ErrorAction SilentlyContinue
        if(!$task){throw '找不到此安装的接收任务，请先运行安装包修复。'}
        $sid=Resolve-UserSid $task.Principal.UserId
        Assert-ConfigurationTask $task $plan.root $sid
        $wasRunning=$task.State -eq 'Running'
        $wasEnabled=[bool]$task.Settings.Enabled
        $sddl="D:(A;;GX;;;$sid)"
        $oldReservation=Test-UrlReservation $oldEndpoint.url $sddl
        $sameEndpoint=$oldEndpoint.url -ceq $plan.endpoint.url
        $newReservation=if($sameEndpoint){$oldReservation}else{Test-UrlReservation $plan.endpoint.url $sddl}
        if(!$sameEndpoint -and $newReservation){throw '新的监听地址已有 HTTP 保留，未接管该地址。'}
        $firewall=Get-NetFirewallRule -Name $identity.ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
        if($firewall -and $firewall.Group -cne $identity.group){throw '同名防火墙规则不属于此安装。'}
        $firewallBefore=Get-ConfigurationFirewallSnapshot $firewall
        $listeners=@(Get-LocalTcpListeners|Where-Object{$_.Port -eq $plan.endpoint.port -and $_.Address.ToString() -in @($plan.endpoint.ip,'0.0.0.0','::',"::ffff:$($plan.endpoint.ip)")})
        if($listeners.Count -and (!$wasRunning -or $oldEndpoint.port -ne $plan.endpoint.port)){throw '新的监听端口已被其它程序占用。'}
        if($wasRunning) {
            $status=Invoke-PreviousAgentRead $oldEndpoint.url $config.apiKey 'bearlp/v2/status' 3000
            if($status.code -ne '0' -or $status.station -cne $config.station){throw '当前监听服务未通过本安装身份检查。'}
        }
        $backup=Join-Path $plan.root ('settings-backup-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,8))
        Protect-Directory $backup '' ''
        foreach($name in @('station-agent.json','routes.json','.setup-owner.json')){[IO.File]::Copy((Join-Path $plan.root $name),(Join-Path $backup $name),$false)}
        $config.listenUrl=$plan.endpoint.url
        $config.station=$plan.station
        $config.apiKey=$plan.apiKey
        $config|Add-Member -MemberType NoteProperty -Name cetaHost -Value $plan.remoteHost -Force
        $routes|Add-Member -MemberType NoteProperty -Name printers -Value $plan.printers -Force
        foreach($pair in @{localIP=$plan.endpoint.ip;station=$plan.station;taskName=$identity.taskName;ruleName=$identity.ruleName;group=$identity.group}.GetEnumerator()) {
            $owner|Add-Member -MemberType NoteProperty -Name $pair.Key -Value $pair.Value -Force
        }
        foreach($entry in @(@{Name='station-agent.json';Value=$config},@{Name='routes.json';Value=$routes},@{Name='.setup-owner.json';Value=$owner})) {
            [IO.File]::WriteAllText((Join-Path $backup ('new-'+$entry.Name)),($entry.Value|ConvertTo-Json -Depth 30),$script:Utf8)
        }
        $createdReservation=$false;$removedOldReservation=$false;$createdFirewall=$false;$mutating=$false
        try {
            Assert-ConfigurationUnchanged $plan $markerHash
            $fresh=Get-ScheduledTask -TaskName $identity.taskName -TaskPath '\' -ErrorAction SilentlyContinue
            Assert-ConfigurationTask $fresh $plan.root $sid
            if(($fresh.State -eq 'Running') -ne $wasRunning -or [bool]$fresh.Settings.Enabled -ne $wasEnabled){throw '接收任务状态已变化，请刷新后重试。'}
            $mutating=$true
            Disable-ScheduledTask -TaskName $identity.taskName -TaskPath '\'|Out-Null
            if($wasRunning){Stop-ScheduledTask -TaskName $identity.taskName -TaskPath '\'}
            Wait-ConfigurationLock $plan.root
            foreach($name in @('station-agent.json','routes.json','.setup-owner.json')) {
                Save-Atomic (Join-Path $backup ('new-'+$name)) (Join-Path $plan.root $name)
                Protect-File (Join-Path $plan.root $name) $sid
            }
            if(!$newReservation){Invoke-Netsh @('http','add','urlacl',"url=$($plan.endpoint.url)","sddl=$sddl")|Out-Null;$createdReservation=$true}
            $filters=@{Direction='Inbound';Action='Allow';Protocol='TCP';LocalAddress=$plan.endpoint.ip;LocalPort=$plan.endpoint.port;RemoteAddress=$plan.remoteHost;RemotePort='Any';Profile='Any';Enabled='True';PolicyStore='PersistentStore'}
            if($firewall){Set-NetFirewallRule -Name $identity.ruleName @filters|Out-Null}
            else{New-NetFirewallRule -Name $identity.ruleName -DisplayName $identity.ruleName -Group $identity.group @filters|Out-Null;$createdFirewall=$true}
            Enable-ScheduledTask -TaskName $identity.taskName -TaskPath '\'|Out-Null
            Start-ScheduledTask -TaskName $identity.taskName -TaskPath '\'
            Invoke-ConfigurationHealth $plan
            if(!$sameEndpoint -and $oldReservation){
                [void](Test-UrlReservation $oldEndpoint.url $sddl)
                Invoke-Netsh @('http','delete','urlacl',"url=$($oldEndpoint.url)")|Out-Null
                $removedOldReservation=$true
            }
            Set-ConfigurationTaskState $task $wasRunning $wasEnabled
            return [pscustomobject]@{ok=$true;message=$(if($wasRunning){'接口设置已保存并应用，接收服务已通过新配置检查。'}else{'接口设置已保存并检查，接收任务保持原停止状态。'});
                endpoint=$plan.endpoint.url;station=$plan.station;backupDirectory=$backup;configHash=(Get-ConfigurationHash $configPath);routesHash=(Get-ConfigurationHash $routesPath)}
        } catch {
            if(!$mutating){throw}
            $restored=$true
            try {
                Stop-ScheduledTask -TaskName $identity.taskName -TaskPath '\'
                Wait-ConfigurationLock $plan.root
                foreach($name in @('station-agent.json','routes.json','.setup-owner.json')) {
                    Save-Atomic (Join-Path $backup $name) (Join-Path $plan.root $name)
                    Protect-File (Join-Path $plan.root $name) $sid
                }
                if($createdFirewall){Remove-NetFirewallRule -Name $identity.ruleName}
                elseif($firewallBefore){Set-NetFirewallRule -Name $identity.ruleName @firewallBefore|Out-Null}
                if($createdReservation){Invoke-Netsh @('http','delete','urlacl',"url=$($plan.endpoint.url)")|Out-Null}
                if($removedOldReservation){Invoke-Netsh @('http','add','urlacl',"url=$($oldEndpoint.url)","sddl=$sddl")|Out-Null}
                Set-ConfigurationTaskState $task $wasRunning $wasEnabled
            } catch {$restored=$false}
            if(!$restored) {
                try {Disable-ScheduledTask -TaskName $identity.taskName -TaskPath '\'|Out-Null;Stop-ScheduledTask -TaskName $identity.taskName -TaskPath '\'} catch { }
                try {Disable-NetFirewallRule -Name $identity.ruleName -PolicyStore PersistentStore|Out-Null} catch { }
                $errorRecord=[InvalidOperationException]::new('应用未完成，自动恢复未全部通过，接收任务保持停用。请从备份恢复并核对。')
            } else {$errorRecord=[InvalidOperationException]::new('应用未完成，已恢复原配置与任务状态。')}
            $errorRecord.Data['BackupDirectory']=$backup
            throw $errorRecord
        }
    } finally {if($owned){$mutex.ReleaseMutex()};$mutex.Dispose()}
}

if($configureLibraryOnly){return}
$exitCode=0
try {
    if(!$configureRequestFile -or !$configureResultFile){throw '需要请求文件与结果文件。'}
    Assert-NoReparse $configureRequestFile
    Assert-NoReparse $configureResultFile
    $request=Read-PrivateJson $configureRequestFile 'Configuration request'
    $result=Set-StationConfiguration $request
} catch {
    $exitCode=1
    $result=[pscustomobject]@{ok=$false;message='接口设置未能应用。请检查配置版本、安装归属、维护确认及管理员权限后重试。';backupDirectory=$_.Exception.Data['BackupDirectory']}
    if($_.Exception.Data['BackupDirectory']){$result.message=$_.Exception.Message}
}
if($configureResultFile){[IO.File]::WriteAllText([IO.Path]::GetFullPath($configureResultFile),($result|ConvertTo-Json -Depth 10),$script:Utf8)}
exit $exitCode
