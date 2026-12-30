using MediaBrowser.Common;
using MediaBrowser.Common.Net;
using MediaBrowser.Plugins.TuneIn.Configuration;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using EmbyHttpException = MediaBrowser.Model.Net.HttpException;

namespace MediaBrowser.Plugins.TuneIn
{
    internal sealed class TuneInProviderResponseException : IOException
    {
        internal int StatusCode { get; }
        internal TuneInProviderResponseException(int statusCode)
            : base("TuneIn catalog returned HTTP " + statusCode + ".") { StatusCode = statusCode; }
    }

    internal static class TuneInRequests
    {
        internal static readonly TimeSpan CatalogResponseTimeout = TimeSpan.FromSeconds(90);
        internal const int CatalogClientTimeoutMarginMs = 10000;
        private static readonly object Gate = new object();
        internal static readonly TuneInRequestPacer Pacer = new TuneInRequestPacer(
            catalogueLimit: () => Plugin.Instance?.Configuration?.MaximumSimultaneousCatalogRequests
                ?? PluginConfiguration.DefaultSimultaneousCatalogRequests,
            forbiddenCooldownEnabled: () => Plugin.Instance?.Configuration?.EnableForbiddenRetries == true);
        private static TuneInDirectory directory;

        internal static TuneInDirectory Directory(IHttpClient client, IApplicationHost host)
        {
            lock (Gate)
            {
                if (directory != null) return directory;
                var created = new TuneInDirectory(() => Plugin.Instance.Configuration, async (request, token, timings) =>
                {
                    var outbound = request.Copy();
                    outbound.Parameters["partnerid"] = "uD1X52pA";
                    outbound.Parameters["formats"] = "mp3,aac";
                    outbound.Parameters["serial"] = host.SystemId;
                    return await ReadCatalogAsync(Pacer, (operationToken) => client.SendAsync(
                        CreateCatalogRequest(outbound.Url, operationToken), "GET"),
                        Plugin.Instance.Configuration.ApiRequestIntervalSeconds, token,
                        CatalogResponseTimeout, timings,
                        timings != null && Plugin.Instance.Configuration.CaptureCatalogErrorResponse,
                        outbound.Parameters.Values, outbound.Url).ConfigureAwait(false);
                });
                created.LoadItemKeys(new TuneInRefreshStore(Plugin.Instance.RefreshStatePath));
                return directory = created;
            }
        }

        internal static HttpRequestOptions CreateCatalogRequest(string url, CancellationToken token) => new HttpRequestOptions
        {
            Url = url, CancellationToken = token, ThrowOnErrorResponse = false, BufferContent = false,
            TimeoutMs = (int)CatalogResponseTimeout.TotalMilliseconds + CatalogClientTimeoutMarginMs
        };

        internal static async Task<XDocument> ReadCatalogAsync(TuneInRequestPacer pacer,
            Func<CancellationToken, Task<HttpResponseInfo>> send, int interval, CancellationToken token,
            TimeSpan responseTimeout, TuneInRefreshTimings timings = null, bool captureError = false,
            System.Collections.Generic.IEnumerable<string> sensitiveValues = null, string diagnosticUrl = null)
        {
            using (var deadline = new CancellationTokenSource())
            using (var operation = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token))
            using (var memory = new MemoryStream())
            {
                var captureGeneration = captureError ? TuneInResponseDiagnostics.BeginCapture() : 0;
                var started = false;
                var expired = false;
                var registration = deadline.Token.Register(() =>
                {
                    if (timings == null) return;
                    expired = true;
                    Interlocked.Increment(ref timings.ExpiredResponses);
                });
                try
                {
                    // This timer excludes queue, pacing and Retry-After waits.
                    using (var response = await pacer.SendAsync(async () =>
                    {
                        started = true;
                        if (timings != null) Interlocked.Increment(ref timings.ActiveResponses);
                        deadline.CancelAfter(responseTimeout);
                        var result = await send(operation.Token).ConfigureAwait(false);
                        try
                        {
                            if ((int)result.StatusCode != 200) return result;
                            var buffer = new byte[8192];
                            int count;
                            while ((count = await result.Content.ReadAsync(buffer, 0, buffer.Length, operation.Token).ConfigureAwait(false)) != 0)
                            {
                                operation.Token.ThrowIfCancellationRequested();
                                if (memory.Length + count > 2 * 1024 * 1024)
                                    throw new InvalidDataException("TuneIn catalog exceeds limit.");
                                memory.Write(buffer, 0, count);
                            }
                            operation.Token.ThrowIfCancellationRequested();
                            return result;
                        }
                        catch
                        {
                            result.Dispose();
                            throw;
                        }
                    }, interval, token, catalogueRequest: true, timings: timings, responseHandler: async result =>
                    {
                        if ((int)result.StatusCode == 200) return;
                        deadline.CancelAfter(Timeout.Infinite);
                        if (captureError)
                            await TuneInResponseDiagnostics.CaptureAsync(result, sensitiveValues, token, captureGeneration, diagnosticUrl,
                                timings == null ? (int?)null : Volatile.Read(ref timings.ForbiddenRetries)).ConfigureAwait(false);
                    }).ConfigureAwait(false))
                    {
                        operation.Token.ThrowIfCancellationRequested();
                        if ((int)response.StatusCode != 200)
                        {
                            throw new TuneInProviderResponseException((int)response.StatusCode);
                        }
                        return TuneInDirectory.ParseCatalogue(memory.ToArray());
                    }
                }
                catch (Exception error) when (!token.IsCancellationRequested
                    && (deadline.IsCancellationRequested
                            && (error is OperationCanceledException || error is IOException || error is TimeoutException)
                        || error is EmbyHttpException embyHttp && embyHttp.IsTimedOut))
                {
                    throw new TuneInCatalogTimeoutException(error is EmbyHttpException ? error : null);
                }
                finally
                {
                    registration.Dispose();
                    if (expired) Interlocked.Decrement(ref timings.ExpiredResponses);
                    if (started && timings != null) Interlocked.Decrement(ref timings.ActiveResponses);
                }
            }
        }

    }

    internal sealed class TuneInCatalogTimeoutException : TimeoutException
    {
        internal TuneInCatalogTimeoutException(Exception inner = null)
            : base("TuneIn catalog response deadline reached.", inner) { }
    }
}
