using MediaBrowser.Controller.Channels;
using MediaBrowser.Model.Channels;
using MediaBrowser.Model.Logging;
using MediaBrowser.Plugins.TuneIn.Configuration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace MediaBrowser.Plugins.TuneIn
{
    public sealed class TuneInRefreshStatus
    {
        public TuneInCleanupStatus Cleanup { get; set; }
        public string State { get; set; } = "NeverRun";
        public bool Busy { get; set; }
        public bool MaintenanceBusy { get; set; }
        public string Category { get; set; }
        public string Phase { get; set; }
        public bool SharedImport { get; set; }
        public int CategoriesTotal { get; set; }
        public int CategoriesCompleted { get; set; }
        public int CategoriesSkipped { get; set; }
        public int SkippedBrowseLinks { get; set; }
        public string SkippedBrowseLinkDetails { get; set; }
        public int RequestsStarted { get; set; }
        public int RequestsCompleted { get; set; }
        public int CacheHits { get; set; }
        public int CatalogPagesCached { get; set; }
        public int CatalogPagesLimit { get; set; } = TuneInCatalogueSession.MaxRefreshPages;
        public int RateLimitRetries { get; set; }
        public int ActiveRequests { get; set; }
        public bool PartialImportAllowed { get; set; }
        public bool ReportAvailable { get; set; }
        public int? LastHttpStatus { get; set; }
        public int ImportFoldersTotal { get; set; }
        public int ImportFoldersServed { get; set; }
        public TuneInImportProgress ImportProgress { get; set; }
        public bool ImportMayHavePartiallyApplied { get; set; }
        public bool Resumed { get; set; }
        public int DiscoveryTimeouts { get; set; }
        public int ImportTimeouts { get; set; }
        public int? AutomaticRetry { get; set; }
        public int? AutomaticRetryLimit { get; set; }
        public string AutomaticRetryPhase { get; set; }
        public string AutomaticRetryReason { get; set; }
        public DateTime? DiscoveryCheckpointUtc { get; set; }
        public double Progress { get; set; }
        public string ErrorCode { get; set; }
        public DateTime? StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
        public string DirtyCategory { get; set; }
        public bool DirtyImportWasScoped { get; set; }
        public TuneInRecoveryDebtStatus[] RecoveryDebts { get; set; }
        public bool HasUnassociatedRecovery { get; set; }
        public bool RecoveryConfigurationMismatch { get; set; }
        public bool ConfigurationChangeInterrupted { get; set; }
        public bool IdentityStateUnavailable { get; set; }
        public bool ScheduleWaitingForRecovery { get; set; }
        public string RecoveryCategory { get; set; }
        public string RecoveryId { get; set; }
        public bool RecoveryChoiceRequired { get; set; }
        public string ActiveRequest { get; set; }
        public bool Cancelling { get; set; }
        public string[] QueuedRequests { get; set; }
        public int QueueSlotsAvailable { get; set; }
        public TuneInCategoryRefreshStatus[] Categories { get; set; }
        public bool? SettingsLocked { get; set; }
        public bool HasRefreshBeenStarted { get; set; }
        public bool HasCompleteBaseline { get; set; }
        public bool HasSuccessfulCategoryRefresh { get; set; }
        public bool OptionalChecksEligible { get; set; }
        public bool? SkipOptionalStartupChecks { get; set; }
        public bool? ChannelRegistered { get; set; }
        public DateTime? LastProgressUtc { get; set; }
        public string Activity { get; set; }
        public string PluginVersion { get; set; } = PluginBuild.Display;
        public bool? PlaybackConnectionPinningAvailable { get; set; }
        public string ArtworkFolder { get; set; }
        public int? ArtworkCards { get; set; }
        public string ArtworkPackName { get; set; }
        public int? ArtworkPackImageCount { get; set; }
        public string ArtworkPackStatus { get; set; }
        public TuneInArtworkPackStatus[] ArtworkPacks { get; set; }
        public bool ArtworkChecksDeferred { get; set; }
        internal TuneInRefreshStatus Copy() => (TuneInRefreshStatus)MemberwiseClone();
    }

    public sealed class TuneInArtworkPackStatus
    {
        public string Scope { get; set; }
        public string Path { get; set; }
        public string Status { get; set; }
        public string Name { get; set; }
        public string PackId { get; set; }
        public string Theme { get; set; }
        public string Version { get; set; }
        public int? ImageCount { get; set; }
        public int? InstalledCount { get; set; }
        public int? MatchedCount { get; set; }
        public int? ModifiedCount { get; set; }
        public int? AddedCount { get; set; }
        public DateTime? CheckedUtc { get; set; }
    }

    internal static class PluginBuild
    {
        internal static readonly string Display = Describe(typeof(PluginBuild).Assembly);

        // Include the source commit to distinguish builds that share an assembly version.
        internal static string Describe(System.Reflection.Assembly assembly)
        {
            var version = "v" + assembly.GetName().Version;
            var informational = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
            var plus = informational?.IndexOf('+') ?? -1;
            if (plus < 0 || plus == informational.Length - 1) return version;
            var commit = informational.Substring(plus + 1);
            return version + " (" + (commit.Length > 7 ? commit.Substring(0, 7) : commit) + ")";
        }
    }

    public sealed class TuneInCategoryRefreshStatus
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public string State { get; set; }
        public DateTime? LastRefreshUtc { get; set; }
        public string LimitReason { get; set; }
        public TuneInDiscoveryLimit[] Limits { get; set; }
        public TuneInStationCounts StationCounts { get; set; }
        public string StoredLibraryVerification { get; set; }
    }

    public sealed class TuneInRecoveryDebtStatus
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string Name { get; set; }
        public bool ImportWasScoped { get; set; }
        public bool DiscoveryPreview { get; set; }
        public bool CategoryEnabled { get; set; }
        public string[] AffectedCategories { get; set; }
    }

    public sealed class TuneInRefreshFailureLog
    {
        public string Text { get; set; }
        public bool Truncated { get; set; }
        public DateTime? FinishedUtc { get; set; }
    }

    internal sealed class TuneInRefresh : IDisposable
    {
        private const int ChannelImportVersion = 2;
        private const long OverlapDiscoveryBudget = 64L * 1024 * 1024;
        private static readonly TimeSpan DiscoveryCheckpointInterval = TimeSpan.FromMinutes(5);
        private static readonly string[] RefreshCategoryOrder = ConfigurationSnapshot.CategoryKeys;
        internal const int InterruptionRetryLimit = 3;
        private const string ImportDeadlineActivity = "Import deadline reached; waiting for active work to stop";
        private const int FailureReportLimit = 64 * 1024;
        private const int SkipReasonDisplayLimit = 5;
        private const int SkippedEntryReportLimit = 100;
        private const int SkippedEntryCharacterLimit = 48 * 1024;
        private readonly object gate = new object();
        private readonly TuneInDirectory directory;
        private readonly TuneInRefreshStore store;
        private readonly Func<TuneInChannel> getChannel;
        private readonly Func<TuneInChannel, string, TuneInCatalogueSession, bool, CancellationToken,
            Task<ChannelItemResult>> getItems;
        private readonly Func<TuneInChannel, TuneInStagedImport, string, CancellationToken, Task> import;
        private readonly ILogger logger;
        internal void LogDiscoveryRiskAcceptance() =>
            logger?.Info("TuneIn administrator accepted experimental discovery import risk notice version {0}.",
                Plugin.DiscoveryImportRiskVersion);
        private readonly Action<TuneInChannel, string, CancellationToken> updateArtwork;
        private readonly Func<TuneInChannel, string, CancellationToken, int?> countStations;
        private readonly Func<TuneInChannel, string, CancellationToken, HashSet<string>> stationIds;
        private readonly Dictionary<string, HashSet<string>> inventoryIds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> discoveryIds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Func<DateTime> clock;
        private readonly TimeSpan? timeoutOverride;
        private TuneInRefreshStatus status = new TuneInRefreshStatus();
        private TuneInRefreshStatus lastStatus = new TuneInRefreshStatus();
        private ConfigurationSnapshot statusConfiguration;
        private TuneInRefreshTimings activeTimings;
        private TuneInRefreshFailureLog failureLog;
        private readonly TuneInDiagnosticCollector diagnostics = new TuneInDiagnosticCollector();
        private string recentPagesKey;
        private string recentPagesCategory;
        private readonly Dictionary<string, TuneInCachedPage> recentPages =
            new Dictionary<string, TuneInCachedPage>(StringComparer.Ordinal);
        private PendingImport pendingImport;
        private TuneInRefreshRecovery activeRecovery;
        private bool activeRecoveryWasResumed;
        private string activeDebtId;
        private readonly Dictionary<string, (int IntervalHours, DateTime DueUtc)> scheduled =
            new Dictionary<string, (int, DateTime)>(StringComparer.Ordinal);
        private bool schedulesLoaded;
        private bool schedulePersistencePending;
        private bool scheduleWaitingForRecovery;
        private readonly Dictionary<string, string> categoryStates = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TuneInStationCounts> categoryCounts = new Dictionary<string, TuneInStationCounts>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime?> categoryLastRefreshDates = new Dictionary<string, DateTime?>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> storedLibraryVerification = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> categoryLimitReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<TuneInDiscoveryLimit>> categoryLimits = new Dictionary<string, List<TuneInDiscoveryLimit>>(StringComparer.Ordinal);
        private string categoryStateKey;
        private bool hasCompleteBaseline;
        private bool hasSuccessfulCategoryRefresh;
        private string dirtyCategory;
        private bool dirtyImportWasScoped;
        private List<TuneInRefreshDebt> recoveryDebts = new List<TuneInRefreshDebt>();
        private bool hasUnassociatedRecovery;
        private bool recoveryConfigurationMismatch;
        private bool configurationChangeInterrupted;
        private CommittedCatalogue committed = new CommittedCatalogue(null,
            new Dictionary<string, ChannelItemResult>(StringComparer.Ordinal));
        private CancellationTokenSource cancellation;
        private Task work;
        private readonly Queue<string> queue = new Queue<string>();
        private const int QueueCapacity = 2;
        private string activeRequest;
        private string recoveryId = Guid.NewGuid().ToString("N");
        private bool disposed;
        private enum RetryOutcome { None, Interruption }
        private readonly TuneInLibraryCleanup libraryCleanup;
        private readonly bool allowScopedImport;
        private TuneInLibraryCleanup.Plan cleanupPlan;
        private string cleanupToken;
        private DateTime cleanupExpires;
        private TuneInCleanupStatus cleanup = new TuneInCleanupStatus();
        private CancellationTokenSource cleanupCancellation;
        private Task cleanupWork;
        private bool Cleaning => cleanup.State == "Running";
        private bool maintenanceActive;
        private readonly Action lockSettings;
        private readonly Func<bool> backupBusy;
        private readonly TimeSpan? inventoryWait;
        private readonly TimeSpan inventoryPoll;

        private sealed class PendingImport
        {
            internal string DebtId;
            internal string DiscoveryKey;
            internal string RequestedCategory;
            internal bool AllowPartial;
            internal DateTime DiscoveryStarted;
            internal TuneInCategorySnapshot[] Listings;
            internal HashSet<string> Partial;
            internal TuneInRefreshStatus DiscoveryStatus;
            internal List<string> SkippedEntries;
            internal int SkippedEntriesOmitted;
        }

        private sealed class CommittedCatalogue
        {
            internal string ConfigurationKey { get; }
            internal Dictionary<string, ChannelItemResult> Folders { get; }
            internal HashSet<string> LocalizedFolders { get; }

            internal CommittedCatalogue(string configurationKey, Dictionary<string, ChannelItemResult> folders,
                HashSet<string> localizedFolders = null)
            {
                ConfigurationKey = configurationKey;
                Folders = folders;
                LocalizedFolders = localizedFolders ?? new HashSet<string>(StringComparer.Ordinal);
            }
        }

        internal TuneInRefresh(TuneInDirectory directory, TuneInRefreshStore store,
            Func<TuneInChannel> getChannel,
            Func<TuneInChannel, string, TuneInCatalogueSession, bool, CancellationToken, Task<ChannelItemResult>> getItems,
            Func<TuneInChannel, TuneInStagedImport, string, CancellationToken, Task> import,
            ILogger logger, Func<DateTime> clock = null, TimeSpan? timeoutOverride = null,
            Action<TuneInChannel, string, CancellationToken> updateArtwork = null,
            Func<TuneInChannel, string, CancellationToken, int?> countStations = null,
            TuneInLibraryCleanup libraryCleanup = null, bool allowScopedImport = false,
            Func<TuneInChannel, string, CancellationToken, HashSet<string>> stationIds = null,
            Action lockSettings = null, Func<bool> backupBusy = null,
            TimeSpan? inventoryWait = null, TimeSpan? inventoryPoll = null)
        {
            this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            this.getChannel = getChannel ?? throw new ArgumentNullException(nameof(getChannel));
            this.getItems = getItems ?? throw new ArgumentNullException(nameof(getItems));
            this.import = import ?? throw new ArgumentNullException(nameof(import));
            this.logger = logger;
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.timeoutOverride = timeoutOverride;
            this.updateArtwork = updateArtwork;
            this.libraryCleanup = libraryCleanup;
            this.allowScopedImport = allowScopedImport;
            this.lockSettings = lockSettings;
            this.backupBusy = backupBusy ?? (() => false);
            this.inventoryWait = inventoryWait;
            this.inventoryPoll = inventoryPoll ?? TimeSpan.FromSeconds(5);
            this.countStations = countStations ?? ((channel, folder, token) => channel.CountCategoryStations(folder, token));
            this.stationIds = stationIds ?? (countStations == null
                ? (Func<TuneInChannel, string, CancellationToken, HashSet<string>>)((channel, folder, token) => channel.CategoryStationIds(folder, token))
                : null);
            var identityError = directory.LoadItemKeys(store);
            if (identityError != null)
                logger?.Error("TuneIn refresh identity state could not be read ({0}); preserving state and blocking catalog operations.", identityError.GetType().Name);
            statusConfiguration = directory.Snapshot();
            LoadCategoryStates(statusConfiguration);
        }

        internal TuneInRefreshStatus Status()
        {
            if (!Monitor.TryEnter(gate))
            {
                var previous = Volatile.Read(ref lastStatus).Copy();
                previous.Busy = true;
                previous.Activity = "Waiting for refresh state";
                return previous;
            }
            try
            {
                var snapshot = statusConfiguration;
                var copy = status.Copy();
                copy.MaintenanceBusy = maintenanceActive || backupBusy();
                if (copy.MaintenanceBusy) lockSettings?.Invoke();
                copy.HasRefreshBeenStarted = categoryStates.Count > 0;
                copy.HasCompleteBaseline = hasCompleteBaseline;
                copy.HasSuccessfulCategoryRefresh = hasSuccessfulCategoryRefresh;
                copy.Cleanup = cleanup.Copy();
                copy.Busy = work != null && !work.IsCompleted;
                copy.ReportAvailable = !copy.Busy && failureLog != null;
                if (!copy.Busy && copy.DiscoveryTimeouts > 0)
                    copy.Phase += copy.DiscoveryTimeouts == 1
                        ? " (1 discovery timeout)" : $" ({copy.DiscoveryTimeouts} discovery timeouts)";
                if (!copy.Busy && copy.ImportTimeouts > 0)
                    copy.Phase += copy.ImportTimeouts == 1
                        ? " (1 import timeout)" : $" ({copy.ImportTimeouts} import timeouts)";
                copy.DirtyCategory = dirtyCategory;
                copy.DirtyImportWasScoped = dirtyImportWasScoped;
                copy.RecoveryDebts = recoveryDebts.Select(debt => new TuneInRecoveryDebtStatus
                {
                    Id = debt.Id, Category = debt.Category, ImportWasScoped = debt.ImportWasScoped,
                    Name = TuneInBrowsing.CategoryName(debt.Category),
                    DiscoveryPreview = debt.DiscoveryPreview, CategoryEnabled = snapshot.Enabled(debt.Category),
                    AffectedCategories = debt.AffectedCategories.ToArray()
                }).ToArray();
                if (copy.RecoveryDebts.Length == 0 && dirtyCategory != null)
                    copy.RecoveryDebts = new[] { new TuneInRecoveryDebtStatus
                    {
                        Category = dirtyCategory, Name = TuneInBrowsing.CategoryName(dirtyCategory),
                        ImportWasScoped = dirtyImportWasScoped, CategoryEnabled = snapshot.Enabled(dirtyCategory),
                        AffectedCategories = dirtyImportWasScoped ? new[] { dirtyCategory } : Array.Empty<string>()
                    } };
                copy.HasUnassociatedRecovery = hasUnassociatedRecovery;
                copy.RecoveryConfigurationMismatch = recoveryConfigurationMismatch;
                copy.ConfigurationChangeInterrupted = configurationChangeInterrupted;
                copy.IdentityStateUnavailable = directory.IdentityStateUnavailable;
                copy.ScheduleWaitingForRecovery = scheduleWaitingForRecovery;
                copy.RecoveryCategory = copy.Busy ? null : (snapshot.Enabled(dirtyCategory) ? dirtyCategory : null) ??
                    (copy.State == "Error" && snapshot.Enabled(activeRequest ?? copy.Category) ? activeRequest ?? copy.Category : null);
                copy.RecoveryId = copy.RecoveryCategory == null ? null : recoveryId;
                copy.ActiveRequest = copy.Busy ? activeRequest ?? "all" : null;
                copy.Cancelling = copy.Busy && cancellation.IsCancellationRequested;
                if (!copy.Busy || copy.Cancelling)
                {
                    copy.AutomaticRetry = null;
                    copy.AutomaticRetryLimit = null;
                    copy.AutomaticRetryPhase = null;
                    copy.AutomaticRetryReason = null;
                }
                if (copy.Busy && !copy.Cancelling && copy.Activity == ImportDeadlineActivity)
                    copy.Phase = "Import deadline reached; draining";
                copy.ActiveRequests = activeTimings == null ? 0 : Volatile.Read(ref activeTimings.ActiveResponses);
                if (copy.Busy && copy.Activity == null && copy.Phase == "Discovering")
                    copy.Activity = activeTimings?.DescribeWait();
                copy.QueuedRequests = queue.Select(category => category ?? "all").ToArray();
                copy.QueueSlotsAvailable = QueueCapacity - queue.Count;
                copy.Categories = snapshot.Categories.Select(category => new TuneInCategoryRefreshStatus
                {
                    Category = category,
                    Name = TuneInBrowsing.CategoryName(category),
                    State = copy.Busy && copy.State == "Running" && copy.Category == category ? copy.Phase :
                        categoryStates.TryGetValue(category, out var state) ? state : "No recorded refresh",
                    LastRefreshUtc = categoryLastRefreshDates.TryGetValue(category, out var lastRefreshUtc) ? lastRefreshUtc : null,
                    LimitReason = categoryStates.TryGetValue(category, out var limitedState) && limitedState.StartsWith("Limited", StringComparison.Ordinal)
                        && categoryLimitReasons.TryGetValue(category, out var reason) ? reason : null,
                    Limits = categoryStates.TryGetValue(category, out var limitState) && limitState.StartsWith("Limited", StringComparison.Ordinal)
                        && categoryLimits.TryGetValue(category, out var limits) ? limits?.ToArray() : null,
                    StationCounts = categoryCounts.TryGetValue(category, out var counts) ? CountsForStatus(category, counts) : null,
                    StoredLibraryVerification = storedLibraryVerification.TryGetValue(category, out var verification) ? verification : null
                }).ToArray();
                Volatile.Write(ref lastStatus, copy);
                return copy.Copy();
            }
            finally { Monitor.Exit(gate); }
        }

        internal bool ChannelRegistered() => getChannel() != null;

        internal TuneInRefreshStatus Start(string category = null, string expectedRecoveryId = null, bool? resumeFirst = null)
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(TuneInRefresh));
                EnsureNoCleanup();
                cleanupPlan = null;
                var snapshot = directory.Snapshot();
                statusConfiguration = snapshot;
                LoadCategoryStates(snapshot);
                if (category != null && !snapshot.Enabled(category))
                    throw new ArgumentException("Choose a category enabled by the saved TuneIn configuration.", nameof(category));
                var current = Status();
                if (current.IdentityStateUnavailable)
                    throw new InvalidOperationException("TuneIn refresh state is unreadable. Preserve the state files and restore a matching backup before restarting Emby.");
                if (current.RecoveryConfigurationMismatch)
                    throw new InvalidOperationException("TuneIn recovery state belongs to a different configuration and must be reviewed before refreshing.");
                if (current.Busy)
                {
                    if (resumeFirst.HasValue || cancellation.IsCancellationRequested)
                        throw new InvalidOperationException("Refresh status changed. Check the current refresh before retrying.");
                    if (activeRequest == category || queue.Contains(category))
                        throw new InvalidOperationException("That TuneIn refresh is already active or queued.");
                    if (queue.Count >= QueueCapacity)
                        throw new InvalidOperationException("The TuneIn refresh queue is full.");
                    queue.Enqueue(category);
                    return Status();
                }
                if (category != null && current.RecoveryCategory != null && current.RecoveryCategory != category)
                {
                    if (!resumeFirst.HasValue)
                    {
                        current.RecoveryChoiceRequired = true;
                        return current;
                    }
                    if (current.RecoveryId != expectedRecoveryId)
                        throw new InvalidOperationException("The TuneIn recovery choice is no longer current.");
                    if (resumeFirst.Value)
                    {
                        queue.Enqueue(category);
                        category = current.RecoveryCategory;
                    }
                }
                else if (resumeFirst.HasValue)
                    throw new InvalidOperationException("The TuneIn recovery choice is no longer current.");
                Begin(snapshot, category, ResumeRecovery(snapshot, category));
                return Status();
            }
        }

        private void Begin(ConfigurationSnapshot snapshot, string category, TuneInRefreshRecovery recovery = null)
        {
            lockSettings?.Invoke();
            cleanupPlan = null;
            Prepare(snapshot, category, recovery);
            work = Task.Run(async () =>
            {
                var next = category;
                while (true)
                {
                    var timings = new TuneInRefreshTimings(TimeSpan.FromMinutes(snapshot.Value.MaximumRateLimitWaitMinutes));
                    try
                    {
                        while (true)
                        {
                            var outcome = await ExecuteAsync(snapshot, next, cancellation.Token, timings).ConfigureAwait(false);
                            if (outcome == RetryOutcome.None) break;
                            lock (gate)
                            {
                                if (cancellation.IsCancellationRequested || disposed) break;
                                activeRecovery.Retries++;
                                WriteActiveRecovery();
                                status = new TuneInRefreshStatus
                                {
                                    State = "Running", Phase = "Preparing", Category = next,
                                    StartedUtc = status.StartedUtc, DiscoveryTimeouts = status.DiscoveryTimeouts,
                                    ImportTimeouts = status.ImportTimeouts,
                                    AutomaticRetry = activeRecovery.Retries,
                                    AutomaticRetryLimit = InterruptionRetryLimit,
                                    AutomaticRetryPhase = activeRecovery.Phase,
                                    AutomaticRetryReason = "interruption"
                                };
                            }
                            logger?.Info("TuneIn refresh for {0}: starting interruption retry after active work drained.",
                                next ?? "all");
                        }
                    }
                    catch (Exception error)
                    {
                        RecordWorkerFailure(error);
                    }
                    try
                    {
                        lock (gate)
                        {
                            // Keep unfinished discovery pacing unless it is already saved in the checkpoint.
                            if (!disposed)
                            {
                                var checkpoint = store.Read();
                                if (status.State != "Error" && status.State != "Cancelled" && status.State != "TimedOut"
                                        && (status.State != "BaselineRequired" || !activeRecoveryWasResumed)
                                    || RecoveryIsRecorded(checkpoint, activeRecovery))
                                    store.ClearRecovery();
                                hasUnassociatedRecovery = HasUnassociatedRecovery(checkpoint, store.ReadRecovery());
                            }
                            if (disposed || cancellation.IsCancellationRequested || queue.Count == 0)
                            {
                                queue.Clear();
                                work = null;
                                return;
                            }
                            next = queue.Dequeue();
                            Prepare(snapshot, next, ResumeRecovery(snapshot, next));
                        }
                    }
                    catch (Exception error)
                    {
                        logger?.Error("TuneIn refresh recovery state could not be updated ({0}).", error.GetType().Name);
                        diagnostics.RecordEmbyHttpException(error);
                        lock (gate)
                        {
                            status.State = "Error";
                            status.ErrorCode = error.GetType().Name;
                            status.FinishedUtc = clock();
                            failureLog = CreateFailureLog(error, status);
                            queue.Clear();
                            work = null;
                        }
                        return;
                    }
                }
            });
        }

        private void RecordWorkerFailure(Exception error)
        {
            logger?.Error("TuneIn refresh worker could not finish ({0}).", error.GetType().Name);
            diagnostics.RecordEmbyHttpException(error);
            lock (gate)
            {
                status.State = "Error";
                status.ErrorCode = error.GetType().Name;
                status.FinishedUtc = clock();
                failureLog = CreateFailureLog(error, status);
            }
        }

        private void Prepare(ConfigurationSnapshot snapshot, string category, TuneInRefreshRecovery recovery = null)
        {
            var checkpoint = store.MigrateLegacyRecovery();
            if (checkpoint?.ConfigurationKey == snapshot.Key)
            {
                recoveryDebts = checkpoint.RecoveryDebts.ToList();
                hasUnassociatedRecovery = HasUnreconciledSetAside(checkpoint);
            }
            scheduleWaitingForRecovery = false;
            storedLibraryVerification.Clear();
            activeRecoveryWasResumed = recovery != null;
            activeRecovery = recovery ?? new TuneInRefreshRecovery { ConfigurationKey = snapshot.Key, RequestedCategory = category };
            activeDebtId = checkpoint?.RecoveryDebts.Any(debt => IsResumedDebt(debt, activeRecovery)) == true
                ? activeRecovery.DebtId : null;
            WriteActiveRecovery();
            cancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            activeRequest = category;
            recoveryId = Guid.NewGuid().ToString("N");
            status = new TuneInRefreshStatus
            {
                State = "Running", Phase = "Preparing", Category = category, StartedUtc = clock(),
                AutomaticRetry = activeRecovery.Retries == 0 ? (int?)null : activeRecovery.Retries,
                AutomaticRetryLimit = activeRecovery.Retries == 0 ? (int?)null : InterruptionRetryLimit,
                AutomaticRetryPhase = activeRecovery.Retries == 0 ? null : activeRecovery.Phase,
                AutomaticRetryReason = activeRecovery.Retries == 0 ? null : "interruption"
            };
            failureLog = null;
            diagnostics.Begin(snapshot.Value, category);
        }

        internal TuneInDiagnosticRun LatestDiagnosticRun()
        {
            lock (gate) return diagnostics.Latest(status, work != null && !work.IsCompleted);
        }

        internal TuneInDiagnosticPack CaptureDiagnostics(string runId, bool includeNavigation, DateTime now, string embyVersion)
        {
            lock (gate) return diagnostics.Capture(runId, status, work != null && !work.IsCompleted, includeNavigation, now, embyVersion);
        }

        private TuneInRefreshRecovery ResumeRecovery(ConfigurationSnapshot snapshot, string category)
        {
            var checkpoint = store.MigrateLegacyRecovery();
            var recovery = store.ReadRecovery();
            if (recovery != null && checkpoint != null)
            {
                var transitions = checkpoint.RecoveryDebts.Where(debt =>
                    debt.Recovery != null && SameRecovery(debt.PreviousRecovery, recovery)).ToArray();
                if (transitions.Length > 1)
                    throw new InvalidOperationException("Ambiguous TuneIn recovery transitions require review.");
                if (transitions.Length == 1)
                    recovery = CopyRecovery(transitions[0].Recovery);
            }
            if (recovery?.DebtId != null && checkpoint != null)
            {
                var associated = checkpoint.RecoveryDebts.FirstOrDefault(debt => debt.Id == recovery.DebtId);
                var recorded = associated?.Recovery;
                if (recorded != null && recorded.DebtId == recovery.DebtId)
                {
                    if (recorded.ConfigurationKey != recovery.ConfigurationKey
                        || recorded.RequestedCategory != recovery.RequestedCategory
                        || recorded.Revision == recovery.Revision && !SameRecovery(recorded, recovery)
                        || recorded.Revision < recovery.Revision && !RecoveryProgresses(recorded, recovery)
                        || recorded.Revision > recovery.Revision && !RecoveryProgresses(recovery, recorded))
                        throw new InvalidOperationException("Conflicting TuneIn recovery records require review.");
                    if (recovery.Revision > recorded.Revision)
                    {
                        associated.Recovery = CopyRecovery(recovery);
                        store.Write(checkpoint);
                    }
                    else if (recorded.Revision > recovery.Revision)
                        recovery = CopyRecovery(recorded);
                }
            }
            var setAside = checkpoint?.UnassociatedLegacyRecovery;
            if (setAside != null && setAside.ConfigurationKey == snapshot.Key && setAside.RequestedCategory == category
                && HoldsNoImportState(setAside) && (recovery == null || HoldsNoImportState(recovery)))
            {
                recovery = setAside;
                store.WriteRecovery(recovery);
                checkpoint.UnassociatedLegacyRecovery = null;
                store.Write(checkpoint);
                hasUnassociatedRecovery = false;
            }
            if (recovery != null && (recovery.ConfigurationKey != snapshot.Key || recovery.RequestedCategory != category
                    || recovery.Retries >= InterruptionRetryLimit
                    || checkpoint?.RecoveryDebts.Count > 0 || checkpoint?.UnassociatedLegacyRecovery != null)
                && !(checkpoint?.UnassociatedLegacyRecovery != null && HoldsNoImportState(recovery))
                && !(checkpoint?.RecoveryDebts.Any(debt => SameRecovery(debt.Recovery, recovery)) == true)
                && !SameRecovery(checkpoint?.UnassociatedLegacyRecovery, recovery))
            {
                if (checkpoint == null)
                    checkpoint = new TuneInRefreshCheckpoint
                    {
                        ConfigurationKey = snapshot.Key,
                        StartedUtc = clock(),
                        SavedUtc = clock(),
                        CompleteBaseline = false
                    };
                if (checkpoint.UnassociatedLegacyRecovery != null
                    && !SameRecovery(checkpoint.UnassociatedLegacyRecovery, recovery))
                    throw new InvalidOperationException("Multiple unassociated TuneIn recovery records require review.");
                checkpoint.UnassociatedLegacyRecovery = recovery;
                store.Write(checkpoint);
                hasUnassociatedRecovery = HasUnreconciledSetAside(checkpoint);
            }
            if (recovery != null && recovery.ConfigurationKey == snapshot.Key && snapshot.Ready
                && recovery.RequestedCategory == category && recovery.Retries < InterruptionRetryLimit)
            {
                recovery.Retries++;
                logger?.Info("TuneIn refresh for {0}: resuming interrupted work on request (retry {1} of {2}).",
                    category ?? "all", recovery.Retries, InterruptionRetryLimit);
                return recovery;
            }
            if (recovery != null) store.ClearRecovery();
            recovery = checkpoint?.RecoveryDebts.AsEnumerable().Reverse()
                .Select(debt => debt.Recovery)
                .FirstOrDefault(saved => saved != null && saved.ConfigurationKey == snapshot.Key
                    && saved.RequestedCategory == category && saved.Retries < InterruptionRetryLimit);
            if (recovery != null) recovery.Retries++;
            return recovery;
        }

        // An import records its phase and debt before writing, so these records have nothing to reconcile.
        private static bool HoldsNoImportState(TuneInRefreshRecovery recovery) =>
            recovery.DebtId == null && recovery.Phase == "discovery" && recovery.DiscoveryImports.Count == 0;

        private static bool SameRecovery(TuneInRefreshRecovery left, TuneInRefreshRecovery right) =>
            left != null && right != null && left.ConfigurationKey == right.ConfigurationKey
            && left.RequestedCategory == right.RequestedCategory && left.DebtId == right.DebtId
            && left.Revision == right.Revision && left.Retries == right.Retries
            && left.Phase == right.Phase && left.DiscoveryImports.Count == right.DiscoveryImports.Count
            && left.DiscoveryImports.Zip(right.DiscoveryImports, (a, b) => a.Category == b.Category
                && a.Passes == b.Passes && a.Entries == b.Entries && a.LastUtc == b.LastUtc).All(equal => equal);

        private static bool RecoveryProgresses(TuneInRefreshRecovery previous, TuneInRefreshRecovery next) =>
            next.Retries >= previous.Retries && previous.DiscoveryImports.All(old =>
                next.DiscoveryImports.Any(current => current.Category == old.Category
                    && current.Passes >= old.Passes && current.Entries >= old.Entries
                    && current.LastUtc >= old.LastUtc));

        private static bool IsResumedDebt(TuneInRefreshDebt debt, TuneInRefreshRecovery recovery)
        {
            if (recovery?.DebtId == null || debt.Id != recovery.DebtId || recovery.Retries == 0) return false;
            var beforeRetry = CopyRecovery(recovery);
            beforeRetry.Retries--;
            return SameRecovery(debt.Recovery, beforeRetry);
        }

        private static bool RecoveryIsRecorded(TuneInRefreshCheckpoint checkpoint, TuneInRefreshRecovery recovery) =>
            checkpoint != null && (checkpoint.RecoveryDebts.Any(debt => SameRecovery(debt.Recovery, recovery))
                || SameRecovery(checkpoint.UnassociatedLegacyRecovery, recovery));

        // Records that reached no import are kept for retry limits but have nothing to reconcile.
        private static bool HasUnassociatedRecovery(TuneInRefreshCheckpoint checkpoint, TuneInRefreshRecovery recovery) =>
            HasUnreconciledSetAside(checkpoint) || recovery != null && !HoldsNoImportState(recovery)
            && !RecoveryIsRecorded(checkpoint, recovery)
            && !(checkpoint?.DirtyCategory != null && checkpoint.RecoveryDebts.Count == 0
                && recovery.ConfigurationKey == checkpoint.ConfigurationKey
                && (recovery.RequestedCategory == null || recovery.RequestedCategory == checkpoint.DirtyCategory));

        private static bool HasUnreconciledSetAside(TuneInRefreshCheckpoint checkpoint) =>
            checkpoint?.UnassociatedLegacyRecovery != null && !HoldsNoImportState(checkpoint.UnassociatedLegacyRecovery);

        private static TuneInRefreshRecovery CopyRecovery(TuneInRefreshRecovery recovery) =>
            recovery == null ? null : new TuneInRefreshRecovery
            {
                ConfigurationKey = recovery.ConfigurationKey,
                RequestedCategory = recovery.RequestedCategory,
                DebtId = recovery.DebtId,
                Revision = recovery.Revision,
                Retries = recovery.Retries,
                Phase = recovery.Phase,
                DiscoveryImports = recovery.DiscoveryImports.Select(pacing => new TuneInDiscoveryImportPacing
                {
                    Category = pacing.Category, Passes = pacing.Passes,
                    Entries = pacing.Entries, LastUtc = pacing.LastUtc
                }).ToList()
            };

        private void SyncActiveRecovery(TuneInRefreshCheckpoint checkpoint)
        {
            if (activeDebtId == null) return;
            var debt = checkpoint?.RecoveryDebts.FirstOrDefault(item => item.Id == activeDebtId)
                ?? throw new InvalidOperationException("The active TuneIn recovery debt is missing.");
            debt.Recovery = CopyRecovery(activeRecovery);
        }

        private void WriteActiveRecovery()
        {
            activeRecovery.Revision = checked(activeRecovery.Revision + 1);
            store.WriteRecovery(activeRecovery);
            if (activeDebtId == null) return;
            var checkpoint = store.Read();
            SyncActiveRecovery(checkpoint);
            checkpoint.RecoveryDebts.First(debt => debt.Id == activeDebtId).PreviousRecovery = null;
            store.Write(checkpoint);
        }

        private static void SyncLegacyDirty(TuneInRefreshCheckpoint checkpoint)
        {
            var debt = checkpoint.RecoveryDebts.FirstOrDefault();
            checkpoint.DirtyCategory = debt?.Category;
            checkpoint.DirtyImportWasScoped = debt?.ImportWasScoped == true;
            checkpoint.DirtyDiscoveryPreview = debt?.DiscoveryPreview == true;
        }

        internal TuneInRefreshStatus Cancel()
        {
            lock (gate)
            {
                if (work == null || work.IsCompleted) return Status();
                queue.Clear();
                cancellation.Cancel();
                status.Phase = "Cancelling and draining";
                return Status();
            }
        }

        internal TuneInCleanupStationSearch SearchCleanupStations(string name)
        {
            EnsureIdentityAvailable();
            return libraryCleanup.SearchStations(directory.Snapshot(), name);
        }

        internal TuneInCleanupPreview PreviewCleanup(string category = null, string stationReference = null)
        {
            lock (gate)
            {
                EnsureCleanupAvailable();
                cleanupPlan = null;
                if (category == "all") category = null;
                if (stationReference != null && category != null)
                    throw new ArgumentException("Choose either category cleanup or a station reference, not both.");
                var plan = stationReference == null ? libraryCleanup.Preview(directory.Snapshot(), category)
                    : libraryCleanup.PreviewStation(directory.Snapshot(), stationReference);
                if (plan.Targets.Length == 0)
                    return new TuneInCleanupPreview { Message = "No verified generated entries were found in the selected cleanup scope." };
                cleanupPlan = plan;
                cleanupToken = Guid.NewGuid().ToString("N");
                cleanupExpires = clock().AddMinutes(5);
                var folders = plan.Targets.Count(item => item.IsFolder);
                return new TuneInCleanupPreview
                {
                    Token = cleanupToken,
                    Scope = plan.SingleStation ? TuneInBrowsing.CategoryName(plan.Category)
                        : category == null ? "All categories" : TuneInBrowsing.CategoryName(category),
                    StationName = plan.StationName,
                    StationReference = plan.SingleStation ? plan.Targets[0].Id.ToString(CultureInfo.InvariantCulture) : null,
                    Folders = folders,
                    Stations = plan.Targets.Length - folders,
                    Message = plan.Unverified == 0 ? null : $"{plan.Unverified} unverified entries will be left alone."
                };
            }
        }

        internal TuneInRefreshStatus StartCleanup(string token)
        {
            lock (gate)
            {
                EnsureCleanupAvailable();
                if (cleanupPlan == null || token != cleanupToken || clock() >= cleanupExpires)
                    throw new InvalidOperationException("The TuneIn cleanup preview is no longer current. Preview again.");
                var checkpoint = store.MigrateLegacyRecovery();
                if (checkpoint?.ConfigurationChangePending == true && checkpoint.ConfigurationKey != directory.Snapshot().Key
                    || checkpoint?.RecoveryDebts.Count > 0 || checkpoint?.UnassociatedLegacyRecovery != null
                    || store.ReadRecovery() != null)
                    throw new InvalidOperationException("Resolve outstanding TuneIn recovery before cleanup.");
                var plan = cleanupPlan;
                lockSettings?.Invoke();
                cleanupPlan = null;
                cleanup = new TuneInCleanupStatus { State = "Running", Total = plan.Targets.Length };
                cleanupCancellation?.Dispose();
                cleanupCancellation = new CancellationTokenSource();
                var cancellationToken = cleanupCancellation.Token;
                cleanupWork = Task.Run(() => RunCleanupAsync(plan, cancellationToken));
                return Status();
            }
        }

        internal TuneInRefreshStatus CancelCleanup()
        {
            lock (gate)
            {
                if (Cleaning && !cleanup.Cancelling)
                {
                    cleanup.Cancelling = true;
                    cleanupCancellation.Cancel();
                    cleanup.Message = "Stopping cleanup; current removals must finish.";
                }
                return Status();
            }
        }

        private async Task RunCleanupAsync(TuneInLibraryCleanup.Plan plan, CancellationToken token)
        {
            var stopped = false;
            var cancelled = false;
            var baselinePreserved = false;
            TuneInRefreshCheckpoint stationRollback = null;
            try
            {
                lock (gate) { recentPages.Clear(); recentPagesKey = null; recentPagesCategory = null; }
                store.ClearRecovery();
                store.ClearDiscovery();
                var snapshot = directory.Snapshot();
                var checkpoint = plan.Category == null ? null : store.Read();
                var preserve = checkpoint != null && checkpoint.ConfigurationKey == snapshot.Key;
                if (preserve)
                {
                    if (plan.SingleStation)
                    {
                        stationRollback = store.Read() ?? throw new InvalidOperationException("The retained snapshot changed during station cleanup.");
                        var parentId = directory.RebindOwned(snapshot, plan.Ancestors[0].ExternalId);
                        var stationId = directory.RebindOwned(snapshot, plan.Targets[0].ExternalId);
                        var saved = checkpoint.Categories.SingleOrDefault(category => category.Category == plan.Category);
                        if (saved != null && parentId != null && stationId != null)
                        {
                            var parentKey = directory.MembershipKey(snapshot, parentId);
                            var stationKey = directory.MembershipKey(snapshot, stationId);
                            var parents = saved.Folders.Where(folder => folder.Id == parentId).ToArray();
                            if (parents.Length == 0) parents = saved.Folders.Where(folder =>
                                directory.MembershipKey(snapshot, folder.Id) == parentKey).ToArray();
                            if (parents.Length > 1) throw new InvalidOperationException("The retained station parent is ambiguous.");
                            if (parents.Length == 1)
                            {
                                var index = parents[0].Items.FindIndex(item => item.Id == stationId);
                                if (index < 0) index = parents[0].Items.FindIndex(item =>
                                    directory.MembershipKey(snapshot, item.Id) == stationKey);
                                if (index >= 0) parents[0].Items.RemoveAt(index);
                            }
                            saved.Fingerprint = TuneInStagedImport.Fingerprint(saved.Folders);
                            saved.StationCounts = null;
                        }
                    }
                    if (!plan.SingleStation && snapshot.Enabled(plan.Category) && !checkpoint.CleanedCategories.Contains(plan.Category))
                        checkpoint.CleanedCategories.Add(plan.Category);
                    store.Write(checkpoint);
                    baselinePreserved = true;
                }
                else store.Clear();
                lock (gate)
                {
                    pendingImport = null;
                    activeRecovery = null;
                    status = new TuneInRefreshStatus();
                    failureLog = null;
                    recoveryId = Guid.NewGuid().ToString("N");
                    committed = new CommittedCatalogue(null, new Dictionary<string, ChannelItemResult>(StringComparer.Ordinal));
                    categoryStateKey = null;
                    LoadCategoryStates(snapshot);
                }
                await libraryCleanup.RunAsync(plan, (removed, failed) =>
                {
                    lock (gate)
                    {
                        cleanup.Removed = removed;
                        cleanup.Failed = failed;
                    }
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception error)
            {
                stopped = true;
                logger?.Error("TuneIn library cleanup stopped ({0}).", error.GetType().Name);
            }
            finally
            {
                if (stationRollback != null && cleanup.Removed == 0)
                {
                    try { store.Write(stationRollback); }
                    catch (Exception error)
                    {
                        stopped = true;
                        logger?.Error("TuneIn station cleanup could not restore the retained snapshot ({0}).", error.GetType().Name);
                    }
                }
                lock (gate)
                {
                    cleanup.Cancelling = false;
                    cleanup.State = stopped ? "Failed" : cancelled ? "Stopped" : cleanup.Failed > 0 ? "Partial" : "Completed";
                    var recoveryMessage = plan.Category == null || !baselinePreserved
                        ? "Run Refresh all enabled categories to rebuild the catalog."
                        : "Other category snapshots were retained. A refresh can recreate enabled categories.";
                    cleanup.Message = stopped ? "Cleanup stopped before completing. Review the server log and preview again if needed."
                        : cancelled ? "Cleanup stopped. Removed entries cannot be restored by stopping. Preview again to remove remaining entries. " + recoveryMessage
                        : plan.Category == null ? "Run Refresh all enabled categories to rebuild the catalog."
                        : baselinePreserved ? "Other category snapshots were retained. A refresh can recreate enabled categories."
                        : "No compatible baseline was retained. Run Refresh all enabled categories to rebuild the catalog.";
                    if (plan.SingleStation)
                        cleanup.Message = stopped ? (cleanup.Removed == 1
                            ? "Station entry removed, but the retained snapshot could not be updated. Review the server log."
                            : "Station removal stopped. Review the server log.")
                            : cleanup.Removed == 1 ? "Only the referenced station entry was removed. Future discovery may add it again; no exclusion was saved."
                            : "Station entry was not removed; its retained snapshot is unchanged.";
                }
            }
        }

        private void EnsureCleanupAvailable()
        {
            EnsureIdentityAvailable();
            if (disposed || libraryCleanup == null) throw new InvalidOperationException("TuneIn cleanup is unavailable.");
            EnsureNoCleanup();
            if (work != null && !work.IsCompleted)
                throw new InvalidOperationException("TuneIn cleanup cannot run while refresh work is active or draining.");
        }

        private void EnsureIdentityAvailable()
        {
            if (directory.IdentityStateUnavailable)
                throw new InvalidOperationException("TuneIn refresh state is unreadable. Preserve the state files and restore a matching backup before restarting Emby.");
        }

        internal void EnsureNoCleanup()
        {
            lock (gate)
            {
                if (Cleaning) throw new InvalidOperationException("TuneIn library cleanup is active.");
                if (maintenanceActive || backupBusy())
                {
                    lockSettings?.Invoke();
                    throw new InvalidOperationException("TuneIn maintenance or Emby backup is active.");
                }
            }
        }

        internal Task RunMaintenance(Func<Task> run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(TuneInRefresh));
                EnsureNoCleanup();
                if (work != null && !work.IsCompleted)
                    throw new InvalidOperationException("Maintenance cannot run while TuneIn refresh work is active or draining.");
                lockSettings?.Invoke();
                cleanupPlan = null;
                maintenanceActive = true;
                return Task.Run(async () =>
                {
                    try { await run().ConfigureAwait(false); }
                    finally { lock (gate) maintenanceActive = false; }
                });
            }
        }

        internal async Task<string[]> RefreshArtwork(string[] categories)
        {
            if (categories == null || categories.Length == 0)
                throw new ArgumentException("Choose at least one enabled TuneIn category.", nameof(categories));

            var snapshot = directory.Snapshot();
            var requested = new HashSet<string>(categories, StringComparer.Ordinal);
            if (requested.Count != categories.Length
                || requested.Any(category => !ConfigurationSnapshot.CategoryKeys.Contains(category)
                    || !snapshot.Enabled(category)))
                throw new ArgumentException("Choose only unique, enabled TuneIn categories.", nameof(categories));
            if (updateArtwork == null)
                throw new InvalidOperationException("TuneIn artwork updates are unavailable.");

            var selected = ConfigurationSnapshot.CategoryKeys.Where(requested.Contains).ToArray();
            await RunMaintenance(async () =>
            {
                var current = directory.Snapshot();
                if (current.Key != snapshot.Key)
                    throw new InvalidOperationException("TuneIn settings changed before artwork could be applied.");
                var channel = getChannel() ?? throw new InvalidOperationException("The TuneIn channel is not registered.");
                foreach (var category in selected)
                {
                    var root = channel.GetCategoryRoot(current, category);
                    updateArtwork(channel, root.Id, CancellationToken.None);
                }
                await Task.CompletedTask.ConfigureAwait(false);
            }).ConfigureAwait(false);
            return selected;
        }

        internal T SetSettingsLock<T>(Func<T> update)
        {
            if (!Monitor.TryEnter(gate))
                throw new InvalidOperationException("TuneIn settings are busy. Check status before changing the lock.");
            try
            {
                EnsureNoCleanup();
                if (work != null && !work.IsCompleted)
                    throw new InvalidOperationException("The TuneIn settings lock cannot change while refresh work is active or draining.");
                cleanupPlan = null;
                return update();
            }
            finally { Monitor.Exit(gate); }
        }

        internal void WithIdleSettings(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (!Monitor.TryEnter(gate))
                throw new InvalidOperationException("TuneIn settings are busy. Check status before continuing.");
            try
            {
                EnsureNoCleanup();
                if (disposed || work != null && !work.IsCompleted)
                    throw new InvalidOperationException("TuneIn settings cannot change while refresh work is active or draining.");
                action();
            }
            finally { Monitor.Exit(gate); }
        }

        internal T InstallArtwork<T>(Func<T> install, Action lockForInstall = null)
        {
            if (install == null) throw new ArgumentNullException(nameof(install));
            lock (gate)
            {
                EnsureNoCleanup();
                if (disposed || work != null && !work.IsCompleted)
                    throw new InvalidOperationException("Artwork installation cannot run while TuneIn refresh work is active or draining.");
                if (lockForInstall != null) lockForInstall();
                else lockSettings?.Invoke();
                cleanupPlan = null;
                return install();
            }
        }

        internal void UpdateConfiguration(Action update)
        {
            if (update == null) throw new ArgumentNullException(nameof(update));
            if (!Monitor.TryEnter(gate))
                throw new InvalidOperationException("TuneIn settings are busy. Check status before saving.");
            try
            {
                EnsureNoCleanup();
                if (work != null && !work.IsCompleted)
                    throw new InvalidOperationException("TuneIn settings cannot change while refresh work is active or draining.");
                EnsureIdentityAvailable();
                cleanupPlan = null;
                var previous = directory.Snapshot();
                var checkpoint = store.MigrateLegacyRecovery();
                var existingMismatch = checkpoint != null && checkpoint.ConfigurationKey != previous.Key
                    && (checkpoint.ConfigurationChangePending || checkpoint.RecoveryDebts.Count > 0
                        || checkpoint.UnassociatedLegacyRecovery != null);
                var recovery = store.ReadRecovery();
                var associated = recovery != null
                    && (checkpoint?.RecoveryDebts.Any(debt => SameRecovery(debt.Recovery, recovery)) == true
                        || SameRecovery(checkpoint?.UnassociatedLegacyRecovery, recovery));
                // With no debt and only discovery records, nothing was imported, so a scope change may retire them.
                var nothingImported = !existingMismatch
                    && (checkpoint == null || checkpoint.DirtyCategory == null && checkpoint.RecoveryDebts.Count == 0
                        && (checkpoint.UnassociatedLegacyRecovery == null
                            || HoldsNoImportState(checkpoint.UnassociatedLegacyRecovery)));
                var discoveryOnly = nothingImported && recovery != null && !associated && HoldsNoImportState(recovery);
                if (!existingMismatch && recovery != null && !associated && !discoveryOnly)
                    throw new InvalidOperationException("TuneIn recovery information is not safely associated with a saved import; settings cannot be changed.");
                if (!existingMismatch && checkpoint?.ConfigurationKey == previous.Key)
                {
                    checkpoint.ConfigurationChangePending = true;
                    store.Write(checkpoint);
                    directory.SetItemKeys(checkpoint.ConfigurationKey,
                        checkpoint.CategoryIdentities.ToDictionary(identity => identity.Category, identity => identity.Key, StringComparer.Ordinal),
                        blocked: true);
                }
                update();
                var current = directory.Snapshot();
                statusConfiguration = current;
                pendingImport = null;
                if (nothingImported && current.Key != previous.Key)
                {
                    var setAside = checkpoint?.UnassociatedLegacyRecovery;
                    var retired = new[] { setAside, discoveryOnly ? recovery : null }
                        .Where(record => record != null).ToArray();
                    foreach (var record in retired) store.RetireRecovery(record);
                    if (retired.Length != 0)
                        logger?.Info("TuneIn settings changed after an unfinished discovery that imported nothing; "
                            + "{0} recovery record(s) were retired and kept beside the refresh state.", retired.Length);
                    if (setAside != null)
                    {
                        store.ClearRecovery();
                        checkpoint.UnassociatedLegacyRecovery = null;
                        store.Write(checkpoint);
                    }
                }
                var preserveRecoveryConfiguration = existingMismatch || current.Key != previous.Key && checkpoint != null
                    && (checkpoint.UnassociatedLegacyRecovery != null || checkpoint.RecoveryDebts.Count > 0);
                if (preserveRecoveryConfiguration)
                {
                    if (current.Key == checkpoint.ConfigurationKey && checkpoint.ConfigurationChangePending)
                    {
                        checkpoint.ConfigurationChangePending = false;
                        store.Write(checkpoint);
                    }
                    directory.RestoreItemKeys(checkpoint);
                    current = directory.Snapshot();
                    statusConfiguration = current;
                    categoryStateKey = null;
                    LoadCategoryStates(current);
                    status = new TuneInRefreshStatus();
                    recoveryId = Guid.NewGuid().ToString("N");
                    failureLog = null;
                    committed = new CommittedCatalogue(null, new Dictionary<string, ChannelItemResult>(StringComparer.Ordinal));
                    return;
                }
                // An unchanged scope keeps its unfinished discovery resumable.
                if (!(discoveryOnly && current.Key == previous.Key)) store.ClearRecovery();
                if (current.Key == previous.Key)
                {
                    if (checkpoint?.ConfigurationChangePending == true)
                    {
                        checkpoint.ConfigurationChangePending = false;
                        store.Write(checkpoint);
                        directory.RestoreItemKeys(checkpoint);
                    }
                    if (current.Value.IncludeMusicSubgenres != previous.Value.IncludeMusicSubgenres)
                    {
                        categoryStateKey = null;
                        LoadCategoryStates(current);
                    }
                    return;
                }
                if (checkpoint?.ConfigurationKey == previous.Key)
                {
                    var itemKeys = checkpoint.CategoryIdentities.ToDictionary(identity => identity.Category,
                        identity => identity.Key, StringComparer.Ordinal);
                    foreach (var category in checkpoint.Categories)
                        if (!itemKeys.ContainsKey(category.Category)) itemKeys.Add(category.Category, previous.Key);
                    previous.WithItemKeys(itemKeys);
                    var retained = new List<TuneInCategorySnapshot>();
                    var needsImport = new HashSet<string>(checkpoint.NeedsImportCategories, StringComparer.Ordinal);
                    var removedCategory = false;
                    foreach (var category in checkpoint.Categories)
                    {
                        var name = category.Category;
                        if (!current.Enabled(name) || name == "presets" && previous.Value.Username != current.Value.Username
                            || name == "local" && (previous.LocalSource == "coordinates" || current.LocalSource == "coordinates")
                                && previous.CategoryScopeKey(name) != current.CategoryScopeKey(name))
                        {
                            removedCategory = true;
                            continue;
                        }
                        if (previous.CategoryScopeKey(name) == current.CategoryScopeKey(name))
                        {
                            retained.Add(category);
                            continue;
                        }
                        itemKeys[name] = current.CategoryScopeKey(name);
                        current.WithItemKeys(itemKeys);
                        var sign = directory.CategoryRebinder(previous, current, category.Category, filterSelections: true);
                        var rebound = new Dictionary<string, string>(StringComparer.Ordinal);
                        string Rebind(string id)
                        {
                            if (!rebound.TryGetValue(id, out var updated))
                                rebound[id] = updated = sign(id);
                            return updated;
                        }
                        category.RootId = Rebind(category.RootId);
                        category.Folders = category.Folders.Where(folder => Rebind(folder.Id) != null).ToList();
                        foreach (var folder in category.Folders)
                        {
                            folder.Id = Rebind(folder.Id);
                            folder.Items = folder.Items.Where(item => Rebind(item.Id) != null).ToList();
                            foreach (var item in folder.Items) item.Id = Rebind(item.Id);
                        }
                        category.Fingerprint = TuneInStagedImport.Fingerprint(category.Folders);
                        needsImport.Add(name);
                        retained.Add(category);
                    }
                    foreach (var category in current.Categories.Where(name => !retained.Any(saved => saved.Category == name)))
                    {
                        itemKeys[category] = current.CategoryScopeKey(category);
                        needsImport.Add(category);
                    }
                    itemKeys = itemKeys.Where(pair => current.Enabled(pair.Key))
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
                    checkpoint.Categories = retained;
                    checkpoint.CleanedCategories.RemoveAll(category => !current.Enabled(category));
                    checkpoint.PendingCategories = current.Categories.Where(category =>
                        !retained.Any(saved => saved.Category == category) &&
                        checkpoint.DirtyCategory != category &&
                        (!previous.Enabled(category) || checkpoint.PendingCategories.Contains(category))).ToList();
                    checkpoint.ConfigurationKey = current.Key;
                    checkpoint.CategoryIdentities = itemKeys.Select(pair => new TuneInCategoryIdentity
                        { Category = pair.Key, Key = pair.Value }).ToList();
                    checkpoint.NeedsImportCategories = current.Categories.Where(needsImport.Contains).ToList();
                    checkpoint.NeedsImport = checkpoint.NeedsImport || removedCategory;
                    checkpoint.ConfigurationChangePending = false;
                    store.Write(checkpoint);
                    directory.RestoreItemKeys(checkpoint);
                    current = directory.Snapshot();
                    statusConfiguration = current;
                }
                else store.Clear();
                categoryStateKey = null;
                LoadCategoryStates(current);
                status = new TuneInRefreshStatus();
                recoveryId = Guid.NewGuid().ToString("N");
                failureLog = null;
                committed = new CommittedCatalogue(null, new Dictionary<string, ChannelItemResult>(StringComparer.Ordinal));
            }
            catch
            {
                var identityError = directory.LoadItemKeys(store);
                if (identityError != null)
                    logger?.Error("TuneIn refresh identity state could not be read ({0}); preserving state and blocking catalog operations.", identityError.GetType().Name);
                statusConfiguration = directory.Snapshot();
                categoryStateKey = null;
                LoadCategoryStates(statusConfiguration);
                throw;
            }
            finally { Monitor.Exit(gate); }
        }

        internal void CheckSchedules()
        {
            lock (gate)
            {
                if (disposed || Cleaning || maintenanceActive || backupBusy()) return;
                var snapshot = directory.Snapshot();
                statusConfiguration = snapshot;
                var now = clock();
                if (!schedulesLoaded)
                {
                    try
                    {
                        var saved = store.ReadSchedules();
                        if (saved != null)
                            foreach (var slot in saved.Slots)
                                scheduled[slot.Category] = (slot.IntervalHours, slot.DueUtc);
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                        || error is InvalidOperationException)
                    {
                        logger?.Warn("TuneIn schedule state could not be read; schedules will be replanned ({0}).",
                            error.GetType().Name);
                    }
                    schedulesLoaded = true;
                }
                var enabled = (snapshot.Value.RefreshSchedules ?? new List<Configuration.CategoryRefreshSchedule>())
                    .Where(schedule => ConfigurationSnapshot.ValidSchedule(schedule) && snapshot.Enabled(schedule.Category))
                    .ToArray();
                var active = new HashSet<string>(enabled.Select(schedule => schedule.Category), StringComparer.Ordinal);
                var changed = false;
                foreach (var category in scheduled.Keys.Where(key => !active.Contains(key)).ToArray())
                {
                    scheduled.Remove(category);
                    changed = true;
                }
                foreach (var schedule in enabled)
                    if (!scheduled.TryGetValue(schedule.Category, out var slot) || slot.IntervalHours != schedule.IntervalHours)
                    {
                        scheduled[schedule.Category] = (schedule.IntervalHours, now.AddHours(schedule.IntervalHours));
                        changed = true;
                    }

                if (changed || schedulePersistencePending) SaveSchedules();
                scheduleWaitingForRecovery = false;
                if (work != null && !work.IsCompleted || !scheduled.Values.Any(slot => slot.DueUtc <= now)) return;
                LoadCategoryStates(snapshot);
                if (recoveryConfigurationMismatch)
                {
                    scheduleWaitingForRecovery = true;
                    return;
                }
                var checkpoint = store.MigrateLegacyRecovery();
                if (checkpoint?.ConfigurationKey == snapshot.Key)
                {
                    recoveryDebts = checkpoint.RecoveryDebts.ToList();
                    hasUnassociatedRecovery = HasUnreconciledSetAside(checkpoint);
                }
                var recovery = store.ReadRecovery();
                if ((dirtyCategory != null || recovery != null) && !hasCompleteBaseline)
                {
                    scheduleWaitingForRecovery = true;
                    return;
                }
                if (!hasCompleteBaseline)
                {
                    foreach (var category in scheduled.Keys.ToArray())
                        if (scheduled[category].DueUtc <= now)
                            scheduled[category] = (scheduled[category].IntervalHours, now.AddHours(scheduled[category].IntervalHours));
                    SaveSchedules();
                    return;
                }
                var independent = allowScopedImport && checkpoint?.ConfigurationKey == snapshot.Key
                    && checkpoint.ChannelImportVersion == ChannelImportVersion && !checkpoint.NeedsImport
                    && checkpoint.PendingCategories.Count == 0
                    && checkpoint.Categories.Count == snapshot.Categories.Count()
                    && recoveryDebts.Count > 0 && !hasUnassociatedRecovery
                    && recoveryDebts.All(debt => debt.ImportWasScoped)
                    && (recovery == null || RecoveryIsRecorded(checkpoint, recovery));
                if (independent)
                {
                    var channel = getChannel();
                    independent = channel != null && checkpoint.Categories.All(category => snapshot.Enabled(category.Category)
                        && channel.GetCategoryRoot(snapshot, category.Category).Id == category.RootId);
                }
                var due = scheduled.Where(entry => entry.Value.DueUtc <= now && !hasUnassociatedRecovery
                        && (!recoveryDebts.Any(debt => debt.ImportWasScoped)
                            || independent && !checkpoint.CleanedCategories.Contains(entry.Key)) &&
                        (dirtyCategory == null || independent && !checkpoint.CleanedCategories.Contains(entry.Key)
                            || dirtyCategory == entry.Key) &&
                        (recovery == null || independent && !checkpoint.CleanedCategories.Contains(entry.Key)
                            || recovery.ConfigurationKey == snapshot.Key
                            && recovery.RequestedCategory == entry.Key && recovery.Retries < InterruptionRetryLimit))
                    .OrderBy(entry => recoveryDebts.Any(debt => debt.Category == entry.Key) ? 0 : 1)
                    .ThenBy(entry => entry.Value.DueUtc).ThenBy(entry => entry.Key, StringComparer.Ordinal).FirstOrDefault();
                if (due.Key == null)
                {
                    scheduleWaitingForRecovery = dirtyCategory != null || recovery != null || hasUnassociatedRecovery;
                    return;
                }
                pendingImport = null;
                Begin(snapshot, due.Key, ResumeRecovery(snapshot, due.Key));
                scheduled[due.Key] = (due.Value.IntervalHours, now.AddHours(due.Value.IntervalHours));
                SaveSchedules();
            }
        }

        private async Task ObserveStoredLibrary(ConfigurationSnapshot snapshot, TuneInChannel channel,
            TuneInCategorySnapshot[] expected, CancellationToken token)
        {
            var pending = expected.ToDictionary(item => item.Category, StringComparer.Ordinal);
            lock (gate)
                foreach (var category in pending.Keys) storedLibraryVerification[category] = "unavailable";
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(inventoryWait ?? TimeSpan.FromSeconds(snapshot.Value.StoredLibraryObservationSeconds));
                Update(() => status.Phase = "Observing stored library");
                try
                {
                    while (pending.Count != 0)
                    {
                        foreach (var category in pending.Keys.ToArray())
                        {
                            deadline.Token.ThrowIfCancellationRequested();
                            TuneInCategorySnapshot actual = null;
                            try
                            {
                                actual = channel.ReadCategorySnapshot(snapshot, category, deadline.Token,
                                    pending[category], requireExactInventory: true);
                            }
                            catch (Exception error) when (error is InvalidOperationException || error is IOException
                                || error is UnauthorizedAccessException || error is ArgumentException)
                            {
                                logger?.Warn("TuneIn stored-library observation for {0} is unavailable or ambiguous ({1}).",
                                    category, error.GetType().Name);
                            }
                            deadline.Token.ThrowIfCancellationRequested();
                            var result = actual == null ? "unavailable"
                                : SameFolderMembership(pending[category], actual) ? "matched" : "unconfirmed";
                            lock (gate) storedLibraryVerification[category] = result;
                            if (result == "matched") pending.Remove(category);
                        }
                        if (pending.Count != 0) await Task.Delay(inventoryPoll, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    // A missing or delayed observation is not evidence that Emby committed a mismatch.
                }
            }
        }

        internal static bool SameFolderMembership(TuneInCategorySnapshot expected, TuneInCategorySnapshot actual)
        {
            if (expected.RootId != actual.RootId || expected.Folders.Count != actual.Folders.Count) return false;
            var folders = actual.Folders.ToDictionary(folder => folder.Id, StringComparer.Ordinal);
            foreach (var folder in expected.Folders)
            {
                if (!folders.TryGetValue(folder.Id, out var observed) || folder.Items.Count != observed.Items.Count)
                    return false;
                var entries = new HashSet<(string Type, string Id)>(folder.Items.Select(item => (item.Type, item.Id)));
                if (entries.Count != folder.Items.Count ||
                    !entries.SetEquals(observed.Items.Select(item => (item.Type, item.Id)))) return false;
            }
            return true;
        }

        private void SaveSchedules()
        {
            try
            {
                store.WriteSchedules(new TuneInScheduleState
                {
                    Slots = scheduled.Select(entry => new TuneInScheduleSlot
                    {
                        Category = entry.Key,
                        IntervalHours = entry.Value.IntervalHours,
                        DueUtc = entry.Value.DueUtc
                    }).ToList()
                });
                schedulePersistencePending = false;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is InvalidOperationException)
            {
                schedulePersistencePending = true;
                logger?.Warn("TuneIn schedule state could not be saved ({0}); schedules may be replanned after restart.",
                    error.GetType().Name);
            }
        }

        internal TuneInRefreshFailureLog GetFailureLog()
        {
            lock (gate)
            {
                if (work != null && !work.IsCompleted || failureLog == null)
                    throw new InvalidOperationException("No recent TuneIn refresh diagnostic report is available.");
                return new TuneInRefreshFailureLog
                {
                    Text = failureLog.Text,
                    Truncated = failureLog.Truncated,
                    FinishedUtc = failureLog.FinishedUtc
                };
            }
        }

        // The checkpoint is bounded but can be large. Read it once per saved scope, not on every status poll.
        private void LoadCategoryStates(ConfigurationSnapshot snapshot)
        {
            if (categoryStateKey == snapshot.Key) return;
            categoryStates.Clear();
            categoryCounts.Clear();
            categoryLastRefreshDates.Clear();
            categoryLimitReasons.Clear();
            categoryLimits.Clear();
            hasCompleteBaseline = false;
            hasSuccessfulCategoryRefresh = false;
            dirtyCategory = null;
            dirtyImportWasScoped = false;
            recoveryDebts.Clear();
            hasUnassociatedRecovery = false;
            recoveryConfigurationMismatch = false;
            configurationChangeInterrupted = false;
            categoryStateKey = snapshot.Key;
            try
            {
                var checkpoint = store.Read();
                hasUnassociatedRecovery = HasUnassociatedRecovery(checkpoint, store.ReadRecovery());
                if (checkpoint == null) return;
                if (checkpoint.ConfigurationKey != snapshot.Key)
                {
                    if (checkpoint.ConfigurationChangePending || checkpoint.DirtyCategory != null || checkpoint.RecoveryDebts.Count > 0
                        || checkpoint.UnassociatedLegacyRecovery != null)
                    {
                        dirtyCategory = checkpoint.DirtyCategory;
                        dirtyImportWasScoped = checkpoint.DirtyImportWasScoped;
                        recoveryDebts = checkpoint.RecoveryDebts.ToList();
                        recoveryConfigurationMismatch = true;
                        configurationChangeInterrupted = checkpoint.ConfigurationChangePending;
                    }
                    return;
                }
                hasCompleteBaseline = HasCompleteBaseline(checkpoint);
                hasSuccessfulCategoryRefresh = checkpoint.SuccessfulCategories.Any(snapshot.Enabled);
                dirtyCategory = checkpoint.DirtyCategory;
                dirtyImportWasScoped = checkpoint.DirtyImportWasScoped;
                recoveryDebts = checkpoint.RecoveryDebts.ToList();
                foreach (var category in checkpoint.Categories)
                {
                    categoryStates[category.Category] = category.DiscoveryPartial ? "Partial (applied)"
                        : category.DiscoveryLimitReason != null ? "Limited (imported)" : "Imported";
                    if (category.Category == "music" && MusicSubgenresNeedRefresh(snapshot, category))
                        categoryStates[category.Category] = "Needs refresh (music subgenre setting changed)";
                    if (checkpoint.NeedsImportCategories.Contains(category.Category))
                        categoryStates[category.Category] = "Needs refresh (category settings changed)";
                    categoryLimitReasons[category.Category] = category.DiscoveryLimitReason;
                    categoryLimits[category.Category] = category.DiscoveryLimits;
                    if (category.StationCounts != null)
                        categoryCounts[category.Category] = category.StationCounts.Copy();
                    categoryLastRefreshDates[category.Category] = category.LastRefreshUtc;
                }
                foreach (var category in checkpoint.CleanedCategories.Where(snapshot.Enabled))
                {
                    categoryStates[category] = "Incomplete (cleanup needs refresh)";
                    categoryCounts.Remove(category);
                }
            }
            catch (Exception error)
            {
                logger?.Error("TuneIn category refresh state could not be read ({0}).", error.GetType().Name);
                foreach (var category in snapshot.Categories) categoryStates[category] = "Status unavailable";
            }
        }

        private static bool HasCompleteBaseline(TuneInRefreshCheckpoint checkpoint) =>
            checkpoint != null && (checkpoint.CompleteBaseline
                ?? (checkpoint.ChannelImportVersion == ChannelImportVersion && checkpoint.Categories.Count > 0));

        private static bool MusicSubgenresNeedRefresh(ConfigurationSnapshot snapshot, TuneInCategorySnapshot category) =>
            (category.MusicSubgenres ?? false) != snapshot.Value.IncludeMusicSubgenres;

        private TuneInStationCounts CountsForStatus(string category, TuneInStationCounts counts)
        {
            var copy = counts.Copy();
            if (hasUnassociatedRecovery
                || recoveryDebts.Any(debt => !debt.ImportWasScoped || debt.Category == category)
                || recoveryDebts.Count == 0 && dirtyCategory != null && (!dirtyImportWasScoped || category == dirtyCategory))
            {
                copy.EmbyCountError = "Import needs reconciliation";
                copy.NotInLatestDiscovery = null;
            }
            return copy;
        }

        private void ReadEmbyStationCount(ConfigurationSnapshot snapshot, TuneInChannel channel, string category,
            string root, CancellationToken token)
        {
            int? count = null;
            HashSet<string> ids = null;
            string errorMessage = null;
            try
            {
                if (stationIds != null)
                {
                    ids = stationIds(channel, root, token);
                    count = ids?.Count;
                }
                else count = countStations(channel, root, token);
                if (count < 0 || count > TuneInStagedImport.MaxItems)
                    throw new InvalidDataException("Invalid TuneIn Emby inventory count.");
                if (!count.HasValue) errorMessage = "Emby inventory service unavailable";
            }
            catch (Exception error) when (!(error is OperationCanceledException))
            {
                count = null;
                errorMessage = "Emby inventory read failed; check server log";
                logger?.Warn("TuneIn station inventory could not be read for {0} ({1}).", category, error.GetType().Name);
            }
            directory.CheckCurrent(snapshot, token);
            lock (gate)
            {
                if (!categoryCounts.TryGetValue(category, out var counts))
                    categoryCounts[category] = counts = new TuneInStationCounts();
                if (ids == null) inventoryIds.Remove(category);
                else inventoryIds[category] = ids;
                counts.NotInLatestDiscovery = ids != null && discoveryIds.TryGetValue(category, out var discovered)
                    ? ids.Count(id => !discovered.Contains(id)) : (int?)null;
                if (count.HasValue)
                {
                    counts.EmbyStations = count;
                    counts.EmbyCheckedUtc = clock();
                }
                counts.EmbyCountError = errorMessage;
            }
        }

        internal bool TryGetCommitted(ConfigurationSnapshot snapshot, string folder, out ChannelItemResult result)
        {
            result = null;
            if (snapshot == null) return false;
            folder = folder ?? string.Empty;
            Task activeRun;
            lock (gate)
            {
                if (committed.ConfigurationKey == snapshot.Key)
                    return (work != null && !work.IsCompleted || committed.LocalizedFolders.Contains(folder))
                        && CopyCommitted(committed, folder, out result);
                activeRun = work;
            }

            TuneInRefreshCheckpoint checkpoint = null;
            try { checkpoint = store.Read(); }
            catch (Exception error)
            {
                logger?.Error("TuneIn committed catalog could not be read ({0}).", error.GetType().Name);
                throw new InvalidOperationException("The saved TuneIn catalog cannot be read safely.", error);
            }
            var loaded = BuildCommitted(checkpoint != null && checkpoint.ConfigurationKey == snapshot.Key
                ? checkpoint : null, snapshot.Key);
            lock (gate)
            {
                if (work != activeRun) return false;
                if (committed.ConfigurationKey != snapshot.Key) committed = loaded;
                return (work != null && !work.IsCompleted || committed.LocalizedFolders.Contains(folder))
                    && CopyCommitted(committed, folder, out result);
            }
        }

        private static bool CopyCommitted(CommittedCatalogue source, string folder, out ChannelItemResult result)
        {
            if (!source.Folders.TryGetValue(folder, out var cached))
            {
                result = null;
                return false;
            }
            result = new ChannelItemResult { Items = cached.Items.Select(CopyItem).ToList() };
            return true;
        }

        private static ChannelItemInfo CopyItem(ChannelItemInfo item) => new ChannelItemInfo
        {
            Id = item.Id,
            Name = item.Name,
            Type = item.Type,
            ContentType = item.ContentType,
            MediaType = item.MediaType,
            ImageUrl = item.ImageUrl,
            LockedFields = item.LockedFields?.ToArray()
        };

        private static CommittedCatalogue BuildCommitted(TuneInRefreshCheckpoint checkpoint, string key)
        {
            var folders = new Dictionary<string, ChannelItemResult>(StringComparer.Ordinal);
            var localized = new HashSet<string>(StringComparer.Ordinal);
            var roots = new List<ChannelItemInfo>();
            foreach (var category in checkpoint?.Categories ?? new List<TuneInCategorySnapshot>())
            {
                if (checkpoint.CleanedCategories.Contains(category.Category)) continue;
                roots.Add(new ChannelItemInfo { Id = category.RootId, Name = category.RootName, Type = ChannelItemType.Folder,
                    LockedFields = category.RootLockedFields?.ToArray() });
                foreach (var folder in category.Folders)
                {
                    folders[folder.Id] = TuneInStagedImport.RestoreFolder(folder);
                    if (category.UseCommittedBrowsing
                        || !string.IsNullOrEmpty(category.LibraryLanguage) && category.LibraryLanguage != "en")
                        localized.Add(folder.Id);
                }
            }
            if (localized.Count != 0)
            {
                folders[string.Empty] = new ChannelItemResult { Items = roots };
                localized.Add(string.Empty);
            }
            return new CommittedCatalogue(key, folders, localized);
        }

        private async Task<RetryOutcome> ExecuteAsync(ConfigurationSnapshot snapshot, string requestedCategory, CancellationToken serverToken,
            TuneInRefreshTimings timings)
        {
            TuneInResponseDiagnostics.Clear();
            TuneInCatalogueSession session = null;
            TuneInRefreshCheckpoint checkpoint = null;
            string currentCategory = null;
            var completed = new HashSet<string>(StringComparer.Ordinal);
            var skipReasons = new Dictionary<string, int>(StringComparer.Ordinal);
            var skippedEntries = new List<string>();
            var skippedEntryCharacters = 0;
            var skippedEntriesOmitted = 0;
            DateTime started = clock();
            var timedOut = false;
            var discovering = false;
            var discoveryTimedOut = false;
            var importTimedOut = false;
            var importDeadlineReached = false;
            var retryInterrupted = false;
            string stoppedPhase = null;
            Exception failure = null;
            int? recoveredHttpStatus = null;
            lock (gate) { inventoryIds.Clear(); discoveryIds.Clear(); }
            var discoveryTime = new Stopwatch();
            var importTime = new Stopwatch();
            var overlapTime = TimeSpan.Zero;
            var overlapTokens = new List<CancellationTokenSource>();
            DateTime discoveryStarted = default, nextCheckpoint = default;
            var savedPageCount = 0;
            string savedDiscoveryCategory = null;
            var discoveryDeadline = TimeSpan.Zero;
            var checkpointMaxAge = TimeSpan.Zero;

            bool SaveDiscovery(CancellationToken token, bool force = false)
            {
                var savedAt = clock();
                if (session == null || (!force && savedAt < nextCheckpoint)
                    || savedAt < discoveryStarted || savedAt - discoveryStarted >= checkpointMaxAge) return false;
                var pages = session.SnapshotPages();
                if (pages.Count == 0 || pages.Count <= savedPageCount && currentCategory == savedDiscoveryCategory) return false;
                directory.CheckCurrent(snapshot, token);
                store.WriteDiscovery(new TuneInDiscoveryCheckpoint
                {
                    ConfigurationKey = snapshot.DiscoveryKey, RequestedCategory = requestedCategory, CurrentCategory = currentCategory,
                    StartedUtc = discoveryStarted, SavedUtc = savedAt, Pages = pages
                });
                savedPageCount = pages.Count;
                savedDiscoveryCategory = currentCategory;
                nextCheckpoint = savedAt + DiscoveryCheckpointInterval;
                Update(() => status.DiscoveryCheckpointUtc = savedAt);
                return true;
            }

            using (var timeout = new CancellationTokenSource())
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(serverToken, timeout.Token))
            using (timeout.Token.Register(() => Update(() =>
                status.Activity = "Attempt deadline reached; waiting for active work to stop")))
            {
                try
                {
                    Update(() => status.PartialImportAllowed = snapshot.Value.AllowPartialCatalogImport);
                    if (snapshot.Value.DiscoveryDeadlineHours < PluginConfiguration.MinDiscoveryDeadlineHours
                        || snapshot.Value.DiscoveryDeadlineHours > PluginConfiguration.MaxDiscoveryDeadlineHours)
                    {
                        Update(() => status.Phase = "Correct the discovery deadline to a value from 2 to 48 hours before refreshing");
                        throw new InvalidOperationException(status.Phase);
                    }
                    if (snapshot.Value.MaxStationCount.HasValue
                        && (snapshot.Value.MaxStationCount < PluginConfiguration.MinMaxStationCount
                            || snapshot.Value.MaxStationCount > PluginConfiguration.MaxMaxStationCount))
                    {
                        Update(() => status.Phase = "Correct Max Station Count to blank or a value from 5 to 100000 before refreshing");
                        throw new InvalidOperationException(status.Phase);
                    }
                    if (snapshot.Value.MaximumConsecutiveRateLimitRetries < 0 || snapshot.Value.MaximumConsecutiveRateLimitRetries > 10)
                    {
                        Update(() => status.Phase = "Correct consecutive HTTP 429 retries to a value from 0 to 10 before refreshing");
                        throw new InvalidOperationException(status.Phase);
                    }
                    if (snapshot.Value.MaximumSimultaneousCatalogRequests < PluginConfiguration.MinSimultaneousCatalogRequests
                        || snapshot.Value.MaximumSimultaneousCatalogRequests > PluginConfiguration.MaxSimultaneousCatalogRequests)
                    {
                        Update(() => status.Phase = "Correct maximum simultaneous catalog requests to a value from 1 to 4 before refreshing");
                        throw new InvalidOperationException(status.Phase);
                    }
                    if (snapshot.Value.MaximumForbiddenRetries < 1 || snapshot.Value.MaximumForbiddenRetries > 20)
                    {
                        Update(() => status.Phase = "Correct HTTP 403 retries to a value from 1 to 20 before refreshing");
                        throw new InvalidOperationException(status.Phase);
                    }
                    ConfigurationSnapshot.ValidateProgressiveSettings(snapshot.Value);
                    ConfigurationSnapshot.ValidateStoredLibraryObservation(snapshot.Value);
                    discoveryDeadline = timeoutOverride ?? TimeSpan.FromHours(snapshot.Value.DiscoveryDeadlineHours);
                    checkpointMaxAge = TimeSpan.FromHours(Math.Max(48, snapshot.Value.DiscoveryDeadlineHours + 24));
                    if (!snapshot.Ready) throw new InvalidOperationException("TuneIn settings are not complete.");
                    directory.CheckCurrent(snapshot, linked.Token);
                    var enabled = snapshot.Categories.ToArray();
                    timeout.CancelAfter(discoveryDeadline);

                    checkpoint = store.Read();
                    var compatible = checkpoint != null && checkpoint.ConfigurationKey == snapshot.Key;
                    if (!compatible)
                    {
                        if (checkpoint?.ConfigurationChangePending == true || checkpoint?.RecoveryDebts.Count > 0
                            || checkpoint?.UnassociatedLegacyRecovery != null)
                            throw new InvalidOperationException("TuneIn recovery state belongs to a different configuration and cannot be discarded.");
                        checkpoint = new TuneInRefreshCheckpoint
                        {
                            ConfigurationKey = snapshot.Key,
                            CompleteBaseline = false,
                            SavedUtc = clock(),
                            StartedUtc = started
                        };
                    }
                    else
                    {
                        started = checkpoint.StartedUtc <= clock() ? checkpoint.StartedUtc : started;
                        lock (gate)
                        {
                            dirtyCategory = checkpoint.DirtyCategory;
                            dirtyImportWasScoped = checkpoint.DirtyImportWasScoped;
                            recoveryDebts = checkpoint.RecoveryDebts.ToList();
                            hasUnassociatedRecovery = HasUnreconciledSetAside(checkpoint);
                            status.Resumed = checkpoint.DirtyCategory != null;
                            status.ImportMayHavePartiallyApplied = checkpoint.DirtyCategory != null;
                        }
                    }

                    var dirtyAtStart = checkpoint.DirtyCategory;
                    var listings = checkpoint.Categories.ToDictionary(category => category.Category, StringComparer.Ordinal);
                    var needsRebuild = checkpoint.ChannelImportVersion != ChannelImportVersion;
                    var now = clock();
                    var replay = pendingImport;
                    pendingImport = null;
                    if (replay != null && (dirtyAtStart == null || !compatible ||
                        replay.DiscoveryKey != snapshot.DiscoveryKey || replay.RequestedCategory != requestedCategory ||
                        replay.AllowPartial != snapshot.Value.AllowPartialCatalogImport ||
                        now < replay.DiscoveryStarted || now - replay.DiscoveryStarted >= checkpointMaxAge))
                        replay = null;
                    if (requestedCategory != null && ((!HasCompleteBaseline(checkpoint) && enabled.Length > 1)
                        || replay == null && (needsRebuild && enabled.Length > 1 ||
                        enabled.Any(category => category != requestedCategory &&
                            !listings.ContainsKey(category) &&
                            (!checkpoint.PendingCategories.Contains(category) || category == dirtyAtStart)))))
                    {
                        lock (gate)
                        {
                            status.State = "BaselineRequired";
                            status.Phase = "Select Refresh all enabled categories to build the catalog baseline first";
                        }
                        return RetryOutcome.None;
                    }
                    var categories = enabled
                        .Where(category => requestedCategory == null || category == requestedCategory)
                        .OrderBy(category => category == dirtyAtStart ? 0 : 1)
                        .ThenBy(category => Array.IndexOf(RefreshCategoryOrder, category))
                        .ToArray();
                    lock (gate) status.CategoriesTotal = categories.Length;
                    if (requestedCategory != null && categories.Length == 0)
                        throw new InvalidOperationException("The selected TuneIn category is no longer enabled.");
                    var channel = categories.Length == 0 ? null
                        : getChannel() ?? throw new InvalidOperationException("TuneIn channel is not registered.");
                    var roots = enabled.Select(category => channel.GetCategoryRoot(snapshot, category)).ToArray();
                    foreach (var category in categories)
                    {
                        var root = roots[Array.IndexOf(enabled, category)];
                        root.Name = TuneInLocalizationService.BundledCategoryName(snapshot.Value.LibraryLanguage, root.Name);
                    }
                    var mayScope = allowScopedImport && compatible && !needsRebuild
                        && !checkpoint.NeedsImport && checkpoint.PendingCategories.Count == 0
                        && !enabled.Any(category => category != requestedCategory && requestedCategory != null
                            && checkpoint.NeedsImportCategories.Contains(category))
                        && (dirtyAtStart == null || checkpoint.DirtyImportWasScoped
                            && (requestedCategory == null || dirtyAtStart == requestedCategory
                                || checkpoint.RecoveryDebts.All(debt => debt.ImportWasScoped)))
                        && checkpoint.Categories.Count == roots.Length
                        && enabled.Select((category, index) => listings.TryGetValue(category, out var saved)
                            && saved.RootId == roots[index].Id).All(matches => matches);
                    var progressive = mayScope && requestedCategory == null && replay == null && roots.Length > 0
                        && checkpoint.CleanedCategories.Count == 0;
                    if (!mayScope && checkpoint.DirtyImportWasScoped && requestedCategory == null
                        && activeRecovery.Retries > 0 && !(allowScopedImport && checkpoint.DirtyDiscoveryPreview))
                        throw new InvalidOperationException("Cannot widen an interrupted scoped TuneIn import. "
                            + "Complete the interrupted category or explicitly refresh all enabled categories.");
                    var partial = replay?.Partial ?? new HashSet<string>(StringComparer.Ordinal);
                    var limited = new HashSet<string>(StringComparer.Ordinal);
                    var didImport = true;
                    var progressivelyApplied = new HashSet<string>(StringComparer.Ordinal);
                    var previewedCategories = new HashSet<string>(StringComparer.Ordinal);
                    if (replay != null)
                    {
                        foreach (var listing in replay.Listings) listings[listing.Category] = listing;
                        skippedEntries = replay.SkippedEntries;
                        skippedEntriesOmitted = replay.SkippedEntriesOmitted;
                        discoveryStarted = replay.DiscoveryStarted;
                        Update(() =>
                        {
                            status.CategoriesCompleted = replay.DiscoveryStatus.CategoriesCompleted;
                            status.SkippedBrowseLinks = replay.DiscoveryStatus.SkippedBrowseLinks;
                            status.SkippedBrowseLinkDetails = replay.DiscoveryStatus.SkippedBrowseLinkDetails;
                        });
                    }
                    else
                    {
                        var savedDiscovery = LoadDiscovery(snapshot.DiscoveryKey, requestedCategory, now, checkpointMaxAge);
                        List<TuneInCachedPage> reusablePages;
                        lock (gate)
                            reusablePages = savedDiscovery == null && requestedCategory != null
                                && checkpoint.CleanedCategories.Count == 0 && dirtyAtStart == null
                                && !needsRebuild && !checkpoint.NeedsImport && activeRecovery.Retries == 0
                                && recentPagesCategory != null && recentPagesCategory != requestedCategory
                                && recentPagesKey == snapshot.DiscoveryKey
                                ? recentPages.Values.ToList() : null;
                        discoveryStarted = savedDiscovery?.StartedUtc ?? now;
                        nextCheckpoint = now + DiscoveryCheckpointInterval;
                        savedPageCount = savedDiscovery?.Pages.Count ?? 0;
                        savedDiscoveryCategory = savedDiscovery?.CurrentCategory;
                        if (savedDiscovery != null)
                        {
                            categories = categories.OrderBy(category => category == dirtyAtStart ? 0
                                : dirtyAtStart == null && category == savedDiscovery.CurrentCategory ? 0 : 1)
                                .ThenBy(category => Array.IndexOf(RefreshCategoryOrder, category)).ToArray();
                            Update(() =>
                            {
                                status.Resumed = true;
                                status.DiscoveryCheckpointUtc = savedDiscovery.SavedUtc;
                            });
                        }
                        // Admitted pages must stay cached for the entire attempt, including near the resume age limit.
                        session = new TuneInCatalogueSession(savedDiscovery?.Pages, checkpointMaxAge + discoveryDeadline, clock,
                            hit => Update(() => { if (hit) status.CacheHits++; else status.RequestsStarted++; }),
                            () => Update(() =>
                            {
                                status.RequestsCompleted++;
                                status.CatalogPagesCached = session.PageCount;
                            }),
                            code => Update(() => status.LastHttpStatus = code), retryRateLimit: true,
                            skippedBrowseLink: (category, reason, details) => Update(() =>
                            {
                                status.SkippedBrowseLinks++;
                                var label = TuneInBrowsing.CategoryName(category) + ": " + reason.TrimEnd('.');
                                skipReasons.TryGetValue(label, out var count);
                                skipReasons[label] = count + 1;
                                var displayed = skipReasons.OrderByDescending(pair => pair.Value)
                                    .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(SkipReasonDisplayLimit).ToArray();
                                status.SkippedBrowseLinkDetails = string.Join("; ", displayed.Select(pair => $"{pair.Value} x {pair.Key}"));
                                var otherCount = status.SkippedBrowseLinks - displayed.Sum(pair => pair.Value);
                                if (otherCount > 0) status.SkippedBrowseLinkDetails += $"; {otherCount} other";
                                var diagnostic = $"Entry {status.SkippedBrowseLinks} ({clock():O}): {label}"
                                    + Environment.NewLine + details;
                                if (skippedEntries.Count < SkippedEntryReportLimit
                                    && skippedEntryCharacters + diagnostic.Length <= SkippedEntryCharacterLimit)
                                {
                                    skippedEntries.Add(diagnostic);
                                    skippedEntryCharacters += diagnostic.Length;
                                }
                                else skippedEntriesOmitted++;
                            }), maxPages: TuneInCatalogueSession.MaxRefreshPages,
                            maxBytes: TuneInCatalogueSession.MaxRefreshBytes, timings: timings,
                            rateLimitRetry: () => Update(() => status.RateLimitRetries++), recentPages: reusablePages,
                            maxRateLimitRetries: snapshot.Value.MaximumConsecutiveRateLimitRetries,
                            maxForbiddenRetries: snapshot.Value.EnableForbiddenRetries ? snapshot.Value.MaximumForbiddenRetries : 0,
                            diagnosticLink: (category, reason, source, target, station) =>
                                diagnostics.Record(category, reason, source, target, station));
                        Update(() =>
                        {
                            activeTimings = timings;
                            status.CatalogPagesCached = session.PageCount;
                            status.LastProgressUtc = clock();
                        });

                        foreach (var category in categories)
                            ReadEmbyStationCount(snapshot, channel, category, roots[Array.IndexOf(enabled, category)].Id, linked.Token);
                        var importRequired = categories.Length != 0 && (needsRebuild || dirtyAtStart != null || checkpoint.NeedsImport
                            || categories.Any(checkpoint.CleanedCategories.Contains)
                            || categories.Any(checkpoint.NeedsImportCategories.Contains));
                        var changed = new HashSet<string>(StringComparer.Ordinal);
                        var cannotApply = false;
                        bool IsForwardPage(string parent, string child) => TuneInBrowsing.IsForwardPage(snapshot,
                            directory.Resolve(snapshot, parent), directory.Resolve(snapshot, child));
                        discovering = true;
                        discoveryTime.Start();
                        TuneInStagedImport prefetched = null;
                        string prefetchedCategory = null;
                        int prefetchedRequestsBefore = 0;
                        for (var categoryIndex = 0; categoryIndex < categories.Length; categoryIndex++)
                        {
                            var category = categories[categoryIndex];
                            linked.Token.ThrowIfCancellationRequested();
                            directory.CheckCurrent(snapshot, linked.Token);
                            currentCategory = category;
                            if (session.PageCount > 0) SaveDiscovery(linked.Token, force: true);
                            var reconcileScoped = !mayScope && allowScopedImport
                                && checkpoint.DirtyDiscoveryPreview && checkpoint.DirtyCategory == category;
                            int requestsBefore;
                            lock (gate) requestsBefore = prefetchedCategory == category
                                ? prefetchedRequestsBefore : status.RequestsCompleted + status.CacheHits;
                            Update(() =>
                            {
                                status.Category = category;
                                status.Phase = "Discovering";
                                status.SharedImport = false;
                                status.ImportFoldersServed = 0;
                                status.ImportProgress = null;
                                status.ImportFoldersTotal = 0;
                            });

                            var root = roots[Array.IndexOf(enabled, category)];
                            var checkpointStations = 0;
                            var pacing = activeRecovery.DiscoveryImports.FirstOrDefault(item => item.Category == category);
                            if (pacing == null)
                            {
                                pacing = new TuneInDiscoveryImportPacing { Category = category };
                                activeRecovery.DiscoveryImports.Add(pacing);
                            }
                            async Task Preview(TuneInStagedImport discovery, int entries)
                            {
                                if (!snapshot.Value.EnableDiscoveryProgressiveImport || !snapshot.Value.AllowPartialCatalogImport
                                    || !allowScopedImport || pacing.Passes >= snapshot.Value.ProgressiveMaximumPasses
                                    || checkpoint.CleanedCategories.Contains(category)
                                    || checkpoint.DirtyCategory != null && checkpoint.DirtyCategory != category)
                                    return;
                                if (listings.TryGetValue(category, out var currentListing)
                                    && (currentListing.LibraryLanguage ?? "en") != (snapshot.Value.LibraryLanguage ?? "en"))
                                    return;
                                if (pacing.Passes == 0)
                                {
                                    if (entries < snapshot.Value.ProgressiveFirstEntries) return;
                                }
                                else
                                {
                                    var growth = (int)Math.Ceiling(pacing.Entries * snapshot.Value.ProgressiveMinimumGrowthPercent / 100d);
                                    if (entries - pacing.Entries < Math.Max(snapshot.Value.ProgressiveMinimumNewEntries, growth)
                                        || clock() - pacing.LastUtc < TimeSpan.FromSeconds(snapshot.Value.ProgressiveMinimumIntervalSeconds))
                                        return;
                                }

                                listings.TryGetValue(category, out var saved);
                                if (checkpoint.CleanedCategories.Contains(category)) saved = null;
                                else saved = channel.ReadCategorySnapshot(snapshot, category, linked.Token, saved) ?? saved;
                                var candidate = discovery.CreateDiscoveryPreview(category, saved,
                                    id => directory.MembershipKey(snapshot, id),
                                    id => directory.Resolve(snapshot, id).Name);
                                candidate.LibraryLanguage = snapshot.Value.LibraryLanguage ?? "en";
                                candidate.UseCommittedBrowsing = saved?.UseCommittedBrowsing == true;
                                if (category == "music") candidate.MusicSubgenres = saved?.MusicSubgenres;
                                SaveDiscovery(linked.Token, force: true);
                                listings[category] = candidate;
                                pacing.Passes++;
                                pacing.Entries = entries;
                                pacing.LastUtc = clock();
                                lock (gate) WriteActiveRecovery();
                                discoveryTime.Stop();
                                await ApplyImport(root.Id, category, discoveryPreview: true).ConfigureAwait(false);
                                Update(() => status.Phase = "Discovering");
                                previewedCategories.Add(category);
                                pacing.LastUtc = clock();
                                lock (gate)
                                {
                                    activeRecovery.Phase = "discovery";
                                    WriteActiveRecovery();
                                }
                                var remaining = discoveryDeadline - discoveryTime.Elapsed - overlapTime;
                                if (remaining <= TimeSpan.Zero) throw new TimeoutException("TuneIn discovery deadline reached.");
                                timeout.CancelAfter(remaining);
                                discoveryTime.Start();
                                discovering = true;
                            }
                            var staged = prefetchedCategory == category ? prefetched : null;
                            prefetched = null;
                            prefetchedCategory = null;
                            if (staged == null)
                                staged = await TuneInStagedImport.DiscoverAsync(channel, root, session, linked.Token,
                                    (folder, catalogue, strict, token) => getItems(channel, folder, catalogue, strict, token),
                                    null,
                                    () => directory.CheckCurrent(snapshot, linked.Token), IsForwardPage,
                                    stations =>
                                    {
                                        Update(() => status.LastProgressUtc = clock());
                                        if (SaveDiscovery(linked.Token, stations - checkpointStations >= 3000))
                                            checkpointStations = stations;
                                    }, snapshot.Value.MaxStationCount, snapshot.Value.TraversalDepthLimit,
                                    id => directory.Resolve(snapshot, id).StationId,
                                    snapshot.Value.EnableDiscoveryProgressiveImport ? Preview : (Func<TuneInStagedImport, int, Task>)null).ConfigureAwait(false);
                            directory.CheckCurrent(snapshot, linked.Token);
                            lock (gate)
                                if (status.RequestsCompleted + status.CacheHits == requestsBefore)
                                    throw new InvalidOperationException("TuneIn category discovery returned no successful provider fetch.");

                            listings.TryGetValue(category, out var previous);
                            if (checkpoint.CleanedCategories.Contains(category)) previous = null;
                            else previous = channel.ReadCategorySnapshot(snapshot, category, linked.Token, previous) ?? previous;
                            if (staged.DiscoveryLimitReason != null)
                            {
                                limited.Add(category);
                                logger?.Warn("TuneIn discovery for {0}: {1}. Retaining existing in-scope entries.",
                                    category, staged.DiscoveryLimitReason);
                            }
                            if (previous != null
                                && (previous.LibraryLanguage ?? "en") != (snapshot.Value.LibraryLanguage ?? "en")
                                && staged.DiscoveryIncomplete)
                            {
                                partial.Add(category);
                                cannotApply = true;
                                Update(() => categoryStates[category] = "Incomplete (language unchanged)");
                                continue;
                            }
                            var discoveredStations = staged.StationIds(id =>
                            {
                                linked.Token.ThrowIfCancellationRequested();
                                return directory.Resolve(snapshot, id).StationId;
                            });
                            Update(() =>
                            {
                                var counts = categoryCounts[category];
                                counts.AvailableStations = discoveredStations.Count;
                                counts.AvailablePartial = staged.DiscoveryIncomplete || staged.DiscoveryLimitReason != null;
                                counts.AvailableCheckedUtc = clock();
                                if (counts.AvailablePartial) discoveryIds.Remove(category);
                                else discoveryIds[category] = discoveredStations;
                                counts.NotInLatestDiscovery = !counts.AvailablePartial
                                    && inventoryIds.TryGetValue(category, out var inventory)
                                    ? inventory.Count(id => !discoveredStations.Contains(id)) : (int?)null;
                            });
                            var allowExclusions = snapshot.Value.AllowPartialCatalogImport;
                            if (staged.DiscoveryIncomplete && checkpoint.CleanedCategories.Contains(category)
                                && !previewedCategories.Contains(category))
                            {
                                partial.Add(category);
                                Update(() => categoryStates[category] = "Incomplete (left unchanged)");
                                if (!progressive) cannotApply = true;
                                continue;
                            }
                            if (progressive && staged.DiscoveryIncomplete && !allowExclusions
                                && !previewedCategories.Contains(category))
                            {
                                partial.Add(category);
                                Update(() => categoryStates[category] = "Incomplete (left unchanged)");
                                if (checkpoint.DirtyCategory == category) break;
                                continue;
                            }
                            var categorySnapshot = staged.MergeRetainedCategory(category, previous,
                                id => directory.MembershipKey(snapshot, id),
                                allowExclusions || category == "music" && !importRequired,
                                id => directory.Resolve(snapshot, id).Name);
                            if (categorySnapshot == null)
                            {
                                Update(() => categoryStates[category] = "Incomplete (catalog links skipped)");
                                cannotApply = true;
                                continue;
                            }
                            categorySnapshot.LibraryLanguage = snapshot.Value.LibraryLanguage ?? "en";
                            categorySnapshot.UseCommittedBrowsing = previous?.UseCommittedBrowsing == true
                                || categorySnapshot.LibraryLanguage == "en"
                                    && previous != null && (previous.LibraryLanguage ?? "en") != "en";
                            if (category == "music")
                                // Limited discovery still ran with the current setting; only skipped links make it incomplete.
                                categorySnapshot.MusicSubgenres = staged.DiscoveryIncomplete
                                    ? previous?.MusicSubgenres : snapshot.Value.IncludeMusicSubgenres;
                            lock (gate) categorySnapshot.StationCounts = categoryCounts[category].Copy();

                            if (snapshot.Value.EnableCatalogIdentityDiagnostics && logger != null)
                            {
                                var identities = TuneInIdentityDiagnostics.Compare(previous, categorySnapshot,
                                    id => directory.Resolve(snapshot, id).StationId, linked.Token);
                                logger.Info("TuneIn catalog identity comparison for {0}: {1}; saved discovery partial={2}; "
                                    + "fresh discovery partial={3}; prior import interrupted={4}. "
                                    + "Saved/fresh catalogs only, not Emby database deletions; change counters may overlap.",
                                    category, identities, previous?.DiscoveryPartial == true,
                                    categorySnapshot.DiscoveryPartial, dirtyAtStart == category);
                            }

                            if (previous == null || previous.Fingerprint != categorySnapshot.Fingerprint
                                || (previous.LibraryLanguage ?? "en") != categorySnapshot.LibraryLanguage
                                || previous.RootName != categorySnapshot.RootName
                                || previous.DiscoveryPartial != categorySnapshot.DiscoveryPartial
                                || previous.DiscoveryLimitReason != categorySnapshot.DiscoveryLimitReason)
                                changed.Add(category);
                            listings[category] = categorySnapshot;
                            if (categorySnapshot.DiscoveryPartial)
                            {
                                partial.Add(category);
                                Update(() => categoryStates[category] = "Incomplete (catalog links skipped)");
                                if (progressive || previewedCategories.Contains(category) || reconcileScoped)
                                {
                                    discoveryTime.Stop();
                                    await ApplyImport(categorySnapshot.RootId, category, interimFinal: true).ConfigureAwait(false);
                                    Update(() => status.Phase = "Discovering");
                                    progressivelyApplied.Add(category);
                                    lock (gate)
                                    {
                                        activeRecovery.Phase = "discovery";
                                        WriteActiveRecovery();
                                    }
                                    var remaining = discoveryDeadline - discoveryTime.Elapsed - overlapTime;
                                    if (remaining <= TimeSpan.Zero) throw new TimeoutException("TuneIn discovery deadline reached.");
                                    timeout.CancelAfter(remaining);
                                    discoveryTime.Start();
                                    discovering = true;
                                }
                                continue;
                            }
                            completed.Add(category);
                            Update(() =>
                            {
                                status.CategoriesCompleted = completed.Count;
                                status.Progress = 99d * completed.Count / categories.Length;
                            });
                            if ((progressive || previewedCategories.Contains(category) || reconcileScoped)
                                && (changed.Contains(category) || checkpoint.NeedsImportCategories.Contains(category)
                                    || checkpoint.DirtyCategory == category
                                    || checkpoint.CleanedCategories.Contains(category)))
                            {
                                discoveryTime.Stop();
                                var overlap = snapshot.Value.EnableOverlappedCategoryDiscovery && progressive
                                    && HasCompleteBaseline(checkpoint)
                                    && !snapshot.Value.EnableDiscoveryProgressiveImport
                                    && dirtyAtStart == null && !activeRecoveryWasResumed
                                    && checkpoint.RecoveryDebts.Count == 0 && checkpoint.UnassociatedLegacyRecovery == null
                                    && !hasUnassociatedRecovery && categorySnapshot.DiscoveryLimitReason == null
                                    && categoryIndex + 1 < categories.Length;
                                if (overlap)
                                {
                                    var nextCategory = categories[categoryIndex + 1];
                                    var nextRoot = roots[Array.IndexOf(enabled, nextCategory)];
                                    var prefetchRemaining = discoveryDeadline - discoveryTime.Elapsed - overlapTime;
                                    if (prefetchRemaining <= TimeSpan.Zero) throw new TimeoutException("TuneIn discovery deadline reached.");
                                    var overlapCancellation = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
                                    overlapTokens.Add(overlapCancellation);
                                    overlapCancellation.CancelAfter(prefetchRemaining);
                                    lock (gate) prefetchedRequestsBefore = status.RequestsCompleted + status.CacheHits;
                                    var overlapTimer = Stopwatch.StartNew();
                                    async Task<TuneInStagedImport> DiscoverNext()
                                    {
                                        try
                                        {
                                            var result = await session.ReadPrefetchAsync(() => TuneInStagedImport.DiscoverAsync(channel, nextRoot, session, overlapCancellation.Token,
                                                (folder, catalogue, strict, token) => getItems(channel, folder, catalogue, strict, token),
                                                null, () => directory.CheckCurrent(snapshot, overlapCancellation.Token), IsForwardPage,
                                                checkpoint: _ => Update(() => status.LastProgressUtc = clock()),
                                                maxStationCount: snapshot.Value.MaxStationCount,
                                                traversalDepthLimit: snapshot.Value.TraversalDepthLimit,
                                                stationId: id => directory.Resolve(snapshot, id).StationId,
                                                maxEstimatedBytes: OverlapDiscoveryBudget)).ConfigureAwait(false);
                                            overlapCancellation.Token.ThrowIfCancellationRequested();
                                            overlapCancellation.CancelAfter(Timeout.InfiniteTimeSpan);
                                            return result;
                                        }
                                        finally { overlapTimer.Stop(); }
                                    }
                                    var nextDiscovery = DiscoverNext();
                                    try
                                    {
                                        await ApplyImport(categorySnapshot.RootId, progressiveCategory: category,
                                            interimFinal: previewedCategories.Contains(category) || reconcileScoped).ConfigureAwait(false);
                                        progressivelyApplied.Add(category);
                                        lock (gate)
                                        {
                                            activeRecovery.Phase = "discovery";
                                            WriteActiveRecovery();
                                        }
                                    }
                                    catch
                                    {
                                        overlapCancellation.Cancel();
                                        try { await nextDiscovery.ConfigureAwait(false); }
                                        catch (OperationCanceledException) when (overlapCancellation.IsCancellationRequested) { }
                                        catch (Exception error)
                                        {
                                            logger?.Warn("TuneIn overlapping discovery stopped while the import failed ({0}).", error.GetType().Name);
                                        }
                                        overlapTime += overlapTimer.Elapsed;
                                        throw;
                                    }
                                    currentCategory = nextCategory;
                                    Update(() => { status.Category = nextCategory; status.Phase = "Discovering"; });
                                    discovering = true;
                                    try
                                    {
                                        prefetched = await nextDiscovery.ConfigureAwait(false);
                                    }
                                    catch (TuneInPrefetchCapacityException)
                                    {
                                        logger?.Info("TuneIn overlapping discovery exceeded its memory budget; continuing serially.");
                                    }
                                    catch (TuneInPrefetchSkippedLinkException)
                                    {
                                        logger?.Info("TuneIn overlapping discovery encountered a skipped link; continuing serially.");
                                    }
                                    catch (OperationCanceledException) when (!serverToken.IsCancellationRequested
                                        && overlapCancellation.IsCancellationRequested)
                                    {
                                        throw new TimeoutException("TuneIn discovery deadline reached.");
                                    }
                                    finally { overlapTime += overlapTimer.Elapsed; }
                                    prefetchedCategory = nextCategory;
                                }
                                else
                                {
                                    await ApplyImport(categorySnapshot.RootId, progressiveCategory: category,
                                        interimFinal: previewedCategories.Contains(category) || reconcileScoped).ConfigureAwait(false);
                                    progressivelyApplied.Add(category);
                                    lock (gate)
                                    {
                                        activeRecovery.Phase = "discovery";
                                        WriteActiveRecovery();
                                    }
                                }
                                Update(() => status.Phase = "Discovering");
                                var remaining = discoveryDeadline - discoveryTime.Elapsed - overlapTime;
                                if (remaining <= TimeSpan.Zero) throw new TimeoutException("TuneIn discovery deadline reached.");
                                timeout.CancelAfter(remaining);
                                discoveryTime.Start();
                                discovering = true;
                            }
                        }

                        directory.CheckCurrent(snapshot, linked.Token);
                        discoveryTime.Stop();
                        if (cannotApply)
                        {
                            directory.CheckCurrent(snapshot, linked.Token);
                            if (checkpoint.DirtyCategory == null)
                            {
                                store.ClearDiscovery();
                                store.ClearRecovery();
                            }
                            Update(() =>
                            {
                                foreach (var category in completed) categoryStates[category] = "Checked (not applied)";
                                status.State = "Partial";
                                status.Phase = checkpoint.DirtyCategory == null
                                    ? "Discovery incomplete; existing library left unchanged"
                                    : "Discovery incomplete; interrupted import requires recovery";
                                status.Category = requestedCategory;
                            });
                            return RetryOutcome.None;
                        }

                        didImport = !progressive && (importRequired || changed.Count != 0);
                    }

                    async Task ApplyImport(string restriction, string progressiveCategory = null,
                        bool discoveryPreview = false, bool interimFinal = false)
                    {
                        // Only newly enabled, never-imported categories may wait outside the complete saved tree.
                        var importedCategories = enabled.Where(listings.ContainsKey).ToArray();
                        if (restriction == null && checkpoint.CleanedCategories.Any(category =>
                            enabled.Contains(category) && !completed.Contains(category)
                            && !(replay != null && categories.Contains(category) && !partial.Contains(category))))
                            throw new InvalidOperationException("A cleaned TuneIn category requires a complete refresh before a channel-wide import.");
                        var importedRoots = restriction != null ? roots
                            : roots.Where(root => importedCategories.Any(category => listings[category].RootId == root.Id)).ToArray();
                        var importedListings = importedCategories.Select(category => listings[category]).ToArray();
                        var appliedCategories = restriction == null ? importedCategories : new[] { progressiveCategory ?? requestedCategory };
                        var appliedRoots = restriction == null ? importedRoots : importedRoots.Where(root => root.Id == restriction);
                        string importDebtId = null;
                        lock (gate)
                            foreach (var category in appliedCategories) storedLibraryVerification.Remove(category);
                        currentCategory = progressiveCategory ?? requestedCategory ?? dirtyAtStart ?? categories.First();
                        directory.CheckCurrent(snapshot, linked.Token);
                        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                        linked.Token.ThrowIfCancellationRequested();
                        discovering = false;
                        using (var importDeadline = new CancellationTokenSource())
                        using (var importCancellation = CancellationTokenSource.CreateLinkedTokenSource(serverToken, importDeadline.Token))
                        using (importDeadline.Token.Register(() =>
                        {
                            int served = 0, total = 0;
                            TuneInImportProgress progress = null;
                            Update(() =>
                            {
                                status.Activity = ImportDeadlineActivity;
                                served = status.ImportFoldersServed;
                                total = status.ImportFoldersTotal;
                                progress = status.ImportProgress;
                            });
                            logger?.Warn("TuneIn import for {0}: deadline reached ({1}/{2} folders served); waiting for active work to stop. No automatic timeout retry.",
                                requestedCategory ?? "all", served, total);
                            if (snapshot.Value.EnableCatalogIdentityDiagnostics)
                                foreach (var line in TuneInImportStallDiagnostics.DescribePending(progress))
                                    logger?.Warn("{0}", line);
                        }))
                        {
                            var importToken = importCancellation.Token;
                            importDeadline.CancelAfter(timeoutOverride ?? TimeSpan.FromHours(snapshot.Value.ImportDeadlineHours));
                            try
                            {
                                directory.CheckCurrent(snapshot, importToken);
                                Update(() =>
                                {
                                    status.Category = currentCategory;
                                    status.Phase = "Preparing import";
                                    status.SharedImport = restriction == null && importedCategories.Length > 1;
                                    status.Activity = replay == null ? null : "Reusing staged catalog without discovery";
                                    status.ImportFoldersTotal = 0;
                                    status.ImportFoldersServed = 0;
                                    status.ImportProgress = null;
                                    status.LastProgressUtc = clock();
                                });
                                var namesBeforeImport = new Dictionary<string, TuneInCategorySnapshot>(StringComparer.Ordinal);
                                foreach (var category in appliedCategories)
                                {
                                    importToken.ThrowIfCancellationRequested();
                                    var root = roots[Array.IndexOf(enabled, category)];
                                    if (!categories.Contains(category) && listings[category].RootName != null)
                                        root.Name = listings[category].RootName;
                                    var baseline = checkpoint.Categories.FirstOrDefault(value => value.Category == category);
                                    var actual = channel.ReadCategorySnapshot(snapshot, category, importToken, baseline);
                                    namesBeforeImport[category] = actual;
                                    TuneInStagedImport.ReconcileExistingNames(listings[category], actual, (folderId, copies) =>
                                        logger?.Warn("TuneIn {0} name conflict within one folder ({1}): {2}.", category,
                                            folderId == listings[category].RootId ? category : directory.Resolve(snapshot, folderId).Name,
                                            string.Join("; ", copies.Select(copy => "'" + copy.Name + "' preserved=" + copy.PreserveName
                                                + " locked=" + string.Join(",", copy.LockedFields ?? Array.Empty<MediaBrowser.Model.Entities.MetadataFields>())))));
                                    if (actual?.RootName != null)
                                    {
                                        root.Name = listings[category].RootName ?? root.Name;
                                        root.LockedFields = listings[category].RootLockedFields?.ToArray();
                                        root.ForceUpdate |= root.Name != actual.RootName;
                                    }
                                }
                                var staged = TuneInStagedImport.ForChannel(importedRoots, importedListings, importToken,
                                    (total, served) => Update(() =>
                                    {
                                        status.ImportFoldersTotal = total;
                                        status.ImportFoldersServed = served;
                                        status.LastProgressUtc = clock();
                                    }), () => directory.CheckCurrent(snapshot, importToken), restriction,
                                    progress => Update(() => status.ImportProgress = progress),
                                    snapshot.Value.EnableCatalogIdentityDiagnostics);
                                directory.CheckCurrent(snapshot, importToken);
                                lock (gate) WriteActiveRecovery();
                                SyncActiveRecovery(checkpoint);
                                var previousRecovery = CopyRecovery(activeRecovery);
                                activeDebtId = null;
                                activeRecovery.Phase = "import";
                                activeRecovery.DebtId = Guid.NewGuid().ToString("N");
                                activeRecovery.Revision = 0;
                                var debt = new TuneInRefreshDebt
                                {
                                    Id = activeRecovery.DebtId,
                                    Category = currentCategory,
                                    ImportWasScoped = restriction != null,
                                    DiscoveryPreview = discoveryPreview || interimFinal && checkpoint.RecoveryDebts.Any(item =>
                                        item.Category == currentCategory && item.DiscoveryPreview),
                                    AffectedCategories = appliedCategories.ToList(),
                                    Recovery = CopyRecovery(activeRecovery),
                                    PreviousRecovery = previousRecovery
                                };
                                checkpoint.RecoveryDebts.Add(debt);
                                importDebtId = debt.Id;
                                SyncLegacyDirty(checkpoint);
                                Persist(snapshot, checkpoint, started);
                                activeDebtId = importDebtId;
                                if (progressiveCategory == null) store.ClearDiscovery();
                                pendingImport = progressiveCategory != null ? null : new PendingImport
                                {
                                    DebtId = importDebtId,
                                    DiscoveryKey = snapshot.DiscoveryKey,
                                    RequestedCategory = requestedCategory,
                                    AllowPartial = snapshot.Value.AllowPartialCatalogImport,
                                    DiscoveryStarted = discoveryStarted,
                                    Listings = importedListings,
                                    Partial = partial,
                                    DiscoveryStatus = status.Copy(),
                                    SkippedEntries = skippedEntries,
                                    SkippedEntriesOmitted = skippedEntriesOmitted
                                };
                                lock (gate)
                                {
                                    importToken.ThrowIfCancellationRequested();
                                    WriteActiveRecovery();
                                    debt.PreviousRecovery = null;
                                }
                                Update(() =>
                                {
                                    status.Phase = "Importing";
                                    status.ImportFoldersTotal = staged.Count;
                                    if (restriction != null) status.Activity = "Importing only " + TuneInBrowsing.CategoryName(appliedCategories[0]);
                                });
                                logger?.Info("TuneIn import for {0}: starting Emby traversal ({1} folders, refresh level {2}).",
                                    currentCategory ?? "all", staged.Count, staged.ImportRefreshLevel);
                                importTime.Start();
                                try
                                {
                                    diagnostics.ImportStarted(staged.ImportRefreshLevel, restriction != null);
                                    var importTask = import(channel, staged, restriction, importToken);
                                    await AwaitImportWithDiagnostics(importTask, importToken).ConfigureAwait(false);
                                }
                                finally
                                {
                                    importTime.Stop();
                                    if (snapshot.Value.EnableCatalogIdentityDiagnostics && importToken.IsCancellationRequested)
                                        foreach (var line in TuneInImportStallDiagnostics.DescribePending(Status().ImportProgress))
                                            logger?.Warn("{0}", line);
                                }
                                staged.Verify();
                                diagnostics.ImportVerified();
                                importToken.ThrowIfCancellationRequested();
                                foreach (var category in appliedCategories)
                                    if ((listings[category].LibraryLanguage ?? "en") != "en"
                                        || (namesBeforeImport[category]?.LibraryLanguage ?? "en") != "en")
                                        channel.ApplyCategoryRootName(snapshot, listings[category], namesBeforeImport[category], importToken);
                                foreach (var root in appliedRoots)
                                    updateArtwork?.Invoke(channel, root.Id, importToken);
                                foreach (var category in appliedCategories)
                                {
                                    ReadEmbyStationCount(snapshot, channel, category, listings[category].RootId, importToken);
                                    lock (gate) listings[category].StationCounts = categoryCounts[category].Copy();
                                }
                                directory.CheckCurrent(snapshot, importToken);
                                importToken.ThrowIfCancellationRequested();
                            }
                            catch (Exception error)
                            {
                                importDeadlineReached = importDeadline.IsCancellationRequested;
                                importTimedOut = error is TimeoutException
                                    || importDeadlineReached && error is OperationCanceledException;
                                if (importTimedOut && !serverToken.IsCancellationRequested)
                                    Update(() => status.ImportTimeouts++);
                                throw;
                            }
                        }
                        directory.CheckCurrent(snapshot, linked.Token);
                        if (discoveryPreview || interimFinal)
                        {
                            checkpoint.Categories.RemoveAll(category => appliedCategories.Contains(category.Category));
                            checkpoint.Categories.AddRange(appliedCategories.Select(category => listings[category]));
                        }
                        else checkpoint.Categories = importedCategories.Select(category => listings[category]).ToList();
                        var importedAt = clock();
                        foreach (var category in appliedCategories)
                            listings[category].LastRefreshUtc = importedAt;
                        foreach (var category in appliedCategories)
                            foreach (var item in listings[category].Folders.SelectMany(folder => folder.Items))
                                item.ForceUpdate = false;
                        checkpoint.PendingCategories.RemoveAll(category => discoveryPreview || interimFinal
                            ? appliedCategories.Contains(category) : listings.ContainsKey(category));
                        if (!discoveryPreview)
                        {
                            bool Covered(string category) => appliedCategories.Contains(category)
                                && completed.Contains(category) && !listings[category].DiscoveryPartial
                                && listings[category].DiscoveryLimitReason == null;
                            checkpoint.RecoveryDebts.RemoveAll(debt => debt.Id == importDebtId
                                || (replay != null && replay.DebtId == debt.Id
                                    && debt.AffectedCategories.Count != 0
                                    && debt.AffectedCategories.All(appliedCategories.Contains))
                                || (debt.ImportWasScoped ? Covered(debt.Category)
                                    : debt.AffectedCategories.Count != 0 && debt.AffectedCategories.All(Covered)));
                            SyncLegacyDirty(checkpoint);
                            if (!checkpoint.RecoveryDebts.Any(debt => debt.Id == activeDebtId))
                            {
                                activeDebtId = null;
                                activeRecovery.DebtId = null;
                                activeRecovery.Revision = 0;
                            }
                            checkpoint.CleanedCategories.RemoveAll(appliedCategories.Contains);
                            checkpoint.NeedsImportCategories.RemoveAll(category => appliedCategories.Contains(category)
                                && completed.Contains(category) && !listings[category].DiscoveryPartial
                                && listings[category].DiscoveryLimitReason == null);
                        }
                        if (!discoveryPreview && !interimFinal)
                        {
                            checkpoint.NeedsImport = false;
                            checkpoint.ChannelImportVersion = ChannelImportVersion;
                        }
                        if (!discoveryPreview && !interimFinal && (requestedCategory == null || enabled.Length == 1) && partial.Count == 0
                            && importedCategories.Length == enabled.Length
                            && (replay != null || completed.Count == enabled.Length))
                            checkpoint.CompleteBaseline = true;
                        Persist(snapshot, checkpoint, started, BuildCommitted(checkpoint, snapshot.Key));
                        pendingImport = null;
                        lock (gate)
                            foreach (var category in appliedCategories)
                            {
                                categoryLastRefreshDates[category] = listings[category].LastRefreshUtc;
                                categoryStates[category] = listings[category].DiscoveryPartial ? "Partial (applied)"
                                    : listings[category].DiscoveryLimitReason != null ? "Limited (imported)" : "Imported";
                                categoryLimitReasons[category] = listings[category].DiscoveryLimitReason;
                                categoryLimits[category] = listings[category].DiscoveryLimits;
                            }
                        if (snapshot.Value.VerifyStoredLibraryAfterImport && !discoveryPreview)
                            await ObserveStoredLibrary(snapshot, channel, appliedCategories.Select(category => listings[category]).ToArray(),
                                linked.Token).ConfigureAwait(false);
                    }

                    if (didImport)
                    {
                        var restriction = mayScope && requestedCategory != null && !listings[requestedCategory].DiscoveryPartial
                            && !checkpoint.CleanedCategories.Contains(requestedCategory)
                            ? listings[requestedCategory].RootId : null;
                        if (restriction == null && requestedCategory != null
                            && checkpoint.RecoveryDebts.Any(debt => debt.ImportWasScoped))
                            throw new InvalidOperationException("Cannot widen a category import while a scoped TuneIn recovery remains outstanding. "
                                + "Complete the affected categories or explicitly refresh all enabled categories.");
                        await ApplyImport(restriction).ConfigureAwait(false);
                    }
                    else
                    {
                        discovering = false;
                        store.ClearDiscovery();
                        Update(() => status.Phase = "Finishing refresh");
                        foreach (var category in categories.Where(category => !progressive
                            || completed.Contains(category) && !progressivelyApplied.Contains(category)))
                        {
                            updateArtwork?.Invoke(channel, roots[Array.IndexOf(enabled, category)].Id, linked.Token);
                            lock (gate) listings[category].StationCounts = categoryCounts[category].Copy();
                        }
                        var refreshedCategories = categories.Where(category => !progressive
                            || completed.Contains(category) && !progressivelyApplied.Contains(category))
                            .Where(listings.ContainsKey).ToArray();
                        var refreshedAt = clock();
                        foreach (var category in refreshedCategories)
                            listings[category].LastRefreshUtc = refreshedAt;
                        checkpoint.Categories = enabled.Where(listings.ContainsKey).Select(category => listings[category]).ToList();
                        if ((requestedCategory == null || enabled.Length == 1) && partial.Count == 0
                            && completed.Count == enabled.Length)
                            checkpoint.CompleteBaseline = true;
                        Persist(snapshot, checkpoint, started);
                        lock (gate)
                            foreach (var category in refreshedCategories)
                                categoryLastRefreshDates[category] = refreshedAt;
                    }
                    lock (gate)
                    {
                        if (!didImport)
                            foreach (var category in categories.Where(category => !progressive
                                || completed.Contains(category) && !progressivelyApplied.Contains(category)))
                            {
                                categoryStates[category] = partial.Contains(category) ? "Partial (unchanged)"
                                    : listings[category].DiscoveryLimitReason != null ? "Limited (unchanged)" : "Unchanged";
                                categoryLimitReasons[category] = listings[category].DiscoveryLimitReason;
                                categoryLimits[category] = listings[category].DiscoveryLimits;
                            }
                        status.CategoriesSkipped = didImport ? 0 : completed.Count(category => !progressivelyApplied.Contains(category));
                    }

                    linked.Token.ThrowIfCancellationRequested();
                    directory.CheckCurrent(snapshot, linked.Token);
                    lock (gate)
                    {
                        linked.Token.ThrowIfCancellationRequested();
                        store.ClearRecovery();
                        foreach (var category in categories)
                            if (listings.TryGetValue(category, out var listing) && listing.DiscoveryLimitReason != null)
                                limited.Add(category);
                        status.State = partial.Count != 0 ? "Partial" : limited.Count != 0 ? "Limited" : "Completed";
                        status.Phase = partial.Count != 0
                            ? (didImport || partial.Any(progressivelyApplied.Contains)
                                ? "Partial refresh completed; valid updates applied, rejected entries excluded"
                                : progressive ? "Partial refresh completed; incomplete categories left unchanged"
                                : "Partial refresh completed; merged library unchanged")
                            : limited.Count != 0 ? (didImport || progressivelyApplied.Count != 0
                                ? "Limited catalog imported; existing in-scope entries retained"
                                : "Limited discovery completed; compatible catalog retained")
                            : (categories.Length == 0 ? "No enabled categories" : "Completed");
                        if (checkpoint.RecoveryDebts.Count != 0 || HasUnreconciledSetAside(checkpoint))
                            status.Phase += "; outstanding recovery remains";
                        if (partial.Count != 0) status.Category = requestedCategory ?? partial.OrderBy(category => category, StringComparer.Ordinal).First();
                        status.Progress = 100;
                        if (partial.Count == 0 && session != null && requestedCategory != null)
                        {
                            if (recentPagesKey != snapshot.DiscoveryKey || recentPagesCategory != requestedCategory)
                                recentPages.Clear();
                            recentPagesKey = snapshot.DiscoveryKey;
                            recentPagesCategory = requestedCategory;
                            foreach (var page in session.SnapshotFetchedPages())
                                recentPages[page.Key] = page;
                            var bytes = 0L;
                            var keep = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var page in recentPages.Values.OrderByDescending(page => page.SavedUtc))
                                if (page.SavedUtc <= clock() && clock() - page.SavedUtc < TimeSpan.FromMinutes(10)
                                    && keep.Count < TuneInCatalogueSession.MaxPages
                                    && bytes + page.Bytes.Length <= TuneInCatalogueSession.MaxBytes)
                                {
                                    keep.Add(page.Key);
                                    bytes += page.Bytes.Length;
                                }
                            foreach (var key in recentPages.Keys.Where(key => !keep.Contains(key)).ToArray())
                                recentPages.Remove(key);
                        }
                        else
                        {
                            recentPages.Clear();
                            recentPagesKey = null;
                            recentPagesCategory = null;
                        }
                        linked.Token.ThrowIfCancellationRequested();
                        if (partial.Count == 0 && limited.Count == 0
                            && categories.Any(category => !checkpoint.SuccessfulCategories.Contains(category)))
                        {
                            foreach (var category in categories)
                                if (!checkpoint.SuccessfulCategories.Contains(category))
                                    checkpoint.SuccessfulCategories.Add(category);
                            Persist(snapshot, checkpoint, started);
                            hasSuccessfulCategoryRefresh = checkpoint.SuccessfulCategories.Any(snapshot.Enabled);
                        }
                    }
                }
                catch (Exception error)
                {
                    diagnostics.RecordEmbyHttpException(error);
                    lock (gate) stoppedPhase = status.Phase;
                    var stalled = error is TuneInCatalogTimeoutException;
                    var cancelled = serverToken.IsCancellationRequested || directory.Snapshot().Key != snapshot.Key;
                    timedOut = (timeout.IsCancellationRequested || stalled || importTimedOut || error is TimeoutException) && !cancelled;
                    discoveryTimedOut = timedOut && discovering;
                    var interrupted = !cancelled && !timedOut && !importDeadlineReached
                        && (stoppedPhase == "Discovering" || stoppedPhase == "Importing") && IsInterruption(error);
                    if (!interrupted && error is OperationCanceledException) cancelled = true;
                    retryInterrupted = interrupted && activeRecovery.Retries < InterruptionRetryLimit;
                    if (interrupted) activeRecovery.Phase = discovering ? "discovery" : "import";
                    discoveryTime.Stop();
                    var discoveryProviderFailure = discovering && !cancelled && !timedOut
                        && (error is TuneInRateLimitWaitExceededException
                            || error is TuneInProviderResponseException response
                                && (response.StatusCode == 403 || response.StatusCode == 408
                                    || response.StatusCode == 429 || response.StatusCode == 504));
                    if (discoveryTimedOut || discovering && interrupted || discoveryProviderFailure)
                    {
                        // The attempt token has expired; still honor user cancellation and scope changes.
                        try { SaveDiscovery(serverToken, force: true); }
                        catch (OperationCanceledException)
                        {
                            discoveryTimedOut = timedOut = retryInterrupted = false;
                            cancelled = true;
                            error = new OperationCanceledException();
                        }
                        catch (Exception saveError)
                        {
                            logger?.Warn("TuneIn could not save additional pages after discovery stopped ({0}); earlier checkpoints are unaffected.",
                                saveError.GetType().Name);
                        }
                        if (stalled && timedOut)
                            logger?.Warn("TuneIn catalog response deadline reached during {0}.", currentCategory ?? requestedCategory ?? "discovery");
                    }
                    lock (gate)
                    {
                        status.State = timedOut ? "TimedOut" : cancelled ? "Cancelled" : "Error";
                        status.Activity = stalled && timedOut ? "TuneIn catalog response deadline reached" : null;
                        if (discoveryTimedOut) status.DiscoveryTimeouts++;
                        failure = status.State == "Error" ? error : null;
                        if (currentCategory != null && categoryStateKey == snapshot.Key)
                            categoryStates[currentCategory] = timedOut ? "Timed out" : cancelled ? "Cancelled" : "Failed";
                        status.ErrorCode = timedOut || cancelled ? status.State : error.GetType().Name;
                        // Only a provider response ending this run may be reported as its HTTP status.
                        if (!cancelled && error is TuneInProviderResponseException terminal)
                            status.LastHttpStatus = terminal.StatusCode;
                        else if (!cancelled && !(error is TuneInRateLimitWaitExceededException))
                        {
                            recoveredHttpStatus = status.LastHttpStatus;
                            status.LastHttpStatus = null;
                        }
                        status.Phase = discoveryTimedOut
                            ? (status.DiscoveryCheckpointUtc.HasValue
                                ? "Discovery timed out; checkpoint saved"
                                : "Discovery timed out before a checkpoint was saved")
                            : timedOut ? (importTimedOut
                                ? "Import timed out; not retried automatically; refresh manually to reconcile"
                                : $"Timed out during {stoppedPhase}; not retried automatically")
                            : cancelled ? "Stopped and drained" : status.Phase;
                        if (interrupted && !retryInterrupted && !cancelled)
                            status.Phase += "; automatic interruption retry limit reached";
                        if (!cancelled && error is TuneInProviderResponseException provider && provider.StatusCode == 429)
                            status.Phase += " (TuneIn rate limit reached; wait before retrying or increase the API request interval)";
                        if (!cancelled && error is TuneInRateLimitWaitExceededException)
                            status.Phase += " (maximum rate-limit wait per refresh exceeded; retry later or increase the limit)";
                    }
                    logger?.Error("TuneIn refresh stopped in {0}/{1} ({2}).",
                        status.Category ?? "preparation", status.Phase, status.ErrorCode);
                }
                finally
                {
                    foreach (var overlapToken in overlapTokens) overlapToken.Dispose();
                    if (session != null)
                    {
                        var wait = timings.PacerQueue + timings.Pacing + timings.Backoff;
                        var fetchMs = Math.Max(0, (timings.Fetch - wait).TotalMilliseconds);
                        logger?.Info("TuneIn refresh attempt for {0}: discovery {1:F0} ms wall time; summed request timings: HTTP fetch and parse excluding waits {2:F0} ms; "
                            + "request queue {3:F0} ms; pacing {4:F0} ms; provider backoff {5:F0} ms; cached page parsing {6:F0} ms; "
                            + "Emby import {7:F0} ms; effective catalog interval {8} s min / {9} s max; {10} requests started, {11} cache hits.",
                            requestedCategory ?? "all", (discoveryTime.Elapsed + overlapTime).TotalMilliseconds, fetchMs,
                            timings.PacerQueue.TotalMilliseconds, timings.Pacing.TotalMilliseconds, timings.Backoff.TotalMilliseconds,
                            timings.CacheReplay.TotalMilliseconds, importTime.Elapsed.TotalMilliseconds,
                            timings.MinIntervalSeconds?.ToString() ?? "n/a", timings.MaxIntervalSeconds?.ToString() ?? "n/a",
                            status.RequestsStarted, status.CacheHits);
                    }
                    if (status.SkippedBrowseLinks > 0)
                        logger?.Warn("TuneIn refresh skipped {0} malformed catalog link(s). By reason: {1}",
                            status.SkippedBrowseLinks, status.SkippedBrowseLinkDetails);
                    lock (gate)
                    {
                        if (status.State != "Completed")
                        {
                            recentPages.Clear();
                            recentPagesKey = null;
                            recentPagesCategory = null;
                        }
                        if (serverToken.IsCancellationRequested || status.State == "Cancelled") pendingImport = null;
                        status.FinishedUtc = clock();
                        if (status.State == "Running")
                        {
                            status.State = "Completed";
                            status.Phase = "Completed";
                            status.Progress = 100;
                        }
                        failureLog = failure != null || timedOut || status.ImportTimeouts > 0
                            || activeRecovery.Retries > 0 || status.SkippedBrowseLinks > 0
                            ? CreateFailureLog(failure, status, skippedEntries, skippedEntriesOmitted, stoppedPhase, recoveredHttpStatus) : null;
                    }
                }
            }
            return retryInterrupted ? RetryOutcome.Interruption : RetryOutcome.None;
        }

        private static bool IsInterruption(Exception error) =>
            error is OperationCanceledException
            || error is IOException && !(error is InvalidDataException)
                && (!(error is TuneInProviderResponseException response)
                    || response.StatusCode >= 500 && response.StatusCode != 504);

        private TuneInDiscoveryCheckpoint LoadDiscovery(string configurationKey, string requestedCategory, DateTime now, TimeSpan maxAge)
        {
            try { return store.ReadDiscovery(configurationKey, requestedCategory, now, maxAge); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is InvalidOperationException || error is InvalidDataException || error is XmlException)
            {
                logger?.Warn("TuneIn discovery checkpoint could not be read; starting discovery again ({0}).", error.GetType().Name);
                return null;
            }
        }

        private static TuneInRefreshFailureLog CreateFailureLog(Exception error, TuneInRefreshStatus failedStatus,
            IEnumerable<string> skippedEntries = null, int skippedEntriesOmitted = 0, string stoppedPhase = null,
            int? recoveredHttpStatus = null)
        {
            var lines = new List<string>
            {
                error == null ? "TuneIn Catalog refresh diagnostics." : "TuneIn Catalog refresh failed.",
                "Started (UTC): " + failedStatus.StartedUtc?.ToString("O"),
                "Finished (UTC): " + failedStatus.FinishedUtc?.ToString("O"),
                "State: " + failedStatus.State,
                "Category: " + (failedStatus.Category ?? "preparation"),
                "Phase: " + (failedStatus.Phase ?? "unknown"),
                "Discovery timeouts: " + failedStatus.DiscoveryTimeouts + " (no automatic timeout retries)",
                "Import timeouts: " + failedStatus.ImportTimeouts + " (no automatic timeout retries)",
                "Automatic interruption retries: " + (failedStatus.AutomaticRetryReason == "interruption" ? failedStatus.AutomaticRetry ?? 0 : 0)
                    + " (limit: " + InterruptionRetryLimit + ")",
                "Discovery checkpoint (UTC): " + (failedStatus.DiscoveryCheckpointUtc?.ToString("O") ?? "none"),
                "Import may have partially applied: " + failedStatus.ImportMayHavePartiallyApplied,
                "Import with exclusions allowed: " + failedStatus.PartialImportAllowed
            };
            if (stoppedPhase != null) lines.Add("Stopped during: " + stoppedPhase);
            if (failedStatus.LastHttpStatus.HasValue)
                lines.Add("TuneIn HTTP status: " + failedStatus.LastHttpStatus.Value);
            if (recoveredHttpStatus.HasValue)
                lines.Add("Earlier recovered TuneIn HTTP status (not the cause of this stop): " + recoveredHttpStatus.Value);
            lines.AddRange(TuneInImportStallDiagnostics.DescribePending(failedStatus.ImportProgress));
            if (failedStatus.SkippedBrowseLinks != 0)
                lines.Add("Skipped malformed catalog links: " + failedStatus.SkippedBrowseLinks
                    + ". By reason: " + failedStatus.SkippedBrowseLinkDetails);
            if (skippedEntries != null)
            {
                lines.Add("Skipped-entry details (non-navigation query parameters omitted; review before sharing):");
                lines.AddRange(skippedEntries);
            }
            if (skippedEntriesOmitted > 0)
                lines.Add("Additional skipped-entry details omitted: " + skippedEntriesOmitted);
            if (error != null) lines.Add("Error: " + error);
            var report = string.Join(Environment.NewLine, lines);
            var truncated = report.Length > FailureReportLimit || skippedEntriesOmitted > 0
                || failedStatus.ImportProgress?.PendingFoldersOmitted > 0;
            if (report.Length > FailureReportLimit) report = report.Substring(0, FailureReportLimit);
            return new TuneInRefreshFailureLog
            {
                Text = report,
                Truncated = truncated,
                FinishedUtc = failedStatus.FinishedUtc
            };
        }

        private void Persist(ConfigurationSnapshot snapshot, TuneInRefreshCheckpoint checkpoint, DateTime started,
            CommittedCatalogue published = null)
        {
            lock (gate)
            {
                checkpoint.ConfigurationKey = snapshot.Key;
                checkpoint.SavedUtc = clock();
                checkpoint.StartedUtc = started;
                SyncActiveRecovery(checkpoint);
                store.Write(checkpoint);
                dirtyCategory = checkpoint.DirtyCategory;
                dirtyImportWasScoped = checkpoint.DirtyImportWasScoped;
                recoveryDebts = checkpoint.RecoveryDebts.ToList();
                hasUnassociatedRecovery = HasUnreconciledSetAside(checkpoint);
                hasCompleteBaseline = HasCompleteBaseline(checkpoint);
                status.ImportMayHavePartiallyApplied = checkpoint.DirtyCategory != null;
                if (published != null) committed = published;
            }
        }

        private void Update(Action update)
        {
            lock (gate) if (status.State == "Running") update();
        }

        private async Task AwaitImportWithDiagnostics(Task importTask, CancellationToken token)
        {
            var diagnostics = new TuneInImportStallDiagnostics();
            try
            {
                while (!importTask.IsCompleted)
                {
                    using (var tick = new CancellationTokenSource())
                    {
                        var delay = Task.Delay(TuneInImportStallDiagnostics.Interval, tick.Token);
                        if (await Task.WhenAny(importTask, delay).ConfigureAwait(false) == importTask)
                        {
                            tick.Cancel();
                            break;
                        }
                    }

                    var current = Status();
                    var message = diagnostics.TryCreate(clock(), current.LastProgressUtc,
                        current.ImportFoldersTotal, current.ImportFoldersServed, token.IsCancellationRequested);
                    if (message != null)
                    {
                        logger?.Warn(message);
                        foreach (var line in TuneInImportStallDiagnostics.DescribePending(current.ImportProgress))
                            logger?.Warn("{0}", line);
                    }
                    if (diagnostics.LimitReached) break;
                }
            }
            // Diagnostic polling must never let a new attempt start before this import drains.
            finally { await importTask.ConfigureAwait(false); }
        }

        public void Dispose()
        {
            Task pending;
            Task pendingCleanup;
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (work != null && !work.IsCompleted) cancellation.Cancel();
                cleanupCancellation?.Cancel();
                pending = work;
                pendingCleanup = cleanupWork;
            }
            if (pending != null)
            {
                try { pending.GetAwaiter().GetResult(); }
                catch (Exception error) { logger?.Error("TuneIn refresh drain failed ({0}).", error.GetType().Name); }
            }
            pendingCleanup?.GetAwaiter().GetResult();
            lock (gate)
            {
                cancellation?.Dispose();
                cancellation = null;
                cleanupCancellation?.Dispose();
            }
        }
    }
}
