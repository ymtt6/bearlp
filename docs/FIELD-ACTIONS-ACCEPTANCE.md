# 字段增删与版本入口验收

2026-11-20，发布2026.11.20.5，基线2026.11.20.4。

字段设置顶部增加“新增字段”“删除所选”“取消”。取消隐式空白新增行，新增按钮创建唯一fieldN键，必填默认勾选、最大长度0，并选中字段键方便改名。删除支持多选，保存设置后生效。沿用原绑定保护：仍被对象使用的字段不能直接删，删除时当场显示字段和引用对象Id，需先解除绑定；不会自动删除对象或把内容改为静态。取消不修改原模板。

“版本”已从编辑工具行移到顶部LabelPrint品牌文字旁，通用模板与固定版式均提供入口，继续显示原BuildDescription里的实际版本和程序路径。

## 检查

- 专项16项通过：真实按钮新增、多选删除、默认值与唯一键、自动选中键、原模型不提前修改、未引用删除、引用保护及对象提示、保存改名同步绑定、取消、两个品牌栏位置及通用界面窗口内可达。日志及截图在diagnostics/field-actions-release/focused。
- 完整设计器196项C#断言及1项CLI未知导入拒绝，共197项通过，diagnostics/field-actions-release/designer-final。包括20.4示例可输出及覆盖像素的新断言，未恢复旧拦截。
- 单EXE封装6项离线检查通过，diagnostics/field-actions-release/bundle-verification。
- 新版站端隔离配置 --list-templates 成功返回9份模板。散件清单18项、运行/客户端ZIP各11项及安装ZIP19项逐条核验。根目录实际版本和内嵌载荷再次检查通过。

源码改动仅TemplateFieldEditor.cs、GenericEditorForm.cs、GenericEditorCommands.cs、MainForm.cs、Program.cs及站端引擎哈希。模板、渲染、远程接口和工位配置行为未改。专项脚本源码为diagnostics/field-actions-checks/FieldChecks.cs，可用既有Build-Check.ps1编译并在隔离目录运行；未提交真实打印。

## 发布哈希

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | B4811390AAC0372BCA89AAD051B63DCB54E8C4FB69218DEC73061E3A03CA3D8A |
| StationAgent.exe | 8EBF863BCA7AAC3619796C4C0F3C92A4B3242FDE29154D117AA9CD76205BAD9A |
| Runtime.zip / LabelPrint-Client-2026.11.20.5.zip | B9596DEC2EC3D7D68B513AD7480A0E07AB34660FAA6DE6D746CCC76F92F336F7 |
| LabelPrint-Setup-2026.11.20.5.zip | 3AF34046CB080F18801541DC840C8B95FC15668F1E7432206BE0F1B776DF527F |
| LabelPrint-Setup-2026.11.20.5.exe | 5F773FEDE1424D12351439AD0B09E85A63382C780889701F89E1E8A09B0FE592 |

旧套件位于diagnostics/backup-2026.11.20.4-field-actions，已逐项核对旧清单。实际安装授权、不同显示缩放和实物出纸未在本轮执行。
