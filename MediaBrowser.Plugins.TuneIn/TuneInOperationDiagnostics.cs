using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Plugins.TuneIn
{
    [DataContract]
    public sealed class TuneInOperationEvent
    {
        [DataMember(Order = 0)] public string Stage { get; set; }
        [DataMember(Order = 1)] public string Outcome { get; set; }
        [DataMember(Order = 2)] public int ElapsedMilliseconds { get; set; }
        [DataMember(Order = 3, EmitDefaultValue = false)] public int? ItemCount { get; set; }
    }

    [DataContract]
    public sealed class TuneInOperationRecording
    {
        [DataMember(Order = 0)] public string Scope { get; set; }
        [DataMember(Order = 1)] public DateTime StartedUtc { get; set; }
        [DataMember(Order = 2)] public string State { get; set; }
        [DataMember(Order = 3)] public TuneInOperationEvent[] Events { get; set; }
    }

    internal sealed class TuneInOperationDiagnostics
    {
        internal const int MaximumEvents = 100;
        internal const int MaximumBytes = 32768;
        internal static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(30);
        internal static readonly TimeSpan Retention = TimeSpan.FromHours(24);
        private static readonly string[] Scopes = { "artwork", "playback", "dashboard" };
        private static readonly string[] Outcomes = { "started", "completed", "failed", "cancelled" };
        private readonly object gate = new object();
        private readonly string directory;
        private readonly Func<DateTime> clock;
        private readonly Dictionary<string, ActiveRecording> active = new Dictionary<string, ActiveRecording>(StringComparer.Ordinal);
        private readonly object dispatchGate = new object();
        private Task dispatch = Task.CompletedTask;
        private readonly Dictionary<string, int> queuedEvents = new Dictionary<string, int>(StringComparer.Ordinal);
        private int activeMask;
        private int queuedActions;
        private readonly HashSet<string> overflowing = new HashSet<string>(StringComparer.Ordinal);
        private string error;

        private sealed class ActiveRecording
        {
            internal string Name;
            internal DateTime Started;
            internal int Count;
            internal FileStream Stream;
            internal Timer Timer;
        }

        internal TuneInOperationDiagnostics(string directory, Func<DateTime> clock = null)
        {
            this.directory = Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory)));
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        internal static bool ValidScope(string scope) => Scopes.Contains(scope);

        internal static bool ValidEvent(string scope, string stage, string outcome, int elapsed, int? count = null) =>
            ValidScope(scope) && Outcomes.Contains(outcome) && elapsed >= 0 && elapsed <= 3600000
            && (stage == "images" ? scope == "artwork" && count.HasValue && count >= 0 && count <= TuneInUploadManifest.MaxImages : !count.HasValue)
            && (scope == "artwork" && new[] { "upload", "validation", "scan", "installation", "images", "library_update" }.Contains(stage)
                || scope == "playback" && new[] { "resolution", "open", "format_mp3", "format_aac", "format_other" }.Contains(stage)
                || scope == "dashboard" && new[] { "settings_save", "refresh" }.Contains(stage));

        internal TuneInOperationRecording[] Status()
        {
            lock (gate)
            {
                StopExpired();
                return ReadAll().Select(item => item.Recording).ToArray();
            }
        }

        internal TuneInOperationRecording Start(string scope)
        {
            if (!ValidScope(scope)) throw new ArgumentException("Select a valid diagnostic scope.");
            lock (gate)
            {
                StopExpired();
                if (active.ContainsKey(scope)) throw new InvalidOperationException("This diagnostic recording is already running.");
                var existing = ReadAll();
                using (var storage = TuneInDiagnosticStorage.Open(directory))
                {
                    foreach (var item in existing.Where(item => item.Recording.Scope == scope))
                        storage.Delete(item.Name);
                    var name = Guid.NewGuid().ToString("N") + ".tmp";
                    var stream = storage.CreateNew(name);
                    try
                    {
                        var started = clock();
                        Write(stream, scope + "|" + started.ToString("O", CultureInfo.InvariantCulture) + "\n");
                        var recording = new ActiveRecording { Name = name, Started = started, Stream = stream };
                        active.Add(scope, recording);
                        Volatile.Write(ref activeMask, activeMask | ScopeBit(scope));
                        recording.Timer = new Timer(_ => Expire(scope, recording), null, MaximumDuration, Timeout.InfiniteTimeSpan);
                        stream = null;
                        error = null;
                        return new TuneInOperationRecording { Scope = scope, StartedUtc = started, State = "recording", Events = Array.Empty<TuneInOperationEvent>() };
                    }
                    finally
                    {
                        if (stream != null) { stream.Dispose(); storage.Delete(name); }
                    }
                }
            }
        }

        internal void Stop(string scope)
        {
            if (!ValidScope(scope)) throw new ArgumentException("Select a valid diagnostic scope.");
            lock (gate)
            {
                if (!active.TryGetValue(scope, out var item))
                    throw new InvalidOperationException("This diagnostic recording is not running.");
                Finish(scope, item, "stopped");
            }
        }

        internal void Delete(string scope)
        {
            if (!ValidScope(scope)) throw new ArgumentException("Select a valid diagnostic scope.");
            lock (gate)
            {
                if (active.ContainsKey(scope)) throw new InvalidOperationException("Stop the recording before deleting it.");
                var matching = ReadAll().Where(item => item.Recording.Scope == scope).ToArray();
                if (matching.Length == 0) throw new InvalidOperationException("The recording is no longer available.");
                using (var storage = TuneInDiagnosticStorage.Open(directory))
                    foreach (var item in matching) storage.Delete(item.Name);
            }
        }

        internal void DeleteAll()
        {
            lock (gate)
            {
                foreach (var pair in active.ToArray()) Finish(pair.Key, pair.Value, "stopped");
                using (var storage = TuneInDiagnosticStorage.Open(directory))
                {
                    var names = storage.EnumerateNames(".tmp");
                    if (names.Length > 64) throw new InvalidDataException("Too many diagnostic recording files.");
                    foreach (var name in names) storage.Delete(name);
                }
                error = null;
            }
        }

        internal void Record(string scope, string stage, string outcome, int elapsed, int? count = null)
        {
            if (!ValidEvent(scope, stage, outcome, elapsed, count)) throw new ArgumentException("Invalid diagnostic event.");
            lock (gate)
            {
                if (!active.TryGetValue(scope, out var item)) return;
                try
                {
                    if (clock() - item.Started >= MaximumDuration || item.Count >= MaximumEvents)
                    {
                        Finish(scope, item, "limit");
                        return;
                    }

                    Write(item.Stream, stage + "|" + outcome + "|" + elapsed.ToString(CultureInfo.InvariantCulture)
                        + (count.HasValue ? "|" + count.Value.ToString(CultureInfo.InvariantCulture) : "") + "\n");
                    item.Count++;
                    if (item.Count >= MaximumEvents) Finish(scope, item, "limit");
                }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is SecurityException)
                {
                    error = "Recording stopped because private diagnostic storage could not be written.";
                    active.Remove(scope);
                    Volatile.Write(ref activeMask, activeMask & ~ScopeBit(scope));
                    item.Timer?.Dispose();
                    try { item.Stream.Dispose(); }
                    catch (Exception disposeFailure) when (disposeFailure is IOException || disposeFailure is UnauthorizedAccessException || disposeFailure is SecurityException) { }
                }
            }
        }

        internal bool EnqueueEvent(string scope, string stage, string outcome, int elapsed, int? count = null)
        {
            if (!ValidEvent(scope, stage, outcome, elapsed, count)) throw new ArgumentException("Invalid diagnostic event.");
            if ((Volatile.Read(ref activeMask) & ScopeBit(scope)) == 0) return false;
            lock (dispatchGate)
            {
                if (overflowing.Contains(scope)) return false;
                queuedEvents.TryGetValue(scope, out var pending);
                if (pending >= MaximumEvents)
                {
                    overflowing.Add(scope);
                    dispatch = dispatch.ContinueWith(_ =>
                    {
                        lock (gate)
                        {
                            if (active.TryGetValue(scope, out var item))
                            {
                                try { Finish(scope, item, "limit"); }
                                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is SecurityException)
                                {
                                    error = "Recording stopped because private diagnostic storage could not be written.";
                                }
                            }
                        }
                        lock (dispatchGate) overflowing.Remove(scope);
                    }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    return false;
                }
                queuedEvents[scope] = pending + 1;
                dispatch = dispatch.ContinueWith(_ =>
                {
                    try { Record(scope, stage, outcome, elapsed, count); }
                    finally { lock (dispatchGate) queuedEvents[scope]--; }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return true;
            }
        }

        internal Task<T> Dispatch<T>(Func<T> operation)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (dispatchGate)
            {
                if (queuedActions >= 16)
                {
                    result.SetException(new InvalidOperationException("Too many diagnostic recording operations are pending."));
                    return result.Task;
                }
                queuedActions++;
                dispatch = dispatch.ContinueWith(_ =>
                {
                    T value = default;
                    Exception failure = null;
                    try { value = operation(); }
                    catch (Exception error) { failure = error; }
                    finally { lock (dispatchGate) queuedActions--; }
                    if (failure == null) result.SetResult(value);
                    else result.SetException(failure);
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
            return result.Task;
        }

        internal string Error { get { lock (gate) return error; } }

        internal void ReportInstrumentationError() =>
            Volatile.Write(ref error, "A diagnostic event was rejected.");

        private void StopExpired()
        {
            foreach (var pair in active.ToArray())
                if (clock() - pair.Value.Started >= MaximumDuration) Finish(pair.Key, pair.Value, "limit");
        }

        private void Expire(string scope, ActiveRecording expected)
        {
            lock (gate)
            {
                if (!active.TryGetValue(scope, out var current) || current != expected) return;
                try { Finish(scope, current, "limit"); }
                catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is SecurityException)
                {
                    error = "Recording stopped because private diagnostic storage could not be written.";
                }
            }
        }

        private void Finish(string scope, ActiveRecording item, string reason)
        {
            try { Write(item.Stream, "stop|" + reason + "\n"); }
            finally
            {
                active.Remove(scope);
                Volatile.Write(ref activeMask, activeMask & ~ScopeBit(scope));
                item.Timer?.Dispose();
                item.Stream.Dispose();
            }
        }

        private static int ScopeBit(string scope) => scope == "artwork" ? 1 : scope == "playback" ? 2 : 4;

        private static void Write(FileStream stream, string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line);
            if (stream.Position + bytes.Length > MaximumBytes) throw new IOException("Diagnostic recording size limit reached.");
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }

        private (string Name, TuneInOperationRecording Recording)[] ReadAll()
        {
            using (var storage = TuneInDiagnosticStorage.Open(directory))
            {
                var names = storage.EnumerateNames(".tmp");
                if (names.Length > Scopes.Length) throw new IOException("Diagnostic recording storage contains too many entries.");
                var result = new List<(string, TuneInOperationRecording)>();
                foreach (var name in names)
                {
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out _))
                        throw new InvalidDataException("A diagnostic recording has an invalid name.");
                    var metadata = storage.Inspect(name);
                    if (!metadata.IsRegular || !metadata.IsPrivate || !metadata.LengthKnown || metadata.Length > MaximumBytes)
                        throw new IOException("A diagnostic recording could not be safely read.");
                    if (metadata.Length == 0 && !active.Values.Any(item => item.Name == name))
                    {
                        storage.Delete(name);
                        continue;
                    }
                    string text;
                    using (var stream = storage.OpenRead(name, metadata, out var length))
                    {
                        if (length > MaximumBytes) throw new IOException("A diagnostic recording exceeds its size limit.");
                        using (var output = new MemoryStream())
                        {
                            var buffer = new byte[4096];
                            int count;
                            while ((count = stream.Read(buffer, 0, Math.Min(buffer.Length, MaximumBytes + 1 - (int)output.Length))) != 0)
                            {
                                output.Write(buffer, 0, count);
                                if (output.Length > MaximumBytes) throw new IOException("A diagnostic recording exceeds its size limit.");
                            }
                            if (output.Length != length) throw new IOException("A diagnostic recording changed while being read.");
                            text = new UTF8Encoding(false, true).GetString(output.ToArray());
                        }
                    }
                    var lines = text.Split('\n');
                    var header = lines[0].Split('|');
                    if (header.Length != 2 || !ValidScope(header[0])
                        || !DateTime.TryParseExact(header[1], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var started)
                        || started.Kind != DateTimeKind.Utc)
                        throw new InvalidDataException("A diagnostic recording is invalid.");
                    if (clock() - started >= Retention)
                    {
                        if (!active.ContainsKey(header[0])) storage.Delete(name);
                        continue;
                    }
                    var events = new List<TuneInOperationEvent>();
                    var state = active.TryGetValue(header[0], out var current) && current.Name == name ? "recording" : "interrupted";
                    var stopped = false;
                    for (var index = 1; index < lines.Length; index++)
                    {
                        if (lines[index].Length == 0) continue;
                        if (index == lines.Length - 1 && !text.EndsWith("\n", StringComparison.Ordinal) && state == "interrupted") break;
                        var fields = lines[index].Split('|');
                        if (!stopped && fields.Length == 2 && fields[0] == "stop" && new[] { "stopped", "limit" }.Contains(fields[1]))
                        { state = fields[1]; stopped = true; continue; }
                        int? count = null;
                        if (fields.Length == 4 && int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                            count = parsed;
                        if ((fields.Length != 3 && (fields.Length != 4 || !count.HasValue))
                            || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var elapsed)
                            || stopped || !ValidEvent(header[0], fields[0], fields[1], elapsed, count) || events.Count >= MaximumEvents)
                            throw new InvalidDataException("A diagnostic recording is invalid.");
                        events.Add(new TuneInOperationEvent { Stage = fields[0], Outcome = fields[1], ElapsedMilliseconds = elapsed, ItemCount = count });
                    }
                    if (state != "recording" && started > clock().AddMinutes(5)) state = "clock_error";
                    result.Add((name, new TuneInOperationRecording { Scope = header[0], StartedUtc = started, State = state, Events = events.ToArray() }));
                }
                if (result.GroupBy(item => item.Item2.Scope).Any(group => group.Count() > 1))
                    throw new InvalidDataException("Diagnostic recordings have duplicate scopes.");
                return result.ToArray();
            }
        }
    }
}
