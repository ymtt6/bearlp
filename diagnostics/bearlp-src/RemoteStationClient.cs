using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class RemotePrintRequest
    {
        internal string Station, JobId, TemplateCode, PrinterKey, TemplateSha256;
        internal int Copies = 1;
        internal Dictionary<string, object> Fields = new Dictionary<string, object>(StringComparer.Ordinal);
        internal RemotePrintRequest Clone()
        {
            return new RemotePrintRequest { Station=Station, JobId=JobId, TemplateCode=TemplateCode,
                PrinterKey=PrinterKey, TemplateSha256=TemplateSha256, Copies=Copies,
                Fields=new Dictionary<string, object>(Fields, StringComparer.Ordinal) };
        }
        internal Dictionary<string, object> ToPayload()
        {
            if (string.IsNullOrWhiteSpace(Station) || Station.Length > 128 || string.IsNullOrWhiteSpace(JobId) || JobId.Length > 192 ||
                string.IsNullOrWhiteSpace(TemplateCode) || TemplateCode.Length > 128 || string.IsNullOrWhiteSpace(PrinterKey) || PrinterKey.Length > 128 ||
                Copies < 1 || Copies > 32767 || Fields == null)
                throw new InvalidOperationException("请连接工位，选择模板和打印机，并填写有效份数。 ");
            var result = new Dictionary<string, object> { {"station",Station}, {"jobId",JobId},
                {"templateCode",TemplateCode}, {"printerKey",PrinterKey}, {"copies",Copies}, {"fields",Fields} };
            if (!string.IsNullOrEmpty(TemplateSha256)) {
                if (TemplateSha256.Length != 64 || !TemplateSha256.All(Uri.IsHexDigit)) throw new InvalidOperationException("模板版本无效，请重新读取远端模板。 ");
                result.Add("templateSha256", TemplateSha256);
            }
            return result;
        }
    }

    internal sealed class RemoteStationClient
    {
        private readonly Uri endpoint;
        private readonly string key;
        private readonly int operationTimeout;
        internal string Endpoint => endpoint.AbsoluteUri;
        internal RemoteStationClient(string address, string apiKey, int timeoutMs = 95000)
        {
            Uri parsed;
            if (!Uri.TryCreate(address, UriKind.Absolute, out parsed) ||
                (parsed.Scheme != "http" && parsed.Scheme != "https") || parsed.UserInfo.Length != 0 ||
                parsed.AbsolutePath != "/" || parsed.Query.Length != 0 || parsed.Fragment.Length != 0 ||
                parsed.Host == "0.0.0.0" || parsed.Host == "*" || parsed.Host == "+")
                throw new ArgumentException("工位地址应为 http://IP:端口/ 或 https://主机:端口/。 ");
            if (apiKey == null || apiKey.Length < 32 || apiKey.Length > 4096 || apiKey.Any(c=>c < 33 || c > 126))
                throw new ArgumentException("请填写工位 API Key，至少 32 位可见 ASCII 字符。 ");
            if (timeoutMs < 1000 || timeoutMs > 120000) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
            endpoint = parsed; key = apiKey; operationTimeout = timeoutMs;
        }
        internal Task<Dictionary<string, object>> GetStatusAsync() => SendAsync("GET", "bearlp/v2/status", null, 5000);
        internal Task<Dictionary<string, object>> GetCatalogAsync() => SendAsync("GET", "bearlp/v2/templates", null, 15000);
        internal Task<Dictionary<string, object>> PreviewAsync(RemotePrintRequest request) => SendAsync("POST", "bearlp/v2/preview", request.ToPayload(), operationTimeout);
        internal Task<Dictionary<string, object>> SubmitAsync(RemotePrintRequest request) => SendAsync("POST", "bearlp/v2/print", request.ToPayload(), operationTimeout);
        internal Task<Dictionary<string, object>> GetJobAsync(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 192) throw new ArgumentException("请填写原作业 ID。 ");
            return SendAsync("GET", "bearlp/v2/jobs/" + Uri.EscapeDataString(id), null, 10000);
        }
        internal static string NewJobId()
        {
            byte[] bytes = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return "lp-" + BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
        private Task<Dictionary<string, object>> SendAsync(string method, string path, Dictionary<string, object> payload, int timeout)
        {
            // Freeze UI input before scheduling background work. Never retry a POST here.
            byte[] body = payload == null ? null : Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload));
            if (body != null && body.Length > 1024 * 1024) throw new InvalidOperationException("字段数据超过工位接口上限。 ");
            return Task.Run(() => {
                var request = (HttpWebRequest)WebRequest.Create(new Uri(endpoint, path));
                request.Method = method; request.Proxy = null; request.AllowAutoRedirect = false;
                request.Timeout = timeout; request.ReadWriteTimeout = timeout;
                request.Headers.Add("X-bearlp-Key", key);
                if (body != null) {
                    request.ContentType = "application/json; charset=utf-8";
                    request.ContentLength = body.Length;
                }
                var deadline = new System.Threading.Timer(_ => { try { request.Abort(); } catch { } },
                    null, timeout, System.Threading.Timeout.Infinite);
                try {
                    if (body != null) using (var output = request.GetRequestStream()) output.Write(body, 0, body.Length);
                    using (var response = (HttpWebResponse)request.GetResponse()) {
                        if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
                            throw new InvalidOperationException("工位返回了重定向或异常状态，未跟随其它地址。 ");
                        var result = ReadResponse(response);
                        if (Text(result,"code") != "0") throw new InvalidOperationException(SafeMessage(Text(result,"message")));
                        return result;
                    }
                } catch (WebException error) {
                    using (var response = error.Response as HttpWebResponse) {
                        if (response != null) {
                            if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.Unauthorized)
                                throw new InvalidOperationException("工位拒绝鉴权，请核对 API Key。 ");
                            try { throw new RemoteResponseException(SafeMessage(Text(ReadResponse(response),"message"))); }
                            catch (RemoteResponseException known) { throw new InvalidOperationException(known.Message); }
                            catch { throw new InvalidOperationException("工位返回异常，请核对目标、模板和队列状态。 "); }
                        }
                    }
                    throw new InvalidOperationException("无法确认工位响应，请检查网络；已提交的作业应使用原 ID 查询，勿直接重发。 ");
                } catch (InvalidOperationException error) {
                    throw new InvalidOperationException(SafeMessage(error.Message));
                } catch {
                    // Malformed JSON/UTF-8 exception messages can contain response bytes.
                    throw new InvalidOperationException("工位响应格式无效或连接中断，请使用原作业 ID 核对结果。 ");
                } finally { deadline.Dispose(); }
            });
        }
        private sealed class RemoteResponseException : Exception { internal RemoteResponseException(string message) : base(message) { } }
        private string SafeMessage(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return "工位返回异常，请检查配置和任务状态。";
            message = message.Replace(key, "[密钥已隐藏]");
            return message.Length > 500 ? message.Substring(0,500) : message;
        }
        private static Dictionary<string, object> ReadResponse(HttpWebResponse response)
        {
            using (var stream = response.GetResponseStream())
            using (var memory = new MemoryStream()) {
                byte[] buffer = new byte[8192]; int read;
                while ((read = stream.Read(buffer,0,buffer.Length)) != 0) {
                    if (memory.Length + read > 8 * 1024 * 1024) throw new InvalidOperationException("工位响应过大。 ");
                    memory.Write(buffer,0,read);
                }
                var result = new JavaScriptSerializer { MaxJsonLength=8*1024*1024 }.DeserializeObject(new UTF8Encoding(false,true).GetString(memory.ToArray())) as Dictionary<string, object>;
                if (result == null) throw new InvalidOperationException("工位返回的数据格式无效。 ");
                return result;
            }
        }
        internal static string Text(Dictionary<string, object> data, string name)
        {
            object value;
            return data != null && data.TryGetValue(name, out value) ? Convert.ToString(value) : "";
        }
        internal static Dictionary<string, object> Object(Dictionary<string, object> data, string name)
        {
            object value;
            return data != null && data.TryGetValue(name,out value) ? value as Dictionary<string,object> : null;
        }
        internal static object[] Items(Dictionary<string, object> data, string name)
        {
            object value;
            return data != null && data.TryGetValue(name,out value) ? value as object[] ?? new object[0] : new object[0];
        }
    }
}
