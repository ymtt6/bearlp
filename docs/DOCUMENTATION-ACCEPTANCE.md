# bearlp 固定文档中心验收

2026-11-25，已发布 **2026.11.25.1**，基线 2026.11.24.1。

软件首页、模板目录页左下角，以及通用 / 旧固定编辑器的侧栏底部均有固定“文档中心”。入口不参与导航拖拽排序，独立模态阅读不会切换当前模板、保存设计或清空业务值。两份文档嵌入 EXE，便携客户端和安装版均无需额外文件或网络。

## 文档与阅读功能

- 操作手册：19 章，覆盖快速开始、模板目录 / 新建 / 导入 / 保存 / 重命名、业务录入、四种字段类型、默认值、设计与图层、业务规则、纸张与拼版、单条 / Excel / CSV 批量、导出、打印机中心与浓度 / 校准、远程、接口设置、历史、草稿、备份诊断和常见问题。
- 接口文档：14 章，按当前 StationAgent / 引擎源码核对 v2 路由、认证、参数、响应、字段类型、模板哈希、幂等与补打、作业状态、错误、PowerShell / curl、旧兼容接口和 CLI。
- 阅读器：文档切换、章节跳转、不区分大小写的“查找下一个”与末尾环回、选择文本、复制全文、关闭 / Esc。正文只读，不加载外部链接。

正文唯一来源为 `diagnostics/LabelPrint-src/help/user-manual.txt` 和 `api-reference.txt`。PowerShell / MSBuild 两种构建配置使用同名嵌入资源，已核对已发布 EXE 内资源与正文源文件 SHA-256 完全一致。

明确记录：示例值可输出；覆盖 / 静区提示不自动禁止输出；业务数量与打印份数分离；数字 / 日期外部字段也用字符串；preview 是设计渲染，不代替驱动预检；远程默认日期跨午夜可能改变；补打请求键 `reason`，查询键 `reprintReason`；结果不明不得自动换 ID 重发。未将历史待实施计划描述为已有功能。

## 验收结果

| 检查 | 结果 | 证据目录（diagnostics/documentation-checks/ 下） |
| --- | --- | --- |
| 文档专项 | 86 通过，真实 144 DPI | ui-final3 |
| 原底部工具栏与动作 | 39 通过 | footer-final |
| 原按钮 / 导航 / DPI / 页面 / 渲染质量 | 596 通过 | quality-final |
| 原首页与目录 | 19 通过 | home-final |
| 实际 9 模板 × 203 / 300 DPI | 18 张新旧逐像素一致 | pixels-final |
| 安装封装离线验证 | 6 项通过 | bundle-final |
| 新 Agent --list-templates | 返回 9 模板，目录哈希校验通过 | final-verification.json 的 CatalogLog |

专项验证了首页、目录、两种编辑器的真实按钮打开；普通及最小阅读窗口控件不裁剪；关键词命中 / 下一处 / 不存在 / 环回；章节定位、文档切换、Esc；未保存模板、业务值、活动页和导航顺序保留。高 DPI 缩窗时 TableLayoutPanel 默认 AutoSize 行列引起的裁切已通过显式 Percent 行列和足够工具栏高度修复。实际最小主窗口为 1639 × 1022，阅读窗口最小约 1170 × 780（144 DPI）。

早期系统剪贴板读写受宿主权限及共享状态影响，已实际观察到程序显示“剪贴板暂时不可用，请稍后重试”，且阅读窗口继续可用。最终检查确认复制入口和原生文本选择可用，未再改写用户共享剪贴板；成功复制全文的系统往返未作为自动验收通过项。此边界保留在最终报告中。

截图均针对自有窗口绘制：阅读器用 PrintWindow 保留原生 RichEdit 正文，主窗口用 DrawToBitmap。最终截图已目检，正文、目录、查找、关闭及左下角入口清晰可见。见 `ui-final3/document-0-minimum.png`、`document-1-minimum.png`、`home-minimum.png`、`editor-minimum.png`。

## 构建、发布与复验

主要命令：

```powershell
pwsh -File diagnostics/LabelPrint-src/Build-LabelPrint.ps1 -OutDir diagnostics/documentation-release/Runtime
pwsh -File diagnostics/documentation-checks/Run-DocumentationChecks.ps1 -Engine diagnostics/documentation-release/Runtime/LabelPrint.exe -OutDir <全新结果目录>
pwsh -File diagnostics/ui-quality-checks/Run-QualityChecks.ps1 -Engine diagnostics/documentation-release/Runtime/LabelPrint.exe -OutDir <全新结果目录> -Case all
pwsh -File diagnostics/footer-layout-checks/Run-FooterLayoutChecks.ps1 -Engine diagnostics/documentation-release/Runtime/LabelPrint.exe -OutDir <全新结果目录>
pwsh -File diagnostics/directory-home-checks/Run-HomeChecks.ps1 -Engine diagnostics/documentation-release/Runtime/LabelPrint.exe -OutDir <全新结果目录> -Case home
powershell -File diagnostics/station-agent/Build-Agent.ps1 -OutDir diagnostics/documentation-release
pwsh -File diagnostics/documentation-checks/Package-Release.ps1
pwsh -File diagnostics/setup-bundle/BundleChecks.ps1 -Bundle diagnostics/documentation-release/bearlp-Setup-2026.11.25.1.exe -OutDir <全新结果目录>
pwsh -File diagnostics/documentation-checks/Verify-Release.ps1
pwsh -File diagnostics/documentation-checks/Package-Release.ps1 -Publish
pwsh -File diagnostics/documentation-checks/Verify-Release.ps1 -Published
```

新引擎最终 SHA-256 已写入 CatalogEngineHash，配套 Agent 已重建。实际磁盘、19 项清单、Runtime ZIP / Client ZIP 各 12 项、安装 ZIP 20 项及安装 EXE 内嵌载荷一致；9 份用户模板保留原字节。已发布文件复验通过，机器可读报告为 `diagnostics/documentation-release/final-verification.json`。

引擎 SHA-256：`921A130E9E01130A0E1029D68E9D596B4039947F0BDBCECEF8FC2875609DAA01`。

StationAgent SHA-256：`F4EA55D7D48F0B00098D0CC0304C6D08B110BE3F5106DAE9BE385A640049D82D`。

交付：根目录 `Runtime/LabelPrint.exe`、`StationAgent.exe`、`Runtime.zip`、`bearlp-Client-2026.11.25.1.zip`、`bearlp-Setup-2026.11.25.1.zip`、`bearlp-Setup-2026.11.25.1.exe`。没有安装系统服务、修改驱动 / 防火墙或提交实物打印。

回滚使用 `diagnostics/backup-2026.11.24.1-documentation/` 的成套散件和归档，保留用户模板、草稿、历史及连接配置。旧版发行包保留。
