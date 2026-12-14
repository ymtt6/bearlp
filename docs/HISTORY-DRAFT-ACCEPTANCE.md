# bearlp 统一打印历史与自动草稿恢复验收

2026-11-23验收并发布，版本2026.11.20.11，开发基线2026.11.20.10。新功能114项专项通过，原核心回归与发布校验通过；原生菜单长循环的焦点环境限制单列，不声称该项已签收。

## 已交付及使用

首页顶部、通用编辑器预览工具行、旧固定编辑器底部、模板目录菜单与远程窗口均提供打印历史入口。可按模板/队列/作业ID搜索，按来源及状态筛选，查看时间、数量、模板快照指纹和数据指纹。覆盖本地、命令行及测试卡的实际PrintService调用，以及当前用户桌面远程发送；旧remote-jobs.json近期记录会幂等导入。预览及文件导出不产生打印记录。远程记录可打开原ID查询，重新连接时输入密钥，不从历史自动重发。不承诺跨用户、网页或所有工位的集中历史。

历史区分入队前失败、发送阶段结果不明、Windows队列已接收、队列报告完成和工位已记录的实物确认；接收/队列完成均不等于实物出纸。数量注明输入记录/请求份数，不能直接当作拼版后的物理枚数。历史只保存指纹和必要摘要，不保存原始业务字段、接口密钥或原始异常载荷。历史IO失败不改变打印已成功返回值、不触发重发，并提供状态提示。

正常GUI启动后，每2秒保存已提交到编辑模型的模板修改、业务输入、示例来源、份数；旧固定模板还保留递增开关与步长。模板图片随XML快照携带。异常退出后启动可选择恢复、丢弃或稍后，也可手动点“恢复草稿”。正在其它进程编辑的会话不会被当成退出草稿。模板未保存和仅业务输入变更均可恢复；取消离开保留恢复点，正常离开/明确放弃清理当前稿，手动保存模板后独立业务输入仍保留草稿。

恢复一律打开未保存副本，并使用用户可写的恢复目录，避免原目录只读/缺失造成无法另存。原稿不自动覆盖，恢复不打印；新恢复点落盘成功后才移除旧退出记录。损坏稿隔离保留，其余稿仍可读。

用户数据目录：

- 历史：`%LOCALAPPDATA%\LabelPrint\print-history`
- 自动草稿：`%LOCALAPPDATA%\LabelPrint\drafts`
- 恢复副本另存目录：`%LOCALAPPDATA%\LabelPrint\RecoveredTemplates`

## 验证结果

| 检查 | 最终结果 | 证据（工作区相对路径） |
| --- | --- | --- |
| 历史存储/并发/旧记录迁移/IO失败与脱敏 | 22通过 | diagnostics/history-draft-checks/final-history-v2 |
| 草稿持久化/隔离/坏稿/真实子进程强制结束 | 21通过 | diagnostics/history-draft-checks/final-draft-v2 |
| 完整界面与两种编辑器恢复流程，真实144DPI | 71通过 | diagnostics/history-draft-checks/final-integrated-v7 |
| 设计器、设置、远程、图层及兼容、字段、页面 | 514通过（含CLI拒绝检查） | diagnostics/history-draft-checks/final-core-v2 |
| 按钮/导航/布局/输出质量 | 596通过 | diagnostics/history-draft-checks/final-quality |
| 模板选择与重命名 | 36通过 | diagnostics/history-draft-checks/final-regression-v2/management |
| 转场/目录首页 | 73及19通过 | diagnostics/history-draft-checks/final-regression-v2-reg/transitions及home |
| 模板目录/示例客户兼容/启动 | 75通过 | diagnostics/history-draft-checks/final-workspace-v3 |
| 新站端v1/v2离线预览 | 12通过 | 同上date-contract相关文件 |
| HTTP客户端边界 | 11通过 | diagnostics/history-draft-checks/final-boundary |
| 当前9模板 × 203/300DPI新旧像素比较 | 18通过 | diagnostics/history-draft-checks/final-side-by-side4 |
| 最终安装封装完整性/篡改/路径越界 | 6通过 | diagnostics/history-draft-checks/final-bundle-v2 |
| 最终清单/归档/站端目录 | 18清单项、11运行ZIP项、19安装ZIP项、9模板全部核验 | diagnostics/history-draft-release/final-verification.json及catalog-final.out |

界面专项实际验证：前导零、未完成日期/文本、图片、示例来源、份数、步长、取消保留稿、异常释放后发现稿、源目录缺失、恢复目录可写、保存后仍保留业务输入，以及新旧草稿交接。最终截图包括restored-draft-copy.png、legacy-restored-raw-inputs.png、missing-source-recovery-warning.png及首页/历史窗口。

## 诊断与验证边界

- 当前用户SAMPLEF已修改，原“自助-物料标签”已改为“测试1”。开工时保留实际9模板快照；交付未覆盖任何这些修改。旧像素基线使用20.10原发布Runtime.zip提取、逐项对照原manifest核验的不可变模板，通过测试专用LABELPRINT_BASELINE_TEMPLATE_DIR显式指定，不修改用户模板和原hash基线。
- 首轮跨进程比较出现3个文字边缘像素差异，首次设计器检查另有3项hash不匹配，原日志全部保留；未改绘图/模板模型源码、未重录基线。旧20.10独立基线12/12与新版完整设计器重跑均通过，最终以两个独立AppDomain确认加载准确旧/新EXE、在同一进程比较当前9模板两档DPI，18/18逐像素相同。不同进程/显示环境的文字栅格差异不作为改变基线的理由。
- 原生菜单长循环未签收：早期有30项行为断言通过但runner退出失败，随后补实际exit.json证据并严格保留失败。定向审查确认菜单打开前自有原生激活/前台/焦点均正确，循环期间前台切到外部Shell_TrayWnd，导致AppFocusChange关闭；旧20.10在同环境也无法稳定取得前台。新旧证据分别为final-menus-v6、old-menu-environment-audit。没有关AutoClose、吞掉异常或改生产菜单生命周期来通过检查；该原生长循环交互留待稳定桌面人工复核。
- Workspace测试缺失目录的原生OK弹窗曾因BM_CLICK未结束超时，测试helper改为仅向本UI线程的预期原生弹窗发送对应WM_COMMAND；保留原状态与取消断言，最终75项及离线12项通过。菜单runner新增自有进程句柄/真实退出码证据，null或非零仍失败。
- 本轮没有安装系统服务、改防火墙或提交实物打印。安装封装仅离线检查；客户机UAC安装、实际队列/走纸/扫码仍需现场核验。Windows接收与实物出纸的区别继续保持。

## 交付与回滚

根目录及Runtime已更新，提供bearlp-Client-2026.11.20.11.zip、bearlp-Setup-2026.11.20.11.zip和bearlp-Setup-2026.11.20.11.exe。模板按开工实际快照9项保留。安装/卸载向导及脚本沿用已验证版本，不执行现场安装。

- Runtime/LabelPrint.exe SHA-256：`3058EB52BE3CDAAE1B302A79BF358EECE4A899EB1E779F6316D50EBB1F47558A`
- StationAgent.exe SHA-256：`99A91C3AAD082CE39FD86E96EE975B42569E02ED97D6A68A0751DC405ACB63AD`

回滚快照在diagnostics/backup-2026.11.20.10-history-draft。original-release-manifest.json与旧归档保留原发布状态，交付清单及散件记录开工实际模板状态；恢复用户工作目录应使用实际快照散件，不能用旧归档覆盖用户已编辑模板。回滚应用时保留用户历史与草稿。