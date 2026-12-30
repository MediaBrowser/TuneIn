using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller;
using System.Reflection;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    [CollectionDefinition("Operation diagnostics globals", DisableParallelization = true)]
    public sealed class OperationDiagnosticsGlobals { }

    [Collection("Operation diagnostics globals")]
    public sealed class OperationInstrumentationTests
    {
        [Fact]
        public async Task LibraryArtworkUpdateRecordsItsOutcome()
        {
            var root = Path.Combine(Path.GetTempPath(), "tunein-instrumentation-" + Guid.NewGuid().ToString("N"));
            var recordings = new TuneInOperationDiagnostics(root);
            var previous = TuneInDiagnosticsService.SharedOperations;
            try
            {
                var library = DispatchProxy.Create<ILibraryManager, LibraryArtworkTests.LibraryProxy>();
                ((LibraryArtworkTests.LibraryProxy)library).Identity = new Channel { InternalId = 10, Name = "TuneIn" };
                var host = DispatchProxy.Create<IServerApplicationHost, LibraryArtworkTests.HostProxy>();
                var channel = new TuneInChannel(new TuneInDirectory(() => new Configuration.PluginConfiguration(), (_, __) => throw new Exception()),
                    serverHost: host, library: library);
                recordings.Start("artwork");
                TuneInDiagnosticsService.SharedOperations = recordings;
                Assert.True(channel.UpdateLibraryArtwork(CancellationToken.None));
                await recordings.Dispatch(() => { recordings.Stop("artwork"); return true; });
                var recording = Assert.Single(recordings.Status());
                Assert.Equal(new[] { "started", "completed" }, recording.Events.Select(item => item.Outcome));
                Assert.All(recording.Events, item => Assert.Equal("library_update", item.Stage));
            }
            finally
            {
                TuneInDiagnosticsService.SharedOperations = previous;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task ArtworkFailureRecordsOnlyAllowlistedStagesAndCannotBeChangedByBadInstrumentation()
        {
            var root = Path.Combine(Path.GetTempPath(), "tunein-instrumentation-" + Guid.NewGuid().ToString("N"));
            var recordings = new TuneInOperationDiagnostics(root);
            var previous = TuneInDiagnosticsService.SharedOperations;
            try
            {
                recordings.Start("artwork");
                TuneInDiagnosticsService.SharedOperations = recordings;
                var channel = new TuneInChannel((TuneInDirectory)null);
                Assert.Throws<InvalidOperationException>(() => channel.UpdateCategoryArtwork("private-path", CancellationToken.None));
                TuneInDiagnosticsService.RecordOperation("artwork", "private-path", "failed", 0);
                await recordings.Dispatch(() => { recordings.Stop("artwork"); return true; });
                var recording = Assert.Single(recordings.Status());
                Assert.Equal(new[] { "started", "failed" }, recording.Events.Select(item => item.Outcome));
                Assert.All(recording.Events, item => Assert.Equal("library_update", item.Stage));
                Assert.NotNull(recordings.Error);
                Assert.DoesNotContain("private-path", File.ReadAllText(Assert.Single(Directory.GetFiles(root))));
            }
            finally
            {
                TuneInDiagnosticsService.SharedOperations = previous;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
