using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace MediaBrowser.Plugins.TuneIn
{
    public class TuneInDiagnosticPackInfo
    {
        public string Id { get; set; }
        public string Revision { get; set; }
        public DateTime CapturedUtc { get; set; }
        public string Category { get; set; }
        public string State { get; set; }
        public int Bytes { get; set; }
        public bool PublicNavigationIncluded { get; set; }
        public string Scope { get; set; }
    }

    public sealed class TuneInDiagnosticPreview : TuneInDiagnosticPackInfo
    {
        public string PreviewText { get; set; }
        public string FileName { get; set; }
        public string Repository { get; set; }
        public string DraftTitle { get; set; }
        public string DraftBody { get; set; }
        public string DraftUrl { get; set; }
        public string ReportingError { get; set; }
    }

    public sealed class TuneInDiagnosticsStatus
    {
        public bool CaptureAvailable { get; set; }
        public string StorageError { get; set; }
        public string StorageErrorCode { get; set; }
        public bool? HasStoredPacks { get; set; }
        public int UnreadablePacks { get; set; }
        public int FutureDatedPacks { get; set; }
        // Raw persisted DiagnosticsIssueRepository (including invalid values) so open pages can resync it.
        public string SavedRepository { get; set; }
        public TuneInDiagnosticRun LatestRefresh { get; set; }
        public TuneInDiagnosticPackInfo[] Packs { get; set; }
        public string Repository { get; set; }
        public string ReportingError { get; set; }
        public TuneInOperationRecording[] Recordings { get; set; }
        public string RecordingError { get; set; }
        public bool RecordingStorageUnavailable { get; set; }
        public int MaximumPacks { get; set; } = TuneInDiagnosticStore.MaximumPacks;
        public int RetentionDays { get; set; } = TuneInDiagnosticStore.RetentionDays;
        public int MaximumPackBytes { get; set; } = TuneInDiagnosticStore.MaximumPackBytes;
        public int MaximumTotalBytes { get; set; } = TuneInDiagnosticStore.MaximumTotalBytes;
    }

    internal sealed class TuneInDiagnosticStore
    {
        internal const int MaximumPacks = 5, RetentionDays = 7, MaximumPackBytes = 256 * 1024, MaximumTotalBytes = 1024 * 1024;
        private static readonly ConcurrentDictionary<string, object> Gates =
            new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly string directory;
        private readonly object gate;
        private readonly Func<DateTime> clock;

        internal TuneInDiagnosticStore(string directory, Func<DateTime> clock = null)
        {
            this.directory = Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory)));
            gate = Gates.GetOrAdd(this.directory, _ => new object());
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        internal TuneInDiagnosticPackInfo[] List() => List(out _, out _);

        internal TuneInDiagnosticPackInfo[] List(out int unreadable) => List(out unreadable, out _);

        internal TuneInDiagnosticPackInfo[] List(out int unreadable, out bool hasStoredPacks)
        {
            lock (gate)
            {
                using (var storage = OpenStorage())
                {
                    CleanupTemporaryFiles(storage);
                    return Prune(storage, out unreadable, false, 0, out hasStoredPacks)
                        .Select(e => Info(e.Pack, e.Bytes)).ToArray();
                }
            }
        }

        internal TuneInDiagnosticPreview Save(TuneInDiagnosticPack pack, CancellationToken token = default)
        {
            Validate(pack);
            var bytes = TuneInDiagnosticFormat.Serialize(pack);
            if (bytes.Length > MaximumPackBytes) throw new InvalidDataException("The diagnostic pack exceeds its size limit.");
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (pack.CapturedUtc > clock().AddMinutes(5) || clock() - pack.CapturedUtc >= TimeSpan.FromDays(RetentionDays))
                    throw new InvalidDataException("The diagnostic capture timestamp is outside its retention window.");
                using (var storage = OpenStorage())
                {
                    CleanupTemporaryFiles(storage);
                    var temporary = pack.Id + ".tmp";
                    try
                    {
                        using (var stream = storage.CreateNew(temporary))
                        {
                            token.ThrowIfCancellationRequested();
                            stream.Write(bytes, 0, bytes.Length);
                            stream.Flush(true);
                        }
                        token.ThrowIfCancellationRequested();
                        Prune(storage, out _, true, bytes.Length, out _);
                        storage.MoveNew(temporary, pack.Id + ".json");
                        return Preview(pack, bytes);
                    }
                    finally { storage.Delete(temporary); }
                }
            }
        }

        internal TuneInDiagnosticPreview Read(string id)
        {
            lock (gate)
            {
                ValidateId(id);
                using (var storage = OpenStorage())
                {
                    if (!TryReadPack(storage, id + ".json", out var entry, out _, out _))
                        throw new InvalidOperationException("The diagnostic pack could not be safely read. Reload saved packs or remove unreadable entries.");
                    if (clock() - entry.Pack.CapturedUtc >= TimeSpan.FromDays(RetentionDays))
                    {
                        storage.Delete(id + ".json");
                        throw new InvalidOperationException("The diagnostic pack expired or was deleted. Reload saved packs.");
                    }
                    return Preview(entry.Pack, entry.Bytes);
                }
            }
        }

        internal void Delete(string id, string revision, bool all)
        {
            lock (gate)
            {
                if (all)
                {
                    using (var storage = OpenStorage())
                        foreach (var name in Paths(storage))
                            storage.Delete(name);
                    return;
                }
                var preview = Read(id);
                if (preview.Revision != revision) throw new InvalidOperationException("The diagnostic pack changed. Review it again before deletion.");
                using (var storage = OpenStorage()) storage.Delete(id + ".json");
            }
        }

        private (TuneInDiagnosticPack Pack, byte[] Bytes)[] Prune(TuneInDiagnosticStorage storage,
            out int unreadable, bool saving, int incomingBytes, out bool hasStoredPacks)
        {
            unreadable = 0;
            var now = clock();
            var readable = new System.Collections.Generic.List<(TuneInDiagnosticPack Pack, byte[] Bytes)>();
            var opaque = new System.Collections.Generic.List<(long Bytes, bool SizeKnown)>();
            var paths = Paths(storage);
            hasStoredPacks = paths.Length != 0;
            foreach (var name in paths)
            {
                if (TryReadPack(storage, name, out var entry, out var length, out var sizeKnown))
                    readable.Add(entry);
                else
                {
                    unreadable++;
                    opaque.Add((length, sizeKnown));
                }
            }

            var kept = new System.Collections.Generic.List<(TuneInDiagnosticPack Pack, byte[] Bytes)>();
            foreach (var entry in readable)
            {
                if (now - entry.Pack.CapturedUtc >= TimeSpan.FromDays(RetentionDays))
                    storage.Delete(entry.Pack.Id + ".json");
                else kept.Add(entry);
            }

            if (saving)
            {
                if (opaque.Any(e => !e.SizeKnown))
                    throw new InvalidDataException("Storage limits cannot be verified because one or more saved entries could not be inspected. Use Delete all packs or remove the inaccessible entry before capturing.");
                if (opaque.Any(e => e.Bytes > MaximumPackBytes))
                    throw new InvalidDataException("An unreadable saved entry exceeds the per-pack size limit. Use Delete all packs or remove the oversized entry before capturing.");
                var opaqueBytes = opaque.Sum(e => e.Bytes);
                if (opaque.Count > MaximumPacks || opaqueBytes > MaximumTotalBytes)
                    throw new InvalidDataException("Unreadable saved entries already exceed the diagnostic storage limits. Use Delete all packs or remove old entries before capturing.");
                var count = opaque.Count + kept.Count + 1;
                var total = opaqueBytes + kept.Sum(e => (long)e.Bytes.Length) + incomingBytes;
                foreach (var entry in kept.OrderBy(e => e.Pack.CapturedUtc)
                    .ThenBy(e => e.Pack.Id, StringComparer.Ordinal).ToArray())
                {
                    if (count <= MaximumPacks && total <= MaximumTotalBytes) break;
                    storage.Delete(entry.Pack.Id + ".json");
                    kept.Remove(entry);
                    count--;
                    total -= entry.Bytes.Length;
                }
                if (count > MaximumPacks || total > MaximumTotalBytes)
                    throw new InvalidDataException("The diagnostic storage limits cannot be met without removing unreadable saved entries. Use Delete all packs or remove old entries before capturing.");
            }
            else if (opaque.Count == 0)
            {
                var count = 0;
                long total = 0;
                var withinQuota = new System.Collections.Generic.List<(TuneInDiagnosticPack Pack, byte[] Bytes)>();
                foreach (var entry in kept.OrderByDescending(e => e.Pack.CapturedUtc)
                    .ThenBy(e => e.Pack.Id, StringComparer.Ordinal))
                {
                    if (count >= MaximumPacks || total + entry.Bytes.Length > MaximumTotalBytes)
                        storage.Delete(entry.Pack.Id + ".json");
                    else
                    {
                        withinQuota.Add(entry);
                        count++;
                        total += entry.Bytes.Length;
                    }
                }
                kept = withinQuota;
            }
            return kept.OrderByDescending(e => e.Pack.CapturedUtc).ToArray();
        }

        private static bool TryReadPack(TuneInDiagnosticStorage storage, string name,
            out (TuneInDiagnosticPack Pack, byte[] Bytes) entry, out long length, out bool sizeKnown)
        {
            entry = default;
            length = 0;
            sizeKnown = false;
            try
            {
                var metadata = storage.Inspect(name);
                length = metadata.Length;
                sizeKnown = metadata.LengthKnown;
                if (!metadata.IsRegular || !metadata.IsPrivate || !metadata.LengthKnown || metadata.Length > MaximumPackBytes)
                    return false;
                using (var stream = storage.OpenRead(name, metadata, out length))
                {
                    sizeKnown = true;
                    if (length > MaximumPackBytes) return false;
                    var bytes = ReadBounded(stream);
                    if (bytes.Length != length) throw new InvalidDataException("The diagnostic pack changed while being read.");
                    var pack = TuneInDiagnosticFormat.Deserialize<TuneInDiagnosticPack>(bytes);
                    Validate(pack);
                    if (pack.Id != Path.GetFileNameWithoutExtension(name)
                        || !bytes.SequenceEqual(TuneInDiagnosticFormat.Serialize(pack)))
                        return false;
                    entry = (pack, bytes);
                    return true;
                }
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException
                || error is SecurityException || error is SerializationException || error is XmlException
                || error is ArgumentException || error is FormatException)
            {
                return false;
            }
        }

        private static string[] Paths(TuneInDiagnosticStorage storage)
        {
            var paths = storage.EnumerateNames(".json");
            if (paths.Length > 64) throw new InvalidDataException("Too many diagnostic files. Remove old diagnostic files before continuing.");
            return paths;
        }

        private static byte[] ReadBounded(Stream file)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int read;
                while ((read = file.Read(buffer, 0, Math.Min(buffer.Length, MaximumPackBytes + 1 - (int)output.Length))) != 0)
                {
                    output.Write(buffer, 0, read);
                    if (output.Length > MaximumPackBytes) throw new InvalidDataException("A saved diagnostic pack exceeds its size limit.");
                }
                return output.ToArray();
            }
        }

        private TuneInDiagnosticStorage OpenStorage() => TuneInDiagnosticStorage.Open(directory);

        private void CleanupTemporaryFiles(TuneInDiagnosticStorage storage)
        {
            var temporary = storage.EnumerateNames(".tmp");
            if (temporary.Length > 64)
                throw new InvalidDataException("Too many interrupted diagnostic captures. Remove old temporary files before continuing.");
            foreach (var name in temporary)
            {
                storage.Delete(name);
            }
        }

        private static void ValidateId(string id)
        {
            if (id == null || !Guid.TryParseExact(id, "N", out var guid) || guid.ToString("N") != id)
                throw new ArgumentException("Select a valid diagnostic pack.");
        }

        private static TuneInDiagnosticPackInfo Info(TuneInDiagnosticPack pack, byte[] bytes) => new TuneInDiagnosticPackInfo
        {
            Id = pack.Id, Revision = TuneInDiagnosticFormat.Revision(bytes), CapturedUtc = pack.CapturedUtc,
            Category = pack.SchemaVersion == 1 ? pack.Refresh.Category : pack.Operation.Scope,
            State = pack.SchemaVersion == 1 ? pack.Refresh.State : pack.Operation.State,
            Bytes = bytes.Length, Scope = pack.SchemaVersion == 1 ? "catalog" : pack.Operation.Scope,
            PublicNavigationIncluded = pack.PublicNavigationIncluded
        };

        private static TuneInDiagnosticPreview Preview(TuneInDiagnosticPack pack, byte[] bytes)
        {
            var info = Info(pack, bytes);
            return new TuneInDiagnosticPreview
            {
                Id = info.Id, Revision = info.Revision, CapturedUtc = info.CapturedUtc, Category = info.Category,
                State = info.State, Bytes = info.Bytes, Scope = info.Scope, PublicNavigationIncluded = info.PublicNavigationIncluded,
                PreviewText = Encoding.UTF8.GetString(bytes), FileName = "TuneIn-diagnostics-" + info.Id + ".json"
            };
        }

        private static void Validate(TuneInDiagnosticPack pack)
        {
            if (pack == null) throw new InvalidDataException("Invalid diagnostic pack.");
            ValidateId(pack.Id);
            if (pack.SchemaVersion == 2)
            {
                var operation = pack.Operation;
                if (pack.CapturedUtc == default || !Version.TryParse(pack.PluginVersion, out _)
                    || pack.EmbyVersion != null && !Version.TryParse(pack.EmbyVersion, out _)
                    || pack.Refresh != null || pack.Settings != null || pack.Counts != null || pack.Reasons != null
                    || pack.Examples != null || pack.PublicNavigationIncluded || pack.OmittedExamples != 0
                    || pack.OmittedNavigationFields != 0 || pack.Truncated || operation == null
                    || !TuneInOperationDiagnostics.ValidScope(operation.Scope)
                    || operation.StartedUtc.Kind != DateTimeKind.Utc || operation.StartedUtc == default
                    || operation.StartedUtc > pack.CapturedUtc.AddMinutes(5)
                    || !new[] { "stopped", "interrupted", "limit" }.Contains(operation.State)
                    || operation.Events == null || operation.Events.Length > TuneInOperationDiagnostics.MaximumEvents
                    || operation.Events.Any(item => item == null || !TuneInOperationDiagnostics.ValidEvent(
                        operation.Scope, item.Stage, item.Outcome, item.ElapsedMilliseconds, item.ItemCount)))
                    throw new InvalidDataException("Invalid operation diagnostic pack.");
                return;
            }
            var run = pack.Refresh;
            if (pack.SchemaVersion != 1 || pack.Operation != null || pack.CapturedUtc == default || !Version.TryParse(pack.PluginVersion, out _)
                || pack.EmbyVersion != null && !Version.TryParse(pack.EmbyVersion, out _)
                || run == null || !Guid.TryParseExact(run.RunId, "N", out _)
                || run.Category != TuneInDiagnosticFormat.Category(run.Category)
                || run.CurrentCategory != TuneInDiagnosticFormat.Category(run.CurrentCategory)
                || run.State != TuneInDiagnosticFormat.State(run.State)
                || !new[] { "discovery", "import", "preparing_or_recovering", "finished" }.Contains(run.Phase)
                || run.ErrorCode != TuneInDiagnosticFormat.Error(run.ErrorCode)
                || run.EmbyHttpExceptionCount < 0
                || run.EmbyHttpExceptionCount == 0 && (run.EmbyHttpIsTimedOut.HasValue || run.EmbyHttpStatusCode.HasValue)
                || run.EmbyHttpExceptionCount > 0 && !run.EmbyHttpIsTimedOut.HasValue
                || run.EmbyHttpStatusCode.HasValue && (run.EmbyHttpStatusCode < 100 || run.EmbyHttpStatusCode > 599)
                || pack.Settings == null || pack.Counts == null || pack.Reasons == null || pack.Reasons.Length > 40
                || pack.Examples == null || pack.Examples.Length > TuneInDiagnosticCollector.MaximumExamples
                || !pack.PublicNavigationIncluded && pack.Examples.Length != 0)
                throw new InvalidDataException("Invalid diagnostic pack fields.");
            foreach (var reason in pack.Reasons)
                if (reason == null || !ValidReason(reason.Category, reason.Code) || reason.Count < 1)
                    throw new InvalidDataException("Invalid diagnostic reason.");
            foreach (var example in pack.Examples)
                if (example == null || !ValidReason(example.Category, example.Code) || example.Category == "presets"
                    || example.Code == "station_url_rejected" || !ValidNavigation(example.Source) || !ValidNavigation(example.Target)
                    || example.FilterShape != null && !Regex.IsMatch(example.FilterShape, @"\A(?:L[0-9]{1,2}|N[0-9]{1,2}|[:~#,*?\-]){0,80}\z"))
                    throw new InvalidDataException("Invalid diagnostic example.");
        }

        private static bool ValidReason(string category, string code) => category == TuneInDiagnosticFormat.Category(category)
            && new[] { "station_url_rejected", "unsupported_filter", "pagination_scope_escape", "catalog_link_rejected" }.Contains(code);
        private static bool ValidNavigation(string text) => text == null || text.Length <= 512
            && TuneInDiagnosticFormat.Navigation("https://opml.radiotime.com" + text, out var omitted, out _) == text && omitted == 0;
    }
}
