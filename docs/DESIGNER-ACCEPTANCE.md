# 多格式导出与单 EXE 安装包验收记录

2026-11-19，发布版本 2026.11.19.2。下方保留上一版设计器的历史验收记录。

## 导出功能

通用模板和专用模板均使用“导出…”入口，支持 PDF、PNG、LabelPrint XML 与 BarTender BTW。XML 携带内嵌图片，可选择任意目录保存后重新导入编辑；导出不改变当前模板路径或未保存状态。PDF/PNG 继续使用业务值检查、份数与分页逻辑，正式输出拦截设计样值。文件输出采用临时文件完成后替换，失败时保留原目标文件。

BTW 是由本机 BarTender 原生保存的文件，内容采用内嵌整版 PNG，按模板设计样值生成。可在 BarTender 移动或缩放整版；文字、字段和条码不拆成独立可编辑对象，需要在 LabelPrint/XML 修改后重新导出。导出需要本机已安装且可用的 BarTender 12.1 或以上版本；本次在 12.1.1 验证。新建 BarTender 文档可能沿用默认打印机纸张，实际打印前应在 BarTender 核对打印机与耗材尺寸。本次默认 PDF 驱动报告 Letter 纸张，但标签版芯尺寸与原模板一致。

## 已执行检查

最终引擎执行：

~~~powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/designer-checks/Run-Checks.ps1 -Engine diagnostics/export-release/Runtime/LabelPrint.exe -Case all -OutDir diagnostics/export-release/final-verification
~~~

185 项模型/UI 断言及 2 项 CLI 导入检查全部通过，共 187 项、失败 0。覆盖旧模板两档 DPI 基线、新对象与编辑操作，以及新增四格式选择、XML 无业务数据导出、内嵌图片迁移、当前文档状态保持、业务输出保护和原子替换失败恢复。日志为 diagnostics/export-release/final-verification/checks.out 与 checks.err。专用界面的 XML 重开、真实业务数据 PDF/PNG 导出另有验证。

四份 BTW 样本由独立 BarTender 进程重开，核对内嵌数据和版芯尺寸：资产约 60×40 mm、纸箱约 180×80 mm、物料约 66×20 mm、旋转资产约 40×60 mm。结果位于 diagnostics/btw-export-stage/verified/native-reopened。使用 zxing-cpp 对四份内嵌 PNG 和四份 BarTender 重开导出的 PNG 分别验码，8 份图像均匹配预期值。最终发布引擎还单独完成一次资产 BTW 导出，文件为 diagnostics/export-release/final-asset.btw。

## 当前发布文件

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | C17B37E6DDD07A3A2D8F153DB2890AFA3A23E2DF862AF94331751281AC7DB23F |
| StationAgent.exe | 0CF1E20A3F6AA29D2EF7778B777AF5D700AA48363F95D16544063D793E549215 |
| Runtime.zip | 547322A7ADC0434921E2C8A69BE314A551866FDC01548B9549DEAB761AB39BDB |
| LabelPrint-Setup-2026.11.19.2.zip | A3DE1734CA2E0D763B7E836E48AB56476924189B0D921D6B9BBC68DA1FC97ECE |
| LabelPrint-Setup-2026.11.19.2.exe | 491ADD792717B63A41C4D73D9E59B1C6CCCC4125A9839C47DA9D5A8D6BE1795E |

## 单文件封装

新增独立安装 EXE，内嵌上述完整安装 ZIP，启动时核对载荷 SHA-256、ZIP 路径与 17 项文件清单。使用独立临时目录启动原安装向导，向导退出后仅清理本轮目录。原向导继续负责站点配置和桌面快捷方式。

离线六项检查通过：资源完整性、完整解包及清单、重复目标目录拒绝、引擎篡改拒绝、ZIP 路径越界拒绝、越界测试无文件写出。检查脚本为 diagnostics/setup-bundle/BundleChecks.ps1，最终输出目录为 diagnostics/setup-bundle/check-final-19.2-user。

根目录实际交付 EXE 再次通过 --selftest、--verify-only 全量提取和非法参数拒绝，载荷哈希与最终安装 ZIP 一致。记录为 diagnostics/export-release/published-bundle-*.out，提取目录为 diagnostics/export-release/published-bundle-extracted。汇总为 diagnostics/setup-bundle/final-check-summary.json。

安装入口复用了要求管理员权限的原向导，启动测试停在 Windows UAC 授权阶段。当前自动化环境无法操作安全桌面，未确认授权后向导窗口、取消及临时目录清理；该项明确保留人工验收，未绕过 UAC 或执行实际安装。支持 --selftest、--verify-only 新目录、--check-extracted 目录用于无安装验证。

配套运行包、安装 ZIP 和清单已同步到 2026.11.19.2，根目录清单 17 项散件哈希一致。Runtime.zip 仅含引擎、配置与九份顶层模板，安装 ZIP 含这套安装文件及清单。新版 StationAgent 在隔离站点配置下执行 --list-templates，成功返回九份模板。回滚备份位于 diagnostics/backup-2026.11.19.1-export。

## 现场待验

未执行本机正式安装、创建快捷方式或实际打印。单文件安装包复用原安装向导与快捷方式逻辑，实际安装时填写站点等配置。实物纸型、走纸、耗材与扫码设备仍需现场验收；125%/150% 显示缩放尚未实测。

---

# 自助模板设计器历史验收记录

2026-11-19。测试引擎 SHA-256 为 D2A6B7AAD981EFA1433FA3F88A62EDF23E02BB1DF53F675E3C9B59F6B0556749。

## 已执行

执行命令为：

~~~powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/LabelPrint-src/Build-LabelPrint.ps1 -OutDir diagnostics/designer-release/Runtime
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/designer-checks/Run-Checks.ps1 -Engine diagnostics/designer-release/Runtime/LabelPrint.exe -Case all -OutDir diagnostics/designer-release/verification
~~~

发布候选 EXE 共通过 167 项自动检查，其中模型/UI 断言 165 项、CLI 导入检查 2 项，失败数为 0。测试输出、预览图、模板迁移副本、UI 截图与 PDF 位于 diagnostics/designer-release/verification。

- 当前顶层六个既有 XML，含用户新增的 180x80-纸箱贴纸11，在 203/300 DPI 下与旧引擎基线 PNG 的 SHA-256 一致。
- 矩形、横线、竖线、椭圆、框内放条码，条码着墨侵入检测。
- EAN-13 标准与等距数字、错误校验位、Code 128 内置明文，以及明文先于条码的数组顺序。
- 图片实际着墨位置、宽高及边框外像素验证，修复高 DPI 物理缩放回归。图片等比显示、裁剪与单色输出、内嵌图片另目录加载、深克隆、坏数据拒绝。条码之后的不透明白图覆盖应拒绝，全透明图应允许。
- 多行文本及自动缩字，两档 DPI。超框文本拒绝。新增对象 .001/.04 mm 的宽高在两档 DPI 下均按对象 ID 拒绝。
- 可空文本、字段长度与正则格式，条码绑定空值拒绝。
- 模板历史撤销、重做和分支重置。
- UI 实例实际执行组合、对齐、复制粘贴、撤销、重做、锁定与层级处理，置顶后保留属性主对象。新对象通过 CanvasDown/CanvasUp 在指定画布坐标放置，校验坐标及 placementPending 清除。生成固定表格并渲染。
- UI 中填入样值后正式数据获取被拒绝，加载业务 JSON 后来源清除且值恢复为业务数据。
- 三种尺寸向导通过创建按钮生成带初始标题的模板，继续执行 LoadModel、添加文字、保存和重开均通过。
- 三份样板在两档 DPI 下渲染成功。
- PDF 经 PrintService.ExportPdf 输出两页，核对旋转后 MediaBox 为 40×163 mm。
- 包含未知码制的 BarTenderFormat 混合模板被拒绝且未写入目录。桌面原始 Ean13CaptionUngrouped XML 导入成功。

跨模板复制图片与字段定义的追加检查也通过，输出位于 results-copy。

## 基线差异排查

初轮旧引擎记录后，新引擎的标准厂内码 203 DPI 有一次哈希差异，原因未确定。使用同一输入、同一备份旧 EXE 重新记录，再由另一个旧 EXE 进程重复验证，十二项均通过；随后新版相同十二项也通过。旧引擎路径为 diagnostics/backup-2026.11.18.3-designer/Runtime/LabelPrint.exe。baseline-repeat 与 diagnostics/designer-release/verification 留存 PNG 以便复核。该记录使用旧引擎生成，未使用新引擎输出更新基线。

## 人工与现场待验

自动检查调用了与界面命令一致的处理函数，并通过新建向导的创建按钮，但从空白完整手工拖放重建三张标签、所有鼠标手柄、吸附参考线、不同显示缩放，以及实物走纸、Logo 暗度和扫码设备仍需现场验证。Windows 100% 环境下已生成编辑器截图，125%/150% 尚未实测。

离线输出与实物打印分别签收。

## 发布核验

当次发布版本为 2026.11.19.1。发布后的 Runtime/LabelPrint.exe --version 返回该版本及当时目录内的实际程序路径。

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | D2A6B7AAD981EFA1433FA3F88A62EDF23E02BB1DF53F675E3C9B59F6B0556749 |
| StationAgent.exe | 004D68CC43B85632817EF3C519726FC104D27C28A893AD7968ED99D9D3C7EC66 |
| Runtime.zip | 66F9C1A2649BA7D499BF175D8679A904E782FA3525E161F234DA2F145A965043 |
| LabelPrint-Setup-2026.11.19.1.zip | B1A6BB1379A1A2E4AC86A909AFC9795BA4DA0C4622B17F9BB85292C0AC0BEDE3 |

清单内 17 项文件哈希均与散件一致。Runtime.zip 仅含引擎、配置与九份顶层模板，逐项验证与散件相同。安装 ZIP 的全部条目逐项验证，包含配套清单。新版 StationAgent 在隔离配置下执行 --list-templates 成功返回九份模板，包括六份既有模板和三份新增样板。Station 必填字段验证允许可空文字，同时保留条码必填要求，目录仍列出全部业务字段。

独立使用 zxing-cpp 对发布候选引擎生成的图像解码，共 18 项通过。覆盖三份新样板中的 Code 128、EAN-13、QR Code，以及 Code 128 内置明文、EAN-13 标准/等距明文，两档 DPI 均按预期值逐对象匹配。图片实际着墨边界检查同时验证 Logo 的设备像素尺寸，300 DPI 下的图片放大问题已修复。

发布后重复运行六份既有模板两档 DPI 的基线检查，十二项全部通过，结果在 diagnostics/designer-release/post-publish。基线比较只针对预先记录的旧模板，新增样板由 workflows 检查覆盖。

表格首版由可编辑线条和文本组合生成。图片资源内嵌，默认等比显示，提供裁剪与单色阈值。P1 数据批量与流水号按方案后续路线推进。

回滚备份位于 diagnostics/backup-2026.11.18.3-designer，包含旧运行目录、站端、清单及 Runtime.zip。恢复旧套件时使用匹配的旧模板，新增模板可另存保留。
