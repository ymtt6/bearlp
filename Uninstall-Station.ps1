#Requires -Version 5.1
#Requires -PSEdition Desktop
[CmdletBinding()]
param(
    [string]$InstallRoot,
    [switch]$Quiet,
    [switch]$RemoveFiles,
    [switch]$KeepJobs,
    [switch]$KeepTemplates,
    [switch]$Force,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$script:Utf8 = [Text.UTF8Encoding]::new($false)

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    return [Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (!$InstallRoot) {
    if ((Test-Path -LiteralPath (Join-Path $PSScriptRoot 'station-agent.json') -PathType Leaf) -or (Test-Path -LiteralPath (Join-Path $PSScriptRoot '.setup-owner.json') -PathType Leaf)) {
        $InstallRoot = $PSScriptRoot
    } else {
        throw '请用 -InstallRoot 指定安装目录，或把本脚本放在安装目录内运行。'
    }
}
$InstallRoot = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$sender=$false
$ownerPath=Join-Path $InstallRoot '.setup-owner.json'
if(Test-Path -LiteralPath $ownerPath -PathType Leaf){
    try{$sender=((Get-Content -LiteralPath $ownerPath -Raw -Encoding UTF8|ConvertFrom-Json).role -ceq 'sender')}catch{throw '安装归属标记无法读取。'}
}
if (!$sender -and !(Test-Path -LiteralPath (Join-Path $InstallRoot 'station-agent.json') -PathType Leaf)) {
    throw "该目录不是 bearlp 安装目录：$InstallRoot"
}
$coreSource = Join-Path $PSScriptRoot 'Install-Station.ps1'
if (!(Test-Path -LiteralPath $coreSource -PathType Leaf)) {
    throw "缺少卸载核心脚本：$coreSource（应与 Uninstall-Station.ps1 放在同一目录）"
}
# 复制到临时目录执行，避免删除安装目录时脚本自身仍被占用。
$coreTempDir = Join-Path ([IO.Path]::GetTempPath()) ('bearlp-uninstall-core-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($coreTempDir) | Out-Null
$core = Join-Path $coreTempDir 'Install-Station.ps1'
[IO.File]::Copy($coreSource, $core, $true)

# 非管理员时以管理员身份重启自己；-DryRun 只做演练，不需要提权。
if (!(Test-Administrator) -and !$DryRun) {
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -InstallRoot `"$InstallRoot`""
    if ($Quiet) { $arguments += ' -Quiet' }
    if ($RemoveFiles) { $arguments += ' -RemoveFiles' }
    if ($KeepJobs) { $arguments += ' -KeepJobs' }
    if ($KeepTemplates) { $arguments += ' -KeepTemplates' }
    if ($Force) { $arguments += ' -Force' }
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $arguments | Out-Null
    return
}

$deleteFiles = [bool]$RemoveFiles
$keepReceipts = [bool]$KeepJobs
$keepTemplateFiles = [bool]$KeepTemplates
if (!$Quiet -and !$DryRun -and !$RemoveFiles) {
    Add-Type -AssemblyName System.Windows.Forms
    $form = New-Object System.Windows.Forms.Form
    $form.Text = $(if($sender){'卸载 bearlp 远程打印客户端'}else{'卸载 bearlp 站端'})
    $form.ClientSize = [Drawing.Size]::new(520, 280)
    $form.StartPosition = 'CenterScreen'
    $form.FormBorderStyle = 'FixedDialog'
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false
    $form.Font = [Drawing.Font]::new('Microsoft YaHei UI', 9)

    $title = New-Object System.Windows.Forms.Label
    $title.Text = $(if($sender){'将从以下位置卸载 bearlp 远程打印客户端'}else{'将从以下位置卸载 bearlp 站端'})
    $title.AutoSize = $true
    $title.Location = [Drawing.Point]::new(16, 16)
    $form.Controls.Add($title)

    $path = New-Object System.Windows.Forms.Label
    $path.Text = $InstallRoot
    $path.AutoSize = $false
    $path.Size = [Drawing.Size]::new(488, 40)
    $path.Location = [Drawing.Point]::new(16, 42)
    $path.ForeColor = [Drawing.Color]::FromArgb(60, 60, 60)
    $form.Controls.Add($path)

    $note = New-Object System.Windows.Forms.Label
    $note.Text = $(if($sender){'将移除客户端快捷方式和卸载登记。本机没有接收任务或监听端口。'}else{'将停止并删除站端计划任务、防火墙规则、HTTP 保留、快捷方式和卸载登记。'})
    $note.AutoSize = $false
    $note.Size = [Drawing.Size]::new(488, 40)
    $note.Location = [Drawing.Point]::new(16, 84)
    $note.ForeColor = [Drawing.Color]::FromArgb(100, 100, 100)
    $form.Controls.Add($note)

    $remove = New-Object System.Windows.Forms.CheckBox
    $remove.Text = '同时删除程序文件（推荐）'
    $remove.Checked = $true
    $remove.AutoSize = $true
    $remove.Location = [Drawing.Point]::new(18, 132)
    $form.Controls.Add($remove)

    $keep = New-Object System.Windows.Forms.CheckBox
    $keep.Text = '保留打印记录 jobs（复制到安装目录旁）'
    $keep.Checked = $true
    $keep.AutoSize = $true
    $keep.Location = [Drawing.Point]::new(18, 160)
    $form.Controls.Add($keep)

    $keepTemplateBox = New-Object System.Windows.Forms.CheckBox
    $keepTemplateBox.Text = '保留模板 Runtime\template（复制到安装目录旁）'
    $keepTemplateBox.Checked = $false
    $keepTemplateBox.AutoSize = $true
    $keepTemplateBox.Location = [Drawing.Point]::new(18, 188)
    $form.Controls.Add($keepTemplateBox)

    $ok = New-Object System.Windows.Forms.Button
    $ok.Text = '卸载'
    $ok.Size = [Drawing.Size]::new(96, 32)
    $ok.Location = [Drawing.Point]::new(300, 232)
    $ok.DialogResult = [Windows.Forms.DialogResult]::OK
    $form.Controls.Add($ok)

    $cancel = New-Object System.Windows.Forms.Button
    $cancel.Text = '取消'
    $cancel.Size = [Drawing.Size]::new(96, 32)
    $cancel.Location = [Drawing.Point]::new(406, 232)
    $cancel.DialogResult = [Windows.Forms.DialogResult]::Cancel
    $form.Controls.Add($cancel)
    $form.AcceptButton = $ok
    $form.CancelButton = $cancel

    if ($form.ShowDialog() -ne [Windows.Forms.DialogResult]::OK) { return }
    $deleteFiles = $remove.Checked
    $keepReceipts = $keep.Checked
    $keepTemplateFiles = $keepTemplateBox.Checked
}

$request = [ordered]@{
    action       = 'uninstall'
    installRoot  = $InstallRoot
    removeFiles  = $deleteFiles
    keepJobs     = $keepReceipts
    keepTemplates = $keepTemplateFiles
    force        = [bool]$Force
    dryRun       = [bool]$DryRun
}
$requestPath = Join-Path ([IO.Path]::GetTempPath()) ('bearlp-uninstall-' + [guid]::NewGuid().ToString('N') + '.json')
$resultPath = Join-Path ([IO.Path]::GetTempPath()) ('bearlp-uninstall-' + [guid]::NewGuid().ToString('N') + '.result.json')
try {
    [IO.File]::WriteAllText($requestPath, ($request | ConvertTo-Json -Depth 5), $script:Utf8)
    $process = Start-Process -FilePath 'powershell.exe' -PassThru -Wait -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$core`"",
        '-RequestFile', "`"$requestPath`"", '-ResultFile', "`"$resultPath`"")
    $result = $null
    if (Test-Path -LiteralPath $resultPath -PathType Leaf) {
        try { $result = Get-Content -LiteralPath $resultPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
    }
    $exit = $process.ExitCode
    if (!$result) {
        if (!$Quiet) { [Windows.Forms.MessageBox]::Show("卸载未完成：没有拿到结果文件。退出代码 $exit", 'bearlp 卸载', 'OK', 'Error') | Out-Null }
        exit 1
    }
    $summary = @()
    $summary += $result.message
    if ($result.removed) { $summary += ('已移除：' + (($result.removed | ForEach-Object { "  - $_" }) -join "`r`n")) }
    if ($result.kept) { $summary += ('已保留：' + (($result.kept | ForEach-Object { "  - $_" }) -join "`r`n")) }
    if ($result.warnings) { $summary += ('提示：' + (($result.warnings | ForEach-Object { "  - $_" }) -join "`r`n")) }
    $text = $summary -join "`r`n`r`n"
    if (!$Quiet) {
        Add-Type -AssemblyName System.Windows.Forms
        $icon = if ($result.ok -and !$DryRun) { 'Information' } else { 'Warning' }
        [Windows.Forms.MessageBox]::Show($text, $(if ($DryRun) { '卸载演练' } else { 'bearlp 卸载' }), 'OK', $icon) | Out-Null
    } else {
        Write-Output $text
    }
    if ($result.ok) { exit 0 } else { exit 1 }
} finally {
    if (Test-Path -LiteralPath $requestPath) { Remove-Item -LiteralPath $requestPath -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $resultPath) { Remove-Item -LiteralPath $resultPath -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $coreTempDir) { Remove-Item -LiteralPath $coreTempDir -Recurse -Force -ErrorAction SilentlyContinue }
}
