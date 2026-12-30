using MediaBrowser.Common.Net;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Plugins.TuneIn
{
    public sealed class TuneInResponseDiagnostic
    {
        public int StatusCode { get; set; }
        public string RetryAfter { get; set; }
        public string ServerHint { get; set; }
        public string ContentType { get; set; }
        public string ContentCharset { get; set; }
        public string ContentEncoding { get; set; }
        public long? ContentLength { get; set; }
        public int? BodyBytesRead { get; set; }
        public bool? RedactionRemovedAllText { get; set; }
        public string CloudflareRayId { get; set; }
        public string CloudflareMitigation { get; set; }
        public string BodyPreview { get; set; }
        public string BodyStatus { get; set; }
        public string RequestUserAgent { get; set; }
        public string RequestAccept { get; set; }
        public string ConfiguredHttpVersion { get; set; }
        public string EffectiveHttpVersion { get; set; }
        public string ProxyConfiguration { get; set; }
        public int? ForbiddenRetriesUsed { get; set; }
        public bool ComparisonAvailable { get; set; }
        public TuneInResponseDiagnostic Comparison { get; set; }
        public DateTime CapturedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; }
    }

    internal static class TuneInResponseDiagnostics
    {
        private const int MaximumBytes = 4096;
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
        private static readonly object Gate = new object();
        private static TuneInResponseDiagnostic latest;
        private static TuneInResponseDiagnostic latestComparison;
        private static string replayUrl;
        private static string[] replaySensitiveValues;
        private static bool replayUsed;
        private static Timer expiryTimer;
        private static long generation;
        private static readonly HttpClient DirectClient = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }) { Timeout = Timeout.InfiniteTimeSpan };

        internal static void Clear()
        {
            lock (Gate)
            {
                generation++;
                latest = null;
                latestComparison = null;
                replayUrl = null;
                replaySensitiveValues = null;
                replayUsed = false;
                expiryTimer?.Dispose();
                expiryTimer = null;
            }
        }

        internal static TuneInResponseDiagnostic Get()
        {
            lock (Gate)
            {
                if (latest == null || latest.ExpiresUtc <= DateTime.UtcNow)
                {
                    latest = null;
                    latestComparison = null;
                    replayUrl = null;
                    replaySensitiveValues = null;
                    expiryTimer?.Dispose();
                    expiryTimer = null;
                    throw new InvalidOperationException("No recent catalog response is available.");
                }
                return new TuneInResponseDiagnostic
                {
                    StatusCode = latest.StatusCode, RetryAfter = latest.RetryAfter,
                    ServerHint = latest.ServerHint, ContentType = latest.ContentType,
                    ContentCharset = latest.ContentCharset, ContentEncoding = latest.ContentEncoding,
                    ContentLength = latest.ContentLength, BodyBytesRead = latest.BodyBytesRead,
                    RedactionRemovedAllText = latest.RedactionRemovedAllText,
                    CloudflareRayId = latest.CloudflareRayId, CloudflareMitigation = latest.CloudflareMitigation,
                    BodyPreview = latest.BodyPreview, BodyStatus = latest.BodyStatus,
                    RequestUserAgent = latest.RequestUserAgent, RequestAccept = latest.RequestAccept,
                    ConfiguredHttpVersion = latest.ConfiguredHttpVersion, EffectiveHttpVersion = latest.EffectiveHttpVersion,
                    ProxyConfiguration = latest.ProxyConfiguration, ForbiddenRetriesUsed = latest.ForbiddenRetriesUsed,
                    ComparisonAvailable = replayUrl != null && !replayUsed,
                    Comparison = latestComparison,
                    CapturedUtc = latest.CapturedUtc, ExpiresUtc = latest.ExpiresUtc
                };
            }
        }

        internal static long BeginCapture()
        {
            lock (Gate) return generation;
        }

        internal static Task<TuneInResponseDiagnostic> CompareAsync(CancellationToken token)
        {
            return CompareAsync(SendDirectAsync, token);
        }

        private static async Task<HttpResponseMessage> SendDirectAsync(Uri uri, CancellationToken token)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                return await DirectClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }

        internal static async Task<TuneInResponseDiagnostic> CompareAsync(
            Func<Uri, CancellationToken, Task<HttpResponseMessage>> send, CancellationToken token)
        {
            string url;
            string[] sensitiveValues;
            TuneInResponseDiagnostic original;
            long captureGeneration;
            lock (Gate)
            {
                if (latest == null || latest.ExpiresUtc <= DateTime.UtcNow || replayUrl == null || replayUsed)
                    throw new InvalidOperationException("No unused recent request is available for comparison.");
                original = latest;
                captureGeneration = generation;
                url = replayUrl;
                sensitiveValues = replaySensitiveValues;
                replayUsed = true;
                replayUrl = null;
                replaySensitiveValues = null;
            }

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    using (var response = await send(new Uri(url), deadline.Token).ConfigureAwait(false))
                    {
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var name in new[] { "Server", "Retry-After", "CF-Ray", "cf-mitigated" })
                            if (response.Headers.TryGetValues(name, out var values)) headers[name] = string.Join(",", values);
                        foreach (var name in new[] { "Content-Type", "Content-Encoding", "Content-Length" })
                            if (response.Content != null && response.Content.Headers.TryGetValues(name, out var values))
                                headers[name] = string.Join(",", values);
                        using (var converted = new HttpResponseInfo
                        {
                            StatusCode = response.StatusCode,
                            Headers = headers,
                            ContentType = Header(headers, "Content-Type"),
                            Content = response.IsSuccessStatusCode || response.Content == null
                                ? null : await response.Content.ReadAsStreamAsync().ConfigureAwait(false)
                        })
                        {
                            var result = await ReadResponseAsync(converted, sensitiveValues, deadline.Token).ConfigureAwait(false);
                            result.RequestUserAgent = "Not explicitly configured; actual wire header unknown";
                            result.RequestAccept = "Not explicitly configured; actual wire header unknown";
                            result.ConfiguredHttpVersion = SafeHttpVersion(response.RequestMessage?.Version);
                            result.EffectiveHttpVersion = SafeHttpVersion(response.Version);
                            result.ProxyConfiguration = "System/default proxy enabled; effective proxy unknown";
                            if (response.IsSuccessStatusCode) result.BodyStatus = "Successful response body omitted";
                            lock (Gate)
                            {
                                if (captureGeneration != generation || !ReferenceEquals(latest, original)
                                    || original.ExpiresUtc <= DateTime.UtcNow)
                                    throw new InvalidOperationException("The original response expired or was cleared.");
                                result.ExpiresUtc = original.ExpiresUtc;
                                latestComparison = result;
                            }
                            return result;
                        }
                    }
                }
                catch (Exception error) when (error is HttpRequestException || error is IOException
                    || error is OperationCanceledException || error is TimeoutException
                    || error is System.Net.Sockets.SocketException)
                {
                    throw new InvalidOperationException("The direct comparison request failed or timed out.");
                }
            }
        }

        private static bool IsTrustedReplayUrl(string value)
        {
            return value != null && value.Length <= 8192
                && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && uri.Fragment.Length == 0 && uri.Host.Equals("opml.radiotime.com", StringComparison.OrdinalIgnoreCase)
                && (uri.AbsolutePath == "/Browse.ashx" || uri.AbsolutePath == "/Tune.ashx");
        }

        internal static async Task CaptureAsync(HttpResponseInfo response, IEnumerable<string> sensitiveValues,
            CancellationToken token, long captureGeneration, string requestUrl = null, int? forbiddenRetriesUsed = null)
        {
            var values = sensitiveValues?.ToArray();
            var result = await ReadResponseAsync(response, values, token).ConfigureAwait(false);
            result.RequestUserAgent = "Unknown (Emby transport hidden)";
            result.RequestAccept = "Unknown (Emby transport hidden)";
            result.ConfiguredHttpVersion = "Unknown (Emby transport hidden)";
            result.EffectiveHttpVersion = "Unknown (Emby transport hidden)";
            result.ProxyConfiguration = "Unknown (Emby transport hidden)";
            result.ForbiddenRetriesUsed = forbiddenRetriesUsed;
            token.ThrowIfCancellationRequested();
            lock (Gate)
            {
                if (captureGeneration != generation) return;
                latest = result;
                latestComparison = null;
                replayUrl = IsTrustedReplayUrl(requestUrl) ? requestUrl : null;
                replaySensitiveValues = replayUrl == null ? null : values;
                replayUsed = false;
                expiryTimer?.Dispose();
                expiryTimer = new Timer(_ =>
                {
                    lock (Gate)
                        if (ReferenceEquals(latest, result))
                        {
                            latest = null;
                            latestComparison = null;
                            replayUrl = null;
                            replaySensitiveValues = null;
                            expiryTimer?.Dispose();
                            expiryTimer = null;
                        }

                }, null, Lifetime, Timeout.InfiniteTimeSpan);
            }
        }

        private static string SafeHttpVersion(Version version)
        {
            if (version == null || version.Major < 0 || version.Major > 9 || version.Minor < 0 || version.Minor > 9)
                return "Unknown";
            return version.Major.ToString(CultureInfo.InvariantCulture) + "." + version.Minor.ToString(CultureInfo.InvariantCulture);
        }

        private static async Task<TuneInResponseDiagnostic> ReadResponseAsync(HttpResponseInfo response,
            IEnumerable<string> sensitiveValues, CancellationToken token)
        {
            var now = DateTime.UtcNow;
            var rawContentType = string.IsNullOrWhiteSpace(response.ContentType)
                ? Header(response.Headers, "Content-Type") : response.ContentType;
            var contentType = SafeContentType(rawContentType);
            var result = new TuneInResponseDiagnostic
            {
                StatusCode = (int)response.StatusCode, CapturedUtc = now, ExpiresUtc = now + Lifetime,
                RetryAfter = SafeRetryAfter(response.Headers), ServerHint = SafeServerHint(response.Headers),
                ContentType = contentType, ContentCharset = SafeCharset(rawContentType),
                ContentEncoding = SafeContentEncoding(response.Headers), CloudflareRayId = SafeCloudflareRayId(response.Headers),
                ContentLength = SafeContentLength(response.Headers),
                CloudflareMitigation = SafeCloudflareMitigation(response.Headers),
                BodyStatus = "Unavailable"
            };
            if (response.Content != null && MayContainText(contentType))
            {
                using (var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    readCancellation.CancelAfter(TimeSpan.FromSeconds(2));
                    var read = ReadPreviewAsync(response.Content, readCancellation.Token);
                    var timeout = Task.Delay(TimeSpan.FromSeconds(2), token);
                    var completed = await Task.WhenAny(read, timeout).ConfigureAwait(false);
                    if (completed == read)
                    {
                        try
                        {
                            var bytes = await read.ConfigureAwait(false);
                            result.BodyBytesRead = bytes.Length;
                            if (TryDecodeText(bytes, out var text))
                            {
                                result.BodyPreview = Redact(text, sensitiveValues);
                                result.RedactionRemovedAllText = !string.IsNullOrWhiteSpace(text)
                                    && string.IsNullOrWhiteSpace(result.BodyPreview);
                                result.BodyStatus = bytes.Length == 0 ? "Empty"
                                    : bytes.Length == MaximumBytes ? "Truncated" : "Captured";
                            }
                            else result.BodyStatus = "Non-text or invalid UTF-8 response omitted";
                        }
                        catch (Exception error) when (error is IOException || error is OperationCanceledException
                            || error is ObjectDisposedException || error is NotSupportedException
                            || error is InvalidOperationException || error is System.Net.Http.HttpRequestException
                            || error is System.Net.Sockets.SocketException || error is TimeoutException
                            || error is UnauthorizedAccessException)
                        {
                            result.BodyStatus = "Read failed";
                        }
                    }
                    else
                    {
                        readCancellation.Cancel();
                        result.BodyStatus = "Read timed out";
                        _ = read.ContinueWith(task => { var ignored = task.Exception; },
                            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    }
                }
            }
            else if (response.Content != null)
                result.BodyStatus = "Non-text response omitted";
            token.ThrowIfCancellationRequested();
            return result;
        }

        private static async Task<byte[]> ReadPreviewAsync(Stream stream, CancellationToken token)
        {
            var buffer = new byte[MaximumBytes];
            var length = 0;
            while (length < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer, length, buffer.Length - length, token).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
            }
            return buffer.Take(length).ToArray();
        }

        private static bool MayContainText(string contentType)
        {
            if (string.IsNullOrEmpty(contentType)) return true;
            if (contentType.StartsWith("text/", StringComparison.Ordinal)
                || contentType.EndsWith("+json", StringComparison.Ordinal)
                || contentType.EndsWith("+xml", StringComparison.Ordinal)) return true;
            return !contentType.StartsWith("image/", StringComparison.Ordinal)
                && !contentType.StartsWith("audio/", StringComparison.Ordinal)
                && !contentType.StartsWith("video/", StringComparison.Ordinal)
                && contentType != "application/pdf"
                && contentType != "application/zip"
                && contentType != "application/gzip";
        }

        private static bool TryDecodeText(byte[] bytes, out string text)
        {
            text = null;
            try
            {
                var decoder = new UTF8Encoding(false, true).GetDecoder();
                var chars = new char[bytes.Length];
                decoder.Convert(bytes, 0, bytes.Length, chars, 0, chars.Length, bytes.Length < MaximumBytes,
                    out _, out var charsUsed, out _);
                for (var i = 0; i < charsUsed; i++)
                    if (char.IsControl(chars[i]) && chars[i] != '\r' && chars[i] != '\n' && chars[i] != '\t')
                        return false;
                text = new string(chars, 0, charsUsed);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }

        private static string Header(IDictionary<string, string> headers, string name)
        {
            return headers?.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
        }

        private static string SafeContentType(string value)
        {
            var type = value?.Split(';')[0].Trim();
            return !string.IsNullOrEmpty(type) && type.Length <= 127
                && Regex.IsMatch(type, @"\A[a-zA-Z0-9!#$&^_.+-]+/[a-zA-Z0-9!#$&^_.+-]+\z")
                ? type.ToLowerInvariant() : null;
        }

        private static string SafeCloudflareRayId(IDictionary<string, string> headers)
        {
            var value = Header(headers, "CF-Ray")?.Trim();
            return value != null && Regex.IsMatch(value, @"\A[0-9a-fA-F]{16,32}-[a-zA-Z]{3}\z") ? value : null;
        }

        private static string SafeCharset(string contentType)
        {
            if (string.IsNullOrEmpty(contentType) || contentType.Length > 512) return null;
            var match = Regex.Match(contentType, @"(?:^|;)\s*charset\s*=\s*""?([a-zA-Z0-9._-]{1,40})""?\s*(?:;|$)",
                RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            var value = match.Groups[1].Value.ToLowerInvariant();
            return new[] { "utf-8", "utf8", "us-ascii", "iso-8859-1", "windows-1252" }.Contains(value)
                ? value : "other";
        }

        private static string SafeContentEncoding(IDictionary<string, string> headers)
        {
            var value = Header(headers, "Content-Encoding")?.Trim().ToLowerInvariant();
            return new[] { "identity", "gzip", "deflate", "br", "zstd" }.Contains(value) ? value : null;
        }

        private static long? SafeContentLength(IDictionary<string, string> headers)
        {
            var value = Header(headers, "Content-Length");
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length >= 0
                ? (long?)length : null;
        }

        private static string SafeCloudflareMitigation(IDictionary<string, string> headers)
        {
            return string.Equals(Header(headers, "cf-mitigated")?.Trim(), "challenge", StringComparison.OrdinalIgnoreCase)
                ? "challenge" : null;
        }

        private static string SafeRetryAfter(IDictionary<string, string> headers)
        {
            var value = Header(headers, "Retry-After");
            if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
                return seconds.ToString(CultureInfo.InvariantCulture);
            if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date.ToUniversalTime().ToString("r", CultureInfo.InvariantCulture);
            return null;
        }

        private static string SafeServerHint(IDictionary<string, string> headers)
        {
            var value = Header(headers, "Server");
            return new[] { "cloudflare", "AkamaiGHost", "envoy", "nginx", "awselb/2.0", "varnish" }
                .FirstOrDefault(name => string.Equals(name, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static string Redact(string body, IEnumerable<string> sensitiveValues)
        {
            body = WebUtility.HtmlDecode(body);
            body = Regex.Replace(body, @"(?is)<(script|style)\b[^>]*>.*?</\1\s*>", " ");
            body = Regex.Replace(body, @"(?s)<[^>]*>", " ");
            body = Regex.Replace(body, @"(?i)\b(?:https?://|www\.)[^\s<>""']+", "[URL omitted]");
            body = Regex.Replace(body, @"(?im)\b(?:set-cookie|cookie|authorization|proxy-authorization)\b[""']?\s*[:=][^\r\n]*", "[private header omitted]");
            body = Regex.Replace(body, @"(?i)\b(?:cookie|authorization|token|password|serial|partnerid|filter|username|api[_-]?key)\b[""']?\s*[:=]\s*[""']?[^,\s;&""']+", "[private field omitted]");
            body = Regex.Replace(body, @"(?i)\b[\w.+-]+@[\w.-]+\.[a-z]{2,}\b", "[address omitted]");
            foreach (var value in sensitiveValues ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(value) && value.Length >= 2)
                {
                    var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(value) + @"(?![\p{L}\p{N}])";
                    body = Regex.Replace(body, pattern, "[value omitted]", RegexOptions.IgnoreCase);
                }
            return Regex.Replace(body, @"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]", "");
        }
    }
}
