# bearlp 2026.11.20.8 验收记录

基线：2026.11.20.7。当前状态：2026.11.20.8 已成套发布至包根目录，1261 项核心回归与安装包校验通过。

## 本次行为

- 软件显示名称统一为小写 bearlp；新小熊标签 Logo 用于 EXE 原生多尺寸图标、窗口/任务栏、桌面快捷方式、首页和编辑器品牌栏、安装/卸载向导、远程工位网页及 favicon。
- 欢迎页重新布局为开始与最近目录。模板目录就是普通文件夹；最近目录双行显示文件夹名与路径，悬停可查看完整路径。启动不自动打开模板或最近目录；选择目录后才列出 XML，点选文件才打开。
- 已选目录页提供切换目录、新建、导入、模板列表；空目录保留明确提示。未保存取消保留文档和原目录，设置/远程打印入口独立可用。
- 安装生成 bearlp.lnk，目标仍为本安装的 Runtime/LabelPrint.exe，图标取该 EXE 的小熊资源。升级仅迁移精确指向本安装且无参数的旧 LabelPrint.lnk；不同目标、有自定义参数或链接类型异常的旧项不改动。
- 保留内部 LabelPrint 命名空间、可执行文件名、服务/注册表身份、模板格式、API 路由/鉴权头及数据字段，避免改名影响现有调用和升级。

## 菜单异常的复现与修复

20.7 使用鼠标与 Enter 的真实 ToolStrip 消息链均捕获 ContextMenuStrip 的 ObjectDisposedException。证据：diagnostics/directory-home-checks/baseline-verified/。栈为 OnMouseUp/ProcessDialogKey → OnItemClicked → SetVisibleCore → ReparentToDropDownOwnerWindow → Control.CreateHandle。

菜单 Closed 尚在 ToolStrip 调用栈内，不能立即 Dispose。初版延期方案在 Closed 内同时销毁 owner 时又遇到菜单句柄暂不存在，触发同步兜底释放；失败证据保留于 final-all/owner-closed-boundary/，未吞异常或删去断言。

最终 OwnedMenuLifetime 由窗口持有，使用独立 UI 调度控件，并跟踪菜单分发深度。命令与释放都在当前 ToolStrip 消息栈完全退出后执行；即使 Closed/Click 里开启嵌套消息循环也不提前销毁对象。独立调度控件在菜单最终释放后销毁。

diagnostics/directory-home-checks/menu-gate-verified/ 主专项 30/30，通过真实鼠标/键盘返回、12 次取消、重复切页、未保存取消、源编辑器销毁、关闭目录和活动菜单时关闭窗口。三个独立子进程各 2/2，通过 Closed 内 owner.Dispose、DoEvents 在其之前与之后的最坏边界；同步异常与 Application.ThreadException 均 0。此处测试引擎与最终候选字节相同。

## 品牌与安装校验

源 PNG 保留透明背景；ICO 包含 16、24、32、48、64、128、256 七个尺寸。除嵌入资源哈希外，还逐帧比对 EXE 的原生 RT_GROUP_ICON/RT_ICON，避免只替换窗口图片而漏掉资源管理器及快捷方式图标。Shell 在本机 144 DPI 返回 48px 图标，与显式 32px 解码的栅格化不同，因此使用严格的原生各帧字节比对。

安装向导原源缺失，从原 46080 字节 EXE 恢复源码并保存原始反编译基线，见 diagnostics/setup-wizard/RECOVERY.md。原版、恢复基线、品牌版各 17 项原有自检通过，不执行安装或打印。两个正式向导 manifest 与各自原版逐字节一致，保留 requireAdministrator、DPI 与 Common Controls 声明。桌面及卸载快捷方式幂等、旧名迁移和自定义旧项保留均在隔离目录验证。

证据：installer-brand-checks.out、installer-resources.out、setup-bearlp-preview.png、uninstall-bearlp-preview.png，均位于 diagnostics/directory-home-checks/。

StationAgent 品牌静态路由、资源字节一致及异常路径拒绝共 11 项通过，见 agent-brand-final.out。单 EXE 包离线自检、解包/清单、已有目录拒绝、篡改引擎拒绝、ZIP 越界拒绝及未写越界文件共 6 项通过，见 final-bundle-core.out。

## 最终回归

- home-final-gate：19/19，最终 A1D9 引擎，实际 144 DPI。已目检 welcome-native144.png，品牌/目录/主次按钮及双行最近目录完整；另含长路径、最小窗口、空目录与设计入口截图。
- workspace-final-gate：75 主断言 + 5 无参启动子进程 + 4 显式文件子进程，共 84/84。未修改模板/字段/未保存取消等原行为断言，仅适配空列表控件的查找方式。
- workspace-final-gate：四次真实 StationAgent v1/v2 日期/默认日期离线预览共 12/12，无实物打印。
- regression-final-gate：514/514（设计器 197、接口 65、远程客户端 37、图层 162、字段 16、七页切换 37）。字段专项仅适配 bearlp 可见品牌及新版欢迎页的同一顶部行版本入口，不删原功能断言。
- quality-final-repeat：596/596（按钮 522、导航 37、页面 19、渲染 18）。首轮 quality-final-gate 为 595/1，单次 Sidebar Space 激活计数失败；在源码、断言和引擎均不变的独立进程中，buttons 522/522、完整 all 596/596 均通过。保留原始失败日志；未重录渲染基线或删除断言。
- 核心回归合计 1261 项，分项证据见 diagnostics/directory-home-checks/FINAL-RESULTS.md。
- installer-compatibility.out：8/8，保留原厂内码迁移兼容检查和旧引擎哈希限制。

## 最终二进制

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | A1D9B206D14F93BD10FAB1606F855DA7D7825C0825F7686ABB0C7D7307E753F9 |
| StationAgent.exe | 69D16AD0488F433EC8AA063C94E85792B1EC82B11CA368CA35174DF61119199E |
| LabelPrint-Setup.exe | A9E53C443E91C5940F5229EF254FEF9F46805ABE139F0908F3223F946758AB5C |
| LabelPrint-Uninstall.exe | 71468FB5CC44B2F4E76516927823754F0543E83C9BE5D78A2877AAC0D55B1461 |
| Runtime.zip / bearlp-Client-2026.11.20.8.zip | 8CECCD585A11DEB523B1FA1DD7626D4C90E6DA336D32B1F4EA16DF9534AAB5E7 |
| bearlp-Setup-2026.11.20.8.zip | 1E6F56F2D9665A23ED2CFEF93F3D7618AE7D3693DD41592E420089F523E61F26 |
| bearlp-Setup-2026.11.20.8.exe | 15167E8534B77416140E786D1C200EEEB1AF9D35F7ED7A5DB9AE76FF16AB044B |

候选清单 18 项，运行/客户端 ZIP 各 11 项，安装 ZIP 19 项均逐项验证。9 个模板与 20.7 备份逐文件 SHA-256 一致。CatalogEngineHash 已同步到 StationAgent 源并重建；候选 StationAgent --list-templates 成功列出 9 个模板。stage 验证配置不进入发行包。

标准 LabelPrint.csproj 同步声明相同 PNG/ICO 资源、应用图标及 bearlp 产品信息；XML 与资源路径已验证。当前机器没有 .NET SDK，因此未运行 dotnet build；正式发布使用项目既有 Build-LabelPrint.ps1（本机 Roslyn + .NET Framework 4.8 引用），已成功构建并以该二进制完成本页回归。

发布日志见 diagnostics/directory-home-checks/package-publish.out：根目录清单 18 项、运行/客户端 ZIP 各 11 项、安装 ZIP 19 项再次逐项校验通过。根 Runtime/LabelPrint.exe 与 StationAgent.exe 的实际 SHA-256 均与清单、已测试候选一致；发布的 StationAgent 与以隔离配置运行 --list-templates 的二进制逐字节相同（成功列出 9 个模板）。包根未创建工位配置文件。

## 验证边界与回滚

没有执行实际安装/卸载、修改服务/防火墙/公共桌面，也没有提交实物打印。截图与窗口测试使用独立测试进程；偏好、模板、业务数据和快捷方式都在 diagnostics 下隔离。

回滚按 diagnostics/backup-2026.11.20.7-directory-home/ 中清单成套恢复，不单独混用旧引擎和新站端。
