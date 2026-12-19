using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NAIStudio
{
    internal class ServiceException : Exception
    {
        public ServiceException(string message) : base(message) { }
    }

    internal static class Friendly
    {
        public static string Error(Exception e)
        {
            if (e is ServiceException || e is InvalidDataException) return e.Message;
            if (e is OperationCanceledException || e is TimeoutException) return "等待超时，请稍后再试。已提交的任务可能仍在服务端运行。";
            if (e is HttpRequestException || e is WebException) return "网络连接失败，请检查站点地址、网络和 HTTPS 证书。";
            if (e is UnauthorizedAccessException) return "没有读写权限，请换一个可写的本地文件夹。";
            if (e is FileNotFoundException || e is DirectoryNotFoundException) return "文件或文件夹已移动，请检查保存位置。";
            if (e is System.Security.Cryptography.CryptographicException) return "无法在当前 Windows 账户下解密密钥，请在设置里重新填写。";
            if (e is IOException) return e.Message.StartsWith("原图已保存") || e.Message.StartsWith("请选择本机") ? e.Message : "读写失败，请检查文件是否被占用、磁盘空间和目录权限。";
            if (e is NotSupportedException || e is System.IO.FileFormatException) return "无法解码图片，请检查文件格式或系统的图像解码器。";
            if (e is FormatException || e is ArgumentException || e is InvalidOperationException) return "数据格式不正确，请检查输入或接口返回的内容。";
            return "操作没有完成，请检查设置和文件后重试。";
        }
        public static string Status(int code)
        {
            string reason;
            switch (code)
            {
                case 400: case 422: reason = "请求不被接受，请检查模型和提示词。"; break;
                case 401: reason = "密钥无效或已过期，请检查 API Key。"; break;
                case 402: reason = "账户余额不足或需要付费，请检查站点额度。"; break;
                case 403: reason = "没有访问权限，请检查账户和模型权限。"; break;
                case 404: reason = "找不到接口或图片，请检查接口根地址或链接有效期。"; break;
                case 408: case 504: reason = "站点等待超时，服务端可能仍在处理。"; break;
                case 413: reason = "消息太长，请缩短提示词。"; break;
                case 429: reason = "请求太频繁或额度用完了，请稍后再试。"; break;
                default: reason = code >= 500 ? "站点暂时出错，请稍后再试。" : "站点未能处理请求，请检查地址和访问权限。"; break;
            }
            return "HTTP " + code + "　" + reason;
        }
    }

    internal static class Reply
    {
        static readonly Regex PicturesInText = new Regex(
            @"!\[[^\]\r\n]*\]\(\s*<?(?<url>(?:https?://|data:image/)(?:[^\s<>()]|\([^()\s]*\))+)>?(?:\s+[""'][^""'\r\n]*[""'])?\s*\)",
            RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
        static readonly Regex RawPicture = new Regex(
            @"https?://[^\s<>""'()\[\]]+?\.(?:png|jpe?g|webp|gif|bmp|tiff?)(?:\?[^\s<>""'()\[\]]*)?(?=$|[\s<>""'()\[\]，。；,])",
            RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));

        static object Field(object obj, string key)
        {
            var d = obj as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        static object Root(string data)
        {
            try { return Json.Parse<object>(data); }
            catch { throw new ServiceException("接口没有返回有效的 JSON，请核对接口根地址。"); }
        }
        public static List<string> Models(string body)
        {
            var items = Field(Root(body), "data") as IList;
            if (items == null) throw new ServiceException("没有找到模型列表 data，请确认接口兼容 OpenAI。");
            var result = new List<string>();
            foreach (object item in items)
            {
                var id = Field(item, "id") as string;
                if (!String.IsNullOrWhiteSpace(id)) result.Add(id);
            }
            if (result.Count == 0) throw new ServiceException("已连接，当前账户没有可用的模型。");
            return result.Distinct().OrderByDescending(Texts.IsImageModel).ToList();
        }
        static void Extract(object value, bool direct, List<string> output)
        {
            if (value == null) return;
            string s = value as string;
            if (s != null)
            {
                s = s.Trim();
                if ((direct || s.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) &&
                    (s.StartsWith("http://",StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://",StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)) && s.IndexOfAny(new [] {' ', '\n', '\r', '\t'}) == -1)
                {
                    output.Add(s);
                    return;
                }
                foreach (Match m in PicturesInText.Matches(s)) output.Add(m.Groups["url"].Value);
                foreach (Match m in RawPicture.Matches(PicturesInText.Replace(s, " "))) output.Add(m.Value);
                return;
            }
            if (value is IList)
            {
                foreach (object part in (IList)value) Extract(part, direct, output);
                return;
            }
            Extract(Field(value,"text"), false, output);
            foreach (string key in new [] { "image_url", "url", "image", "images", "src", "output_image" })
                Extract(Field(value,key), true, output);
            var b64 = Field(value, "b64_json") as string;
            if (!String.IsNullOrEmpty(b64)) output.Add("data:image/png;base64," + b64);
        }
        public static List<string> Links(string data)
        {
            var choices = Field(Root(data), "choices") as IList;
            object message = choices == null || choices.Count < 1 ? null : Field(choices[0],"message");
            if (message == null) throw new ServiceException("没有收到 choices[0].message，请检查模型或接口格式。");
            var output = new List<string>();
            try
            {
                Extract(Field(message,"content"), false, output);
                Extract(Field(message,"images"), true, output);
            }
            catch (RegexMatchTimeoutException) { throw new ServiceException("回复过长，无法安全提取图片链接。"); }
            if (output.Count == 0) throw new ServiceException("站点已回复，但没有找到图片链接。请确认选择的是生图模型，或换一条提示词。");
            return output.Distinct().ToList();
        }
    }

    internal sealed partial class Api : IDisposable
    {
        readonly HttpClient client;
        readonly string address;
        readonly string key;
        readonly Uri site;
        readonly int timeout;
        public static string Normalize(string text)
        {
            Uri u;
            if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out u) || !Allowed(u) ||
                !String.IsNullOrEmpty(u.Query) || !String.IsNullOrEmpty(u.Fragment))
                throw new ServiceException("请填写完整的 HTTPS 接口根地址，不要带密钥、参数或锚点。");
            return u.AbsoluteUri.TrimEnd('/');
        }
        static bool Allowed(Uri u)
        {
            return u.IsAbsoluteUri && String.IsNullOrEmpty(u.UserInfo) &&
                (u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback));
        }
        public static string CleanKey(string input)
        {
            var key=(input??"").Trim();
            if(key.StartsWith("Authorization:",StringComparison.OrdinalIgnoreCase))
                key=key.Substring("Authorization:".Length).TrimStart();
            if(key.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)) key=key.Substring(7).TrimStart();
            if(key.Equals("Bearer",StringComparison.OrdinalIgnoreCase) || key.Length==0 || key.Any(ch=>ch<33 || ch>126))
                throw new ServiceException("请只填一行本站 API Key，不要粘贴网页 Cookie 或其他请求头。");
            return key;
        }
        public Api(string url, string token, int seconds = 900, bool useProxy=false)
        {
            address = Normalize(url);
            site = new Uri(address);
            key = CleanKey(token);
            timeout = seconds;
            client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false, UseCookies = false, UseProxy = useProxy, UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            });
            client.Timeout = Timeout.InfiniteTimeSpan;
        }
        public void Dispose() { client.Dispose(); }
        async Task<byte[]> Request(Uri url, string payload, bool api, CancellationToken cancel, Func<string,bool> permit,bool native=false)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(timeout));
                var ct = deadline.Token;
                try
                {
                    for (int hops=0; hops<=5; hops++)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!Allowed(url) || (!site.IsLoopback && url.IsLoopback))
                            throw new ServiceException("已阻止不安全的图片地址，仅允许 HTTPS 图片。");
                        if (!api && !String.Equals(site.GetLeftPart(UriPartial.Authority),url.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase))
                        {
                            if (permit == null || !permit(url.GetLeftPart(UriPartial.Authority)))
                                throw new ServiceException("已跳过未授权的外站图片。");
                        }
                        using (var req = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post, url))
                        {
                            if(native) req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/zip"));
                            if (api) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key);
                            if (payload != null) req.Content = new StringContent(payload, Encoding.UTF8,"application/json");
                            using (var rsp = await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct))
                            {
                                int code = (int)rsp.StatusCode;
                                if (code >= 300 && code < 400)
                                {
                                    if(native) throw NativeRedirect(code,url,rsp.Headers.Location);
                                    if (api || rsp.Headers.Location == null)
                                        throw new ServiceException("接口要求跳转。为保护密钥，请将设置改为最终接口根地址。");
                                    url = new Uri(url, rsp.Headers.Location);
                                    continue;
                                }
                                if(native && (code==401 || code==403))
                                    throw new NativeRequestException(code,code==401?"站点未接受出图凭据":"站点拒绝出图请求",
                                        code==401?"请核对本站 API Key。":"请检查站点访问限制和模型权限。","请求被拒绝");
                                if (!rsp.IsSuccessStatusCode) throw new ServiceException(Friendly.Status(code));
                                if(native && rsp.Content.Headers.ContentType!=null &&
                                    String.Equals(rsp.Content.Headers.ContentType.MediaType,"text/html",StringComparison.OrdinalIgnoreCase))
                                    throw new NativeRequestException(code,"收到网页，未收到 ZIP 图片包","请核对原生 API 地址。","返回 HTML 网页");
                                int limit = api ? 64*1024*1024 : Pictures.Limit;
                                if (rsp.Content.Headers.ContentLength > limit) throw new ServiceException("返回文件过大。单张图片上限 48 MB，接口回复上限 64 MB。");
                                using (ct.Register(() => rsp.Dispose()))
                                using (var source = await rsp.Content.ReadAsStreamAsync())
                                using (var buffer = new MemoryStream())
                                {
                                    var block = new byte[81920];
                                    int n;
                                    while ((n = await source.ReadAsync(block,0,block.Length,ct)) > 0)
                                    {
                                        if (buffer.Length+n > limit) throw new ServiceException("回复超过大小限制，已停止下载。");
                                        buffer.Write(block,0,n);
                                    }
                                    ct.ThrowIfCancellationRequested();
                                    return buffer.ToArray();
                                }
                            }
                        }
                    }
                    throw new ServiceException("图片链接跳转次数过多。");
                }
                catch
                {
                    cancel.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) throw new TimeoutException();
                    throw;
                }
            }
        }
        public async Task<List<string>> Models(CancellationToken cancel)
        {
            var data = await Request(new Uri(address+"/models"),null,true,cancel,null);
            return await Task.Run(() => Reply.Models(Encoding.UTF8.GetString(data).TrimStart('\uFEFF')),cancel);
        }
        public async Task<List<string>> Generate(string model, string prompt, CancellationToken cancel, string reference=null)
        {
            var payload = await Task.Run(()=>{
                object content=prompt;
                if(reference!=null)
                    content=new object[] {
                        new {type="text",text=prompt},
                        new {type="image_url",image_url=new {url=reference}}
                    };
                return Json.Encode(new { model = model, messages = new [] { new { role = "user", content = content } }, stream = false });
            },cancel);
            try
            {
                var data = await Request(new Uri(address+"/chat/completions"),payload,true,cancel,null);
                return await Task.Run(() => Reply.Links(Encoding.UTF8.GetString(data).TrimStart('\uFEFF')),cancel);
            }
            catch(ServiceException e)
            {
                if(reference!=null && Regex.IsMatch(e.Message,@"^HTTP (400|413|415|422)\b"))
                    throw new ServiceException(e.Message.Substring(0,8)+"　站点未接受图文消息。请换支持参考图的模型、缩小图片或移除参考图。未自动重发。");
                throw;
            }
        }
        public async Task<byte[]> Download(string link, Func<string,bool> permit, CancellationToken cancel)
        {
            if (link.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))
            {
                int comma = link.IndexOf(',');
                if (comma < 0 || !link.Substring(0,comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase))
                    throw new ServiceException("图片内嵌数据格式无效。");
                return await Task.Run(() => Convert.FromBase64String(link.Substring(comma+1)),cancel);
            }
            Uri url;
            if (!Uri.TryCreate(WebUtility.HtmlDecode(link),UriKind.Absolute,out url)) throw new ServiceException("图片链接格式不正确。");
            return await Request(url,null,false,cancel,permit);
        }
    }
}
