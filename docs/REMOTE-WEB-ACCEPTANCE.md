# 桌面远程打印与独立 API 验收

2026-11-20，发布 2026.11.20.1，基线 2026.11.19.3。

## 使用方法

1. 接打印机的电脑：运行 LabelPrint-Setup-2026.11.20.1.exe 安装工位接收服务及驱动，配置本机监听地址、API Key、队列映射和允许访问的电脑 IPv4。旧安装向导可能仍称该地址为“CETA 服务器”，实际填写浏览器电脑、LabelPrint 发送电脑或业务服务器地址即可，不依赖 CETA。
2. 操作电脑：解压 LabelPrint-Client-2026.11.20.1.zip，运行其中 LabelPrint.exe，从左侧“远程打印”打开原生桌面窗口。此电脑不必安装工位接收服务，“设置”未安装提示不影响“远程打印”。
3. 输入目标工位地址及密钥，连接后选远端打印机和模板。页面按远端 templateFields 生成手工输入框；填写字段、份数，生成预览，核对并勾选确认后提交。
4. 业务系统可直接调用同一套 API，详见 REMOTE-PRINT-API.md。本机原有打印入口保持本机语义，远程打印使用独立窗口，不影响当前标签文档。

原生窗口保留最多 30 条查询元数据，发送前先保存原 jobId，超时后查询原作业；不自动重发。历史不保存密钥或业务字段，密钥只在窗口内存。改变地址、队列、模板、字段或份数后原预览失效，重复打印需要重新预览。操作电脑与打印工位可处于不同网段，只要地址、端口、路由及防火墙可达。当前设置允许配置一个调用方 IPv4；不同调用电脑的放行范围需按实际网络管理。

附带浏览器入口：工位同一地址根路径提供独立网页，输入密钥后操作该工位，无需 CETA、额外网页服务或 .NET 10。切换工位访问另一工位的网页地址；桌面窗口可直接填写目标地址。网页数据接口仍鉴权，静态资源内嵌在 StationAgent.exe，不读取用户请求指定的文件路径。

## 验证结果

| 检查 | 结果与证据 |
| --- | --- |
| 桌面远程客户端与原生 UI | 37 项通过，diagnostics/web-checks/native-verified/checks.out；测试引擎与交付 SHA 一致 |
| HTTP 客户端边界 | 11 项通过，diagnostics/web-checks/client-boundary-results-b2252c8d；坏 JSON/UTF-8/业务错误脱敏、重定向不转发密钥、整体超时、响应上限、POST 输入冻结及不重试 |
| 最终 StationAgent 真实 HTTP | 13 项通过，diagnostics/web-checks/service-results-b7656329；实际最终 EXE 资源字节核验、HEAD/404/405/路径遍历、安全头、未授权拒绝、目录哈希、真实 PNG 预览，无打印回执 |
| 浏览器真实 Chrome 模拟流程 | 24 项通过，diagnostics/web-checks/results-web-complete/results.json；预览竞态、参数变化、hash绑定、XSS、双击防重、提交断响应只查询、刷新恢复、无密钥/字段持久化及390px窄屏 |
| 最终完整设计器回归 | 185 项 C# 断言与 1 项 CLI 未知导入拒绝，共186项通过，diagnostics/web-release/designer-final；依赖已移除桌面原始XML的可选检查未执行 |
| 最终工位设置回归 | 65 项通过，diagnostics/web-release/interface-final |
| 安装封装 | 6 项离线检查通过，diagnostics/web-release/bundle-verification；载荷、全量清单、篡改、已有目录与路径越界拒绝 |
| 交付完整性 | 散件清单18项、运行及客户端ZIP各11项、安装ZIP19项逐条核对；站端列出9模板及9份哈希；实际根目录程序版本和单文件载荷校验通过 |

原生模拟覆盖真实按钮连接、动态手填、预览、改字段立即失效、模板哈希变化阻止、双击一次提交、1000ms真实等待超时后只查询原 ID、查询更新 Windows 接收状态、历史不含密钥/字段、840×640布局及两工作台打开/取消不改变原文档。截图 desktop-remote.png 为模拟图像，不是实际出纸照片。

初轮原生测试先运行无消息循环的模型测试，丢失 WinForms 同步上下文，导致后续 UI await 后跨线程创建控件。测试恢复与正式应用相同的 WindowsFormsSynchronizationContext 后全部通过；未通过关闭跨线程检查隐藏错误，生产 UI 无需修改。

旧设计器基线使用 LabelData 默认当天日期，跨到11月20日后厂内码日期导致新旧版本都偏离11月19日的固定哈希；新旧引擎在当前日期的输出逐像素相同。只将测试数据 ProductionDate 显式固定为原记录日2026-11-19，原哈希保持不变，旧引擎12/12和最终完整回归均通过。生产日期逻辑未修改。

## 交付哈希

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | 07A014642269A68DCFC69F70855BFD675E11041BED961EBA1186A226D315E736 |
| StationAgent.exe | 4AB7F944B765C549B21A5BB72BAEFB6403B6A58740BEC00ECFFBAA0BBF5E68C1 |
| Runtime.zip / LabelPrint-Client-2026.11.20.1.zip | 0245E1FD6D9BA96406067A890F39EF90BAE97A33CB41EE20C98A04E2D23F3DA8 |
| LabelPrint-Setup-2026.11.20.1.zip | 59CD4F64FDE5DD47078058B75CB7A52CF41094D85E30F324FA3EEB2019950146 |
| LabelPrint-Setup-2026.11.20.1.exe | 24FDC521982AD7A0E4BBEDADF0579AE9684693C9A71C5DA6818F5995506E5C43 |

回滚套件 diagnostics/backup-2026.11.19.3-web 已按旧清单逐条验证。恢复应用套件不删除工位 jobs 历史或重新提交原作业。

## 现场待验

桌面和浏览器提交使用本机模拟 API，没有向真实 Windows 队列提交打印。真实服务验证仅状态、目录、预览、未知作业查询和资源读取，未修改系统 URLACL、防火墙、计划任务或工位配置。实际安装 UAC、客户工位网络/VPN、允许地址、驱动、走纸及扫码需现场验收。Windows 队列接受与实物出纸分别核对，不把队列状态当作已确认出纸。首版连接接口沿用HTTP，适用于受控内网/VPN，公网TLS和统一账号管理不在本轮。
