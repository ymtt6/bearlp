# 数字属性微调验收

2026-11-30 · 已发布2026.11.30.1，基线2026.11.25.2。

对象属性和纸张/拼版属性中的可编辑数字，在选中编辑格右侧显示上下按钮。小数每次0.01，整数每次1；↑增加，↓减少，Shift十倍。按钮可长按连续调整，松开停止。文本、布尔、枚举和只读属性不显示数字按钮。画布原有方向键按打印点移动语义保持。

保留手工输入；先输入数字再点箭头，以尚未提交的输入为基准。原四位坐标不因两位步长而截断。原生PropertyGrid负责转换、setter校验与PropertyValueChanged；锁定对象和预览DPI上限仍拒绝修改。属性提交刷新预览、记录未保存状态及撤销历史；二维码宽高联动、保存重开正常。纯数值变化不重建字段和属性绑定，以保留长按操作。

生产修改：diagnostics/bearlp-src/NumericPropertyGrid.cs（新增）、GenericEditorForm.cs（Grid类型和数字变更刷新）、Program.cs/bearlp.csproj/build-metadata/bearlp.AssemblyInfo.cs.txt（版本），diagnostics/station-agent/StationAgent.cs（版本及CatalogEngineHash）。未修改用户模板、渲染器、业务数据和接口。

验证结果：

- 31项专项：原生上下键、鼠标上下按钮、两种步长、手输后步进、无效文本、Esc、只读/文本无按钮、事件单次提交、真实编辑器坐标/预览/dirty、撤销/重做、二维码宽高联动、保存重开、长按/释放、锁定拒绝、纸张宽度、DPI整数和上限、窄窗口。
- 596项既有QualityChecks全部通过，原断言未修改。
- 当前9个现场模板在203/300DPI共18张位图与25.2逐像素一致。
- 19项清单、12项运行ZIP/客户端ZIP、20项安装ZIP逐项SHA-256一致；9模板原字节保留。封装6项检查通过，包含载荷、解包清单、已有目标拒绝、篡改拒绝、危险ZIP拒绝及无越界写出。
- 用已发布文件的隔离副本运行新版StationAgent.exe --list-templates，目录校验返回9模板；v2离线预览生成PNG且未提交打印作业。

最终引擎SHA-256：6A03E11563EE05513927EB64BE0A122959E05C0EC507BF0F2BDEA4964CDE9BD1。

最终StationAgent SHA-256：01EB9102B72CEB3C6591E13B3BEB67537A53F5C25CAAF7BE59BF790046AEFF26。

证据索引：diagnostics/numeric-release/final-verification.json；numeric-checks/NumericChecks-121524016、QualityChecks-121553347、ReflectionPixels-121645001、bundle、offline-published。界面采用144DPI原生控件消息和离屏窗口渲染验证，object-properties-144dpi.png中可见右侧上下按钮。桌面处于锁屏状态，未宣称完成解锁桌面截图或实物打印验收；未安装系统服务或修改驱动。

交付：Runtime/bearlp.exe、StationAgent.exe、交付清单、Runtime.zip、bearlp-Client-2026.11.30.1.zip、bearlp-Setup-2026.11.30.1.zip、bearlp-Setup-2026.11.30.1.exe。原安装辅助程序保持25.2的已验字节。

回滚：diagnostics/backup-2026.11.25.2-numeric中保存19清单文件、旧归档和源码。需要回滚时成套恢复散件/清单/Runtime.zip，不改用户数据；本轮新版本归档可另行保留。发布时原引擎映像被占用，已先将旧文件安全移动到该备份目录retired-bearlp.exe，再放入通过验证的新引擎；未终止用户进程。
