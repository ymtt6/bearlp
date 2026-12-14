# bearlp 2026.11.20.10 模板选择与重命名验收

基线：2026.11.20.9。状态：2026.11.20.10 已成套发布至包根目录；1459项核心检查、封装及发布校验通过。

## 选择稳定与页面行为

真实144DPI窗口中，用原生鼠标消息选择20.9列表项，记录到一次LB_RESETCONTENT、35次LB_ADDSTRING、两次SelectedIndexChanged，模板库0切到业务数据1，同时启动整页淡化；结束后750ms没有继续WM_PAINT。证据位于 diagnostics/template-management-checks/baseline-verified-20.9/。复现的是列表重建、跳页和转场叠加的短闪，没有认定存在持续计时器刷新循环。

20.10的SetCurrentTemplate对比当前有效路径序列；集合未变时保留原TemplateFile实例，只在选中项实际不同才同步。真正新增/删除/重命名时更新列表并保留可用的滚动位置；选择处理防重入，取消切换恢复原高亮。重复原生点击允许Windows发出SelectedIndexChanged通知，但不会再次加载模型、构造字段或重置列表。

LoadModel保持当前section及designView，首次从目录打开显式进入模板库。同一编辑器切模板不再整页截图/淡化，目录进入编辑器及返回目录保留短转场。没有修改ThemeListBox绘图：现有证据支持修列表更新与导航，未以重画掩盖重载问题。

最终新增专项中，单次选择LB_RESETCONTENT=0、LB_ADDSTRING=0、SelectedIndexChanged=1，十个业务字段只构造一轮20个标签/输入控件，视图保持模板库，未产生整页overlay；重复选择、hover及后台纸型摘要完成均不重载。

## 重命名

模板列表新增“重命名”按钮及F2对话框，默认填入文件名，提示新名称同时作为API模板编码。错误在原对话框内显示，用户可修改或取消；不静默覆盖已有文件。没有增加额外审批步骤。

后端RenameTemplate更新文件名与已保存GenericLayout.Name，保持其它XML内容的语义。目录、原文件、prepared文件使用经核验的原生句柄：同目录准备完整XML并flush，原件暂存，prepared以不覆盖方式提交新名；原件的可撤销删除标记在UI回调之前完成，成功后只关闭句柄。回调失败清除我们持有的prepared精确对象并恢复原路径/原字节。普通用户目录同名示例客户模板可改名，真实内置工位的固定v1模板继续使用原保护。

主窗口回调只就地更改身份，不重新加载正在编辑的模型。path、窗口标题、模板名称与历史名称同步；对象、字段值、示例来源、dirty标志、预览实例、history实例及游标保留。Undo/Redo不会恢复旧文件身份，后续保存写入新路径。回调异常会恢复文档身份与历史名称，磁盘事务同时回滚。

## 已通过专项

- release-final/management：36/36，真实鼠标选择、F2取消/确认、首开模板库、保留属性页/designView、重复选择不重载、活动/非活动及大小写改名、dirty对象与字段保留、Undo/Redo身份、冲突/保留名、一次TextChanged观察器抛错的磁盘+文档+历史回滚、保存新路径、重开与预览像素一致。
- panel：13/13，20次SetCurrent仍无Native reset/add，列表实例与TopIndex不变、取消恢复、真实新增、重命名不触发Load、回调失败恢复。
- rename-core/results-final及results-long-detail：50/50，中文/精确no-op/大小写、无效名/重名/目录外/锁定/只读/硬链接/junction拒绝、旧v1保护、回调失败原字节及原显示名回滚、legacy原字节保持、203/300DPI渲染一致、长目标名被拒并完整回滚。
- 新版站端品牌资源11项、单EXE封装6项离线检查通过。站端--list-templates成功校验新引擎并列出9模板。

最终整套：release-final/previous-regression的转场73/首页19，短路径r/menus36、r/workspace84+offline12、r/regression514，q-final596全部通过；加management36、工人26、文件重命名core50及panel13，共1459项。

原长结果路径令两个菜单子进程夹具保存临时XML超出.NET路径上限，Typed Probe记录实际PathTooLongException（最终XML228字符，替换用临时名267字符）。生产/菜单断言不改，以短结果路径重跑36项全部通过。

Quality首轮595/1为Plain focused=False/cue=True/diff0，独立buttons522/522自然通过。随后仅在QualityChecks加自有host/button取得真实Focus的1秒有界前置条件，获取失败仍抛错，像素/Space/Enter断言不变；最终q-final596/596通过，18次Focus均一次成功且native handle匹配。未修改Theme生产绘制或重录基线，原失败证据保留。

全部证据位于 diagnostics/template-management-checks/。已目检release-final/management/rename-confirm-dialog.png与renamed-library-native144.png，中文提示/按钮完整、列表与标题新名一致、编辑后的预览保持。

旧转场检查仅将“同编辑器整页fade”过时断言改为“无overlay且目标已更新”，保留目录进入/返回的真实中间帧。旧Workspace业务字段检查前显式导航业务页，继续原字段断言；不重录渲染基线。

## 二进制与包

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | 2DA5ACBC56C4A56406DAFC3F6B9F4D050C670E1C71C9C1D553203DE8F2ED9A5B |
| StationAgent.exe | B810B1D5B7225807F435FEB3A640D07B7AFCC06D06A3D086204634D11E14F807 |
| Runtime.zip / bearlp-Client-2026.11.20.10.zip | 813A07AF0DDEB9D01496128AFDE4B65086F6F867B709841F2D95A70692C7296F |
| bearlp-Setup-2026.11.20.10.zip | 44971B71ACF9D4D9F2FF940FFDC2E6A75FEF00D172DDDDE0B94508D13B6840C5 |
| bearlp-Setup-2026.11.20.10.exe | B70EB9EB997AC2BE02C8B990D9A1DEB3438C2A22085CB3979B1115B5A691BDB6 |

候选清单18项、运行/客户端ZIP各11项、安装ZIP19项逐项核验；9个运行模板原SHA不变。CatalogEngineHash已同步并重建StationAgent。安装/卸载向导与安装脚本沿用上一版，验证配置不进入发行包。

发布日志package-publish.out再次核对根清单18项、ZIP11/11/19项；根两个EXE与清单及已测试候选一致，发布站端与成功执行--list-templates的候选逐字节一致。根未创建工位配置文件。

## 验证边界及恢复

所有改名只作用于隔离夹具，没有更名用户运行目录中的9个模板，没有安装服务或提交实物打印。模板改名会改变API编码，用户需同步使用新编码；程序不会自动改写外部系统配置。

若外部进程恰好在事务腾出原名的瞬间抢建同名文件，恢复绝不覆盖该外部文件：原件保留于备份，错误显示其路径；prepared对象被精确清理。该竞争边界已实测并记录于rename-core/README.md。正常冲突、锁定、只读、回调失败均完整恢复原路径。

回滚整套软件使用 diagnostics/backup-2026.11.20.9-template-management/；用户自行确认的新模板文件名不由软件版本回滚自动撤销。
