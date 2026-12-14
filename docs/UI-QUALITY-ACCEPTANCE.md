# 界面清晰度与导航排序验收

2026-11-20，已发布2026.11.20.6，基线2026.11.20.5。

## 已交付

- 圆角按钮完整重绘父背景，去除黑色边角和残影；统一悬停、按下、禁用及键盘焦点。卡片、导航与状态控件同步处理绘图和字体资源释放。
- GUI启动启用系统DPI感知，按96设计基准缩放窗口及动态通用页面；修复侧栏标题、导航行、分隔位置及默认字体。字段说明按实际宽度换行，表头自动适应字体高度，表格采用统一浅色主题。
- 预览缩小时使用高质量采样，原图像素/放大继续保持像素显示。模板模型和打印绘图代码未修改。
- 最左导航整行或六点手柄拖动排序，显示插入线并支持边缘滚动；视觉顺序与页面逻辑索引分开。当前用户LocalAppData/LabelPrint中分别保存generic/legacy导航键，右键恢复默认。无效偏好或IO失败保持可用。

## 最终文件的验证

以下专项和regression-release目录的引擎SHA均为下方最终85448E23…，没有用测试后改动过的引擎交付。

| 验证 | 结果 | 记录目录（相对工作区） |
| --- | --- | --- |
| 实际系统144 DPI / 150%专项 | 595通过，0失败 | diagnostics/ui-quality-checks/final-quality |
| 原设计器 | 196项及1项CLI导入通过 | diagnostics/ui-quality-checks/regression-release/designer |
| 接口设置 | 65通过 | diagnostics/ui-quality-checks/regression-release/interface |
| 桌面远程打印 | 37通过 | diagnostics/ui-quality-checks/regression-release/remote |
| 图层及兼容性 | 当前161及旧引擎兼容1通过 | diagnostics/ui-quality-checks/regression-release/layers |
| 字段增删 / 品牌行版本入口 | 16通过 | diagnostics/ui-quality-checks/regression-release/fields |
| 左侧编辑页面及大预览 | 37通过 | diagnostics/ui-quality-checks/regression-release/tabs |
| 偏好存储独立专项 | 13通过 | diagnostics/ui-quality-checks/nav-store-results-d1382535 |
| 安装封装离线检查 | 6通过 | diagnostics/ui-quality-checks/bundle-final |
| 新StationAgent目录检查 | 9个模板，目录校验通过 | diagnostics/ui-quality-release/catalog-final.out |

150%截图包含通用模板库、属性页、小窗口、固定模板、字段表和远程窗口；字段表头实际29px，字体测量24px，已完整显示。按钮覆盖六类样式、三类父底及六种状态，四角、重绘、中文文字、焦点及键盘操作均通过。排序覆盖阈值、拖放事件、上下/空白末尾、插入线、滚动、取消、外来数据拒绝、重建恢复、损坏偏好、默认恢复，以及重排后页面和文档状态保持。

同DPI下旧新版三类模板在203/300 DPI的六张打印位图逐像素一致。首轮不同进程曾出现少量文字边缘像素变体，未修改渲染器或旧hash基线；原基线在独立复跑和最终完整回归中全部匹配。证据及限定结论见diagnostics/ui-quality-checks/PIXEL-AUDIT.md。

## 验证边界

100%为布局模拟，11项通过；125%模拟有10项通过、1项属性区面积检查未通过：当前非感知测试进程被虚拟屏幕限制为1300×820，设置更大MaximumSize后仍受限，记录保留在sim125-verified，未降低断言。125%原生显示器仍待现场验收，不能将模拟结果称为原生多DPI测试。

原生按住鼠标进入OLE拖动阶段受当前自动化桌面限制，已验证鼠标阈值和实际拖放事件处理链，完整手拖仍待人工体验。采用系统DPI感知，未承诺跨不同缩放显示器动态重布局。没有修改系统显示比例、安装服务或提交实物打印。

## 成套交付

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | 85448E23D1FBD6759F919CD6683CADAE091CC1910076DCE7FE7143D51CD29A9C |
| StationAgent.exe | 50F71B3C3DFF3F97D7DA729C07DE4D807FA76DACAD6B544E140A9C22D99D87F4 |
| Runtime.zip / LabelPrint-Client-2026.11.20.6.zip | E8D87C4F0E515EC6693C6B083101B2E8598BFAE4059B588E4A1C7AACEDC5CE27 |
| LabelPrint-Setup-2026.11.20.6.zip | 8193C13E79FADB5088DB2E6184C621B4F6D708B365F6EA2D9722DFE85937FF5C |
| LabelPrint-Setup-2026.11.20.6.exe | A14B83B8C854D41401D04EE3FBFA0F8C8D54058735C9A7369A1A1883C5DC3DC2 |

CatalogEngineHash已同步并重建站端；根目录清单18项全部匹配，运行/客户端ZIP各11项、安装ZIP19项逐项一致。旧套件保留于diagnostics/backup-2026.11.20.5-ui-quality，可成套回滚。当前已打开的旧进程需关闭后重新启动新版。
