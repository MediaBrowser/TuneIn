using MediaBrowser.Common.Net;
using MediaBrowser.Plugins.TuneIn;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    [CollectionDefinition("Response diagnostics", DisableParallelization = true)]
    public class ResponseDiagnosticsCollection { }

    [Collection("Response diagnostics")]
    public class ResponseDiagnosticsTests
    {
        [Fact]
        public async Task OptInCapturesBoundedRedactedResponseWithoutChangingFailure()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                var now = DateTime.UtcNow;
                var pacer = new TuneInRequestPacer(() => now, (delay, _) =>
                {
                    now += delay;
                    return Task.CompletedTask;
                });
                HttpResponseInfo Response() => new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "text/html; charset=utf-8",
                    Headers = new Dictionary<string, string> { ["Retry-After"] = "120", ["Server"] = "cloudflare",
                        ["CF-Ray"] = "0123456789abcdef-SEA", ["cf-mitigated"] = "challenge",
                        ["Content-Encoding"] = "gzip", ["Content-Length"] = "120", ["Set-Cookie"] = "secret-cookie" },
                    Content = new MemoryStream(Encoding.UTF8.GetBytes(
                        "<html><body>Forbidden https://example.test/private?token=hidden " +
                        "serial=machine-secret filter=private-filter token=hidden " +
                        "<script>secret-script</script></body></html>"))
                };
                var error = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                    TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(Response()), 1,
                        CancellationToken.None, TimeSpan.FromSeconds(10), captureError: false));
                Assert.Equal(403, error.StatusCode);
                Assert.Throws<InvalidOperationException>(() => TuneInResponseDiagnostics.Get());

                error = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                    TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(Response()), 1,
                        CancellationToken.None, TimeSpan.FromSeconds(10), captureError: true,
                        sensitiveValues: new[] { "machine-secret", "private-filter" }));
                Assert.Equal(403, error.StatusCode);
                var result = TuneInResponseDiagnostics.Get();
                Assert.Equal(403, result.StatusCode);
                Assert.Contains("Unknown", result.RequestUserAgent);
                Assert.Contains("Unknown", result.RequestAccept);
                Assert.Contains("Unknown", result.ConfiguredHttpVersion);
                Assert.Contains("Unknown", result.EffectiveHttpVersion);
                Assert.Contains("Unknown", result.ProxyConfiguration);
                Assert.Equal("120", result.RetryAfter);
                Assert.Equal("cloudflare", result.ServerHint);
                Assert.Equal("text/html", result.ContentType);
                Assert.Equal("utf-8", result.ContentCharset);
                Assert.Equal("gzip", result.ContentEncoding);
                Assert.Equal(120, result.ContentLength);
                Assert.True(result.BodyBytesRead > 0);
                Assert.False(result.RedactionRemovedAllText);
                Assert.Equal("0123456789abcdef-SEA", result.CloudflareRayId);
                Assert.Equal("challenge", result.CloudflareMitigation);
                Assert.Contains("Forbidden", result.BodyPreview);
                Assert.DoesNotContain("example.test", result.BodyPreview);
                Assert.DoesNotContain("machine-secret", result.BodyPreview);
                Assert.DoesNotContain("private-filter", result.BodyPreview);
                Assert.DoesNotContain("hidden", result.BodyPreview);
                Assert.DoesNotContain("secret-script", result.BodyPreview);
                Assert.Equal(TimeSpan.FromMinutes(5), result.ExpiresUtc - result.CapturedUtc);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Theory]
        [InlineData("", 0, "Empty", false)]
        [InlineData("<script>secret</script>", 23, "Captured", true)]
        public async Task BodyCountDistinguishesEmptyFromRemovedText(string body, int expectedBytes, string status, bool removed)
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    Headers = new Dictionary<string, string> { ["Content-Length"] = "-1" },
                    Content = new MemoryStream(Encoding.UTF8.GetBytes(body))
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Equal(expectedBytes, result.BodyBytesRead);
                Assert.Equal(status, result.BodyStatus);
                Assert.Equal(removed, result.RedactionRemovedAllText);
                Assert.Null(result.ContentLength);
                Assert.True(string.IsNullOrWhiteSpace(result.BodyPreview));
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task DirectComparisonIsExplicitSingleUseAndKeepsOriginal()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                const string url = "https://opml.radiotime.com/Browse.ashx?id=g4143&serial=private-value";
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    Content = new MemoryStream(Array.Empty<byte>())
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, new[] { "private-value" }, CancellationToken.None,
                    TuneInResponseDiagnostics.BeginCapture(), url);
                var calls = 0;
                var comparison = await TuneInResponseDiagnostics.CompareAsync((uri, _) =>
                {
                    calls++;
                    Assert.Equal(url, uri.ToString());
                    var message = new HttpResponseMessage(HttpStatusCode.Forbidden)
                    {
                        Content = new StringContent("Denied private-value"),
                        Version = new Version(2, 0),
                        RequestMessage = new HttpRequestMessage(HttpMethod.Get, uri) { Version = new Version(1, 1) }
                    };
                    message.Headers.TryAddWithoutValidation("CF-Ray", "0123456789abcdef-SEA");
                    return Task.FromResult(message);
                }, CancellationToken.None);
                Assert.Equal(1, calls);
                Assert.Equal(403, comparison.StatusCode);
                Assert.Equal("1.1", comparison.ConfiguredHttpVersion);
                Assert.Equal("2.0", comparison.EffectiveHttpVersion);
                Assert.Contains("unknown", comparison.RequestUserAgent);
                Assert.Contains("unknown", comparison.RequestAccept);
                Assert.Contains("unknown", comparison.ProxyConfiguration);
                Assert.Equal("0123456789abcdef-SEA", comparison.CloudflareRayId);
                Assert.DoesNotContain("private-value", comparison.BodyPreview);
                var saved = TuneInResponseDiagnostics.Get();
                Assert.Equal("Empty", saved.BodyStatus);
                Assert.False(saved.ComparisonAvailable);
                Assert.Equal(comparison.BodyPreview, saved.Comparison.BodyPreview);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    TuneInResponseDiagnostics.CompareAsync((_, __) => throw new Exception("Unexpected request"), CancellationToken.None));
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Theory]
        [InlineData("http://opml.radiotime.com/Browse.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com.evil.example/Browse.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com:8443/Browse.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com/other?id=g1")]
        public async Task UntrustedReplayUrlsCannotBeRequested(string url)
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None,
                    TuneInResponseDiagnostics.BeginCapture(), url);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    TuneInResponseDiagnostics.CompareAsync((_, __) => throw new Exception("Unexpected request"), CancellationToken.None));
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task ClearingDuringComparisonDiscardsItsResult()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None,
                    TuneInResponseDiagnostics.BeginCapture(), "https://opml.radiotime.com/Browse.ashx?id=g1");
                var sent = new TaskCompletionSource<HttpResponseMessage>();
                var comparison = TuneInResponseDiagnostics.CompareAsync((_, __) => sent.Task, CancellationToken.None);
                TuneInResponseDiagnostics.Clear();
                sent.SetResult(new HttpResponseMessage(HttpStatusCode.OK));
                await Assert.ThrowsAsync<InvalidOperationException>(() => comparison);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task ComparisonDoesNotExposeSuccessBodiesOrTransportErrors()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden };
                const string url = "https://opml.radiotime.com/Browse.ashx?serial=private-value";
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None,
                    TuneInResponseDiagnostics.BeginCapture(), url);
                var result = await TuneInResponseDiagnostics.CompareAsync((_, __) =>
                    Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("private-value")
                    }), CancellationToken.None);
                Assert.Equal("Successful response body omitted", result.BodyStatus);
                Assert.Null(result.BodyPreview);
                Assert.Null(result.BodyBytesRead);

                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None,
                    TuneInResponseDiagnostics.BeginCapture(), url);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    TuneInResponseDiagnostics.CompareAsync((_, __) =>
                        Task.FromException<HttpResponseMessage>(new HttpRequestException("Failed " + url)), CancellationToken.None));
                Assert.DoesNotContain("private-value", error.ToString());
                Assert.Null(error.InnerException);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task NonTextResponsesAreNotExposed()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "application/octet-stream",
                    Content = new MemoryStream(new byte[] { 1, 2, 3 })
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Null(result.BodyPreview);
                Assert.Equal("Non-text or invalid UTF-8 response omitted", result.BodyStatus);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("application/octet-stream")]
        [InlineData("application/x-provider-error")]
        public async Task TextWithMissingOrAmbiguousContentTypeIsCapturedSafely(string contentType)
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = contentType,
                    Content = new MemoryStream(Encoding.UTF8.GetBytes("Access denied token=private"))
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Equal(contentType, result.ContentType);
                Assert.Equal("Captured", result.BodyStatus);
                Assert.Contains("Access denied", result.BodyPreview);
                Assert.DoesNotContain("private", result.BodyPreview.Replace("[private field omitted]", ""));
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task HeaderValuesAreValidatedAndParametersAreNotExposed()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "",
                    Headers = new Dictionary<string, string>
                    {
                        ["content-type"] = "Text/HTML; boundary=private-value; charset=private-value",
                        ["CF-Ray"] = "private-value", ["cf-mitigated"] = "private-value",
                        ["Content-Encoding"] = "private-value"
                    },
                    Content = new MemoryStream(Encoding.UTF8.GetBytes("Forbidden"))
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Equal("text/html", result.ContentType);
                Assert.Equal("other", result.ContentCharset);
                Assert.Null(result.ContentEncoding);
                Assert.Null(result.CloudflareRayId);
                Assert.Null(result.CloudflareMitigation);
                Assert.Equal("Forbidden", result.BodyPreview);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task InvalidUtf8AndControlCharactersAreOmitted()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                foreach (var bytes in new[] { new byte[] { 0xff, 0xfe }, new byte[] { 65, 0, 66 }, new byte[] { 0xc2, 0x85 } })
                {
                    using var response = new HttpResponseInfo
                    {
                        StatusCode = HttpStatusCode.Forbidden,
                        Content = new MemoryStream(bytes)
                    };
                    await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                    var result = TuneInResponseDiagnostics.Get();
                    Assert.Null(result.BodyPreview);
                    Assert.Equal("Non-text or invalid UTF-8 response omitted", result.BodyStatus);
                }
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task TextTruncatedInsideUtf8CharacterRetainsValidPrefix()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    Content = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 4095) + "\u20ac"))
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Equal("Truncated", result.BodyStatus);
                Assert.Equal(new string('x', 4095), result.BodyPreview);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task LargeResponseIsBoundedAndUnsafeHeadersAreOmitted()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "text/plain",
                    Headers = new Dictionary<string, string> { ["Retry-After"] = "token=secret", ["Server"] = "private-server" },
                    Content = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 5000)))
                };
                await TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                var result = TuneInResponseDiagnostics.Get();
                Assert.Null(result.RetryAfter);
                Assert.Null(result.ServerHint);
                Assert.Equal("Truncated", result.BodyStatus);
                Assert.Equal(4096, result.BodyPreview.Length);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task SlowErrorBodyDoesNotReplaceTheProviderError()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                var pacer = new TuneInRequestPacer();
                var error = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                    TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(new HttpResponseInfo
                    {
                        StatusCode = HttpStatusCode.Forbidden,
                        ContentType = "text/plain",
                        Content = new StalledStream()
                    }), 1, CancellationToken.None, TimeSpan.FromSeconds(10), captureError: true));
                Assert.Equal(403, error.StatusCode);
                Assert.Equal("Read timed out", TuneInResponseDiagnostics.Get().BodyStatus);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task SocketErrorReadingBodyDoesNotReplaceTheProviderError()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                var error = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                    TuneInRequests.ReadCatalogAsync(new TuneInRequestPacer(), _ => Task.FromResult(new HttpResponseInfo
                    {
                        StatusCode = HttpStatusCode.Forbidden,
                        ContentType = "text/plain",
                        Content = new SocketErrorStream()
                    }), 1, CancellationToken.None, TimeSpan.FromSeconds(10), captureError: true));
                Assert.Equal(403, error.StatusCode);
                Assert.Equal("Read failed", TuneInResponseDiagnostics.Get().BodyStatus);
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task ClearDiscardsAnInFlightCapture()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                using var stream = new PendingStream();
                using var response = new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "text/plain",
                    Content = stream
                };
                var capture = TuneInResponseDiagnostics.CaptureAsync(response, null, CancellationToken.None, TuneInResponseDiagnostics.BeginCapture());
                await stream.Started.Task;
                TuneInResponseDiagnostics.Clear();
                stream.Release.TrySetResult(true);
                await capture;
                Assert.Throws<InvalidOperationException>(() => TuneInResponseDiagnostics.Get());
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task ClearDiscardsAResponseFromAnInFlightRequest()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                var sent = new TaskCompletionSource<bool>();
                var response = new TaskCompletionSource<HttpResponseInfo>();
                var request = TuneInRequests.ReadCatalogAsync(new TuneInRequestPacer(), _ =>
                {
                    sent.TrySetResult(true);
                    return response.Task;
                }, 1, CancellationToken.None, TimeSpan.FromSeconds(10), captureError: true);
                await sent.Task;
                TuneInResponseDiagnostics.Clear();
                response.TrySetResult(new HttpResponseInfo
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ContentType = "text/plain",
                    Content = new MemoryStream(Encoding.UTF8.GetBytes("Forbidden"))
                });
                await Assert.ThrowsAsync<TuneInProviderResponseException>(() => request);
                Assert.Throws<InvalidOperationException>(() => TuneInResponseDiagnostics.Get());
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        [Fact]
        public async Task SerialCatalogLimitWaitsForSlowResponseBody()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var pacer = new TuneInRequestPacer(() => now, (delay, _) =>
            {
                now += delay;
                return Task.CompletedTask;
            }, catalogueLimit: () => 1);
            var timings = new TuneInRefreshTimings();
            using var body = new SlowCatalogStream();
            var first = TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(new HttpResponseInfo
                { StatusCode = HttpStatusCode.OK, Content = body }), 1, CancellationToken.None,
                TimeSpan.FromSeconds(10), timings);
            await body.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var secondStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = TuneInRequests.ReadCatalogAsync(pacer, _ =>
            {
                secondStarted.TrySetResult(true);
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK,
                    Content = new MemoryStream(Encoding.UTF8.GetBytes("<opml><body /></opml>")) });
            }, 1, CancellationToken.None, TimeSpan.FromSeconds(10), timings);
            Assert.False(secondStarted.Task.IsCompleted);
            body.Release.TrySetResult(true);
            await first;
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await second;
        }

        [Fact]
        public async Task SerialCatalogLimitWaitsForErrorDiagnosticBody()
        {
            TuneInResponseDiagnostics.Clear();
            try
            {
                var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
                var pacer = new TuneInRequestPacer(() => now, (delay, _) =>
                {
                    now += delay;
                    return Task.CompletedTask;
                }, catalogueLimit: () => 1);
                var timings = new TuneInRefreshTimings();
                using var body = new PendingStream();
                var first = TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(new HttpResponseInfo
                    { StatusCode = HttpStatusCode.Forbidden, ContentType = "text/plain", Content = body }),
                    1, CancellationToken.None, TimeSpan.FromSeconds(10), timings, captureError: true);
                await body.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var second = TuneInRequests.ReadCatalogAsync(pacer, _ =>
                {
                    started.TrySetResult(true);
                    return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK,
                        Content = new MemoryStream(Encoding.UTF8.GetBytes("<opml><body /></opml>")) });
                }, 1, CancellationToken.None, TimeSpan.FromSeconds(10), timings);
                Assert.False(started.Task.IsCompleted);
                body.Release.TrySetResult(true);
                await Assert.ThrowsAsync<TuneInProviderResponseException>(() => first);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await second;
            }
            finally { TuneInResponseDiagnostics.Clear(); }
        }

        private sealed class SlowCatalogStream : MemoryStream
        {
            internal readonly TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal SlowCatalogStream() : base(Encoding.UTF8.GetBytes("<opml><body /></opml>")) { }
            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                Started.TrySetResult(true);
                await Release.Task;
                return await base.ReadAsync(buffer, offset, count, token);
            }
        }

        private sealed class PendingStream : MemoryStream
        {
            internal readonly TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>();
            internal readonly TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>();
            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                Started.TrySetResult(true);
                await Release.Task;
                return 0;
            }
        }

        private sealed class StalledStream : MemoryStream
        {
            private readonly TaskCompletionSource<int> pending = new TaskCompletionSource<int>();
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => pending.Task;
            protected override void Dispose(bool disposing)
            {
                pending.TrySetCanceled();
                base.Dispose(disposing);
            }
        }

        private sealed class SocketErrorStream : MemoryStream
        {
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
                Task.FromException<int>(new System.Net.Sockets.SocketException());
        }
    }
}
