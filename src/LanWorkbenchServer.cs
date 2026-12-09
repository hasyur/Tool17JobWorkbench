using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tool17
{
    internal sealed class LanWorkbenchServer : IDisposable
    {
        internal const int Port = 8765;
        private const int MaxRequests = 8;
        private const int MaxBodyBytes = 64 * 1024;
        private readonly HttpListener _listener;
        private readonly Uri _baseUri;
        private readonly string _token;
        private readonly Func<IPAddress, bool> _allowsClient;
        private readonly Func<LanWorkbenchServer, HttpListenerRequest, byte[], Task<LanReply>> _dispatch;
        private readonly Dictionary<string, StaticAsset> _assets = new Dictionary<string, StaticAsset>(StringComparer.Ordinal);
        private int _inFlight;

        public LanWorkbenchServer(string prefix, string assetFolder, Func<IPAddress, bool> allowsClient,
            Func<LanWorkbenchServer, HttpListenerRequest, byte[], Task<LanReply>> dispatch)
        {
            _baseUri = new Uri(prefix);
            _allowsClient = allowsClient;
            _dispatch = dispatch;
            byte[] secret = new byte[32];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create()) generator.GetBytes(secret);
            _token = Convert.ToBase64String(secret).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            _assets.Add("/", ReadAsset(assetFolder, "index.html", "text/html; charset=utf-8"));
            _assets.Add("/styles.css", ReadAsset(assetFolder, "styles.css", "text/css; charset=utf-8"));
            _assets.Add("/app.js", ReadAsset(assetFolder, "app.js", "text/javascript; charset=utf-8"));
            _listener = new HttpListener();
            _listener.Prefixes.Add(prefix);
            _listener.IgnoreWriteExceptions = true;
        }

        public string AccessLink { get { return _baseUri.AbsoluteUri + "#" + _token; } }

        public void Start()
        {
            _listener.Start();
            Task ignored = AcceptAsync();
        }

        public void Dispose()
        {
            _listener.Close();
        }

        private async Task AcceptAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { return; }
                catch (HttpListenerException) { return; }

                if (Interlocked.Increment(ref _inFlight) > MaxRequests)
                {
                    Interlocked.Decrement(ref _inFlight);
                    context.Response.StatusCode = 429;
                    context.Response.Close();
                    continue;
                }

                Task ignored = HandleAsync(context);
            }
        }

        private async Task HandleAsync(HttpListenerContext context)
        {
            HttpListenerResponse response = context.Response;
            try { await ServeAsync(context).ConfigureAwait(false); }
            catch (IOException) { }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
                response.Close();
            }
        }

        private async Task ServeAsync(HttpListenerContext context)
        {
            HttpListenerResponse response = context.Response;
            bool failed = false;
            try
            {
                AddResponseHeaders(response);
                HttpListenerRequest request = context.Request;
                if (!_allowsClient(request.RemoteEndPoint.Address) ||
                    !String.Equals(request.Headers["Host"], _baseUri.Authority, StringComparison.OrdinalIgnoreCase))
                {
                    await WriteReplyAsync(response, LanReply.Error(403, "此地址无法访问局域网工作台。"));
                    return;
                }

                string path = request.Url.AbsolutePath;
                StaticAsset asset;
                if (request.HttpMethod == "GET" && _assets.TryGetValue(path, out asset))
                {
                    await WriteAsync(response, asset.ContentType, asset.Bytes);
                    return;
                }

                if (!path.StartsWith("/api/", StringComparison.Ordinal))
                {
                    await WriteReplyAsync(response, LanReply.Error(404, "未找到此页面。"));
                    return;
                }

                if (!IsSameOrigin(request))
                {
                    await WriteReplyAsync(response, LanReply.Error(403, "此请求来源不受支持。"));
                    return;
                }
                if (!IsAuthorized(request.Headers["Authorization"]))
                {
                    response.AddHeader("WWW-Authenticate", "Bearer");
                    await WriteReplyAsync(response, LanReply.Error(401, "请使用主机复制的完整访问链接。"));
                    return;
                }
                if (request.HttpMethod != "GET" && request.HttpMethod != "POST")
                {
                    await WriteReplyAsync(response, LanReply.Error(405, "此请求方法不受支持。"));
                    return;
                }

                byte[] body = null;
                if (request.HttpMethod == "POST")
                {
                    string contentType = (request.ContentType ?? String.Empty).Split(';')[0].Trim();
                    if (!String.Equals(contentType, "application/json", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteReplyAsync(response, LanReply.Error(415, "请求须使用 JSON 格式。"));
                        return;
                    }
                    if (request.ContentLength64 <= 0)
                    {
                        await WriteReplyAsync(response, LanReply.Error(411, "请提供固定长度的请求内容。"));
                        return;
                    }
                    if (request.ContentLength64 > MaxBodyBytes)
                    {
                        await WriteReplyAsync(response, LanReply.Error(413, "请求内容超过 64 KB。"));
                        return;
                    }

                    Task<byte[]> read = ReadBodyAsync(request);
                    if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(7))) != read)
                    {
                        response.Abort();
                        return;
                    }
                    body = await read;
                    if (body == null)
                    {
                        await WriteReplyAsync(response, LanReply.Error(400, "请求内容不完整。"));
                        return;
                    }
                }

                LanReply reply = await _dispatch(this, request, body);
                await WriteReplyAsync(response, reply);
            }
            catch (IOException) { throw; }
            catch (HttpListenerException) { throw; }
            catch (ObjectDisposedException) { throw; }
            catch (Exception) { failed = true; }
            if (failed) await WriteReplyAsync(response, LanReply.Error(500, "主机暂时无法处理此请求。"));
        }

        private static async Task<byte[]> ReadBodyAsync(HttpListenerRequest request)
        {
            byte[] bytes = new byte[(int)request.ContentLength64];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = await request.InputStream.ReadAsync(bytes, offset, bytes.Length - offset).ConfigureAwait(false);
                if (read == 0) return null;
                offset += read;
            }
            return bytes;
        }

        private bool IsSameOrigin(HttpListenerRequest request)
        {
            string origin = request.Headers["Origin"];
            if (origin != null && !String.Equals(origin, _baseUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                return false;
            string site = request.Headers["Sec-Fetch-Site"];
            return site == null || site == "same-origin" || site == "none";
        }

        private bool IsAuthorized(string authorization)
        {
            const string scheme = "Bearer ";
            if (authorization == null || !authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ||
                authorization.Length != scheme.Length + _token.Length) return false;
            int different = 0;
            for (int i = 0; i < _token.Length; i++) different |= _token[i] ^ authorization[scheme.Length + i];
            return different == 0;
        }

        private static void AddResponseHeaders(HttpListenerResponse response)
        {
            response.KeepAlive = false;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["X-Frame-Options"] = "DENY";
            response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        }

        private static Task WriteReplyAsync(HttpListenerResponse response, LanReply reply)
        {
            response.StatusCode = reply.Status;
            if (reply.ETag != null) response.Headers["ETag"] = reply.ETag;
            using (MemoryStream stream = new MemoryStream())
            {
                new DataContractJsonSerializer(reply.Data.GetType()).WriteObject(stream, reply.Data);
                return WriteAsync(response, "application/json; charset=utf-8", stream.ToArray());
            }
        }

        private static Task WriteAsync(HttpListenerResponse response, string contentType, byte[] bytes)
        {
            response.ContentType = contentType;
            response.ContentLength64 = bytes.Length;
            return response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
        }

        private static StaticAsset ReadAsset(string folder, string file, string contentType)
        {
            return new StaticAsset { ContentType = contentType, Bytes = File.ReadAllBytes(Path.Combine(folder, file)) };
        }

        private sealed class StaticAsset
        {
            public string ContentType;
            public byte[] Bytes;
        }
    }

    internal sealed class LanReply
    {
        public int Status { get; private set; }
        public object Data { get; private set; }
        public string ETag { get; private set; }

        private LanReply(int status, object data, string etag)
        {
            Status = status;
            Data = data;
            ETag = etag;
        }

        public static LanReply Ok(object data, string etag = null) { return new LanReply(200, data, etag); }
        public static LanReply Saved(string etag = null) { return Ok(new SaveResult { Ok = true }, etag); }
        public static LanReply Error(int status, string message) { return new LanReply(status, new ErrorResult { Error = message }, null); }

        [DataContract]
        private sealed class SaveResult
        {
            [DataMember(Name = "ok")] public bool Ok { get; set; }
        }

        [DataContract]
        private sealed class ErrorResult
        {
            [DataMember(Name = "error")] public string Error { get; set; }
        }
    }

    [DataContract]
    internal sealed class LanSettings
    {
        [DataMember(Name = "searchTerms", IsRequired = true)] public string[] SearchTerms { get; set; }
        [DataMember(Name = "city", IsRequired = true)] public string City { get; set; }
        [DataMember(Name = "cityCode", IsRequired = true)] public string CityCode { get; set; }
        [DataMember(Name = "salaryMinK", IsRequired = true)] public int SalaryMinK { get; set; }
        [DataMember(Name = "salaryMaxK", IsRequired = true)] public int SalaryMaxK { get; set; }
        [DataMember(Name = "experienceFilters", IsRequired = true)] public string[] ExperienceFilters { get; set; }
        [DataMember(Name = "blockedCompanies", IsRequired = true)] public string[] BlockedCompanies { get; set; }
        [DataMember(Name = "excludedTitleTerms", IsRequired = true)] public string[] ExcludedTitleTerms { get; set; }
        [DataMember(Name = "descriptionKeywords", IsRequired = true)] public string[] DescriptionKeywords { get; set; }
        [DataMember(Name = "autoSync", IsRequired = true)] public bool AutoSync { get; set; }
        [DataMember(Name = "syncIntervalHours", IsRequired = true)] public int SyncIntervalHours { get; set; }

        public static LanSettings FromUserSettings(UserSettings settings)
        {
            return new LanSettings
            {
                SearchTerms = Values(settings.SearchTerms).ToArray(),
                City = settings.City,
                CityCode = settings.CityCode,
                SalaryMinK = settings.SalaryMinK,
                SalaryMaxK = settings.SalaryMaxK,
                ExperienceFilters = Values(settings.ExperienceFilters).ToArray(),
                BlockedCompanies = Values(settings.BlockedCompanies).ToArray(),
                ExcludedTitleTerms = Values(settings.ExcludedTitleTerms).ToArray(),
                DescriptionKeywords = Values(settings.DescriptionKeywords).ToArray(),
                AutoSync = settings.AutoSync,
                SyncIntervalHours = settings.SyncIntervalHours
            };
        }

        public UserSettings ToUserSettings()
        {
            return new UserSettings
            {
                SearchTerms = Values(SearchTerms).ToList(),
                City = City,
                CityCode = CityCode,
                SalaryMinK = SalaryMinK,
                SalaryMaxK = SalaryMaxK,
                ExperienceFilters = Values(ExperienceFilters).ToList(),
                BlockedCompanies = Values(BlockedCompanies).ToList(),
                ExcludedTitleTerms = Values(ExcludedTitleTerms).ToList(),
                DescriptionKeywords = Values(DescriptionKeywords).ToList(),
                AutoSync = AutoSync,
                SyncIntervalHours = SyncIntervalHours
            };
        }

        private static IEnumerable<string> Values(IEnumerable<string> values) { return values ?? Enumerable.Empty<string>(); }

        public static bool AreEqual(UserSettings left, UserSettings right)
        {
            return left.City == right.City && left.CityCode == right.CityCode && left.SalaryMinK == right.SalaryMinK &&
                left.SalaryMaxK == right.SalaryMaxK && left.AutoSync == right.AutoSync && left.SyncIntervalHours == right.SyncIntervalHours &&
                Values(left.SearchTerms).SequenceEqual(Values(right.SearchTerms)) &&
                Values(left.ExperienceFilters).SequenceEqual(Values(right.ExperienceFilters)) &&
                Values(left.BlockedCompanies).SequenceEqual(Values(right.BlockedCompanies)) &&
                Values(left.ExcludedTitleTerms).SequenceEqual(Values(right.ExcludedTitleTerms)) &&
                Values(left.DescriptionKeywords).SequenceEqual(Values(right.DescriptionKeywords));
        }
    }
}
