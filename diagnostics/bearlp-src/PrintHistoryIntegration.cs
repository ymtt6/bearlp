using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace bearlp
{
    internal static class PrintHistoryIntegration
    {
        internal static void ShowFor(IWin32Window owner) => PrintHistoryDialog.ShowFor(owner);
        internal static PrintHistoryRecord BeginLocal(LabelSpec spec, IList<LabelData> labels, string queue, string document, int copies, bool testCard = false)
        {
            var record = new PrintHistoryRecord { Id=PrintHistoryStore.Digest(Guid.NewGuid().ToString("N")), CreatedUtc=PrintHistoryStore.UtcNow(),
                Source=testCard ? "test-card" : "local", Queue=queue, LabelCount=labels?.Count ?? (testCard ? 1 : 0), DriverCopies=copies,
                TemplateName=spec?.GenericLayout?.Name ?? (spec?.AfterSalesQr != null ? "售后二维码" : "固定标签"), State="preparing", ResultCode="precheck" };
            try {
                using (var memory = new MemoryStream()) {
                    new XmlSerializer(typeof(LabelSpec)).Serialize(memory, spec);
                    record.TemplateSha256=PrintHistoryStore.Digest(memory.ToArray());
                }
                // 与旧版 JSON 数组逐字节一致，但不再将整个展开批次拼成一个大字符串。
                using (var sha = SHA256.Create()) {
                    using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) {
                        using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, true)) {
                            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                            writer.Write('['); bool first = true;
                            if (labels != null) foreach (var data in labels) {
                                var ordered = data?.Fields?.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new[] {p.Key,p.Value}).ToArray();
                                record.FieldCount += data?.Fields?.Count ?? 0;
                                if (!first) writer.Write(','); first = false;
                                writer.Write(serializer.Serialize(new object[] { data?.Code, data?.PartNo, data?.MoNo, data?.ProductionDate, data?.QrContent, data?.CustomerSku, data?.CustomerCode, ordered }));
                            }
                            writer.Write(']'); writer.Flush();
                        }
                        stream.FlushFinalBlock();
                        record.DataSha256 = BitConverter.ToString(sha.Hash).Replace("-", "");
                    }
                }
            } catch { record.ResultCode="snapshot-unavailable"; }
            new PrintHistoryStore().Save(record);
            return record;
        }
        internal static void Update(PrintHistoryRecord record, string state, string code)
        {
            if (record == null) return;
            record.State=state; record.ResultCode=code;
            new PrintHistoryStore().Save(record);
        }
        internal static PrintHistoryRecord BeginRemote(RemotePrintRequest request, string endpoint, string queue, string directory = null)
        {
            var record = new PrintHistoryRecord { Id=PrintHistoryStore.RemoteId(endpoint, request.JobId), JobId=request.JobId,
                CreatedUtc=PrintHistoryStore.UtcNow(), Source="remote", State="sending", ResultCode="request-started",
                Endpoint=SafeEndpoint(endpoint), Station=request.Station, TemplateName=request.TemplateCode,
                TemplateSha256=request.TemplateSha256, Queue=queue, LabelCount=request.Copies, DriverCopies=1, FieldCount=request.Fields.Count };
            try {
                record.DataSha256=PrintHistoryStore.Digest(new JavaScriptSerializer().Serialize(request.Fields.OrderBy(p=>p.Key, StringComparer.Ordinal).Select(p=>new object[] {p.Key,p.Value}).ToArray()));
            } catch { record.ResultCode="snapshot-unavailable"; PrintHistoryStore.Warn(); }
            new PrintHistoryStore(directory).Save(record);
            return record;
        }
        internal static void UpdateRemote(string endpoint, string jobId, string state, string directory = null)
        {
            var store = new PrintHistoryStore(directory);
            var record = store.ReadAll().FirstOrDefault(r=>r.Id == PrintHistoryStore.RemoteId(endpoint,jobId));
            if (record != null) { record.State=state; record.ResultCode="queried-original"; store.Save(record); }
        }
        internal static string SafeEndpoint(string value)
        {
            Uri uri;
            return Uri.TryCreate(value,UriKind.Absolute,out uri) && (uri.Scheme=="http" || uri.Scheme=="https") && uri.UserInfo.Length==0 &&
                uri.Query.Length==0 && uri.Fragment.Length==0 && uri.AbsolutePath=="/" ? uri.AbsoluteUri : null;
        }
        internal static string StateLabel(string state)
        {
            switch(state) {
                case "accepted": return UiText.Get("Windows 队列已接收，出纸待核对");
                case "queue-completed": return UiText.Get("队列报告完成，出纸待核对");
                case "confirmed": return UiText.Get("工位已确认实物出纸");
                case "failed": return UiText.Get("入队前失败，未提交");
                case "sending": return UiText.Get("提交阶段，结果待核对");
                case "preparing": return UiText.Get("预检阶段，结果待核对");
                default: return UiText.Get("结果不明，需核对原作业和现场");
            }
        }
    }
}
