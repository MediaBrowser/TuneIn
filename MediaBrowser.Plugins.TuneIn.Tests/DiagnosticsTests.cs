using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Channels;
using MediaBrowser.Model.Services;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public sealed class DiagnosticsTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "tunein-diagnostics-" + Guid.NewGuid().ToString("N"));
        private DateTime now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        private TuneInDiagnosticStore Store => new TuneInDiagnosticStore(root, () => now);
        private static PluginConfiguration Configuration() => new PluginConfiguration
        {
            SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true,
            Username = "private-user-name", LatLon = "12.345,67.890", NavigationSecret = "private-signing-secret",
            LocalCities = { new CatalogSelection { Id = "r999", Name = "private-city-name" } }
        };
        private static TuneInDiagnosticCollector Collector()
        {
            var collector = new TuneInDiagnosticCollector();
            collector.Begin(Configuration());
            return collector;
        }
        private TuneInDiagnosticPack Pack(TuneInDiagnosticCollector collector = null, bool navigation = false)
        {
            collector = collector ?? Collector();
            var status = new TuneInRefreshStatus
            {
                State = "Partial", Category = "location", StartedUtc = now.AddMinutes(-1), FinishedUtc = now,
                Phase = "private-folder-path", ActiveRequest = "private-request", SkippedBrowseLinkDetails = "private-log",
                ErrorCode = "private-exception-type", RequestsStarted = 2, SkippedBrowseLinks = 1,
                ImportProgress = new TuneInImportProgress
                {
                    StationEntriesTotal = 10, StationEntriesServed = 8,
                    PendingFolders = new[] { new TuneInImportFolderDetails { Name = "private-folder-name", Path = "private-server-path", Reference = "private-reference" } }
                }
            };
            return collector.Capture(collector.Latest(status, false).RunId, status, false, navigation, now, "4.10.2.0");
        }

        [Theory]
        [InlineData("api_token=private-token")]
        [InlineData("filter=private-token%3Dcredential")]
        [InlineData("filter=private-token%253Dcredential")]
        [InlineData("filter=private-token%25253Dcredential")]
        [InlineData("filter=private-token%00%0A")]
        [InlineData("filter=private-token&filter=s%3A~A")]
        [InlineData("filter=")]
        public void RedactionPrecedesPersistenceAndNeverCopiesUnknownValues(string tail)
        {
            var collector = Collector();
            collector.Record("location", "private-reason", "https://opml.radiotime.com/Browse.ashx?id=r123",
                "https://opml.radiotime.com/Browse.ashx?id=r124&" + tail, false);
            collector.Record("presets", "private-favorite", "https://opml.radiotime.com/Browse.ashx?id=r999",
                "https://opml.radiotime.com/Browse.ashx?c=presets&username=private-user-name", false);
            collector.Record("music", "private-error", "https://opml.radiotime.com/Browse.ashx?id=r123",
                "https://opml.radiotime.com/Browse.ashx?id=r125&sid=private-station", true);
            var preview = Store.Save(Pack(collector, true));
            Assert.DoesNotContain("private-", preview.PreviewText);
            Assert.Contains("r123", preview.PreviewText);
            Assert.DoesNotContain("r999", preview.PreviewText);
            Assert.DoesNotContain("12.345", preview.PreviewText);
            Assert.DoesNotContain("username", preview.PreviewText, StringComparison.OrdinalIgnoreCase);
            Assert.All(Directory.GetFiles(root), path => Assert.DoesNotContain("private-", File.ReadAllText(path)));
            var restored = Store.Read(preview.Id);
            Assert.Equal(preview.PreviewText, restored.PreviewText);
            Assert.Equal(preview.Revision, restored.Revision);
        }

        [Theory]
        [InlineData("https://127.0.0.1/Browse.ashx?id=r1")]
        [InlineData("https://private-host/Browse.ashx?id=r1")]
        [InlineData("https://private-user:private-password@opml.radiotime.com/Browse.ashx?id=r1")]
        [InlineData("https://opml.radiotime.com:8443/Browse.ashx?id=r1")]
        [InlineData("https://opml.radiotime.com/Tune.ashx?id=s123")]
        [InlineData("file:///private-server-path")]
        public void UntrustedAndPlaybackLinksAreNotExported(string link)
        {
            Assert.Null(TuneInDiagnosticFormat.Navigation(link, out var omitted, out var shape));
            Assert.Equal(1, omitted);
            Assert.Null(shape);
        }

        [Fact]
        public void PublicNavigationIsOptInAndUnknownFiltersExportOnlyShape()
        {
            var collector = Collector();
            collector.Record("location", "Invalid catalog link parameter: filter",
                "https://opml.radiotime.com/Browse.ashx?id=r123&filter=s%3A~A%3Acountry",
                "https://opml.radiotime.com/Browse.ashx?id=r124&filter=secret%2Fvalue&password=hidden", false);
            var safe = Pack(collector);
            Assert.Empty(safe.Examples);
            Assert.Equal(1, safe.OmittedExamples);
            Assert.Equal("unsupported_filter", Assert.Single(safe.Reasons).Code);
            var detailed = Pack(collector, true);
            var example = Assert.Single(detailed.Examples);
            Assert.Contains("s%3A~A%3Acountry", example.Source);
            Assert.Equal("L6?L5", example.FilterShape);
            Assert.DoesNotContain("secret", example.Target);
            Assert.True(detailed.OmittedNavigationFields >= 2);
            Assert.Equal("operation_failed", detailed.Refresh.ErrorCode);
            Assert.Equal("finished", detailed.Refresh.Phase);
        }

        [Fact]
        public void EmbyHttpDiagnosticsAreStructuredPrivateAndResetForEachRun()
        {
            var collector = Collector();
            var legacy = Store.Save(Pack(collector));
            Assert.DoesNotContain("EmbyHttp", legacy.PreviewText);
            collector.RecordEmbyHttpException(new IOException("private-wrapper",
                new MediaBrowser.Model.Net.HttpException("private-url-and-credentials")
                {
                    IsTimedOut = true, StatusCode = HttpStatusCode.TooManyRequests
                }));
            var captured = Pack(collector);
            Assert.Equal(1, captured.Refresh.EmbyHttpExceptionCount);
            Assert.True(captured.Refresh.EmbyHttpIsTimedOut);
            Assert.Equal(429, captured.Refresh.EmbyHttpStatusCode);
            var saved = Store.Save(captured);
            Assert.DoesNotContain("private-", saved.PreviewText);
            Assert.Equal(legacy.PreviewText, Store.Read(legacy.Id).PreviewText);
            Assert.Equal(saved.PreviewText, Store.Read(saved.Id).PreviewText);

            collector.RecordEmbyHttpException(new MediaBrowser.Model.Net.HttpException("private")
                { IsTimedOut = false, StatusCode = (HttpStatusCode)999 });
            captured = Pack(collector);
            Assert.Equal(2, captured.Refresh.EmbyHttpExceptionCount);
            Assert.False(captured.Refresh.EmbyHttpIsTimedOut);
            Assert.Null(captured.Refresh.EmbyHttpStatusCode);
            collector.Begin(Configuration());
            Assert.Equal(0, Pack(collector).Refresh.EmbyHttpExceptionCount);
        }

        [Fact]
        public void DiagnosticStoreRejectsInconsistentEmbyHttpMetadata()
        {
            var pack = Pack();
            pack.Refresh.EmbyHttpStatusCode = 429;
            Assert.Throws<InvalidDataException>(() => Store.Save(pack));
            pack.Refresh.EmbyHttpExceptionCount = 1;
            pack.Refresh.EmbyHttpIsTimedOut = true;
            pack.Refresh.EmbyHttpStatusCode = 999;
            Assert.Throws<InvalidDataException>(() => Store.Save(pack));
        }

        [Fact]
        public void LegacyPackRejectsOperationPayload()
        {
            var pack = Pack();
            pack.Operation = new TuneInOperationRecording
            {
                Scope = "private-value", Events = Array.Empty<TuneInOperationEvent>()
            };
            Assert.Throws<InvalidDataException>(() => Store.Save(pack));
        }

        [Fact]
        public async Task OperationRecordingEndpointsRequireAdminAndCaptureStoppedRecordings()
        {
            using var refresh = EmptyRefresh();
            var recordings = new TuneInOperationDiagnostics(Path.Combine(root, "recordings"), () => now);
            Store.List();
            var service = new TuneInDiagnosticsService(refresh, Store, () => "owner/repo", "4.10.2.0",
                clock: () => now, operations: recordings) { Request = Mock.Of<IRequest>() };
            Assert.Equal("Admin", typeof(ChangeTuneInDiagnosticRecording).GetCustomAttribute<AuthenticatedAttribute>().Roles);
            Assert.Equal("Admin", typeof(CaptureTuneInOperationDiagnostics).GetCustomAttribute<AuthenticatedAttribute>().Roles);
            Assert.Equal("Admin", typeof(RecordTuneInDashboardDiagnostic).GetCustomAttribute<AuthenticatedAttribute>().Roles);
            var anonymous = new TuneInDiagnosticsService(refresh, Store, () => null, "4.10.2.0", operations: recordings);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => anonymous.Post(new ChangeTuneInDiagnosticRecording()));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => anonymous.Post(new CaptureTuneInOperationDiagnostics()));
            Assert.Throws<UnauthorizedAccessException>(() => anonymous.Post(new RecordTuneInDashboardDiagnostic()));
            await service.Post(new ChangeTuneInDiagnosticRecording { Scope = "dashboard", Action = "start" });
            Assert.Throws<ArgumentException>(() => service.Post(new RecordTuneInDashboardDiagnostic
                { Stage = "private-user-input", Outcome = "failed", ElapsedMilliseconds = 1 }));
            service.Post(new RecordTuneInDashboardDiagnostic { Stage = "settings_save", Outcome = "completed", ElapsedMilliseconds = 7 });
            await service.Post(new ChangeTuneInDiagnosticRecording { Scope = "dashboard", Action = "stop" });
            var dashboard = Assert.IsType<TuneInDiagnosticPreview>(await service.Post(new CaptureTuneInOperationDiagnostics { Scope = "dashboard" }));
            Assert.Contains("\"Stage\": \"settings_save\"", dashboard.PreviewText);
            Assert.DoesNotContain("private-user-input", dashboard.PreviewText);
            await service.Post(new ChangeTuneInDiagnosticRecording { Scope = "artwork", Action = "start" });
            recordings.EnqueueEvent("artwork", "validation", "completed", 42);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.Post(new CaptureTuneInOperationDiagnostics { Scope = "artwork" }));
            await service.Post(new ChangeTuneInDiagnosticRecording { Scope = "artwork", Action = "stop" });
            var preview = Assert.IsType<TuneInDiagnosticPreview>(await service.Post(new CaptureTuneInOperationDiagnostics { Scope = "artwork" }));
            Assert.Equal("artwork", preview.Scope);
            Assert.Contains("\"Stage\": \"validation\"", preview.PreviewText);
            Assert.DoesNotContain("refresh", preview.DraftTitle);
            Assert.Equal(preview.Revision, Store.Read(preview.Id).Revision);
        }

        [Fact]
        public void CaptureIsBoundedDeduplicatedAndDoesNotMutateTheRunningCollector()
        {
            var collector = Collector();
            for (var i = 1; i <= 150; i++)
                collector.Record("location", "TuneIn pagination escaped its selected node (private-name)",
                    "https://opml.radiotime.com/Browse.ashx?id=r1",
                    "https://opml.radiotime.com/Browse.ashx?id=r" + i, false);
            var captured = Pack(collector, true);
            Assert.Equal(100, captured.Examples.Length);
            Assert.Equal(50, captured.OmittedExamples);
            Assert.Equal(150, Assert.Single(captured.Reasons).Count);
            Assert.True(captured.Truncated);
            collector.Record("location", "anything", null, null, false);
            Assert.Equal(150, Assert.Single(captured.Reasons).Count);
            var run = collector.Latest(new TuneInRefreshStatus(), true);
            collector.Begin(Configuration());
            Assert.Throws<InvalidOperationException>(() => collector.Capture(run.RunId, new TuneInRefreshStatus(), true, false, now, null));
        }

        [Fact]
        public void SavedPacksSurviveRestartAndExpireOnTheExactRetentionBoundary()
        {
            var saved = Store.Save(Pack());
            now = now.AddDays(7).AddTicks(-1);
            Assert.Equal(saved.PreviewText, Store.Read(saved.Id).PreviewText);
            now = now.AddTicks(1);
            Assert.Empty(Store.List());
            Assert.Empty(Directory.GetFiles(root));
            Assert.Throws<InvalidOperationException>(() => Store.Read(saved.Id));
        }

        [Fact]
        public void FutureDatedValidPacksRemainReviewableAndIndividuallyDeletable()
        {
            var saved = Store.Save(Pack());
            var pack = TuneInDiagnosticFormat.Deserialize<TuneInDiagnosticPack>(Encoding.UTF8.GetBytes(saved.PreviewText));
            pack.CapturedUtc = now.AddDays(30);
            var bytes = TuneInDiagnosticFormat.Serialize(pack);
            File.WriteAllBytes(Path.Combine(root, saved.Id + ".json"), bytes);

            var listed = Assert.Single(Store.List());
            Assert.Equal(pack.CapturedUtc, listed.CapturedUtc);
            var preview = Store.Read(saved.Id);
            Assert.Equal(TuneInDiagnosticFormat.Revision(bytes), preview.Revision);
            Store.Delete(saved.Id, preview.Revision, false);
            Assert.Empty(Store.List());
        }

        [Fact]
        public void NewCapturesRejectTimestampsBeyondFiveMinutesInTheFuture()
        {
            var boundary = Pack();
            boundary.CapturedUtc = now.AddMinutes(5);
            var saved = Store.Save(boundary);
            var tooFar = Pack();
            tooFar.CapturedUtc = now.AddMinutes(5).AddTicks(1);

            Assert.Throws<InvalidDataException>(() => Store.Save(tooFar));
            Assert.Equal(saved.Id, Assert.Single(Store.List()).Id);
        }

        [Fact]
        public void ClockRollbackWarnsWithoutHidingOrPreventingDeletionOfValidPacks()
        {
            var saved = Store.Save(Pack());
            now = now.AddDays(-1);
            using var refresh = EmptyRefresh();
            var service = Service(refresh);

            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Equal(saved.Id, Assert.Single(status.Packs).Id);
            Assert.Equal(1, status.FutureDatedPacks);
            Assert.Equal(0, status.UnreadablePacks);
            var preview = Store.Read(saved.Id);
            Assert.Equal(saved.Revision, preview.Revision);
            Store.Delete(saved.Id, preview.Revision, false);

            status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Empty(status.Packs);
            Assert.Equal(0, status.FutureDatedPacks);
        }

        [Fact]
        public void FutureDatedPacksShareQuotaAndEvictByCaptureTime()
        {
            var saved = new List<TuneInDiagnosticPreview>();
            for (var index = 0; index < TuneInDiagnosticStore.MaximumPacks; index++)
            {
                saved.Add(Store.Save(Pack()));
                now = now.AddSeconds(1);
            }
            now = now.AddDays(-1);
            var incoming = Store.Save(Pack());

            var packs = Store.List(out var unreadable);
            Assert.Equal(0, unreadable);
            Assert.Equal(TuneInDiagnosticStore.MaximumPacks, packs.Length);
            Assert.True(packs.Sum(pack => (long)pack.Bytes) <= TuneInDiagnosticStore.MaximumTotalBytes);
            Assert.DoesNotContain(packs, pack => pack.Id == saved[0].Id);
            Assert.All(saved.Skip(1), item => Assert.Contains(packs, pack => pack.Id == item.Id));
            Assert.Contains(packs, pack => pack.Id == incoming.Id);
            Assert.All(packs, pack => Assert.InRange(pack.Bytes, 1, TuneInDiagnosticStore.MaximumPackBytes));
        }

        [Fact]
        public void FutureDatedPacksCountTowardTotalBytesDuringCapture()
        {
            var future = Store.Save(Pack());
            now = now.AddDays(-1);
            var incoming = Pack();
            var incomingBytes = TuneInDiagnosticFormat.Serialize(incoming).Length;
            var remaining = TuneInDiagnosticStore.MaximumTotalBytes - future.Bytes - incomingBytes + 1;
            long opaqueBytes = 0;
            for (var index = 0; index < 4; index++)
            {
                var size = Math.Min(remaining, TuneInDiagnosticStore.MaximumPackBytes);
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    file.SetLength(size);
                remaining -= size;
                opaqueBytes += size;
            }
            Assert.Equal(0, remaining);
            Assert.True(opaqueBytes + future.Bytes + incomingBytes > TuneInDiagnosticStore.MaximumTotalBytes);

            var saved = Store.Save(incoming);
            var packs = Store.List(out var unreadable);
            Assert.Equal(4, unreadable);
            Assert.Equal(saved.Id, Assert.Single(packs).Id);
            Assert.True(opaqueBytes + saved.Bytes <= TuneInDiagnosticStore.MaximumTotalBytes);
            Assert.DoesNotContain(packs, pack => pack.Id == future.Id);
        }

        [Fact]
        public void TotalByteQuotaRejectsCaptureEvenWhenPackCountWouldFit()
        {
            Store.List();
            var paths = new List<string>();
            for (var index = 0; index < 4; index++)
            {
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    file.SetLength(TuneInDiagnosticStore.MaximumPackBytes);
                paths.Add(path);
            }
            Assert.Equal(TuneInDiagnosticStore.MaximumTotalBytes, paths.Sum(path => new FileInfo(path).Length));
            Assert.True(paths.Count + 1 <= TuneInDiagnosticStore.MaximumPacks);

            var error = Assert.Throws<InvalidDataException>(() => Store.Save(Pack()));
            Assert.Contains("storage limits cannot be met", error.Message);
            Assert.All(paths, path => Assert.Equal(TuneInDiagnosticStore.MaximumPackBytes, new FileInfo(path).Length));
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
            Assert.Empty(Store.List(out var unreadable));
            Assert.Equal(4, unreadable);
        }

        [Fact]
        public void WindowsSharingViolationIsIsolatedAndOtherPacksRemainAvailable()
        {
            if (!OperatingSystem.IsWindows()) return;
            var accessible = Store.Save(Pack());
            var blocked = Store.Save(Pack());
            var path = Path.Combine(root, blocked.Id + ".json");
            using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                using var refresh = EmptyRefresh();
                var status = Assert.IsType<TuneInDiagnosticsStatus>(Service(refresh).Get(new GetTuneInDiagnostics()));
                Assert.Null(status.StorageError);
                Assert.Equal(1, status.UnreadablePacks);
                Assert.Equal(accessible.Id, Assert.Single(status.Packs).Id);
                Assert.Equal(accessible.Revision, Store.Read(accessible.Id).Revision);
                var saved = Store.Save(Pack());
                Assert.Equal(2, Store.List(out var unreadable).Length);
                Assert.Equal(1, unreadable);
                Assert.Equal(saved.Revision, Store.Read(saved.Id).Revision);
            }
            Assert.Equal(3, Store.List(out var restoredUnreadable).Length);
            Assert.Equal(0, restoredUnreadable);
        }

        [Fact]
        public void LinuxDeniedReadIsIsolatedAndOtherPacksRemainAvailable()
        {
            if (!OperatingSystem.IsLinux() || Environment.UserName == "root") return;
            var accessible = Store.Save(Pack());
            var blocked = Store.Save(Pack());
            var path = Path.Combine(root, blocked.Id + ".json");
            var originalMode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.UserWrite);
            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(path));
                using var refresh = EmptyRefresh();
                var status = Assert.IsType<TuneInDiagnosticsStatus>(Service(refresh).Get(new GetTuneInDiagnostics()));
                Assert.Null(status.StorageError);
                Assert.Equal(1, status.UnreadablePacks);
                Assert.Equal(accessible.Id, Assert.Single(status.Packs).Id);
                Assert.Equal(accessible.Revision, Store.Read(accessible.Id).Revision);
                var saved = Store.Save(Pack());
                Assert.Equal(2, Store.List(out var unreadable).Length);
                Assert.Equal(1, unreadable);
                Assert.NotNull(Store.Read(saved.Id));
                Assert.Equal(UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
            finally { File.SetUnixFileMode(path, originalMode); }
            Assert.Equal(3, Store.List(out var restoredUnreadable).Length);
            Assert.Equal(0, restoredUnreadable);
        }

        [Fact]
        public void LinkedEntriesAreSkippedAndCountTowardCaptureQuotasWithoutFollowingTheirTargets()
        {
            if (!OperatingSystem.IsLinux()) return;
            var external = Path.Combine(Path.GetTempPath(), "tunein-diagnostic-external-" + Guid.NewGuid().ToString("N") + ".json");
            var linkName = Guid.NewGuid().ToString("N");
            var link = Path.Combine(root, linkName + ".json");
            File.WriteAllText(external, "external-private-data");
            try
            {
                Store.List();
                File.CreateSymbolicLink(link, external);
                var saved = new List<TuneInDiagnosticPreview>();
                for (var index = 0; index < TuneInDiagnosticStore.MaximumPacks; index++)
                    saved.Add(Store.Save(Pack()));

                var listed = Store.List(out var unreadable, out var hasStoredPacks);
                Assert.Equal(1, unreadable);
                Assert.True(hasStoredPacks);
                Assert.Equal(TuneInDiagnosticStore.MaximumPacks - 1, listed.Length);
                Assert.Contains(listed, item => item.Id == saved[saved.Count - 1].Id);
                Assert.Equal("external-private-data", File.ReadAllText(external));

                Store.Delete(null, null, true);
                Assert.False(File.Exists(link));
                Assert.Equal("external-private-data", File.ReadAllText(external));
            }
            finally
            {
                if (File.Exists(link)) File.Delete(link);
                if (File.Exists(external)) File.Delete(external);
            }
        }

        [Fact]
        public void UnreadableEntriesWithKnownSizesReservePackSlotsWhenCapturing()
        {
            Store.List();
            var old = Store.Save(Pack());
            for (var index = 0; index < TuneInDiagnosticStore.MaximumPacks - 1; index++)
                File.WriteAllText(Path.Combine(root, Guid.NewGuid().ToString("N") + ".json"), "{\"legacy\":" + index + "}");

            var saved = Store.Save(Pack());
            var listed = Store.List(out var unreadable, out var hasStoredPacks);
            Assert.Equal(4, unreadable);
            Assert.True(hasStoredPacks);
            Assert.Equal(saved.Id, Assert.Single(listed).Id);
            Assert.DoesNotContain(listed, item => item.Id == old.Id);
        }

        [Fact]
        public void LinuxStorageUsesPrivateCreateModesAndDoesNotChangeExistingDirectoryModes()
        {
            if (!OperatingSystem.IsLinux()) return;
            Store.List();
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(root));
            var saved = Store.Save(Pack());
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(Path.Combine(root, saved.Id + ".json")));

            var existing = root + "-existing";
            Directory.CreateDirectory(existing);
            var originalMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
            File.SetUnixFileMode(existing, originalMode);
            try
            {
                Assert.Throws<IOException>(() => new TuneInDiagnosticStore(existing, () => now).List());
                Assert.Equal(originalMode, File.GetUnixFileMode(existing));
            }
            finally { Directory.Delete(existing, true); }
        }

        [Theory]
        [InlineData(0xef53u)]
        [InlineData(0x58465342u)]
        [InlineData(0x9123683eu)]
        [InlineData(0x01021994u)]
        public void LinuxStorageAllowsVerifiedLocalFilesystemTypes(uint type)
        {
            TuneInDiagnosticStorage.VerifyLinuxFileSystemType(type);
        }

        [Theory]
        [InlineData(0xff534d42u)]
        [InlineData(0xfe534d42u)]
        [InlineData(0x6969u)]
        [InlineData(0x65735546u)]
        [InlineData(0x794c7630u)]
        [InlineData(0x01021997u)]
        [InlineData(0u)]
        public void LinuxStorageRejectsNetworkOverlayFuseAndUnknownFilesystemTypes(uint type)
        {
            var error = Assert.Throws<IOException>(() => TuneInDiagnosticStorage.VerifyLinuxFileSystemType(type));
            Assert.Contains("storage directory and files", error.Message);
            if (type != 0x794c7630)
                Assert.Throws<IOException>(() => TuneInDiagnosticStorage.VerifyLinuxFileSystemType(type, true));
        }

        [Fact]
        public void LinuxOverlayIsAcceptedOnlyForAncestors()
        {
            TuneInDiagnosticStorage.VerifyLinuxFileSystemType(0x794c7630, true);
            Assert.Throws<IOException>(() => TuneInDiagnosticStorage.VerifyLinuxFileSystemType(0x794c7630));
        }

        [Fact]
        public void LinuxStorageFailsClosedForUnverifiableOrUnsupportedFilesystemHandles()
        {
            if (!OperatingSystem.IsLinux()) return;
            using (var invalid = new Microsoft.Win32.SafeHandles.SafeFileHandle(new IntPtr(-1), false))
                Assert.Throws<IOException>(() => TuneInDiagnosticStorage.VerifyLinuxFileSystem(invalid));
            var originalMode = File.GetUnixFileMode("/proc");
            var error = Assert.Throws<IOException>(() => TuneInDiagnosticStorage.Open("/proc/self"));
            Assert.Contains("storage directory and files", error.Message);
            Assert.Equal(originalMode, File.GetUnixFileMode("/proc"));
        }

        [Fact]
        public void LinuxEnumerationUsesOpenedDirectoryAfterPathReplacement()
        {
            if (!OperatingSystem.IsLinux()) return;
            var saved = Store.Save(Pack());
            var temporary = Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(Path.Combine(root, temporary), "old");
            var moved = root + "-moved";
            try
            {
                using (var storage = TuneInDiagnosticStorage.Open(root))
                {
                    Directory.Move(root, moved);
                    Directory.CreateDirectory(root);
                    var replacement = Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllText(Path.Combine(root, replacement), "replacement");

                    Assert.Equal(saved.Id + ".json", Assert.Single(storage.EnumerateNames(".json")));
                    Assert.Equal(temporary, Assert.Single(storage.EnumerateNames(".tmp")));
                    storage.Delete(temporary);
                    Assert.True(File.Exists(Path.Combine(root, replacement)));
                    Assert.False(File.Exists(Path.Combine(moved, temporary)));
                }
            }
            finally
            {
                if (Directory.Exists(moved)) Directory.Delete(moved, true);
            }
        }

        [Theory]
        [InlineData(".json", "Too many diagnostic files")]
        [InlineData(".tmp", "Too many interrupted diagnostic captures")]
        public void DiagnosticEnumerationPreservesFileCountBounds(string extension, string message)
        {
            Store.List();
            for (var index = 0; index < 65; index++)
                File.WriteAllText(Path.Combine(root, Guid.NewGuid().ToString("N") + extension), "test");

            var error = Assert.Throws<InvalidDataException>(() => Store.List());
            Assert.Contains(message, error.Message);
        }

        [Fact]
        public void LinuxContainerMountFixtureEnforcesStorageAndEntryFilesystemPolicy()
        {
            if (!OperatingSystem.IsLinux()) return;
            var fixture = Environment.GetEnvironmentVariable("TUNEIN_DIAGNOSTIC_MOUNT_TEST_ROOT");
            if (string.IsNullOrEmpty(fixture)) return;
            var overlay = Path.Combine(fixture, "overlay");
            var bind = Path.Combine(fixture, "bind");
            var nested = Path.Combine(fixture, "nested");
            var overlayMode = File.GetUnixFileMode(overlay);
            var bindMode = File.GetUnixFileMode(bind);
            var nestedDirectory = Path.Combine(nested, "diagnostics");
            var nestedMode = File.GetUnixFileMode(nestedDirectory);
            var mountedEntry = Path.Combine(nestedDirectory, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.json");
            var mountedMode = File.GetUnixFileMode(mountedEntry);
            var directory = Path.Combine(bind, "diagnostics-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new TuneInDiagnosticStore(directory, () => now);
                var saved = store.Save(Pack());
                Assert.Equal(saved.Revision, Assert.Single(store.List()).Revision);
                Assert.Equal(saved.Revision, store.Read(saved.Id).Revision);
                store.Delete(saved.Id, saved.Revision, false);
                Assert.Empty(store.List());
                Assert.Throws<IOException>(() => TuneInDiagnosticStorage.Open(overlay));

                var nestedStore = new TuneInDiagnosticStore(nestedDirectory, () => now);
                Assert.Empty(nestedStore.List(out var unreadable));
                Assert.Equal(1, unreadable);
                var error = Assert.Throws<InvalidDataException>(() => nestedStore.Save(Pack()));
                Assert.Contains("could not be inspected", error.Message);
                Assert.Equal(overlayMode, File.GetUnixFileMode(overlay));
                Assert.Equal(bindMode, File.GetUnixFileMode(bind));
                Assert.Equal(nestedMode, File.GetUnixFileMode(nestedDirectory));
                Assert.Equal(mountedMode, File.GetUnixFileMode(mountedEntry));
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        [Fact]
        public async Task ConcurrentCapturesKeepOnlyFiveBoundedImmutablePacks()
        {
            var packs = Enumerable.Range(0, 12).Select(_ => Pack()).ToArray();
            await Task.WhenAll(packs.Select(pack => Task.Run(() => Store.Save(pack))));
            var list = Store.List();
            Assert.Equal(5, list.Length);
            Assert.Equal(5, list.Select(p => p.Id).Distinct().Count());
            Assert.True(list.Sum(p => p.Bytes) <= TuneInDiagnosticStore.MaximumTotalBytes);
            foreach (var item in list)
            {
                var preview = Store.Read(item.Id);
                Assert.Equal(item.Revision, TuneInDiagnosticFormat.Revision(Encoding.UTF8.GetBytes(preview.PreviewText)));
                Assert.InRange(item.Bytes, 1, TuneInDiagnosticStore.MaximumPackBytes);
            }
        }

        [Fact]
        public void CancelledCaptureDoesNotWriteAndDeletionRequiresTheReviewedRevision()
        {
            var saved = Store.Save(Pack());
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() => Store.Save(Pack(), cancellation.Token));
            Assert.Single(Store.List());
            Assert.Throws<InvalidOperationException>(() => Store.Delete(saved.Id, "stale", false));
            Assert.Single(Store.List());
            Store.Delete(saved.Id, saved.Revision, false);
            Assert.Empty(Store.List());
            Assert.Throws<ArgumentException>(() => Store.Read("..\\private-server-path"));
        }

        [Fact]
        public void UnknownOnDiskFieldsAreNeverReturnedAndCorruptStorageHasExplicitRecovery()
        {
            var saved = Store.Save(Pack());
            var path = Path.Combine(root, saved.Id + ".json");
            File.WriteAllText(path, saved.PreviewText.Insert(saved.PreviewText.LastIndexOf('}'), ",\"Unexpected\":\"private-secret\""));
            using var refresh = EmptyRefresh();
            var service = Service(refresh);
            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Null(status.StorageError);
            Assert.True(status.HasStoredPacks);
            Assert.Empty(status.Packs);
            Assert.Equal(1, status.UnreadablePacks);
            Assert.True(File.Exists(path));
            Assert.Throws<InvalidOperationException>(() => service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            var cleared = Assert.IsType<TuneInDiagnosticsStatus>(service.Post(new DeleteTuneInDiagnosticPacks { All = true }));
            Assert.False(cleared.HasStoredPacks);
            Assert.Null(cleared.StorageError);
            Assert.Equal(0, cleared.UnreadablePacks);
        }

        [Fact]
        public void LegacyOrCorruptPacksAreSkippedWithoutDeletionAndCaptureStillWorks()
        {
            var valid = Store.Save(Pack());
            var legacy = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(legacy, "{\"SchemaVersion\":0,\"Format\":\"older-plugin\"}");
            var truncated = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(truncated, "{\"Id\":");
            var listed = Store.List(out var unreadable);
            Assert.Equal(valid.Revision, Assert.Single(listed).Revision);
            Assert.Equal(2, unreadable);
            using var refresh = EmptyRefresh();
            var service = Service(refresh);
            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Null(status.StorageError);
            Assert.Equal(2, status.UnreadablePacks);
            Assert.Single(status.Packs);
            Store.Save(Pack());
            Assert.True(File.Exists(legacy));
            Assert.True(File.Exists(truncated));
        }

        [Fact]
        public void DeserializablePacksWithInvalidFieldsAreIsolatedFromValidPacks()
        {
            var valid = Store.Save(Pack());
            var invalid = Store.Save(Pack());
            var path = Path.Combine(root, invalid.Id + ".json");
            var invalidPack = TuneInDiagnosticFormat.Deserialize<TuneInDiagnosticPack>(Encoding.UTF8.GetBytes(invalid.PreviewText));
            invalidPack.SchemaVersion = 0;
            File.WriteAllBytes(path, TuneInDiagnosticFormat.Serialize(invalidPack));

            using var refresh = EmptyRefresh();
            var status = Assert.IsType<TuneInDiagnosticsStatus>(Service(refresh).Get(new GetTuneInDiagnostics()));
            Assert.Null(status.StorageError);
            Assert.Equal(1, status.UnreadablePacks);
            Assert.Equal(valid.Id, Assert.Single(status.Packs).Id);
            Assert.Equal(valid.Revision, Store.Read(valid.Id).Revision);
            Assert.True(File.Exists(path));
            var saved = Store.Save(Pack());
            Assert.Equal(saved.Revision, Store.Read(saved.Id).Revision);
            Assert.True(File.Exists(path));
        }

        [Fact]
        public void RepositorySaveChangesOnlyTheDestinationAndRejectsUrls()
        {
            using var refresh = EmptyRefresh();
            string repository = null;
            var saves = new List<(string Value, string Expected)>();
            var service = new TuneInDiagnosticsService(refresh, Store, () => repository, "4.10.2.0", clock: () => now,
                saveRepository: (value, expected) => { saves.Add((value, expected)); repository = value; })
                { Request = Mock.Of<IRequest>() };
            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Post(new SaveTuneInDiagnosticRepository
                { Repository = "oconnoradv/EmbyTuneIn", ExpectedRepository = "" }));
            Assert.Equal("oconnoradv/EmbyTuneIn", status.Repository);
            Assert.Equal("oconnoradv/EmbyTuneIn", status.SavedRepository);
            repository = "https://private-host/report";
            var invalid = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Null(invalid.Repository);
            Assert.Equal("https://private-host/report", invalid.SavedRepository);
            repository = "oconnoradv/EmbyTuneIn";
            service.Post(new SaveTuneInDiagnosticRepository { Repository = "", ExpectedRepository = "oconnoradv/EmbyTuneIn" });
            Assert.Equal(new[] { ("oconnoradv/EmbyTuneIn", (string)null), ((string)null, "oconnoradv/EmbyTuneIn") }, saves);
            var error = Assert.Throws<InvalidOperationException>(() => service.Post(new SaveTuneInDiagnosticRepository
                { Repository = "https://github.com/owner/repo" }));
            Assert.Contains("not a URL", error.Message);
            Assert.Equal(2, saves.Count);
            Assert.Equal("Admin", typeof(SaveTuneInDiagnosticRepository).GetCustomAttribute<AuthenticatedAttribute>().Roles);
            var anonymous = new TuneInDiagnosticsService(refresh, Store, () => null, "4.10.2.0",
                saveRepository: (value, expected) => saves.Add((value, expected)));
            Assert.Throws<UnauthorizedAccessException>(() => anonymous.Post(new SaveTuneInDiagnosticRepository { Repository = "owner/repo" }));
            Assert.Equal(2, saves.Count);
        }

        [Fact]
        public void OversizedFilesAreRejectedAndInterruptedTemporaryFilesAreRemoved()
        {
            Store.List();
            var id = Guid.NewGuid().ToString("N");
            var temporary = Path.Combine(root, id + ".tmp");
            File.WriteAllText(temporary, "redacted interrupted snapshot");
            Assert.Empty(Store.List());
            Assert.False(File.Exists(temporary));
            File.WriteAllBytes(Path.Combine(root, id + ".json"), new byte[TuneInDiagnosticStore.MaximumPackBytes + 1]);
            Assert.Empty(Store.List(out var unreadable));
            Assert.Equal(1, unreadable);
            Store.Delete(null, null, true);
            Assert.Empty(Store.List());
        }

        [Fact]
        public void FailedStorageDoesNotEvictPreviouslySavedPacks()
        {
            var saved = Store.Save(Pack());
            var blocked = Path.Combine(root, "blocked");
            File.WriteAllText(blocked, "not a directory");
            var unavailable = new TuneInDiagnosticStore(blocked, () => now);
            Assert.Throws<IOException>(() => unavailable.Save(Pack()));
            Assert.Throws<IOException>(() => unavailable.List());
            Assert.Equal(saved.Revision, Assert.Single(Store.List()).Revision);
        }

        [Fact]
        public void DirectoryWideStorageFailureIsReportedWithoutClaimingTheStoreIsEmpty()
        {
            Store.List();
            var blocked = Path.Combine(root, "blocked");
            File.WriteAllText(blocked, "not a directory");
            using var refresh = EmptyRefresh();
            var service = new TuneInDiagnosticsService(refresh, new TuneInDiagnosticStore(blocked, () => now),
                () => null, "4.10.2.0") { Request = Mock.Of<IRequest>() };

            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.NotNull(status.StorageError);
            Assert.Equal("StorageUnavailable", status.StorageErrorCode);
            Assert.Contains("private storage could not be verified", status.StorageError);
            Assert.Null(status.HasStoredPacks);
        }

        [Theory]
        [InlineData("https://github.com/owner/repo")]
        [InlineData("owner/repo?token=private")]
        [InlineData("owner/repo/extra")]
        [InlineData("owner/..")]
        [InlineData("owner/repo.git")]
        [InlineData(" owner/repo ")]
        [InlineData("owner\n/repo")]
        public void DestinationRejectsInvalidGitHubRepositoryNames(string value)
        {
            Assert.Throws<ArgumentException>(() => TuneInDiagnosticFormat.Repository(value));
        }

        [Theory]
        [InlineData("MediaBrowser/TuneIn")]
        [InlineData("oconnoradv/EmbyTuneIn")]
        [InlineData("other-owner/custom.repo")]
        public void DestinationCreatesGitHubDraftForConfiguredRepository(string repository)
        {
            var saved = Store.Save(Pack());
            using var refresh = EmptyRefresh();
            var service = Service(refresh, () => repository);
            var preview = Assert.IsType<TuneInDiagnosticPreview>(service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            Assert.Equal(repository, preview.Repository);
            Assert.StartsWith("https://github.com/" + repository + "/issues/new?", preview.DraftUrl);
        }

        [Fact]
        public void DestinationChangesInvalidateReviewWithoutChangingThePackOrCatalogIdentity()
        {
            var saved = Store.Save(Pack());
            using var refresh = EmptyRefresh();
            string repository = "owner/repo";
            var service = Service(refresh, () => repository);
            var original = Assert.IsType<TuneInDiagnosticPreview>(service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            Assert.Equal("owner/repo", original.Repository);
            Assert.StartsWith("https://github.com/owner/repo/issues/new?", original.DraftUrl);
            Assert.InRange(original.DraftUrl.Length, 1, 1800);
            var draft = Assert.IsType<TuneInDiagnosticDraft>(service.Post(new CreateTuneInDiagnosticDraft
                { Id = saved.Id, Revision = saved.Revision, Repository = original.Repository }));
            Assert.Equal(original.DraftUrl, draft.Url);
            repository = "MediaBrowser/TuneIn";
            Assert.Throws<InvalidOperationException>(() => service.Post(new CreateTuneInDiagnosticDraft
                { Id = saved.Id, Revision = saved.Revision, Repository = original.Repository }));
            var updated = Assert.IsType<TuneInDiagnosticPreview>(service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            Assert.Equal(saved.PreviewText, updated.PreviewText);
            Assert.Equal(saved.Revision, updated.Revision);
            Assert.Contains("/MediaBrowser/TuneIn/issues/new?", updated.DraftUrl);
            repository = "https://private-host/report";
            var invalid = Assert.IsType<TuneInDiagnosticPreview>(service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            Assert.Null(invalid.DraftUrl);
            Assert.NotNull(invalid.ReportingError);
            Assert.Equal(saved.PreviewText, invalid.PreviewText);
            var configuration = Configuration();
            var before = new ConfigurationSnapshot(configuration);
            configuration.DiagnosticsIssueRepository = "MediaBrowser/TuneIn";
            var after = new ConfigurationSnapshot(configuration);
            Assert.Equal(before.Key, after.Key);
            Assert.Equal(before.CategoryScopeKey("music"), after.CategoryScopeKey("music"));
            Assert.Equal("MediaBrowser/TuneIn", after.Value.DiagnosticsIssueRepository);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void UnconfiguredDestinationAllowsLocalPacksButRejectsDrafts(string repository)
        {
            var saved = Store.Save(Pack());
            using var refresh = EmptyRefresh();
            var service = Service(refresh, () => repository);
            var status = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
            Assert.Null(status.Repository);
            Assert.Contains("No reporting repository is configured", status.ReportingError);
            Assert.Single(status.Packs);
            var preview = Assert.IsType<TuneInDiagnosticPreview>(service.Get(new GetTuneInDiagnosticPack { Id = saved.Id }));
            Assert.Equal(saved.PreviewText, preview.PreviewText);
            Assert.Null(preview.Repository);
            Assert.Null(preview.DraftUrl);
            Assert.NotNull(preview.ReportingError);
            Assert.Throws<InvalidOperationException>(() => service.Post(new CreateTuneInDiagnosticDraft
                { Id = saved.Id, Revision = saved.Revision, Repository = null }));
        }

        [Fact]
        public void AllDiagnosticRoutesRequireAdministratorAndMissingContextCannotMutateStorage()
        {
            var types = new[] { typeof(GetTuneInDiagnostics), typeof(CaptureTuneInDiagnostics), typeof(GetTuneInDiagnosticPack),
                typeof(DeleteTuneInDiagnosticPacks), typeof(CreateTuneInDiagnosticDraft) };
            foreach (var type in types) Assert.Equal("Admin", type.GetCustomAttribute<AuthenticatedAttribute>().Roles);
            using var refresh = EmptyRefresh();
            var service = new TuneInDiagnosticsService(refresh, Store, () => null, "4.10.2.0");
            Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInDiagnostics()));
            Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInDiagnosticPack()));
            Assert.Throws<UnauthorizedAccessException>(() => service.Post(new CaptureTuneInDiagnostics()));
            Assert.Throws<UnauthorizedAccessException>(() => service.Post(new DeleteTuneInDiagnosticPacks { All = true }));
            Assert.Throws<UnauthorizedAccessException>(() => service.Post(new CreateTuneInDiagnosticDraft()));
            Assert.False(Directory.Exists(root));
        }

        [Fact]
        public async Task CaptureDuringDiscoveryDoesNotStopTheRefreshAndRecordsVerifiedPartialImport()
        {
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var configuration = Configuration();
            configuration.NavigationSecret = new PluginConfiguration().NavigationSecret;
            var directory = new TuneInDirectory(() => configuration, async (_, token) =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='private-station-name'/>"
                    + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=r124&amp;filter=private-invalid/value'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var statePath = Path.Combine(root, "refresh.xml");
            Store.List();
            using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(statePath), () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) =>
                {
                    void Read(string id)
                    {
                        foreach (var item in staged.Read(id, token).Items.Where(i => i.Type == ChannelItemType.Folder)) Read(item.Id);
                    }
                    Read(null);
                    return Task.CompletedTask;
                }, null);
            try
            {
                refresh.Start();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var service = Service(refresh);
                var available = Assert.IsType<TuneInDiagnosticsStatus>(service.Get(new GetTuneInDiagnostics()));
                Assert.True(available.LatestRefresh.Busy);
                var active = Assert.IsType<TuneInDiagnosticPreview>(service.Post(new CaptureTuneInDiagnostics { RunId = available.LatestRefresh.RunId }));
                Assert.True(refresh.Status().Busy);
                release.TrySetResult(true);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (refresh.Status().Busy && DateTime.UtcNow < deadline) await Task.Delay(10);
                Assert.False(refresh.Status().Busy);
                Assert.Equal("Partial", refresh.Status().State);
                var completed = Assert.IsType<TuneInDiagnosticPreview>(service.Post(new CaptureTuneInDiagnostics
                    { RunId = available.LatestRefresh.RunId, IncludePublicNavigation = true }));
                var payload = TuneInDiagnosticFormat.Deserialize<TuneInDiagnosticPack>(Encoding.UTF8.GetBytes(completed.PreviewText));
                Assert.Equal("unsupported_filter", Assert.Single(payload.Reasons).Code);
                Assert.True(payload.Counts.LastImportConsumptionVerified);
                Assert.True(payload.Counts.LastImportRefreshLevel > 0);
                Assert.DoesNotContain("private-", completed.PreviewText);
                Assert.Equal(active.PreviewText, Store.Read(active.Id).PreviewText);
            }
            finally { release.TrySetResult(true); refresh.Cancel(); }
        }

        private TuneInDiagnosticsService Service(TuneInRefresh refresh, Func<string> repository = null) =>
            new TuneInDiagnosticsService(refresh, Store, repository ?? (() => null), "4.10.2.0", clock: () => now)
                { Request = Mock.Of<IRequest>() };

        private static TuneInRefresh EmptyRefresh()
        {
            var configuration = Configuration();
            var directory = new TuneInDirectory(() => configuration, (_, __) => throw new InvalidOperationException());
            return new TuneInRefresh(directory, new TuneInRefreshStore(null), () => null,
                (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                (_, __, ___, ____) => throw new InvalidOperationException(), null);
        }

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
