using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public sealed class OperationDiagnosticsTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "tunein-operation-diagnostics-" + Guid.NewGuid().ToString("N"));
        private DateTime now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void RecordingRejectsUnapprovedValuesAndSurvivesRestart()
        {
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            diagnostics.Start("artwork");
            diagnostics.Record("artwork", "validation", "completed", 42);
            diagnostics.Record("artwork", "images", "completed", 0, 3);
            Assert.Throws<ArgumentException>(() => diagnostics.Record("artwork", "private-path", "failed", 1));
            Assert.Throws<ArgumentException>(() => diagnostics.Record("artwork", "open", "completed", 1));
            Assert.Throws<ArgumentException>(() => diagnostics.Record("artwork", "images", "completed", 0, 20001));
            Assert.Throws<ArgumentException>(() => diagnostics.Record("artwork", "validation", "completed", 0, 3));
            var recovered = Assert.Single(new TuneInOperationDiagnostics(root, () => now).Status());
            Assert.Equal("interrupted", recovered.State);
            Assert.Equal("validation", recovered.Events[0].Stage);
            Assert.Equal(3, recovered.Events[1].ItemCount);
            diagnostics.Stop("artwork");
            Assert.Equal("stopped", Assert.Single(diagnostics.Status()).State);
            Assert.DoesNotContain("private-path", File.ReadAllText(Assert.Single(Directory.GetFiles(root))));
            diagnostics.Delete("artwork");
            Assert.Empty(diagnostics.Status());
        }

        [Fact]
        public void RecordingStopsAtEventAndTimeLimitsAndExpires()
        {
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            diagnostics.Start("playback");
            for (var index = 0; index <= TuneInOperationDiagnostics.MaximumEvents; index++)
                diagnostics.Record("playback", "open", "completed", 1);
            var limited = Assert.Single(diagnostics.Status());
            Assert.Equal("limit", limited.State);
            Assert.Equal(TuneInOperationDiagnostics.MaximumEvents, limited.Events.Length);
            diagnostics.Start("dashboard");
            now += TuneInOperationDiagnostics.MaximumDuration;
            Assert.Equal("limit", diagnostics.Status().Single(recording => recording.Scope == "dashboard").State);
            now += TuneInOperationDiagnostics.Retention;
            Assert.Empty(diagnostics.Status());
        }

        [Fact]
        public void IncompleteFinalEventIsNotRecoveredAsData()
        {
            using (var storage = TuneInDiagnosticStorage.Open(root))
            using (var stream = storage.CreateNew(Guid.NewGuid().ToString("N") + ".tmp"))
            {
                var bytes = Encoding.UTF8.GetBytes("playback|" + now.ToString("O") + "\nopen|completed|5\nprivate-incomplete");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            var recovered = Assert.Single(new TuneInOperationDiagnostics(root, () => now).Status());
            Assert.Equal("interrupted", recovered.State);
            Assert.Equal("open", Assert.Single(recovered.Events).Stage);
        }

        [Fact]
        public void InvalidPersistedEventsAreRejected()
        {
            using (var storage = TuneInDiagnosticStorage.Open(root))
            using (var stream = storage.CreateNew(Guid.NewGuid().ToString("N") + ".tmp"))
            {
                var bytes = Encoding.UTF8.GetBytes("artwork|" + now.ToString("O") + "\nprivate-path|failed|1\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            Assert.Throws<InvalidDataException>(() => diagnostics.Status());
            diagnostics.DeleteAll();
            Assert.Empty(diagnostics.Status());
        }

        [Fact]
        public void EmptyCrashFileIsRemovedAndFutureDatedRecordingCanBeDeleted()
        {
            using (var storage = TuneInDiagnosticStorage.Open(root))
            using (storage.CreateNew(Guid.NewGuid().ToString("N") + ".tmp")) { }
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            Assert.Empty(diagnostics.Status());
            diagnostics.Start("artwork");
            diagnostics.Stop("artwork");
            now = now.AddHours(-1);
            Assert.Equal("clock_error", Assert.Single(diagnostics.Status()).State);
            diagnostics.Start("dashboard");
            diagnostics.DeleteAll();
            Assert.Empty(diagnostics.Status());
        }

        [Fact]
        public void OperationPacksAreValidatedAndUseTheExistingStore()
        {
            var store = new TuneInDiagnosticStore(root, () => now);
            var pack = new TuneInDiagnosticPack
            {
                SchemaVersion = 2,
                Id = Guid.NewGuid().ToString("N"),
                CapturedUtc = now,
                PluginVersion = "1.0.0.0",
                Operation = new TuneInOperationRecording
                {
                    Scope = "playback", StartedUtc = now.AddMinutes(-1), State = "stopped",
                    Events = new[] { new TuneInOperationEvent { Stage = "open", Outcome = "failed", ElapsedMilliseconds = 3 } }
                }
            };
            var preview = store.Save(pack);
            Assert.Equal("playback", preview.Scope);
            Assert.Equal(preview.PreviewText, store.Read(preview.Id).PreviewText);
            pack.Id = Guid.NewGuid().ToString("N");
            pack.Operation.Events[0].Stage = "private-url";
            Assert.Throws<InvalidDataException>(() => store.Save(pack));
            pack.Operation.Events[0].Stage = "open";
            pack.Operation.State = "recording";
            Assert.Throws<InvalidDataException>(() => store.Save(pack));
            pack.Operation.State = "stopped";
            pack.Examples = Array.Empty<TuneInDiagnosticExample>();
            Assert.Throws<InvalidDataException>(() => store.Save(pack));
        }

        [Fact]
        public async Task QueuedEventsCompleteBeforeStop()
        {
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            await diagnostics.Dispatch(() => diagnostics.Start("playback"));
            diagnostics.EnqueueEvent("playback", "resolution", "started", 0);
            diagnostics.EnqueueEvent("playback", "resolution", "completed", 42);
            await diagnostics.Dispatch(() => { diagnostics.Stop("playback"); return true; });
            var recording = Assert.Single(await diagnostics.Dispatch(() => diagnostics.Status()));
            Assert.Equal(new[] { "started", "completed" }, recording.Events.Select(item => item.Outcome));
            Assert.Equal("stopped", recording.State);
        }

        [Fact]
        public async Task QueueLimitsAreIsolatedByScope()
        {
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            diagnostics.Start("artwork");
            diagnostics.Start("playback");
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var blocked = diagnostics.Dispatch(() => { entered.Set(); release.Wait(); return true; });
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                for (var index = 0; index <= TuneInOperationDiagnostics.MaximumEvents; index++)
                    diagnostics.EnqueueEvent("artwork", "upload", "started", 0);
                Assert.True(diagnostics.EnqueueEvent("playback", "open", "started", 0));
            }
            finally { release.Set(); }
            await blocked;
            var status = await diagnostics.Dispatch(() => diagnostics.Status());
            Assert.Equal("limit", status.Single(item => item.Scope == "artwork").State);
            Assert.Equal("recording", status.Single(item => item.Scope == "playback").State);
            Assert.Single(status.Single(item => item.Scope == "playback").Events);
            diagnostics.Stop("playback");
        }

        [Fact]
        public async Task AdministrativeQueueHasABoundedBacklog()
        {
            var diagnostics = new TuneInOperationDiagnostics(root, () => now);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var blocked = diagnostics.Dispatch(() => { entered.Set(); release.Wait(); return 0; });
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
                var pending = Enumerable.Range(0, 15).Select(index => diagnostics.Dispatch(() => index)).ToArray();
                await Assert.ThrowsAsync<InvalidOperationException>(() => diagnostics.Dispatch(() => 99));
                release.Set();
                await Task.WhenAll(pending);
            }
            finally { release.Set(); }
            await blocked;
        }

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
