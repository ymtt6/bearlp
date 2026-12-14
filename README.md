<p align="center">
  <img src="docs/assets/logo-512.png" width="170" alt="BearLp logo">
</p>

<h1 align="center">BearLp</h1>

<p align="center">
  BearLp —— Windows 标签打印系统：本机设计模板与出纸，也能把打印任务从远程电脑或业务服务器派到指定工位
</p>

<p align="center">
  <img alt=".NET Framework" src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10.0-512BD4">
  <img alt="Platform" src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4">
  <img alt="License" src="https://img.shields.io/badge/License-Non--Commercial-red">
  <a href="https://github.com/ymtt6/bearlp/releases/latest"><img alt="Download" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD-%E6%9C%80%E6%96%B0%E7%89%88-2F6BFF"></a>
</p>

> A Windows label printing stack: template designer, barcode/label engine, station agent with an HTTP print API,
> and a remote print queue (ASP.NET Core + connector). Source is published for learning, research and secondary
> development under a non-commercial license; commercial use requires a separate license.

## 这是什么

一套可以把标签打印从"每台电脑各装一份、各连一台打印机"变成"设计端随便放、出纸集中在工位"的完整实现：

- **设计端**：Windows 桌面程序，拖坐标画模板、贴条码、填字段、批量导入数据、预览后出纸。
- **工位端**：一台连着标签打印机的电脑跑工位代理，暴露本机 HTTP 接口；别的电脑或业务系统把任务推过来出纸。
- **远程队列**：可选部署的 Portal 服务 + 连接器，做作业排队、权限、预览审批、租约与回执，适合多工位多站点。

四个可执行件全部是自包含的：打印引擎与两个向导是 .NET Framework 4.8，队列与连接器是 .NET 10，都不需要装运行时以外的组件。

## 功能

### 模板设计

- 毫米坐标画布，文本框、图片、横线/竖线、矩形、椭圆、表格自由摆放，支持图层、层级与对齐参考。
- 点选元素改属性（位置、尺寸、字号、行距、字间距、基线、旋转、换行/自动压缩/自动缩放）。
- 模板以 XML 保存，一个模板一个文件，进版本库、发给别人、拿记事本改都行。
- 模板列表、重命名、编辑历史、草稿恢复（崩溃或误关后能捡回未保存内容）。
- 模板导出与面板模板导入；兼容导入 BarTender 的 `.btw` / `.btw` XML，把现有模板迁过来。
- 售后专用布局（二维码 + 明细行的固定版式）与通用布局二选一，互斥校验。

### 条码与二维码

| 类型 | 说明 |
| --- | --- |
| Code 128 | 自研编码器，B/C 码集自动切换，含校验位与停止符，可显示码下明文 |
| EAN-13 / EAN-8 / UPC-A | 校验位规范化，码下数字等距排列可选 |
| Code 39 | 上限 80 字符，不做大小写自动改写 |
| ITF-14 | 包装箱用，带承载框，校验位自动补 |
| GS1-128 / GS1 DataMatrix | 括号 AI 输入（如 `(01)04006381333931(17)271231(10)LOT01`），校验 AI 长度、数字约束与日期合法性，明文与编码数据分离 |
| QR 二维码 | 自研编码器，四种尺寸/静区口径（墨迹原点、墨迹+静区、外框、设计墨迹原点） |
| Data Matrix | 经 ZXing.Net，方形符号 |

线性码按模块宽度排布，尺寸不足会明确报错而不是印出扫不出来的码；静区（quiet zone）与售后二维码禁区参与版面校验。

### 数据与批量

- 批量打印支持 `.xlsx` 与 `.csv`；CSV 自动识别 UTF-8 / UTF-16 / UTF-32 BOM 与 GB18030，也能手动指定编码。
- 含宏工作簿会被拦下并要求另存为普通 `.xlsx`，避免把宏带进产线。
- 批量计划先算行数、校验每行字段，再一次性提交，失败行单独列出。
- 类型化字段：字段有类型（文本/数字/日期/GS1 元素），输入就校验，非法值不进打印队列。
- 业务规则：可给模板挂规则对话框，约束字段组合（例如某型号必填某字段）。

### 打印与设备

- 打印中心：管理逻辑打印机到 Windows 队列的映射、驱动 DPI、纸型匹配、校准。
- 打印校准可输出校准页，按实际出纸修正偏移与缩放，结果按档案保存复用。
- 打印历史：任务、时间、模板、字段、结果、回执，可重打与追溯。
- 打印前预览按真实 DPI 渲染，预览与出纸走同一套渲染代码。
- 智能布局：给定纸宽与元素集合自动排布；配合静区覆盖层看飞边与禁区。
- 多语言界面（简体中文 / English），切换后下次启动生效。

### 远程打印

- 工位代理内置网页与 HTTP 接口，工位地址形如 `http://192.168.1.50:18190/`，请求头带 `X-bearlp-Key`。
- 发送方白名单：工位设置里限定允许调用它的 IPv4，只放行业务服务器或指定电脑。
- 远程打印对话框：连工位 → 拉取该工位的打印机与模板 → 填数据 → 取远端预览 → 核对后提交。
- 只用浏览器也能打：直接访问工位地址，不装任何客户端。
- 可选 Portal 队列：操作员网页登录、作业排队、预览审批、设备心跳、作业租约、重打、站点/设备密钥轮换与吊销。
- 连接器常驻进程：从 Portal 领作业 → 调工位接口出纸 → 回写事件与回执，出纸结果不确定时标记为"待核对"而不是当成成功。

### 交付与运维

- 一个安装包选角色装两台电脑：打印工位（连打印机）或远程电脑（只发送）。见 [docs/INSTALL-ROLES.md](docs/INSTALL-ROLES.md)。
- 自解包安装程序：把运行包与脚本封进单个 exe，解包前校验 SHA-256。
- 更新走同角色同目录覆盖，保留密钥、模板、端口、任务回执；切换角色必须用独立目录。
- 卸载可保留本地模板与用户数据；打印工位的任务与防火墙规则单独处理。
- 维护工具：配置备份与还原、打印引擎/驱动自检、诊断报告。
- 交付清单与哈希：`package-manifest.json` 记录每个交付文件的 SHA-256，工位代理启动时校验引擎哈希。

## 架构

```
图形界面 / 浏览器                业务系统
      │                            │
      │ 直接打印                    │ HTTP（X-bearlp-Key）
      ▼                            ▼
 bearlp.exe  ────────────►  StationAgent.exe（工位，:18190）
 打印引擎                    ├─ 校验调用方 IPv4
 ├─ 模板 XML 解析             ├─ 取模板 / 预览 / 提交打印
 ├─ 条码编码（自研+ZXing）    ├─ 调 bearlp.exe 出纸
 ├─ GDI+ 按 DPI 渲染          └─ 任务回执
 └─ 打印机队列
                                   ▲
                                   │ 领作业 / 回执
                              bearlp.Connector
                                   │
                                   ▼
                              bearlp.Portal（可选）
                               作业队列 · 预览审批 · 权限 · 站点与设备
```

| 部分 | 源码 | 技术栈 |
| --- | --- | --- |
| 打印引擎 `bearlp.exe` | [diagnostics/bearlp-src](diagnostics/bearlp-src) | .NET Framework 4.8 / WinForms / GDI+ |
| 工位代理 `StationAgent.exe` | [diagnostics/station-agent](diagnostics/station-agent) | C# 5 / HttpListener，资源内嵌 |
| 工位网页 | [diagnostics/station-web](diagnostics/station-web) | 原生 HTML/CSS/JS |
| 安装向导 `bearlp-Setup.exe` | [diagnostics/setup-wizard](diagnostics/setup-wizard) | WinForms 单文件 |
| 卸载向导 `bearlp-Uninstall.exe` | [diagnostics/uninstall-wizard](diagnostics/uninstall-wizard) | WinForms 单文件 |
| 自解包程序 | [diagnostics/setup-bundle](diagnostics/setup-bundle) | 内嵌 zip + 哈希校验 |
| 远程队列 | [src/bearlp.Portal](src/bearlp.Portal) | ASP.NET Core `net10.0` / Razor Pages / Npgsql |
| 连接器 | [src/bearlp.Connector](src/bearlp.Connector) | `net10.0` 控制台常驻 |

安装脚本：`Install-Station.ps1`（安装包入口，选角色、复制运行包、注册接收）、`Configure-Station.ps1`（改已装工位配置）、`Uninstall-Station.ps1`（卸载）。

## 目录

```
.
├─ Install-Station.ps1        安装入口：选用途、复制运行包、注册接收
├─ Configure-Station.ps1      已安装工位的配置改写
├─ Uninstall-Station.ps1      卸载（可保留模板与用户数据）
├─ package-manifest.json      交付文件清单与 SHA-256
├─ AGENTS.md                  交付前的哈希与校验约定
├─ 先读我.txt                 安装选择、源码位置、编译命令速查
├─ Runtime/                   运行包：标签模板与第三方声明
├─ src/                       Portal 与连接器源码
├─ diagnostics/               引擎、代理、向导、打包器源码与检查脚本
└─ docs/                      方案、验收记录、接口文档
```

## 快速开始

**只想用**：到 [Releases](https://github.com/ymtt6/bearlp/releases/latest) 下载 `bearlp-Setup-<版本>.exe`，运行后第一步选这台电脑的用途（打印电脑 / 远程电脑）。

**想编译**：

```powershell
# 打印引擎（PowerShell 7，用 Roslyn 直接编译）
pwsh -File diagnostics/bearlp-src/Build-bearlp.ps1 -OutDir diagnostics/bearlp-src/app

# 工位代理（内嵌 station-web 与品牌资源）
pwsh -File diagnostics/station-agent/Build-Agent.ps1 -OutDir <输出目录>

# 安装 / 卸载向导
pwsh -File diagnostics/setup-wizard/Build-SetupWizard.ps1 -OutDir <输出目录>
pwsh -File diagnostics/uninstall-wizard/Build-UninstallWizard.ps1 -OutDir <输出目录>

# 自解包安装程序
pwsh -File diagnostics/setup-bundle/Build-Bundle.ps1 -PackageZip <安装包 zip> -Version 2026.12.3.2 -OutFile <输出 exe>

# 远程队列与连接器
dotnet build src/bearlp.Portal -c Release
dotnet build src/bearlp.Connector -c Release
```

编译依赖：Windows 10/11、.NET Framework 4.8（引擎与向导用系统自带 `csc`）、PowerShell 7（引擎编译）、.NET 10 SDK（Portal / Connector）。

**跑 Portal**：配置全部走环境变量，源码里不放站点、密钥和数据库地址。

| 变量 | 作用 |
| --- | --- |
| `PORTAL_DB` | PostgreSQL 连接串；不填则用文件存储 |
| `PORTAL_DATA_DIR` | 文件存储目录 |
| `PORTAL_OPERATORS` | 操作员数组（用户、密码、角色、可见站点） |
| `PORTAL_DEVICES` | 站点与设备数组（含设备密钥哈希种子、可打印模板） |
| `PORTAL_JOB_TTL_MINUTES` | 作业有效期，默认 120 |
| `PORTAL_CLAIM_TTL_SECONDS` | 领取租约秒数，默认 90 |
| `PORTAL_PREVIEW_TTL_SECONDS` | 预览有效期，默认 180 |
| `PORTAL_STATION_ONLINE_SECONDS` | 工位在线判定窗口，默认 90 |

未注入 `PORTAL_OPERATORS` 时会启用试点账号，正式部署必须覆盖。

## 二次开发指引

几个好上手的切入点：

| 想做的事 | 从哪看起 |
| --- | --- |
| 加一种条码 | `diagnostics/bearlp-src/GenericLabelLayout.cs` 的 `GenericObjectType` 枚举、`ExtendedBarcode.cs`（编码）、`ExtendedBarcodeSupport.cs`（分发）、`GenericEditorCommands.cs`（插入菜单）、`LabelRenderer.cs`（落版） |
| 改模板 XML 结构 | `GenericLabelLayout.cs` 的 `[XmlAttribute]` 定义，读写都在同一文件，旧模板兼容由默认值兜底 |
| 加类型化字段 | `TypedFieldValues.cs`、`TemplateFieldDefinition.cs`、`TemplateFieldEditor.cs` |
| 加业务规则 | `TemplateBusinessRules.cs` + `BusinessRulesDialog.cs`，规则挂在模板上跟着模板走 |
| 换布局算法 | `SmartLayoutEngine.cs` / `GenericSmartLayout.cs`，输入纸宽与元素集合，输出坐标 |
| 接新的数据源 | `BatchDataReader.cs`（`.xlsx` / `.csv` 之外的格式在这里加分支）、`BatchPrintPlan.cs`（校验与计划） |
| 改工位接口 | `diagnostics/station-agent/StationAgent.cs`，路由集中在 `Handle` 内的前缀判断 |
| 换队列存储 | `src/bearlp.Portal/JobStore.cs` 的 `IJobStore`，已带 PostgreSQL 与文件两种实现，加第三种只要实现接口 |
| 改连接器行为 | `src/bearlp.Connector/Program.cs` 的主循环、`PortalClient.cs`、`StationClient.cs` |
| 改安装流程 | `diagnostics/setup-wizard/SetupWizard.cs`、根目录 `Install-Station.ps1` |

改完引擎要同步的哈希约定见 [AGENTS.md](AGENTS.md)：重算 `Runtime/bearlp.exe` 的 SHA-256 → 更新工位代理里的 `CatalogEngineHash` → 重建 `StationAgent.exe` → 同步交付清单与运行包 → 用 `StationAgent.exe --list-templates` 验证。

## 接口

- 工位 HTTP 接口：`/bearlp/v2/print`、`/bearlp/v2/preview`、`/bearlp/v2/templates`、`/bearlp/v2/status`、`/bearlp/v2/jobs/…`，请求头 `X-bearlp-Key`。详见 [docs/REMOTE-PRINT-API.md](docs/REMOTE-PRINT-API.md)。
- Portal 接口：`/api/auth/*`（登录/登出）、`/api/portal/*`（预览、作业提交与查询、重打、确认）、`/api/device/*`（心跳、模板、领作业、授权、事件）、`/api/admin/*`（站点启用、设备密钥轮换与吊销、模板发布）。
- 工位代理保留了旧前缀 `/labelprint` 兼容，新集成请用 `/bearlp/v2/`。

## 文档

- [docs/INSTALL-ROLES.md](docs/INSTALL-ROLES.md)：同一个安装包如何选打印工位 / 远程电脑
- [docs/REMOTE-PRINT-API.md](docs/REMOTE-PRINT-API.md)：工位 HTTP 打印接口
- [docs/LANGUAGE-ACCEPTANCE.md](docs/LANGUAGE-ACCEPTANCE.md) 等 `*-ACCEPTANCE.md`：各功能验收记录（做了什么、怎么验的、边界在哪）

## 仓库内容说明

本仓库只放源码、脚本与文档：编译产物（`*.exe`、构建出的 `*.dll`）、安装包、运行包模板与检查过程产物不入库，按需在 Releases 提供。唯一入库的二进制是条码编码依赖 `diagnostics/bearlp-src/third-party/zxing.dll`（Apache-2.0）。

仓库不附带示例模板。想验证渲染效果，直接在软件里新建模板即可；模板 XML 的结构见 `GenericLabelLayout.cs`，也可参考 `docs/*-ACCEPTANCE.md` 里引用的字段与版式说明。

## 第三方

条码与二维码编解码使用 [ZXing.Net](https://github.com/micjahn/ZXing.Net)（Apache-2.0）。声明、来源与许可证见
[diagnostics/bearlp-src/third-party](diagnostics/bearlp-src/third-party)，汇总见 [Runtime/THIRD-PARTY-NOTICES.txt](Runtime/THIRD-PARTY-NOTICES.txt)。

## 许可证

[非商业许可](LICENSE)（bearlp Non-Commercial License 1.0）：

- **可以**：学习、研究、修改、二次开发，并在保留本许可与版权声明的前提下分发；个人与教育/非营利组织的非商业使用免费。
- **不可以**：任何商业目的，包括销售、收费 SaaS/托管、按台按年收费、为客户实施收费项目、企业内部营利性生产使用。
- **商业授权**：需要商用请通过 Issue 联系，说明使用场景与规模，另行书面授权。

注意：标签打印涉及生产现场，请在受控条件下试打并核对纸型、条码可读性与出纸结果后再投产。

## 打赏支持

软件对个人与教学用途免费。如果它确实帮到了你，欢迎打赏支持，金额随意。

<p align="center">
  <img src="docs/assets/sponsor/wechat-pay.jpg" width="320" alt="微信支付收款码">
</p>

<p align="center">微信扫一扫 → 转账，备注里可以写你用它的场景</p>

- 打赏完全自愿，不影响任何许可条款，也不构成商业授权。
- 支付宝与 GitHub Sponsors 暂未开通；需要走这两种方式，通过 [Issue](https://github.com/ymtt6/bearlp/issues) 联系我。
- 需要商用授权、定制开发或现场部署支持，请走上面的商业授权渠道。

## 参与

Issue 和 PR 都欢迎。提交前请：

1. 说明改的是哪个部分（引擎 / 代理 / 向导 / Portal / 连接器 / 文档）。
2. 引擎和代理的改动附上构建命令与实际运行结果，涉及模板的附上受影响的模板文件。
3. 改了 `Runtime/` 下任何交付文件，同步 `package-manifest.json` 的哈希。
