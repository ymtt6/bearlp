# 单安装包电脑用途选择验收

日期：2026-12-02。安装包版本：2026.12.2.5；基线：2026.12.2.4。已发布到项目根目录。

## 交付行为

- 单文件 `bearlp-Setup-2026.12.2.5.exe` 第一页选择“打印电脑（连接打印机）”或“远程电脑（发送打印任务）”，点击“下一步”进入对应配置。
- 打印电脑沿用工位接收安装，支持本机地址、允许电脑、工位、Windows 账户、打印机映射和模板来源。原工位升级继续保护维护确认，保持密钥、端口、资源身份、模板和回执。
- 远程电脑只选择安装目录；安装客户端、卸载组件和独立的“bearlp 远程打印”快捷方式，不安装 StationAgent、接收配置或路由，不创建接收任务、HTTP 监听权限和防火墙规则。本地模板目录初始为空，远程模板由打印电脑提供。
- 发送端完成页说明“首页 → 远程打印”、地址/密钥来源、连接/选模板/预览/提交步骤；隐藏本机地址、密钥复制及工位模板目录动作。快捷方式打开现有 bearlp 客户端，由用户点击远程打印。
- 两种用途共用现有客户端。跨角色覆盖被拒绝；发送端同角色更新保留用户模板和数据，文件被占用安全失败，首次安装失败完整回滚后可在同目录重试。
- 发送端有独立开始菜单和 Windows 卸载登记，卸载 GUI 支持无 station-agent.json 的合法角色归属，拒绝错误根路径、错误安装身份及混入接收程序；发送端卸载不进入接收资源清理。

## 文件与版本

生产改动仅四个源码文件：`Install-Station.ps1`、`Uninstall-Station.ps1`、`diagnostics/setup-wizard/SetupWizard.cs`、`diagnostics/uninstall-wizard/UninstallWizard.cs`。已重建根目录的安装和卸载向导，版本 2026.12.2.5。

客户端 `Runtime/bearlp.exe`、`StationAgent.exe`、`Runtime.zip`、9 个模板及其他未涉及的发行文件均与 12.2.4 完全相同；客户端/Agent 仍显示自身 12.2.4 版本，安装包及向导为 12.2.5。引擎没有更新，因此保留已匹配的 CatalogEngineHash 和 Agent 原字节。19 清单、12 运行包条目、20 安装包条目逐项哈希核验通过；新版本 Client ZIP 为原运行内容，Setup ZIP/单 EXE 包含新安装逻辑。旧发行归档保留。

基线备份：`diagnostics/backup-2026.12.2.4-role-setup`。最终结果：`diagnostics/role-setup-release/final-verification.json`；字节及证据绑定：`diagnostics/role-setup-checks/release-gate.json`。

## 验收证据

证据目录均位于 `diagnostics/role-setup-checks`。

| 验证 | 结果 | 证据 |
| --- | --- | --- |
| 正式安装向导真实 WinForms/请求与结果校验 | 57 项通过，含真实点击两角色“下一步”、角色切换/配置/完成页、144 DPI/980×670 | gui-20261202-174124939 |
| 原安装向导安全自检 | 原 17 项保留并通过（GUI 驱动首项内执行） | 同上 checks.out |
| 正式卸载向导角色专项 | 20 项通过 | uninstall-formal |
| 发送端安装/更新/卸载及失败恢复 | 24 项通过，接收资源调用 0 次 | installer-results-2b90e011 |
| 接收端配置事务回归 | 26 项通过 | receiver-20261202-174124271/configuration |
| 接收端安装身份/端口/旧命名/快捷方式兼容 | 29 项通过 | receiver-20261202-174124271/naming.out |
| 原旧模板兼容专项 | 8 项通过 | receiver-legacy-regression |
| 最终单 EXE 封装 | 6 项通过，包括哈希及路径穿越拒绝 | bundle-final |
| 暂存/正式实际字节 Agent 目录及离线预览 | 9 模板目录、PNG 预览、无提交作业 | offline / offline-published |

已目检角色页、远程配置/完成页、打印电脑最小配置页和卸载页面。新增高 DPI 检查发现并修复动态配置列宽及浏览按钮文字换行/裁切；新增入口点击检查发现并修复首屏句柄创建后按钮状态未刷新的问题。截图为实际 WinForms DrawToBitmap，不冒充完整解锁桌面截图。

## 验证边界与复验

安装/更新/卸载文件流程在本任务隔离目录实际执行，快捷方式在隔离目录实际创建；系统登记、任务和防火墙操作使用模拟，不在当前机器部署工位或实际卸载已有程序。未跨电脑联调、未实体打印。客户端引擎字节未变，不重复执行标签渲染像素回归。

补充尝试的真实接收端只读卸载演练受宿主 CIM 访问权限限制，未计为通过；接收端由上述 26+29 项隔离回归验收。此前 interface 旧 fixture 使用旧引擎名/旧身份，未作为本轮正式验收；最终使用 rebrand 当前契约测试。没有因环境限制改变生产逻辑。

可复验命令（PowerShell 7 中执行驱动，核心脚本由 Windows PowerShell 5.1 执行）：

```powershell
pwsh -NoProfile -File diagnostics/role-setup-checks/Run-Checks.ps1 -Setup diagnostics/role-setup-release/bearlp-Setup.exe
pwsh -NoProfile -File diagnostics/role-setup-checks/Run-UninstallRoleChecks.ps1 -Target diagnostics/role-setup-release/bearlp-Uninstall.exe
pwsh -NoProfile -File diagnostics/role-setup-checks/Run-ReceiverChecks.ps1 -Setup diagnostics/role-setup-release/bearlp-Setup.exe -Uninstall diagnostics/role-setup-release/bearlp-Uninstall.exe
powershell -NoProfile -ExecutionPolicy Bypass -File diagnostics/role-setup-checks/InstallerRoleChecks.ps1
pwsh -NoProfile -File diagnostics/role-setup-checks/Verify-Release.ps1 -Published
```

封装/离线复验分别使用 `Run-BundleChecks.ps1 -Bundle <正式单EXE> -OutDirectory <新的隔离目录>`、`Run-OfflineChecks.ps1 -SourceDirectory . -OutDirectory <新的隔离目录>`。不要覆盖已绑定证据目录。回滚可恢复基线成套安装文件与清单，保留用户模板、配置和旧归档。
