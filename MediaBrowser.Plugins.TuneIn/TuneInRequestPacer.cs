using MediaBrowser.Common.Net;
using MediaBrowser.Plugins.TuneIn.Configuration;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Plugins.TuneIn
{
    internal sealed class TuneInRefreshTimings
    {
        internal TuneInRefreshTimings(TimeSpan? rateLimitBudget = null)
        {
            RateLimitBudget = rateLimitBudget ?? TimeSpan.MaxValue;
        }

        internal readonly TimeSpan RateLimitBudget;
        internal TimeSpan RateLimitWait;
        internal DateTime? RateLimitWaitStarted;
        internal DateTime RateLimitWaitUntil;
        internal int RateLimitQueued;

        internal void UpdateRateLimitWait(DateTime now, DateTime until)
        {
            if (RateLimitWaitStarted.HasValue)
            {
                var end = now < RateLimitWaitUntil ? now : RateLimitWaitUntil;
                if (end > RateLimitWaitStarted.Value)
                    RateLimitWait += end - RateLimitWaitStarted.Value;
                RateLimitWaitStarted = null;
            }
            if (RateLimitQueued > 0 && until > now)
            {
                RateLimitWaitStarted = now;
                RateLimitWaitUntil = until;
            }
        }

        internal bool RateLimitWaitExceedsBudget(DateTime now) =>
            RateLimitWait > RateLimitBudget
            || RateLimitWaitStarted.HasValue
                && RateLimitWaitUntil - now > RateLimitBudget - RateLimitWait;

        internal readonly object Gate = new object();
        internal int ForbiddenRetries;
        internal bool ReserveForbiddenRetry(int limit)
        {
            lock (Gate)
            {
                if (ForbiddenRetries >= limit) return false;
                ForbiddenRetries++;
                return true;
            }
        }
        internal TimeSpan PacerQueue;
        internal TimeSpan Pacing;
        internal TimeSpan Backoff;
        internal TimeSpan Fetch;
        internal TimeSpan CacheReplay;
        internal int? MinIntervalSeconds;
        internal int? MaxIntervalSeconds;
        internal int BackoffWaiters;
        internal int ActiveResponses;
        internal int ExpiredResponses;

        internal string DescribeWait() => Volatile.Read(ref ExpiredResponses) != 0
            ? "TuneIn response deadline reached; waiting for the request to stop"
            : Volatile.Read(ref ActiveResponses) != 0
            ? "Waiting for TuneIn catalog response"
            : Volatile.Read(ref BackoffWaiters) != 0 ? "Waiting for TuneIn retry delay" : null;

        internal void RecordInterval(int seconds)
        {
            MinIntervalSeconds = Math.Min(MinIntervalSeconds ?? seconds, seconds);
            MaxIntervalSeconds = Math.Max(MaxIntervalSeconds ?? seconds, seconds);
        }
    }

    internal sealed class TuneInRequestPacer
    {
        private const int SuccessesBeforeRecovery = 20;
        internal const int MaxParallelCatalogue = PluginConfiguration.MaxSimultaneousCatalogRequests;
        private readonly object gate = new object();
        private readonly LinkedList<bool> catalogue = new LinkedList<bool>();
        private readonly LinkedList<bool> playback = new LinkedList<bool>();
        private const int PlaybackBurst = 2;
        private TaskCompletionSource<bool> slotChanged = NewSlotSignal();
        private int activeCatalogue;
        private bool parallelCatalogueActive;
        private bool activePlayback;
        private int playbackBurst;
        private bool serialCatalogue;
        private readonly Func<DateTime> clock;
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private readonly Func<int> catalogueLimit;
        private readonly Func<bool> forbiddenCooldownEnabled;
        private DateTime nextRequestUtc;
        private DateTime retryNotBeforeUtc;
        private DateTime rateLimitNotBeforeUtc;
        private DateTime forbiddenNotBeforeUtc;
        private readonly HashSet<TuneInRefreshTimings> queuedRefreshes = new HashSet<TuneInRefreshTimings>();
        private DateTime lastRequestUtc;
        private int catalogueIntervalSeconds;
        private int consecutiveCatalogueRateLimits;
        private int consecutiveCatalogueSuccesses;
        private long catalogueRateLimitGeneration;

        internal TuneInRequestPacer(Func<DateTime> clock = null,
            Func<TimeSpan, CancellationToken, Task> delay = null, Func<int> catalogueLimit = null,
            Func<bool> forbiddenCooldownEnabled = null)
        {
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.delay = delay ?? ((duration, token) => Task.Delay(duration, token));
            this.catalogueLimit = catalogueLimit ?? (() => PluginConfiguration.DefaultSimultaneousCatalogRequests);
            this.forbiddenCooldownEnabled = forbiddenCooldownEnabled ?? (() => false);
        }

        internal async Task<HttpResponseInfo> SendAsync(Func<Task<HttpResponseInfo>> send,
            int intervalSeconds, CancellationToken token, bool catalogueRequest = false, TuneInRefreshTimings timings = null,
            Func<HttpResponseInfo, Task> responseHandler = null)
        {
            if (send == null) throw new ArgumentNullException(nameof(send));
            var parallel = catalogueRequest && timings != null;
            Task<HttpResponseInfo> request;
            TimeSpan interval;
            long requestGeneration = 0;
            LinkedListNode<bool> turn;
            lock (gate)
            {
                turn = (catalogueRequest ? catalogue : playback).AddLast(parallel);
                if (catalogueRequest && timings != null)
                {
                    timings.RateLimitQueued++;
                    queuedRefreshes.Add(timings);
                    timings.UpdateRateLimitWait(clock(), rateLimitNotBeforeUtc);
                }
                SignalWaiters();
            }
            try
            {
                while (true)
                {
                    Task slot = null;
                    TimeSpan wait = TimeSpan.Zero;
                    bool backoff = false;
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        if (catalogueRequest && timings != null)
                        {
                            var current = clock();
                            timings.UpdateRateLimitWait(current, rateLimitNotBeforeUtc);
                            if (timings.RateLimitWaitExceedsBudget(current))
                                throw new TuneInRateLimitWaitExceededException();
                        }
                        interval = TimeSpan.FromSeconds(Math.Min(PluginConfiguration.MaxApiRequestIntervalSeconds,
                            Math.Max(PluginConfiguration.MinApiRequestIntervalSeconds,
                                Math.Max(intervalSeconds, catalogueRequest ? catalogueIntervalSeconds : 0))));
                        var now = clock();
                        var catalogReady = catalogue.First != null && (activeCatalogue == 0
                            || (activeCatalogue < Math.Max(PluginConfiguration.MinSimultaneousCatalogRequests,
                                    Math.Min(MaxParallelCatalogue, catalogueLimit()))
                                && parallelCatalogueActive && !serialCatalogue && catalogue.First.Value));
                        var playbackReady = playback.First != null && !activePlayback;
                        var next = playbackReady && (!catalogReady || now < forbiddenNotBeforeUtc || playbackBurst < PlaybackBurst)
                            ? playback.First : catalogReady ? catalogue.First : null;
                        if (next != turn)
                            slot = slotChanged.Task;
                        else
                        {
                            var earliest = lastRequestUtc == default(DateTime) ? now : lastRequestUtc + interval;
                            var pacingUntil = earliest > nextRequestUtc ? earliest : nextRequestUtc;
                            var backoffUntil = retryNotBeforeUtc;
                            if (catalogueRequest && forbiddenNotBeforeUtc > backoffUntil)
                                backoffUntil = forbiddenNotBeforeUtc;
                            backoff = backoffUntil > now && backoffUntil >= pacingUntil;
                            wait = (backoff ? backoffUntil : pacingUntil) - now;
                            if (wait <= TimeSpan.Zero)
                            {
                                if (timings != null)
                                    lock (timings.Gate) timings.RecordInterval((int)interval.TotalSeconds);
                                lastRequestUtc = now;
                                nextRequestUtc = now + interval;
                                if (catalogueRequest)
                                {
                                    TuneInCatalogueSession.MarkRequestStarted();
                                    requestGeneration = catalogueRateLimitGeneration;
                                    activeCatalogue++;
                                    parallelCatalogueActive = parallel;
                                    playbackBurst = 0;
                                }
                                else
                                {
                                    activePlayback = true;
                                    playbackBurst = catalogue.Count == 0 ? 0 : Math.Min(PlaybackBurst, playbackBurst + 1);
                                }
                                turn.List.Remove(turn);
                                RemoveQueuedRefresh(timings, catalogueRequest);
                                SignalWaiters();
                                try { request = send(); }
                                catch (Exception error) { request = Task.FromException<HttpResponseInfo>(error); }
                                break;
                            }
                            slot = slotChanged.Task;
                        }
                    }
                    var elapsed = timings == null ? null : Stopwatch.StartNew();
                    if (backoff && timings != null) Interlocked.Increment(ref timings.BackoffWaiters);
                    try
                    {
                        if (wait <= TimeSpan.Zero)
                        {
                            var cancelled = NewSlotSignal();
                            using (token.Register(() => cancelled.TrySetCanceled()))
                                await (await Task.WhenAny(slot, cancelled.Task).ConfigureAwait(false)).ConfigureAwait(false);
                        }
                        else
                        {
                            using (var wake = CancellationTokenSource.CreateLinkedTokenSource(token))
                            {
                                var timer = delay(wait > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : wait, wake.Token);
                                if (await Task.WhenAny(slot, timer).ConfigureAwait(false) == timer)
                                    await timer.ConfigureAwait(false);
                                else
                                {
                                    wake.Cancel();
                                    try { await timer.ConfigureAwait(false); }
                                    catch (OperationCanceledException) when (wake.IsCancellationRequested) { }
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (timings != null)
                        {
                            if (backoff) Interlocked.Decrement(ref timings.BackoffWaiters);
                            lock (timings.Gate)
                            {
                                if (wait <= TimeSpan.Zero) timings.PacerQueue += elapsed.Elapsed;
                                else if (backoff) timings.Backoff += elapsed.Elapsed;
                                else timings.Pacing += elapsed.Elapsed;
                            }
                        }
                    }
                }
            }
            finally
            {
                lock (gate)
                    if (turn.List != null)
                    {
                        turn.List.Remove(turn);
                        RemoveQueuedRefresh(timings, catalogueRequest);
                        if (catalogue.Count == 0) playbackBurst = 0;
                        SignalWaiters();
                    }
            }

            HttpResponseInfo response = null;
            try
            {
                try { response = await request.ConfigureAwait(false); }
                finally
                {
                    lock (gate)
                    {
                        ObserveResponse(response, catalogueRequest, intervalSeconds, (int)interval.TotalSeconds, requestGeneration);
                        if (catalogueRequest && response != null)
                            TuneInCatalogueSession.MarkResponseReceived((int)response.StatusCode);
                    }
                }
                try
                {
                    if (responseHandler != null) await responseHandler(response).ConfigureAwait(false);
                }
                catch { response?.Dispose(); throw; }
                return response;
            }
            finally
            {
                lock (gate)
                {
                    if (catalogueRequest) activeCatalogue--;
                    else activePlayback = false;
                    SignalWaiters();
                }
            }
        }

        private void RemoveQueuedRefresh(TuneInRefreshTimings timings, bool catalogueRequest)
        {
            if (!catalogueRequest || timings == null) return;
            timings.RateLimitQueued--;
            timings.UpdateRateLimitWait(clock(), rateLimitNotBeforeUtc);
            if (timings.RateLimitQueued == 0) queuedRefreshes.Remove(timings);
        }

        private void SignalWaiters()
        {
            var signal = slotChanged;
            slotChanged = NewSlotSignal();
            signal.TrySetResult(true);
        }

        internal void ConfigurationChanged()
        {
            lock (gate) SignalWaiters();
        }

        private static TaskCompletionSource<bool> NewSlotSignal() =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        private void ObserveResponse(HttpResponseInfo response, bool catalogueRequest, int configured, int interval, long requestGeneration)
        {
    var code = response == null ? 0 : (int)response.StatusCode;
    if (catalogueRequest && code == 403 && forbiddenCooldownEnabled())
    {
        var until = clock().AddSeconds(60);
        if (until > forbiddenNotBeforeUtc) forbiddenNotBeforeUtc = until;
        TuneInCatalogueSession.MarkForbiddenCooldown();
        SignalWaiters();
    }
    if (code == 429 || code == 503)
    {
        var retryAfter = response.Headers?.FirstOrDefault(pair =>
            pair.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase)).Value;
        var now = clock();
        var retryAt = RetryAt(retryAfter, now);
        if (catalogueRequest && code == 429)
        {
            catalogueRateLimitGeneration++;
            catalogueIntervalSeconds = Math.Min(PluginConfiguration.MaxApiRequestIntervalSeconds,
                Math.Max(catalogueIntervalSeconds, interval * 2));
            consecutiveCatalogueRateLimits = Math.Min(3, consecutiveCatalogueRateLimits + 1);
            var cooldown = now.AddSeconds(30 * (1 << (consecutiveCatalogueRateLimits - 1)));
            if (!retryAt.HasValue || retryAt.Value < cooldown) retryAt = cooldown;
        }
        if (code == 429 || retryAt.HasValue) serialCatalogue = true;
        if (retryAt.HasValue && retryAt.Value > retryNotBeforeUtc) retryNotBeforeUtc = retryAt.Value;
        if (code == 429 && retryAt.HasValue && retryAt.Value > rateLimitNotBeforeUtc)
        {
            rateLimitNotBeforeUtc = retryAt.Value;
            foreach (var queued in queuedRefreshes)
                queued.UpdateRateLimitWait(now, rateLimitNotBeforeUtc);
        }
    }
    if (!catalogueRequest) return;
    if (code != 200) { consecutiveCatalogueSuccesses = 0; return; }
    // A response already in flight when throttled must not count as recovery.
    if (requestGeneration != catalogueRateLimitGeneration
        || clock() < retryNotBeforeUtc || (serialCatalogue && activeCatalogue > 1)) return;
    consecutiveCatalogueRateLimits = 0;
    if ((serialCatalogue || catalogueIntervalSeconds > configured) &&
        ++consecutiveCatalogueSuccesses >= SuccessesBeforeRecovery)
    {
        serialCatalogue = false;
        consecutiveCatalogueSuccesses = 0;
        if (catalogueIntervalSeconds > configured)
        {
            catalogueIntervalSeconds--;
            nextRequestUtc = lastRequestUtc.AddSeconds(Math.Max(PluginConfiguration.MinApiRequestIntervalSeconds,
                Math.Max(configured, catalogueIntervalSeconds)));
        }

    }
}

private static DateTime? RetryAt(string value, DateTime now)
{
    if (string.IsNullOrWhiteSpace(value)) return null;
    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
    {
        if (seconds < 0) return null;
        var maximum = (DateTime.MaxValue - now).Ticks / TimeSpan.TicksPerSecond;
        return seconds > maximum ? DateTime.MaxValue : now.AddTicks(seconds * TimeSpan.TicksPerSecond);
    }
    if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
        return date.UtcDateTime;
    return null;
}

    }

    internal sealed class TuneInRateLimitWaitExceededException : Exception
    {
        internal TuneInRateLimitWaitExceededException()
            : base("TuneIn rate-limit delay exceeds the remaining refresh wait budget.") { }
    }
}
