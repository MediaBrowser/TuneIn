using MediaBrowser.Common;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;
using MediaBrowser.Model.Tasks;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security;
using System.Threading.Tasks;
using System.Xml;

namespace MediaBrowser.Plugins.TuneIn
{
    [Route("/TuneIn/Diagnostics", "GET")]
    [Authenticated(Roles = "Admin")]
    public sealed class GetTuneInDiagnostics : IReturn<TuneInDiagnosticsStatus> { }

    [Route("/TuneIn/Diagnostics/Capture", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class CaptureTuneInDiagnostics : IReturn<TuneInDiagnosticPreview>
    {
        public string RunId { get; set; }
        public bool IncludePublicNavigation { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Recording", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class ChangeTuneInDiagnosticRecording : IReturn<TuneInOperationRecording[]>
    {
        public string Scope { get; set; }
        public string Action { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Recording/Capture", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class CaptureTuneInOperationDiagnostics : IReturn<TuneInDiagnosticPreview>
    {
        public string Scope { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Recording/Event", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class RecordTuneInDashboardDiagnostic : IReturn<object>
    {
        public string Stage { get; set; }
        public string Outcome { get; set; }
        public int ElapsedMilliseconds { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Pack", "GET")]
    [Authenticated(Roles = "Admin")]
    public sealed class GetTuneInDiagnosticPack : IReturn<TuneInDiagnosticPreview>
    {
        public string Id { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Delete", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class DeleteTuneInDiagnosticPacks : IReturn<TuneInDiagnosticsStatus>
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public bool All { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Draft", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class CreateTuneInDiagnosticDraft : IReturn<TuneInDiagnosticDraft>
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public string Repository { get; set; }
    }

    public sealed class TuneInDiagnosticDraft
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public string Repository { get; set; }
        public string Url { get; set; }
    }

    [Route("/TuneIn/Diagnostics/Repository", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class SaveTuneInDiagnosticRepository : IReturn<TuneInDiagnosticsStatus>
    {
        public string Repository { get; set; }
        public string ExpectedRepository { get; set; }
    }

    public sealed class TuneInDiagnosticsService : IService, IRequiresRequest
    {
        private readonly TuneInRefresh refresh;
        private readonly TuneInDiagnosticStore store;
        private readonly Func<string> repository;
        private readonly Action<string, string> saveRepository;
        private readonly string embyVersion;
        private readonly ILogger logger;
        private readonly Func<DateTime> clock;
        private readonly TuneInOperationDiagnostics operations;
        private static readonly ConcurrentDictionary<string, TuneInOperationDiagnostics> OperationStores =
            new ConcurrentDictionary<string, TuneInOperationDiagnostics>(StringComparer.OrdinalIgnoreCase);
        internal static TuneInOperationDiagnostics SharedOperations;
        internal static void RecordOperation(string scope, string stage, string outcome, int elapsed, int? count = null)
        {
            var recorder = SharedOperations;
            if (recorder == null) return;
            try { recorder.EnqueueEvent(scope, stage, outcome, elapsed, count); }
            catch (ArgumentException) { recorder.ReportInstrumentationError(); }
        }
        public IRequest Request { get; set; }

        public TuneInDiagnosticsService(IHttpClient client, IApplicationHost host, IApplicationPaths paths,
            IChannelManager manager, ILogManager logs, ILibraryManager library, ITaskManager tasks)
            : this(TuneInRefreshService.GetShared(client, host, paths, manager, logs, library, tasks),
                new TuneInDiagnosticStore(Path.Combine(paths.PluginConfigurationsPath, "TuneInDiagnostics")),
                () => Plugin.Instance.Configuration.DiagnosticsIssueRepository,
                host.GetType().Assembly.GetName().Version?.ToString(), logs.GetLogger(nameof(TuneInDiagnosticsService)),
                saveRepository: (value, expected) => Plugin.Instance.SaveDiagnosticsIssueRepository(value, expected),
                operations: GetOperations(paths.PluginConfigurationsPath)) { }

        private static TuneInOperationDiagnostics GetOperations(string root)
        {
            var path = Path.GetFullPath(Path.Combine(root, "TuneInRecordings"));
            return SharedOperations = OperationStores.GetOrAdd(path, value => new TuneInOperationDiagnostics(value));
        }

        internal TuneInDiagnosticsService(TuneInRefresh refresh, TuneInDiagnosticStore store, Func<string> repository,
            string embyVersion, ILogger logger = null, Func<DateTime> clock = null, Action<string, string> saveRepository = null,
            TuneInOperationDiagnostics operations = null)
        {
            this.refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            this.repository = repository ?? throw new ArgumentNullException(nameof(repository));
            this.saveRepository = saveRepository;
            this.embyVersion = embyVersion;
            this.logger = logger;
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.operations = operations;
        }

        public object Get(GetTuneInDiagnostics request)
        {
            EnsureAdmin();
            var saved = repository();
            if (string.IsNullOrEmpty(saved)) saved = null;
            var destination = Destination(saved, out var error);
            var latest = refresh.LatestDiagnosticRun();
            TuneInDiagnosticPackInfo[] packs;
            string storageError = null;
            var unreadable = 0;
            bool? hasStoredPacks = null;
            try
            {
                packs = store.List(out unreadable, out var stored);
                hasStoredPacks = stored;
            }
            catch (Exception failure) when (StorageFailure(failure))
            {
                logger?.Error("TuneIn diagnostic storage failed ({0}).", failure.GetType().Name);
                storageError = StorageError;
                packs = Array.Empty<TuneInDiagnosticPackInfo>();
            }
            if (unreadable > 0)
                logger?.Warn("TuneIn diagnostics skipped {0} saved pack(s) that this plugin version cannot read.", unreadable);
            var recordings = Array.Empty<TuneInOperationRecording>();
            var recordingError = operations?.Error;
            var recordingStorageUnavailable = false;
            if (operations != null)
            {
                try { recordings = operations.Status(); }
                catch (Exception failure) when (StorageFailure(failure))
                {
                    logger?.Error("TuneIn recording storage failed ({0}).", failure.GetType().Name);
                    recordingError = StorageError;
                    recordingStorageUnavailable = true;
                }
            }
            var currentTime = clock();
            return new TuneInDiagnosticsStatus
            {
                CaptureAvailable = latest != null && storageError == null, LatestRefresh = latest, Packs = packs,
                Repository = destination, SavedRepository = saved,
                ReportingError = error, StorageError = storageError, UnreadablePacks = unreadable,
                StorageErrorCode = storageError == null ? null : "StorageUnavailable",
                HasStoredPacks = hasStoredPacks, FutureDatedPacks = packs.Count(pack => pack.CapturedUtc > currentTime),
                Recordings = recordings, RecordingError = recordingError, RecordingStorageUnavailable = recordingStorageUnavailable
            };
        }

        public async Task<object> Post(ChangeTuneInDiagnosticRecording request)
        {
            EnsureAdmin();
            if (operations == null) throw new InvalidOperationException("Operation diagnostics are unavailable.");
            return await operations.Dispatch(() => Storage(() =>
            {
                if (request.Action == "start") operations.Start(request.Scope);
                else if (request.Action == "stop") operations.Stop(request.Scope);
                else if (request.Action == "delete") operations.Delete(request.Scope);
                else if (request.Action == "delete_all") operations.DeleteAll();
                else throw new ArgumentException("Select start, stop or delete.");
                return operations.Status();
            })).ConfigureAwait(false);
        }

        public async Task<object> Post(CaptureTuneInOperationDiagnostics request)
        {
            EnsureAdmin();
            if (operations == null) throw new InvalidOperationException("Operation diagnostics are unavailable.");
            return await operations.Dispatch(() => Storage(() =>
            {
                if (!TuneInOperationDiagnostics.ValidScope(request.Scope))
                    throw new ArgumentException("Select a valid diagnostic scope.");
                var recording = operations.Status().SingleOrDefault(item => item.Scope == request.Scope);
                if (recording == null || recording.State == "recording" || recording.State == "clock_error")
                    throw new InvalidOperationException("Stop the recording before capturing a pack.");
                var pack = new TuneInDiagnosticPack
                {
                    SchemaVersion = 2, Id = Guid.NewGuid().ToString("N"), CapturedUtc = clock(),
                    PluginVersion = typeof(Plugin).Assembly.GetName().Version.ToString(),
                    EmbyVersion = Version.TryParse(embyVersion, out var version) ? version.ToString() : null,
                    Operation = recording
                };
                return WithDraft(store.Save(pack));
            })).ConfigureAwait(false);
        }

        public object Post(RecordTuneInDashboardDiagnostic request)
        {
            EnsureAdmin();
            if (operations == null) throw new InvalidOperationException("Operation diagnostics are unavailable.");
            return new { Accepted = operations.EnqueueEvent("dashboard", request.Stage, request.Outcome, request.ElapsedMilliseconds) };
        }

        public object Post(SaveTuneInDiagnosticRepository request)
        {
            EnsureAdmin();
            if (saveRepository == null) throw new InvalidOperationException("The reporting destination cannot be saved.");
            string value;
            try { value = TuneInDiagnosticFormat.Repository(string.IsNullOrEmpty(request.Repository) ? null : request.Repository); }
            catch (ArgumentException)
            {
                throw new InvalidOperationException("Enter a GitHub.com repository as owner/repo, not a URL.");
            }
            saveRepository(value, string.IsNullOrEmpty(request.ExpectedRepository) ? null : request.ExpectedRepository);
            return Get(new GetTuneInDiagnostics());
        }

        public object Post(CaptureTuneInDiagnostics request)
        {
            EnsureAdmin();
            var pack = refresh.CaptureDiagnostics(request.RunId, request.IncludePublicNavigation, clock(), embyVersion);
            return WithDraft(Storage(() => store.Save(pack)));
        }

        public object Get(GetTuneInDiagnosticPack request)
        {
            EnsureAdmin();
            return WithDraft(Storage(() => store.Read(request.Id)));
        }

        public object Post(DeleteTuneInDiagnosticPacks request)
        {
            EnsureAdmin();
            Storage(() => { store.Delete(request.Id, request.Revision, request.All); return true; });
            return Get(new GetTuneInDiagnostics());
        }

        public object Post(CreateTuneInDiagnosticDraft request)
        {
            EnsureAdmin();
            var preview = WithDraft(Storage(() => store.Read(request.Id)));
            if (preview.ReportingError != null) throw new InvalidOperationException(preview.ReportingError);
            if (request.Revision != preview.Revision || request.Repository != preview.Repository)
                throw new InvalidOperationException("The diagnostic pack or reporting destination changed. Reload the preview and review it again.");
            return new TuneInDiagnosticDraft
            {
                Id = preview.Id, Revision = preview.Revision, Repository = preview.Repository, Url = preview.DraftUrl
            };
        }

        private TuneInDiagnosticPreview WithDraft(TuneInDiagnosticPreview preview)
        {
            preview.Repository = Destination(out var error);
            preview.ReportingError = error;
            if (error != null) return preview;
            var refresh = preview.Scope == "catalog";
            preview.DraftTitle = "[TuneIn diagnostics] " + preview.Category + (refresh ? " refresh - " : " - ") + preview.State;
            preview.DraftBody = (refresh ? "## Refresh diagnostic summary\n" : "## Diagnostic summary\n")
                + "Category: " + preview.Category + "\nResult: " + preview.State
                + (refresh ? "\nPublic navigation details: " + (preview.PublicNavigationIncluded ? "included; review before sharing" : "excluded") : "")
                + "\nPack revision: " + preview.Revision
                + "\n\n## What happened?\nDescribe the expected and actual behavior here."
                + "\n\n## Diagnostic pack\nAttach the downloaded redacted JSON pack after reviewing it."
                + "\nOpening this draft has not created an issue or uploaded the pack.";
            preview.DraftUrl = "https://github.com/" + preview.Repository + "/issues/new?title="
                + Uri.EscapeDataString(preview.DraftTitle) + "&body=" + Uri.EscapeDataString(preview.DraftBody);
            if (preview.DraftUrl.Length > 1800)
                throw new InvalidOperationException("The GitHub issue draft is too large to open safely. Download the pack and create an issue manually.");
            return preview;
        }

        private string Destination(out string error) => Destination(repository(), out error);

        private static string Destination(string saved, out string error)
        {
            try
            {
                var result = TuneInDiagnosticFormat.Repository(saved);
                error = result == null
                    ? "No reporting repository is configured. Choose and save a GitHub issue repository in settings. Local capture and download are still available."
                    : null;
                return result;
            }
            catch (ArgumentException)
            {
                error = "The saved DiagnosticsIssueRepository setting is invalid. Correct its GitHub owner/repo value before reporting. Local capture and download are still available.";
                return null;
            }
        }

        private T Storage<T>(Func<T> operation)
        {
            try { return operation(); }
            catch (Exception error) when (StorageFailure(error))
            {
                logger?.Error("TuneIn diagnostic storage failed ({0}).", error.GetType().Name);
                throw new InvalidOperationException(error is InvalidDataException ? error.Message : StorageError);
            }
        }

        private const string StorageError = "The diagnostic storage operation failed because private storage could not be verified or accessed. Check its permissions, parent directory, available space and filesystem support. Existing permissions are not changed; remove unsafe or unreadable entries only after checking them.";
        private static bool StorageFailure(Exception error) => error is IOException || error is InvalidDataException
            || error is UnauthorizedAccessException || error is System.Security.SecurityException
            || error is SerializationException || error is XmlException || error is ArgumentException;

        private void EnsureAdmin()
        {
            if (Request == null) throw new UnauthorizedAccessException("TuneIn diagnostics requires administrator access.");
        }
    }
}
