using System.Collections.Generic;
namespace bearlp
{
    internal static partial class UiText
    {
        private static void AddCore(Dictionary<string, string> d)
        {
            d["下次启动生效，当前工作会保留"] = "Applies next launch; your work stays open";
            d["无法保存语言选择，请检查用户设置目录权限。"] = "Could not save the language. Check access to your user settings folder.";
            d["数值微调：上增加，下减少，Shift十倍"] = "Adjust value: Up increases, Down decreases; hold Shift for ten times the step";
            d["归属标识："] = "Attribution ID: ";
            d["\n.NET Framework 4.8 · 自助模板设计器"] = "\n.NET Framework 4.8 · Label template designer";
            d["无法打开界面："] = "Could not open the application: ";
            d["标签打印"] = "Label printing";
            d["作者：yinming · 品牌：bearlp"] = "Author: yinming · Brand: bearlp";
            d["不旋转"] = "No rotation";
            d["顺时针90度"] = "90 degrees clockwise";
            d["旋转180度"] = "180 degrees";
            d["顺时针270度"] = "270 degrees clockwise";
            d["不增强"] = "None";
            d["增强1点"] = "Add 1 dot";
            d["增强2点"] = "Add 2 dots";
            d["增强一档"] = "Level 1";
            d["增强二档"] = "Level 2";
            d["增强三档"] = "Level 3";
            d["跟随工单"] = "Follow work order";
            d["固定左距"] = "Fixed left position";
            d["条码右对齐"] = "Align to barcode right edge";
            d["请先运行安装包，安装工位接收服务后再配置。"] = "Install the receiver service before configuring it.";
            d["监听地址必须是本机网卡的非回环 IPv4 地址。"] = "Use a non-loopback IPv4 address assigned to this computer.";
            d["端口范围为 1 至 65535。"] = "The port must be between 1 and 65535.";
            d["请填写有效工位名称，最多 128 个字符。"] = "Enter a valid station name, up to 128 characters.";
            d["API Key 需要 32 至 4096 位可打印 ASCII 字符，且不含空格。"] = "The API key must contain 32–4096 printable ASCII characters with no spaces.";
            d["请填写允许访问的浏览器电脑或业务服务器 IPv4 地址。"] = "Enter the IPv4 address of the computer or business server allowed to connect.";
            d["请配置 1 至 100 条打印机映射。"] = "Configure between 1 and 100 printer mappings.";
            d["打印机映射的接口标识不能为空，最多 128 个字符。"] = "A printer mapping ID is required and may contain up to 128 characters.";
            d["打印机接口标识不能重复，包括大小写变体。"] = "Printer mapping IDs must be unique, ignoring case.";
            d["请为每个接口标识选择 Windows 打印队列。"] = "Select a Windows printer queue for each mapping ID.";
            d["请确认已暂停上游派发，并等待当前打印完成。"] = "Confirm that upstream dispatch is paused and current printing has finished.";
            d["连接检查未通过，请核对接口地址与鉴权配置。"] = "Connection check failed. Verify the endpoint and authentication settings.";
            d["状态响应过大，连接检查已停止。"] = "The status response is too large. The connection check was stopped.";
            d["接收服务返回异常状态，请核对工位配置。"] = "The receiver returned an unexpected status. Check the station settings.";
            d["无法连接当前接收服务，请检查服务状态、本机地址、端口及 API Key。"] = "Could not connect to the receiver. Check its status, address, port and API key.";
            d["当前安装缺少配置辅助程序，请用新版安装包更新工位。"] = "The configuration helper is missing. Update the station using the latest installer.";
            d["配置程序未返回结果。请检查管理员授权和当前安装。"] = "The configuration helper returned no result. Check administrator approval and installation.";
            d["接口设置已应用，请同步调用方的连接配置。"] = "Interface settings applied. Update the calling application's connection settings.";
            d["应用失败，请核对工位状态和配置条件后重试。"] = "Could not apply settings. Check the station status and configuration, then retry.";
            d["已取消管理员授权，设置未应用。"] = "Administrator approval was cancelled. Settings were not applied.";
            d["无法应用接口设置。请检查安装目录权限及管理员授权。"] = "Could not apply interface settings. Check installation folder access and administrator approval.";
            d["请连接工位，选择模板和打印机，并填写有效份数。 "] = "Connect to a station, choose a template and printer, and enter a valid copy count. ";
            d["模板版本无效，请重新读取远端模板。 "] = "Invalid template version. Reload the remote template. ";
            d["工位地址应为 http://IP:端口/ 或 https://主机:端口/。 "] = "Use http://IP:port/ or https://host:port/ for the station address. ";
            d["请填写工位 API Key，至少 32 位可见 ASCII 字符。 "] = "Enter the station API key: at least 32 visible ASCII characters. ";
            d["请填写原作业 ID。 "] = "Enter the original job ID. ";
            d["字段数据超过工位接口上限。 "] = "Field data exceeds the station interface limit. ";
            d["工位返回了重定向或异常状态，未跟随其它地址。 "] = "The station returned a redirect or unexpected status. No other address was followed. ";
            d["工位拒绝鉴权，请核对 API Key。 "] = "Station authentication failed. Check the API key. ";
            d["工位返回异常，请核对目标、模板和队列状态。 "] = "Unexpected station response. Check the target, template and queue status. ";
            d["无法确认工位响应，请检查网络；已提交的作业应使用原 ID 查询，勿直接重发。 "] = "The station response could not be confirmed. Check the network; query submitted jobs using the original ID before resending. ";
            d["工位响应格式无效或连接中断，请使用原作业 ID 核对结果。 "] = "Invalid station response or interrupted connection. Check the result using the original job ID. ";
            d["工位返回异常，请检查配置和任务状态。"] = "Unexpected station response. Check configuration and job status.";
            d["工位响应过大。 "] = "The station response is too large. ";
            d["工位返回的数据格式无效。 "] = "Invalid data format returned by the station. ";
            d["请选择模板目录。"] = "Choose a template folder.";
            d["无法核对模板文件。"] = "Could not verify the template file.";
            d["模板目录只允许普通目录和 XML 文件，不能通过链接访问。"] = "The template folder must contain regular folders and XML files, accessed without links.";
            d["模板编码必须是单个有效文件名，不含路径或 .xml 后缀。"] = "The template code must be a valid filename without a path or .xml extension.";
            d["模板目录不能使用链接。"] = "The template folder cannot be a link.";
            d["请选择当前模板目录中的 XML。"] = "Choose an XML file in the current template folder.";
            d["请选择 BarTender .btw 原件。"] = "Choose the original BarTender .btw file.";
            d["请选择 bearlp 的 .xml 模板文件。"] = "Choose a bearlp .xml template file.";
            d["请选择本地普通 XML 文件，不能是链接或目录。"] = "Choose a regular local XML file, not a link or directory.";
            d["所选 XML 无法识别：应为 bearlp 模板（根元素 LabelSpec）、btw2xml.py 导出的 BarTenderFormat，或标签设计器导出的 template/panels XML。"] = "Unrecognized XML. Use a bearlp template (LabelSpec root), BarTenderFormat exported by btw2xml.py, or template/panels XML from the label designer.";
            d["不能删除「标准厂内码」。这台工控机的 CETA 旧版（v1）厂内码打印接口固定使用 标准厂内码.xml。"] = "Cannot delete the template ‘标准厂内码’. This station's legacy CETA v1 interface requires 标准厂内码.xml.";
            d["请先选择通用模板。"] = "Choose an object-based template first.";
            d["批次预览尺寸或分辨率过大，请将单页控制在 3200 万像素内（36～1200 DPI）。"] = "The batch preview is too large. Keep each page within 32 million pixels (36–1200 DPI).";
            d["拼接表达式不能为空值且最多4096字符。"] = "A concatenation expression is required, up to 4096 characters.";
            d["拼接表达式的字段花括号未闭合。"] = "A field brace in the concatenation expression is not closed.";
            d["拼接表达式含未配对的右花括号；固定花括号请写成 {{ 或 }}。"] = "Unmatched closing brace. Use {{ or }} for literal braces.";
            d["单条拼接规则最多引用128次字段。"] = "A concatenation rule may contain at most 128 field references.";
            d["业务规则模板最多512个字段定义。"] = "A business-rule template may define at most 512 fields.";
            d["业务规则包含空字段定义。"] = "A business rule contains an empty field definition.";
            d["计算字段规则最多64条。"] = "At most 64 calculated-field rules are supported.";
            d["计算字段规则不能为null。"] = "A calculated-field rule cannot be null.";
            d["业务规则输入最多1024个字段。"] = "Business-rule input may contain at most 1024 fields.";
            d["请先安装工位接收服务，再恢复工位设置。"] = "Install the receiver service before restoring station settings.";
            d["备份中的工位连接设置无效。"] = "The backup contains invalid station connection settings.";
            d["备份文件数量超过上限。"] = "The backup contains too many files.";
            d["备份文件名存在大小写或字符规范化冲突。"] = "Backup filenames conflict in case or Unicode normalization.";
            d["备份展开大小超过上限。"] = "The expanded backup exceeds the size limit.";
            d["备份ZIP超过64 MiB上限。"] = "The backup ZIP exceeds the 64 MiB limit.";
            d["备份已在检查后更改，请重新选择并检查备份。"] = "The backup changed after inspection. Select and inspect it again.";
            d["无法确定当前用户偏好目录。"] = "Could not locate the user preferences folder.";
            d["当前偏好已被其它窗口修改，请重新恢复。"] = "Preferences changed in another window. Restart the restore operation.";
            d["备份ZIP为空或超过大小上限。"] = "The backup ZIP is empty or exceeds the size limit.";
            d["备份条目数量无效。"] = "Invalid number of backup entries.";
            d["备份包含未知、重复或不安全路径。"] = "The backup contains unknown, duplicate or unsafe paths.";
            d["备份不允许链接或目录条目。"] = "Links and directory entries are not allowed in this backup.";
            d["备份条目长度不符。"] = "Backup entry length mismatch.";
            d["缺少备份清单。"] = "The backup manifest is missing.";
            d["备份清单无法读取。"] = "Could not read the backup manifest.";
            d["备份格式或清单版本不受支持。"] = "Unsupported backup format or manifest version.";
            d["备份内容与清单长度或SHA-256不符。"] = "Backup contents do not match the manifest length or SHA-256.";
            d["备份工位设置无法读取。"] = "Could not read the backed-up station settings.";
            d["模板文件名不安全。"] = "Unsafe template filename.";
            d["目标目录被文件占用。"] = "A file occupies the target directory path.";
            d["文件超过备份大小上限。"] = "The file exceeds the backup size limit.";
            d["文件展开超过大小上限。"] = "The expanded file exceeds the size limit.";
            d["请选择.zip文件。"] = "Choose a .zip file.";
        }
        private static void AddCorePatterns(List<KeyValuePair<string, string>> p)
        {
            p.Add(new KeyValuePair<string, string>("接收服务连接正常 · {0} 条打印机映射。", "Receiver connected · {0} printer mappings."));
        }
    }
}
