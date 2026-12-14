# bearlp 备份恢复与一键诊断验收

2026-11-23，已实施并发布2026.11.23.1，基线2026.11.20.11。新增156项专项通过，原有核心回归及发布校验通过。源硬链创建测试受环境限制，原生菜单长循环沿用此前人工复核边界，均未虚报为通过。

## 使用入口与备份范围

首页右上角“维护”、通用及旧固定编辑器“备份与诊断”、模板目录菜单均可打开三页维护窗口。打开窗口不改变当前模板目录、模型、业务输入或未保存状态。

备份页选择当前或另一个模板目录，保存为用户备份ZIP。内容为已保存的第一层XML模板（图片内嵌随文件携带）、最近目录与两种导航顺序偏好，以及可读取的已安装工位连接设置/打印机映射。未保存编辑需先保存；打印历史与自动草稿继续独立保存，不混入该备份。没有模板目录仍可备份可用设置。无法校验的XML保留原始字节并明确标记需复核；不可读或超限文件则报告备份失败，不假报完整成功。

备份包含产品及格式版本、程序版本、UTC时间和每项长度/SHA-256。限制为64MiB压缩、128MiB展开、16MiB单项、1024项；拒绝越界/绝对路径、重复大小写/Unicode规范化冲突、目录/链接条目、未知类型及清单不符。失败保留原有目标ZIP。

## 恢复行为

先选择并完整检查备份，显示模板/需复核XML/偏好/工位设置摘要。恢复绑定检查时的归档SHA-256，检查后换包会拒绝。选择恢复父目录后仅在其中创建新的bearlp-restored-时间戳-唯一标识文件夹，原模板不覆盖，也不自动切换正在编辑的工作区。模板在其templates子目录，可通过“打开恢复目录”或原主界面的“打开模板目录”使用。

“恢复界面偏好”默认不勾选。勾选后只应用备份中实际存在的三个白名单文件；当前偏好先保存到`%LOCALAPPDATA%\LabelPrint\maintenance-rollback\<唯一标识>`。每项原子替换，失败回滚；检测到其它窗口已更改时不盲目覆盖，原偏好快照保留供回退。界面偏好重启生效。

“载入工位设置”仅将白名单参数载入现有接口设置窗口供核对，保持本机当前密钥、安装归属和期望配置哈希。密钥不进入用户备份，跨机器恢复沿用目标机器的密钥。仍需按原“保存并应用”流程处理本机地址/队列、维护确认及Windows管理员授权；载入或取消不会改写配置、监听权限、防火墙或计划任务。尚未安装接收服务时给出安装提示，不创建伪生效配置。

## 一键诊断及隐私范围

点击“一键诊断 → 开始只读诊断”，检查程序版本、文件指纹和发布清单、模板可读性/兼容性、工位配置与本机监听、历史状态计数、草稿数量，以及打印队列的驱动默认DPI/纸型/可打印区域。每项显示正常/警告/失败/未确认及建议。端口存在不等于服务健康，未确认的数值DPI不当作0物理DPI或已匹配纸型，也不把队列状态当成实物出纸。

可能阻塞的驱动能力查询位于自有子进程中，通常限定8秒左右；超时/取消只终止本次自有子进程。无法确认能力时明确未确认，不冻结主界面、不触发打印。报告只做本机静态与能力检查，不发HTTP密钥、不自动修复系统或上传。

“导出脱敏报告”生成仅含report.json和report.txt的ZIP。默认不含接口密钥、业务字段/XML原文、原始异常、完整路径、用户名/主机名或IP/URL；模板与队列用序号和指纹。导出采用collector生成时冻结的投影，之后修改显示DTO也不会把秘密带入报告。报告与用户备份不能在本会话中互相覆盖。

## 验证结果

| 检查 | 结果 | 证据目录（工作区相对路径） |
| --- | --- | --- |
| 备份/校验/新目录恢复/偏好故障回滚/恶意ZIP | 42通过 | diagnostics/maintenance-checks/final-backup |
| 诊断只读/秘密诱饵/冻结导出/真实探针/超时取消 | 39通过 | diagnostics/maintenance-checks/final-diagnostics |
| 三页完整流程、真实三处入口、配置载入、144DPI最小窗口 | 75通过 | diagnostics/maintenance-checks/final-ui2 |
| 上轮草稿恢复完整UI | 71通过 | diagnostics/maintenance-checks/final-regression/history-ui |
| 打印历史/草稿存储及真实异常退出 | 22及21通过 | final-regression/history及draft |
| 模板选择/重命名 | 36通过 | final-regression/management |
| 转场/错误保留文档 | 73通过 | diagnostics/maintenance-checks/remaining-regression/transitions-fixed |
| 目录首页 | 19通过 | remaining-regression/home |
| 模板目录/厂内码/离线v1/v2 | 75及12通过 | remaining-regression/workspace |
| 原设计器/设置/远程/图层/字段/页面 | 514通过（含CLI检查） | remaining-regression/core |
| 界面质量/导航/输出 | 596通过 | remaining-regression/quality |
| HTTP边界 | 11通过 | remaining-regression/http-boundary |
| 实际9模板 × 203/300 DPI新旧输出 | 18逐像素一致 | diagnostics/maintenance-checks/final-pixels |
| 最终安装封装/篡改/ZIP越界 | 6通过 | diagnostics/maintenance-checks/final-bundle |
| 散件/运行ZIP/安装ZIP/站端目录 | 18清单项、11运行ZIP项、19安装ZIP项、9模板核验通过 | diagnostics/maintenance-release/final-verification.json及catalog-final.out |

核心回归沿用已核验的不可变旧模板目录，未改用户模板或重录图像基线。新旧输出比较明确分别加载20.11旧引擎和23.1新引擎，在独立AppDomain、同一进程条件下逐像素比较。

已目检final-ui2中的backup-minimum-native144.png、restore-completed-native144.png和diagnosis-native144.png，三页文字/按钮/结果均可读取。截图使用专项隔离数据，含一个故意损坏的XML以验证需复核提示，不代表用户模板损坏。

## 边界与诊断记录

- 源硬链fixture创建被环境拒绝（Win32=5），明确记SKIP；源普通文件/硬链拒绝代码仍启用，ZIP符号链接拒绝已真实验证，不将未执行项算通过。
- 首轮UI的未安装提示原生按钮匹配、旧转场测试的错误提示BM_CLICK未关闭导致超时。仅修改测试helper，对本测试PID/UI线程可见的真实原生弹窗发送对应WM_COMMAND按钮消息，保留真实弹窗观察/取消不写配置/载入失败保留文档等断言。生产对话框和错误处理没有为测试改动，原失败日志保留。
- 原生菜单长循环受桌面抢焦影响的旧版与新版对照证据见上轮HISTORY-DRAFT-ACCEPTANCE.md；本轮不将其宣称已现场签收。新维护入口通过首页及两种编辑器真实按钮的打开/关闭、文档保持专项。
- 未执行真实安装UAC、工位系统设置应用或实物打印。工位设置只载入隔离fixture并取消，驱动查询和站端预览均只读；生产机器安装/应用以及走纸扫码仍需现场核验。

## 交付与回滚

根目录Runtime/LabelPrint.exe、StationAgent.exe、清单和Runtime.zip已成套更新，提供bearlp-Client-2026.11.23.1.zip、bearlp-Setup-2026.11.23.1.zip及bearlp-Setup-2026.11.23.1.exe。安装卸载脚本及向导、当前九张模板（含已修改SAMPLEF与测试1）保持基线实际字节不变。

- 引擎SHA-256：`F3600003F4458B9D347455581C09D63B6D8DEF726E6628868C6BA6B23AE8CD48`
- StationAgent SHA-256：`E12D34ABBA59D80DB9EB99DEAA5696AC0619566F2954E79DF0F374541BD92A23`

20.11成套快照在diagnostics/backup-2026.11.20.11-maintenance，回滚程序时保留用户备份、历史、草稿与偏好回滚目录。