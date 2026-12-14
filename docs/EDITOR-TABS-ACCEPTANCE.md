# 左侧导航及预览布局验收

2026-11-20，发布2026.11.20.3，基线2026.11.20.2。

## 最终布局

按用户红框澄清，“图层 / 对象属性 / 纸张与拼版”的切换入口位于最左侧深色工作台导航栏，中间不再放横向标签栏。三个页面分别独占编辑区高度，图层表格与属性表不再上下分摊高度。设置与远程打印仍独立弹窗，关闭后恢复原导航页及选中状态。

编辑区和右侧打印预览使用可拖动SplitContainer，默认编辑区340px，取代原固定486px，预览获得多出的宽度。编辑区最小280px，预览最小300px，窗口变化时优先保留预览剩余空间。共有插入/编辑工具放在编辑页上方，静区开关在共用底部，切换不重建模板或保存内容。纸型说明按编辑区宽度换行。

通用模板设计页应用本次调整，旧固定模板保持原界面，可用“编辑为通用副本…”进入通用设计器。

## 实测

正常窗口1240×736：图层表格269px，对象属性表268px，纸张属性表229px。小窗口1100×700：分别233px、232px、207px。上一版正常窗口截图中属性表约78px；本轮不靠固定分配图层高度挤压属性。

布局专项37项通过：点击左侧导航切换三页、每次仅一页可见、控件填满所属布局单元、窗口内可达、选中对象/绑定/路径/dirty和XML快照保持、共用静区开关、预览比编辑区更宽及拖动分隔条有效。证据为diagnostics/editor-tabs-release/tabs-checks/checks.out及1240/1100-tab-{0,1,2}.png。

首轮尝试中间横向标签，与用户红框意图不符，已在发布前移除。布局检查以最终导航结构为准。高度检查依据实际可用空间及底部纸型控件，不要求小窗口所有页面固定220px；同时检查每页独占区域、窗口内可达与实际高度，未降低文档保持断言。

## 发布回归

- 完整设计器185项C#断言及1项CLI未知导入拒绝，共186项通过，diagnostics/editor-tabs-release/designer-final。
- 工位设置65项通过，diagnostics/editor-tabs-release/interface-final。
- 桌面远程客户端37项通过，diagnostics/editor-tabs-release/remote-final，使用模拟API，无真实打印。
- 图层与静区161项及旧引擎提示更新1项，共162项通过，diagnostics/editor-tabs-release/layer-final；旧新版48组输出位图一致。
- 单EXE离线封装6项通过，diagnostics/editor-tabs-release/bundle-verification。
- 新版站端隔离配置列出9份模板；散件清单18项、运行与客户端ZIP各11项、安装ZIP19项逐条哈希核验，根目录程序版本及内嵌载荷再次通过。

## 哈希与回滚

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | A240A969549B5F4493F7943D64863E92E4233CB664866CF6BD6F1D6B63909AF1 |
| StationAgent.exe | 87D6FFB0154E0EE61C1AE5EF48C23122EDC34ECCB82054A22EC56BFF1A65F84A |
| Runtime.zip / LabelPrint-Client-2026.11.20.3.zip | D022A9E1672BFB6FC46CA2367A7AED7ADE8FBB1C05ED6B55F7E2CF449D11B88B |
| LabelPrint-Setup-2026.11.20.3.zip | 7BEF9CD51327073E0B632663FAE8E5F353D03E02DFB44BBD124B4234B33E6147 |
| LabelPrint-Setup-2026.11.20.3.exe | 54C9E07AC91C26767C19DE40047651E325DF148BB8667BDE6A42A2004A1500A1 |

旧套件在diagnostics/backup-2026.11.20.2-editor-tabs，按旧清单完整核验。模板和渲染逻辑未改；层名最低版本仍为2026.11.20.2。未实际安装、修改系统权限或提交实物打印。125%/150%缩放及现场机器仍待验。
