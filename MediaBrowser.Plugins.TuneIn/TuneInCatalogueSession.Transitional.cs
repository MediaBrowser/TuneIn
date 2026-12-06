using MediaBrowser.Controller.Channels;
using MediaBrowser.Model.Channels;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace MediaBrowser.Plugins.TuneIn
{
    public sealed class TuneInCachedPage
    {
        public string Key { get; set; }
        public DateTime SavedUtc { get; set; }
        public byte[] Bytes { get; set; }
    }

    internal sealed class TuneInCatalogueSession
    {
        internal const int MaxPages = 128;
        internal const int MaxBytes = 8 * 1024 * 1024;
        internal const int MaxRefreshPages = 60000;
        internal const int MaxRefreshBytes = 640 * 1024 * 1024;
        private readonly object gate = new object();
        private readonly Dictionary<string, TuneInCachedPage> pages = new Dictionary<string, TuneInCachedPage>();
        private readonly Dictionary<string, TuneInCachedPage> recentPages;
        private readonly HashSet<string> fetchedPages = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> liveOnlyPages = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource<bool>> pending = new Dictionary<string, TaskCompletionSource<bool>>();
        private readonly AsyncLocal<FolderRead> currentFolder = new AsyncLocal<FolderRead>();
        // The pacer reports actual dispatch and response order, not when a fetch first queued.
        private static readonly AsyncLocal<RequestAttempt> currentRequest = new AsyncLocal<RequestAttempt>();
        private readonly Func<DateTime> clock;
        private readonly TimeSpan lifetime;
        private readonly Action<bool> requested;
        private readonly Action completed;
        private readonly Action<int> received;
        private readonly Action rateLimitRetry;
        private readonly Action<string, string, string> skippedBrowseLink;
        private readonly Action<string, string, string, string, bool> diagnosticLink;
        private readonly bool strictBudget;
        private readonly int maxPages;
        private readonly int maxBytes;
        private long cachedBytes;
        private readonly bool retryRateLimit;
        private readonly int maxRateLimitRetries;
        private int consecutiveRateLimits;
        private long rateLimitGeneration;
        internal int SkippedBrowseLinks { get; private set; }
        internal int SkippedStationUrls { get; private set; }
        internal int PageCount { get { lock (gate) return pages.Count; } }
        internal TuneInRefreshTimings Timings { get; }
        private sealed class RequestAttempt
        {
            internal Action Started;
            internal Action<int> Received;
        }

        internal static void MarkRequestStarted() => currentRequest.Value?.Started();
        internal static void MarkResponseReceived(int statusCode) => currentRequest.Value?.Received(statusCode);

        internal sealed class FolderRead
        {
            internal bool SkippedLink;
            internal bool SkippedStation;
        }

        internal async Task<(T Result, FolderRead Skips)> ReadFolderAsync<T>(Func<Task<T>> read)
        {
            var skips = new FolderRead();
            currentFolder.Value = skips;
            try { return (await read().ConfigureAwait(false), skips); }
            finally { currentFolder.Value = null; }
        }

        internal TuneInCatalogueSession(IEnumerable<TuneInCachedPage> cached, TimeSpan lifetime, Func<DateTime> clock,
            Action<bool> requested = null, Action completed = null, Action<int> received = null,
            bool strictBudget = true, bool retryRateLimit = false, Action<string, string, string> skippedBrowseLink = null,
            int maxPages = MaxPages, TuneInRefreshTimings timings = null, int maxBytes = MaxBytes,
            Action rateLimitRetry = null, IEnumerable<TuneInCachedPage> recentPages = null, int maxRateLimitRetries = 6,
            Action<string, string, string, string, bool> diagnosticLink = null)
        {
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.lifetime = lifetime;
            this.requested = requested;
            this.completed = completed;
            this.received = received;
            this.rateLimitRetry = rateLimitRetry;
            this.skippedBrowseLink = skippedBrowseLink;
            this.diagnosticLink = diagnosticLink;
            this.strictBudget = strictBudget;
            this.maxPages = maxPages;
            this.maxBytes = maxBytes;
            this.recentPages = (recentPages ?? Enumerable.Empty<TuneInCachedPage>())
                .ToDictionary(page => page.Key, StringComparer.Ordinal);
            Timings = timings;
            this.retryRateLimit = retryRateLimit;
            if (maxRateLimitRetries < 0 || maxRateLimitRetries > 10)
                throw new ArgumentOutOfRangeException(nameof(maxRateLimitRetries));
            this.maxRateLimitRetries = maxRateLimitRetries;
            foreach (var page in cached ?? Enumerable.Empty<TuneInCachedPage>())
                if (Fresh(page)) CachePage(page);
        }

        private void CachePage(TuneInCachedPage page)
        {
            RemovePage(page.Key);
            pages.Add(page.Key, page);
            cachedBytes += page.Bytes.Length;
        }

        private void RemovePage(string key)
        {
            if (!pages.TryGetValue(key, out var page)) return;
            cachedBytes -= page.Bytes.Length;
            pages.Remove(key);
        }

        internal bool TrySkipCatalogLink(string category, string reason, DirectoryRequest source, string rejectedLink,
            bool stationUrl = false)
        {
            if (skippedBrowseLink == null) return false;
            lock (gate)
            {
                SkippedBrowseLinks++;
                if (stationUrl) SkippedStationUrls++;
            }
            var folder = currentFolder.Value;
            if (folder != null)
            {
                folder.SkippedLink = true;
                folder.SkippedStation |= stationUrl;
            }
            diagnosticLink?.Invoke(category, reason, source.Url, rejectedLink, stationUrl);
            skippedBrowseLink(category, stationUrl ? "station URL: " + reason : reason,
                "Source: " + TuneInCatalogDiagnostics.DescribeLink(source.Url)
                + Environment.NewLine + "Rejected link: " + TuneInCatalogDiagnostics.DescribeLink(rejectedLink));
            return true;
        }

        internal List<TuneInCachedPage> SnapshotPages()
        {
            lock (gate) return pages.Values.Where(page => !liveOnlyPages.Contains(page.Key)).ToList();
        }

        internal List<TuneInCachedPage> SnapshotFetchedPages()
        {
            lock (gate) return pages.Values.Where(page => fetchedPages.Contains(page.Key)
                && !liveOnlyPages.Contains(page.Key)).ToList();
        }

        private bool Fresh(TuneInCachedPage page) =>
            page != null && page.SavedUtc <= clock() && clock() - page.SavedUtc < lifetime;

        internal async Task<XDocument> FetchAsync(DirectoryRequest request, Func<Task<XDocument>> fetch, CancellationToken token,
            bool liveOnly = false)
        {
            token.ThrowIfCancellationRequested();
            string key;
            using (var hash = SHA256.Create())
                key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(
                    (liveOnly ? "live validation:" : "") + request.Url))).Replace("-", "");

            if (liveOnly)
            {
                // Prove branch membership afresh after resuming discovery; never checkpoint this evidence.
                lock (gate)
                    if (liveOnlyPages.Add(key)) RemovePage(key);
            }

            if (Timings == null) return await FetchPageAsync(key, fetch, token).ConfigureAwait(false);

            TaskCompletionSource<bool> reservation;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                lock (gate)
                {
                    if (!pending.TryGetValue(key, out reservation))
                    {
                        if (!pages.ContainsKey(key) && pages.Count + pending.Keys.Count(k => !pages.ContainsKey(k)) >= maxPages)
                            throw new InvalidDataException($"TuneIn refresh exceeds its {maxPages}-page catalog limit.");
                        reservation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        pending.Add(key, reservation);
                        break;
                    }
                }
                // Both discovery readers share the same batch cancellation token.
                await reservation.Task.ConfigureAwait(false);
            }
            try { return await FetchPageAsync(key, fetch, token).ConfigureAwait(false); }
            finally
            {
                lock (gate) pending.Remove(key);
                reservation.TrySetResult(true);
            }
        }

        private async Task<XDocument> FetchPageAsync(string key, Func<Task<XDocument>> fetch, CancellationToken token)
        {
            TuneInCachedPage cached;
            lock (gate) pages.TryGetValue(key, out cached);
            if (cached == null && recentPages.TryGetValue(key, out var recent)
                && recent.SavedUtc <= clock() && clock() - recent.SavedUtc < TimeSpan.FromMinutes(10))
            {
                cached = new TuneInCachedPage { Key = recent.Key, Bytes = recent.Bytes, SavedUtc = clock() };
                lock (gate)
                {
                    if (pages.Count >= maxPages || cachedBytes + cached.Bytes.Length > maxBytes)
                        throw new InvalidDataException("TuneIn refresh exceeds its catalog cache limit.");
                    CachePage(cached);
                }
            }
            if (cached != null && Fresh(cached))
            {
                requested?.Invoke(true);
                token.ThrowIfCancellationRequested();
                var replay = Timings == null ? null : Stopwatch.StartNew();
                try { return TuneInDirectory.ParseCatalogue(cached.Bytes); }
                finally { if (Timings != null) lock (Timings.Gate) Timings.CacheReplay += replay.Elapsed; }
            }

            lock (gate)
                if (strictBudget && pages.Count >= maxPages && !pages.ContainsKey(key))
                    throw new InvalidDataException($"TuneIn refresh exceeds its {maxPages}-page catalog limit.");
            XDocument document;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                requested?.Invoke(false);
                var elapsed = Timings == null ? null : Stopwatch.StartNew();
                long generation;
                var rateLimitRecorded = false;
                var rateLimitAllowed = false;
                lock (gate) generation = rateLimitGeneration;
                try
                {
                    currentRequest.Value = new RequestAttempt
                    {
                        Started = () => { lock (gate) generation = rateLimitGeneration; },
                        Received = code =>
                        {
                            if (code != 429) return;
                            lock (gate)
                            {
                                rateLimitRecorded = true;
                                rateLimitGeneration++;
                                rateLimitAllowed = ++consecutiveRateLimits <= maxRateLimitRetries;
                            }
                        }
                    };
                    document = await fetch().ConfigureAwait(false);
                    lock (gate)
                        if (generation == rateLimitGeneration) consecutiveRateLimits = 0;
                    break;
                }
                catch (TuneInProviderResponseException failure)
                {
                    received?.Invoke(failure.StatusCode);
                    if (failure.StatusCode != 429 || !retryRateLimit) throw;
                    lock (gate)
                    {
                        if (!rateLimitRecorded)
                        {
                            rateLimitGeneration++;
                            rateLimitAllowed = ++consecutiveRateLimits <= maxRateLimitRetries;
                        }
                        if (!rateLimitAllowed) throw;
                    }
                    rateLimitRetry?.Invoke();
                }
                finally
                {
                    currentRequest.Value = null;
                    if (Timings != null) lock (Timings.Gate) Timings.Fetch += elapsed.Elapsed;
                }
            }
            token.ThrowIfCancellationRequested();
            var bytes = Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
            var validated = TuneInDirectory.ParseCatalogue(bytes);
            lock (gate)
            {
                if (bytes.Length > maxBytes)
                    throw new InvalidDataException($"TuneIn catalog page exceeds its {maxBytes / (1024 * 1024)} MiB cache limit.");
                if (!strictBudget)
                {
                    RemovePage(key);
                    foreach (var expired in pages.Where(pair => !Fresh(pair.Value)).Select(pair => pair.Key).ToList())
                        RemovePage(expired);
                    while (pages.Count >= maxPages || cachedBytes + bytes.Length > maxBytes)
                        RemovePage(pages.OrderBy(pair => pair.Value.SavedUtc).First().Key);
                }
                pages.TryGetValue(key, out var previous);
                var otherBytes = cachedBytes - (previous?.Bytes.Length ?? 0);
                if (pages.Count >= maxPages && previous == null)
                    throw new InvalidDataException($"TuneIn refresh exceeds its {maxPages}-page catalog limit.");
                if (otherBytes + bytes.Length > maxBytes)
                    throw new InvalidDataException($"TuneIn refresh exceeds its {maxBytes / (1024 * 1024)} MiB catalog cache limit.");
                CachePage(new TuneInCachedPage { Key = key, Bytes = bytes, SavedUtc = clock() });
                fetchedPages.Add(key);
            }
            completed?.Invoke();
            return validated;
        }

    }
}
