using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AILauncher.Services
{
    internal sealed class Handoff
    {
        public string From { get; set; }
        public string To { get; set; }
        public string SourceId { get; set; }
        public string TargetId { get; set; }
        public string Text { get; set; }
        public string Result { get; set; }
        public DateTime Created { get; set; }
        public string Route { get { return From + "  →  " + To; } }
        public string Summary
        {
            get
            {
                var source = Result ?? Text ?? "";
                int count = Math.Min(96, source.Length);
                if (count > 0 && char.IsHighSurrogate(source[count - 1])) count--;
                return source.Substring(0, count).Replace('\r', ' ').Replace('\n', ' ');
            }
        }
        public string Stamp { get { return Created.ToString("HH:mm"); } }
        public bool HasResult { get { return Result != null; } }
        public bool CanReceiveReply { get { return Result == null; } }
        public string ActionText { get { return Result == null ? "载入" : "接力"; } }
    }

    /// <summary>Session-only handoff ledger. No background clipboard monitoring, disk or telemetry.</summary>
    internal sealed class HandoffLog
    {
        public const int MaxLength = 32000;
        public const int Limit = 20;
        private readonly List<Handoff> _items = new List<Handoff>();
        public IEnumerable<Handoff> Items { get { return _items; } }
        public void Record(Handoff item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > MaxLength)
                throw new ArgumentException("交接正文应为 1 至 32000 字符。");
            if (item.Result != null && (string.IsNullOrWhiteSpace(item.Result) || item.Result.Length > MaxLength))
                throw new ArgumentException("回复应为 1 至 32000 字符。");
            item.Created = DateTime.Now;
            _items.Insert(0, item);
            if (_items.Count > Limit) _items.RemoveRange(Limit, _items.Count - Limit);
        }
        public bool Receive(Handoff item, string reply)
        {
            if (item == null || !_items.Contains(item) || item.HasResult ||
                string.IsNullOrWhiteSpace(reply) || reply.Length > MaxLength) return false;
            item.Result = reply;
            return true;
        }
        public void Clear() { _items.Clear(); }
    }

    /// <summary>
    /// Optional direct handoff to an explicitly configured OpenAI-compatible process on this PC.
    /// No redirects, proxies, DNS or authentication. Only the current reviewed draft is sent.
    /// </summary>
    internal static class LocalModelClient
    {
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            Timeout = TimeSpan.FromMinutes(3),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };

        public static bool TryEndpoint(string text, out Uri normalized)
        {
            normalized = null;
            Uri uri;
            if (!Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                (uri.Host != "127.0.0.1" && uri.Host != "localhost" && uri.Host != "[::1]") ||
                uri.Port <= 0 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return false;
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path != "" && path != "/v1" && path != "/v1/chat/completions") return false;
            normalized = new UriBuilder(uri.Scheme, uri.Host == "localhost" ? "127.0.0.1" : uri.Host,
                uri.Port, "/v1/chat/completions").Uri;
            return true;
        }

        public static async Task<string> CompleteAsync(string endpoint, string model, string draft, CancellationToken token)
        {
            Uri uri;
            if (!TryEndpoint(endpoint, out uri) || string.IsNullOrWhiteSpace(model) || model.Length > 256 ||
                model.Any(char.IsControl) || string.IsNullOrWhiteSpace(draft) || draft.Length > HandoffLog.MaxLength)
                throw new ArgumentException("请检查本机模型地址、模型名和正文。");
            var payload = new Request { Model = model, Messages = new[] { new Message { Role = "user", Content = draft } } };
            byte[] bytes;
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Request)).WriteObject(stream, payload);
                bytes = stream.ToArray();
            }
            using (var body = new ByteArrayContent(bytes))
            {
                body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                using (var response = await Client.PostAsync(uri, body, token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new InvalidOperationException("本机服务返回 HTTP " + (int)response.StatusCode + "。请检查模型与端口。");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        token.ThrowIfCancellationRequested();
                        var result = new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream) as Reply;
                        var first = result == null || result.Choices == null ? null : result.Choices.FirstOrDefault();
                        if (first == null || first.Message == null || string.IsNullOrWhiteSpace(first.Message.Content))
                            throw new InvalidOperationException("未收到文字回复，请检查接口是否兼容。");
                        if (first.Message.Content.Length > HandoffLog.MaxLength)
                            throw new InvalidOperationException("回复超过 32000 字符。请缩短要求或在模型端限制长度。");
                        return first.Message.Content;
                    }
                }
            }
        }

        [DataContract] private sealed class Request
        {
            [DataMember(Name = "model")] public string Model { get; set; }
            [DataMember(Name = "messages")] public Message[] Messages { get; set; }
            [DataMember(Name = "stream")] public bool Stream { get; set; }
        }
        [DataContract] private sealed class Message
        {
            [DataMember(Name = "role")] public string Role { get; set; }
            [DataMember(Name = "content")] public string Content { get; set; }
        }
        [DataContract] private sealed class Reply
        {
            [DataMember(Name = "choices")] public Choice[] Choices { get; set; }
        }
        [DataContract] private sealed class Choice
        {
            [DataMember(Name = "message")] public Message Message { get; set; }
        }
    }
}
