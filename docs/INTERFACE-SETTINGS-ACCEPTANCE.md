# 工位接口设置验收记录

2026-11-19，发布版本 2026.11.19.3，基线 2026.11.19.2。

## 使用入口与范围

专用模板和通用模板工作台左侧均新增“设置”，打开“设置 · 工位接口”。可编辑本机监听 IPv4、端口、工位名称、API Key、允许访问的 CETA 服务器 IPv4 和 printerKey 到 Windows 打印队列的映射。密钥默认遮挡，可显示或生成新值；映射支持新增、删除和队列选择。

“检查已保存接口”仅向原已保存地址发送带鉴权的 GET 状态请求，禁用代理和重定向，不提交打印。“保存并应用”要求确认已暂停上游派发并等待当前打印结束，随后请求管理员授权，使用独立受限临时文件调用安装目录 Configure-Station.ps1。监听、工位、密钥或标识改变后，需同步上游 CETA 对接配置。

设置读取当前已安装工位的 station-agent.json、routes.json 和 .setup-owner.json，不写入标签 XML。没有完整工位安装时提示先运行安装包，禁止保存伪生效配置。旧安装未记录 cetaHost 时需补填原服务器地址；缺辅助脚本时需使用新版安装包更新。关闭设置保留当前标签、未保存状态、路径、字段数据与工作区。

## 配置应用

新脚本校验安装归属、原配置哈希、任务身份、本机地址、队列、HTTP 保留和防火墙归属。应用前在安装根创建仅管理员/SYSTEM 可访问的 settings-backup-*，保留原配置和安装标记。配置序列化保留其它旧接口与未知属性，打印机映射按界面列表完整替换，删除映射可生效。

应用过程只操作本安装的计划任务、HTTP URLACL 和防火墙规则，更新后读取状态及目录验证。保留原运行/启用状态：原运行则重新启动，原停止则临时检查后恢复停止。失败恢复旧配置、权限资源和任务状态；恢复未全部完成时停用本任务并提示从备份恢复，不自动补发作业。

安装与卸载复用稳定的任务和规则身份，并使用共享互斥。设置迁移 IPv4 或端口后，后续安装更新继承已配置端口，卸载仍识别原安装资源。安装器将 Configure-Station.ps1 和 Install-Station.ps1 库本身纳入哈希验证、安装事务复制与回滚。

## 已执行检查

- 设计器完整回归：185 项 C# 断言及 1 项 CLI 未知导入拒绝检查，共 186 项通过、0 失败。最终日志 diagnostics/interface-release/designer-final/checks.out。原桌面输入 XML 已不在原路径，本轮跳过依赖该外部文件的可选导入检查；上一版记录保留在 DESIGNER-ACCEPTANCE.md。
- 接口专项：65 项通过、0 失败。覆盖安装发现、输入和大小写重复标识校验、原配置哈希请求、密钥随机性与遮挡、维护确认、真实 BindingList.AddNew 和网格新行、忙碌期间禁用、取消不写、IP 回显、HTTP 200/401/鉴权且不打印，以及两个工作台取消后文档保持。日志及截图 diagnostics/interface-checks/results-final。
- 系统事务隔离模拟：26 项通过、0 失败。覆盖连续 IP/端口迁移、稳定身份、未知项与旧字段保留、完整映射删除、并发冲突、外来任务/防火墙/URLACL 拒绝、健康失败恢复、恢复失败停用、任务状态恢复、锁占用、不同 SID 拒绝及升级/卸载兼容。结果 diagnostics/interface-checks/system-results-dce6b4d2/summary.json。
- 单文件封装：6 项离线检查通过，覆盖资源完整性、全量解包清单、既有目录拒绝、引擎篡改拒绝、路径越界拒绝及无越界文件写出。记录 diagnostics/interface-release/bundle-verification。
- 站端目录：最终配套 StationAgent.exe 在隔离配置下 --list-templates 成功，返回九份模板，记录 diagnostics/interface-release/catalog-final.out。未将测试配置放入安装归档。
- 发布散件清单 18 项 SHA-256 一致；Runtime.zip 11 项、安装 ZIP 19 项均逐条与散件相符。根目录实际 EXE --version 与单文件 --selftest 再次通过，载荷哈希与安装 ZIP 一致。

检查命令：

~~~powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/designer-checks/Run-Checks.ps1 -Engine diagnostics/interface-release/Runtime/LabelPrint.exe -Case all -OutDir diagnostics/interface-release/designer-final
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/interface-checks/Run-InterfaceChecks.ps1 -Engine diagnostics/interface-release/Runtime/LabelPrint.exe -OutDir <新目录>
powershell -NoProfile -ExecutionPolicy Bypass -File diagnostics/interface-checks/StationConfigurationChecks.ps1
pwsh -NoProfile -ExecutionPolicy Bypass -File diagnostics/setup-bundle/BundleChecks.ps1 -Bundle diagnostics/interface-release/LabelPrint-Setup-2026.11.19.3.exe -OutDir <新目录>
~~~

首轮完整回归有三份旧模板图像的像素哈希不一致，分别只有 2、4、4 个像素差异，原因未确定。未修改渲染代码或基线：相同旧引擎独立复跑和新引擎基线复跑均 12/12 通过，随后新引擎完整回归全部通过。保留 diagnostics/interface-release/designer-verification、baseline-old、baseline-repeat 与 designer-final 供核对，未以新版输出覆盖预先记录的基线。

## 发布哈希

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | 3C215EFA900BC9111494F52B3D6FA70C34DC5DBD19ED55D1B4AA22B0E1485591 |
| StationAgent.exe | 32C8D44E970F8704E61AB73FC3BE6088CEF5EF0DCBEB397410D07A48F72B525D |
| Configure-Station.ps1 | 071BBECC8799CE14EE8D105284DF523D78A30BB3AB48CF8346C7A2153D1D3570 |
| Install-Station.ps1 | 2956ADB99A0310BBE6E18C4EB0B622600499E02B6474289672ED5E7F6E8B9E1C |
| Runtime.zip | 0139F2A0DE4E7079C4CF3DF037491A347713F355158D2FD0990C90FE8203E37F |
| LabelPrint-Setup-2026.11.19.3.zip | 5FAD5A62081DAFA401D5830C99C52134BFB98DE0566EF287D69EBD142762FF5F |
| LabelPrint-Setup-2026.11.19.3.exe | C43A84A8CB728061B78E2267471CBD61D99B6F0C04457BB6B0A8EE13AA9E06D1 |

回滚套件位于 diagnostics/backup-2026.11.19.2-interface，旧载荷清单 17 项已逐条验证。工位实际配置回滚使用应用设置时产生的 settings-backup-*，需保留打印历史，不因版本回退重发已有作业。

## 现场待验

本轮仅使用隔离文件、真实 UI 函数、本地模拟 HTTP 和系统命令模拟，没有修改本机实际工位配置、HTTP URLACL、防火墙或计划任务，也未执行正式安装与打印。实际 UAC 允许/取消、不同管理员账号授权、真实系统资源变更及异常恢复、上游改址后通信和实物打印需在已安装工位验收。界面已检查 720×640 与 820×720；125%/150% 显示缩放仍未实测。
