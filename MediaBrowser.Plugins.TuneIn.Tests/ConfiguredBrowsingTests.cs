using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Net;
using MediaBrowser.Common.Net;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Model.Cryptography;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Channels;
using MediaBrowser.Model.Services;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class ConfiguredBrowsingTests
    {
        private static PluginConfiguration Ready() => new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true };

        [Theory]
        [InlineData("", 1000)]
        [InlineData("<MaxStationCount>500</MaxStationCount>", 500)]
        [InlineData("<MaxStationCount>2500</MaxStationCount>", 2500)]
        [InlineData("<MaxStationCount xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true' />", null)]
        [InlineData("<MaxStationCountUnlimited>true</MaxStationCountUnlimited>", null)]
        public void StationLimitDefaultsWithoutOverwritingSavedValues(string setting, int? expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            Assert.Equal(expected, config.MaxStationCount);
            Assert.Equal(expected, new ConfigurationSnapshot(config).Value.MaxStationCount);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(500)]
        [InlineData(100000)]
        public void StationLimitSurvivesNullOmittingJsonAndXmlRoundTrip(int? maximum)
        {
            var original = Ready();
            original.MaxStationCount = maximum;
            var options = new System.Text.Json.JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            var json = System.Text.Json.JsonSerializer.Serialize(original, options);
            var received = System.Text.Json.JsonSerializer.Deserialize<PluginConfiguration>(json);
            Assert.Equal(maximum, received.MaxStationCount);
            Assert.Equal(!maximum.HasValue, received.MaxStationCountUnlimited);
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using var xml = new StringWriter();
            serializer.Serialize(xml, received);
            var restored = (PluginConfiguration)serializer.Deserialize(new StringReader(xml.ToString()));
            Assert.Equal(maximum, restored.MaxStationCount);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("<EnableForbiddenRetries>false</EnableForbiddenRetries>", false)]
        [InlineData("<EnableForbiddenRetries>true</EnableForbiddenRetries>", true)]
        public void ForbiddenRetriesDefaultToEnabledWithoutOverwritingSavedChoice(string setting, bool expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            Assert.Equal(expected, config.EnableForbiddenRetries);
            Assert.Equal(expected, new ConfigurationSnapshot(config).Value.EnableForbiddenRetries);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        [InlineData(10, true)]
        [InlineData(20, true)]
        [InlineData(21, false)]
        public void ForbiddenRetryLimitValidatesWithoutInvalidatingDiscovery(int retries, bool valid)
        {
            var config = Ready();
            var before = new ConfigurationSnapshot(config);
            config.MaximumForbiddenRetries = retries;
            if (!valid)
            {
                Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
                return;
            }
            ConfigurationSnapshot.Validate(config);
            var after = new ConfigurationSnapshot(config);
            Assert.Equal(before.Key, after.Key);
            Assert.Equal(before.DiscoveryKey, after.DiscoveryKey);
        }

        [Theory]
        [InlineData(null, 3, true)]
        [InlineData(5, 50, true)]
        [InlineData(10000, 5, true)]
        [InlineData(100000, 5, true)]
        [InlineData(4, 5, false)]
        [InlineData(100001, 5, false)]
        [InlineData(250, 2, false)]
        [InlineData(250, 51, false)]
        public void DiscoveryLimitsValidateWithoutChangingStationIdentity(int? maximum, int depth, bool valid)
        {
            var config = Ready();
            config.EnableTalk = true;
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var before = directory.Snapshot();
            var station = directory.Register(before, new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" });
            config.MaxStationCount = maximum;
            config.TraversalDepthLimit = depth;
            if (!valid)
            {
                Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
                return;
            }
            ConfigurationSnapshot.Validate(config);
            var after = directory.Snapshot();
            Assert.Equal(before.Key, after.Key);
            Assert.Equal("s1", directory.Resolve(after, station).StationId);
            Assert.NotEqual(before.DiscoveryKey, after.DiscoveryKey);
        }

        [Fact]
        public async Task RefreshCacheAcceptsSixtyThousandPagesAndRejectsAnother()
        {
            var session = new TuneInCatalogueSession(null, TimeSpan.FromHours(1), () => DateTime.UtcNow,
                maxPages: TuneInCatalogueSession.MaxRefreshPages, maxBytes: TuneInCatalogueSession.MaxRefreshBytes);
            var document = Opml("");
            for (var index = 0; index < TuneInCatalogueSession.MaxRefreshPages; index++)
            {
                var request = new DirectoryRequest();
                request.Parameters["id"] = "c" + index;
                await session.FetchAsync(request, () => Task.FromResult(document), Token);
            }
            Assert.Equal(60000, session.PageCount);
            var extra = new DirectoryRequest();
            extra.Parameters["id"] = "c60000";
            await Assert.ThrowsAsync<InvalidDataException>(() => session.FetchAsync(extra,
                () => Task.FromResult(document), Token));
        }

        [Fact]
        public async Task RecentPagesExpireWithoutRenewalAndNeverReplaceLiveValidation()
        {
            var now = DateTime.UtcNow;
            var request = new DirectoryRequest();
            request.Parameters["id"] = "c1";
            var calls = 0;
            Task<XDocument> Fetch()
            {
                calls++;
                return Task.FromResult(Opml("<outline type='audio' guide_id='s1'/>"));
            }
            var first = new TuneInCatalogueSession(null, TimeSpan.FromHours(1), () => now);
            await first.FetchAsync(request, Fetch, Token);
            var recent = first.SnapshotFetchedPages();
            now = now.AddMinutes(9);
            var second = new TuneInCatalogueSession(null, TimeSpan.FromHours(1), () => now, recentPages: recent);
            await second.FetchAsync(request, Fetch, Token);
            Assert.Equal(1, calls);
            Assert.Empty(second.SnapshotFetchedPages());
            await second.FetchAsync(request, Fetch, Token, liveOnly: true);
            Assert.Equal(2, calls);
            now = now.AddMinutes(1);
            var expired = new TuneInCatalogueSession(null, TimeSpan.FromHours(1), () => now, recentPages: recent);
            await expired.FetchAsync(request, Fetch, Token);
            Assert.Equal(3, calls);
        }

        [Fact]
        public async Task RegionalGenreOptOutKeepsExistingIdsAndOrdinaryListings()
        {
            var config = Ready();
            config.HideRegionalGenres = false;
            config.HasStartedCatalogRefresh = true;
            config.EnableLocation = true;
            config.Locations.Add(new CatalogSelection { Id = "r10" });
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(Opml(
                "<outline type='link' text='Rock' URL='https://opml.radiotime.com/Browse.ashx?id=r10&amp;filter=g79'/>"
                + "<outline type='link' text='Country' URL='https://opml.radiotime.com/Browse.ashx?id=r10&amp;filter=s:g2754:country'/>"
                + "<outline type='link' text='Popular' URL='https://opml.radiotime.com/Browse.ashx?id=r10&amp;filter=s:popular'/>"
                + "<outline type='audio' text='Radio' guide_id='s1'/>")));
            var before = directory.Snapshot();
            var legacyOverrides = new System.Xml.Serialization.XmlAttributeOverrides();
            foreach (var member in new[] { "RefreshSchedules", "ApiRequestIntervalSeconds", "MaximumSimultaneousCatalogRequests", "MaximumRateLimitWaitMinutes", "MaximumConsecutiveRateLimitRetries", "EnableForbiddenRetries", "MaximumForbiddenRetries", "DiscoveryDeadlineHours", "ImportDeadlineHours", "MaxStationCount", "MaxStationCountUnlimited", "TraversalDepthLimit", "EnableCatalogIdentityDiagnostics", "CaptureCatalogErrorResponse", "VerifyStoredLibraryAfterImport", "StoredLibraryObservationSeconds", "AllowDirectHlsPlayback", "HideRegionalGenres",
                "IncludeMusicSubgenres", "LibraryLanguage", "AllowPartialCatalogImport", "EnableOverlappedCategoryDiscovery", "EnableDiscoveryProgressiveImport", "DiscoveryImportRiskVersion",
                "DiscoveryImportRiskAcceptedUtc", "DiscoveryImportRiskToken", "ProgressiveFirstEntries",
                "ProgressiveMinimumNewEntries", "ProgressiveMinimumGrowthPercent", "ProgressiveMinimumIntervalSeconds",
                "ProgressiveMaximumPasses", "HasStartedCatalogRefresh", "SkipOptionalStartupChecks",
                "SettingsSaved", "TalkMode", "TalkIds", "SportsMode", "SportsIds", "PodcastsMode", "PodcastIds", "PodcastEpisodeOrder" })
                legacyOverrides.Add(typeof(PluginConfiguration), member, new System.Xml.Serialization.XmlAttributes { XmlIgnore = true });
            using (var xml = new StringWriter(System.Globalization.CultureInfo.InvariantCulture))
            {
                new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration), legacyOverrides).Serialize(xml, before.Value);
                Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xml.ToString()))), before.Key);
            }
            var folder = directory.Register(before, TuneInBrowsing.StartingEntries(before, "location").Single());
            var browser = new TuneInBrowsing(directory, _ => null);
            Assert.Equal(4, (await browser.GetItemsAsync(folder, Token)).Items.Count);
            config.HideRegionalGenres = true;
            var after = directory.Snapshot();
            Assert.Equal(before.Key, after.Key);
            Assert.NotEqual(before.DiscoveryKey, after.DiscoveryKey);
            Assert.Equal(new[] { "Popular", "Radio" },
                (await browser.GetItemsAsync(folder, Token)).Items.Select(item => item.Name).OrderBy(name => name));
        }

        [Theory]
        [InlineData("local")]
        [InlineData("location")]
        [InlineData("talk")]
        [InlineData("sports")]
        [InlineData("podcast")]
        public async Task KeepsProviderGenrePivotAndItsContentsButNotIndividualAliases(string category)
        {
            var config = Ready();
            config.EnableLocation = config.EnableTalk = config.EnableSports = config.EnablePodcasts = true;
            config.EnableLocalRadio = true;
            config.LocalRadioSource = "regions";
            config.LocalCities.Add(new CatalogSelection { Id = "r10" });
            config.Locations.Add(new CatalogSelection { Id = "r10" });
            var id = category == "location" || category == "local" ? "r10" : "c100";
            var directory = new TuneInDirectory(() => config, (request, _) => Task.FromResult(Opml(
                (request.Parameters.ContainsKey("pivot") ? "" :
                    "<outline type='link' text='By Genre' URL='https://opml.radiotime.com/Browse.ashx?id=" + id +
                    "&amp;pivot=genre&amp;filter=country'/>") +
                "<outline type='link' text='Rock' URL='https://opml.radiotime.com/Browse.ashx?id=" + id + "&amp;filter=g79'/>" +
                "<outline type='audio' text='Radio' guide_id='s1'/>")));
            var snapshot = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            var listing = category == "location"
                ? directory.Register(snapshot, TuneInBrowsing.StartingEntries(snapshot, category).Single())
                : browser.CategoryRoot(snapshot, category).Id;
            var visible = (await browser.GetItemsAsync(listing, Token)).Items;
            Assert.DoesNotContain(visible, item => item.Name == "Rock");
            var pivot = Assert.Single(visible, item => item.Name == "By Genre");
            var grouped = (await browser.GetItemsAsync(pivot.Id, Token)).Items;
            Assert.Contains(grouped, item => item.Name == "Rock");
            Assert.Contains(grouped, item => item.Name == "Radio");
        }

        [Theory]
        [InlineData("", 3)]
        [InlineData("<ApiRequestIntervalSeconds>1</ApiRequestIntervalSeconds>", 1)]
        [InlineData("<ApiRequestIntervalSeconds>2</ApiRequestIntervalSeconds>", 2)]
        [InlineData("<ApiRequestIntervalSeconds>17</ApiRequestIntervalSeconds>", 17)]
        public void RequestIntervalDefaultsOnlyWhenNotSaved(string setting, int expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            Assert.Equal(expected, config.ApiRequestIntervalSeconds);
        }

        [Theory]
        [InlineData("", 2)]
        [InlineData("<MaximumSimultaneousCatalogRequests>1</MaximumSimultaneousCatalogRequests>", 1)]
        [InlineData("<MaximumSimultaneousCatalogRequests>4</MaximumSimultaneousCatalogRequests>", 4)]
        public void CatalogConcurrencyDefaultsForLegacyConfigurations(string setting, int expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            Assert.Equal(expected, config.MaximumSimultaneousCatalogRequests);
            Assert.Equal(expected, new ConfigurationSnapshot(config).Value.MaximumSimultaneousCatalogRequests);
        }

        [Theory]
        [InlineData("", 15)]
        [InlineData("<MaximumRateLimitWaitMinutes>5</MaximumRateLimitWaitMinutes>", 5)]
        [InlineData("<MaximumRateLimitWaitMinutes>60</MaximumRateLimitWaitMinutes>", 60)]
        public void RateLimitWaitDefaultsForLegacyConfigurations(string setting, int expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            ConfigurationSnapshot.Validate(config);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.Equal(expected, snapshot.Value.MaximumRateLimitWaitMinutes);
            config.MaximumRateLimitWaitMinutes = expected == 5 ? 60 : 5;
            Assert.Equal(snapshot.DiscoveryKey, new ConfigurationSnapshot(config).DiscoveryKey);
        }

        [Theory]
        [InlineData(4)]
        [InlineData(61)]
        public void InvalidRateLimitWaitIsRejected(int minutes)
        {
            var config = Ready();
            config.MaximumRateLimitWaitMinutes = minutes;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Theory]
        [InlineData("", 24)]
        [InlineData("<ImportDeadlineHours>1</ImportDeadlineHours>", 1)]
        [InlineData("<ImportDeadlineHours>6</ImportDeadlineHours>", 6)]
        [InlineData("<ImportDeadlineHours>10</ImportDeadlineHours>", 10)]
        [InlineData("<ImportDeadlineHours>24</ImportDeadlineHours>", 24)]
        [InlineData("<ImportDeadlineHours>100</ImportDeadlineHours>", 100)]
        public void ImportDeadlineSurvivesLegacyLoadingAndSnapshotsWithoutInvalidatingCatalog(string setting, int expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            ConfigurationSnapshot.Validate(config);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.Equal(expected, snapshot.Value.ImportDeadlineHours);
            config.ImportDeadlineHours = expected == 100 ? 1 : 100;
            var changed = new ConfigurationSnapshot(config);
            Assert.Equal(snapshot.Key, changed.Key);
            Assert.Equal(snapshot.DiscoveryKey, changed.DiscoveryKey);
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("<EnableCatalogIdentityDiagnostics>true</EnableCatalogIdentityDiagnostics>", true)]
        public void IdentityDiagnosticsDefaultOffAndPersistWithoutInvalidatingCatalog(string setting, bool expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.Equal(expected, snapshot.Value.EnableCatalogIdentityDiagnostics);
            config.EnableCatalogIdentityDiagnostics = !expected;
            var changed = new ConfigurationSnapshot(config);
            Assert.Equal(snapshot.Key, changed.Key);
            Assert.Equal(snapshot.DiscoveryKey, changed.DiscoveryKey);
        }

        [Theory]
        [InlineData("", 12)]
        [InlineData("<DiscoveryDeadlineHours>2</DiscoveryDeadlineHours>", 2)]
        [InlineData("<DiscoveryDeadlineHours>48</DiscoveryDeadlineHours>", 48)]
        public void DiscoveryDeadlineSurvivesLegacyLoadingWithoutInvalidatingCatalog(string setting, int expected)
        {
            using var reader = new StringReader("<PluginConfiguration>" + setting + "</PluginConfiguration>");
            var config = (PluginConfiguration)new XmlSerializer(typeof(PluginConfiguration)).Deserialize(reader);
            ConfigurationSnapshot.Validate(config);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.Equal(expected, snapshot.Value.DiscoveryDeadlineHours);
            config.DiscoveryDeadlineHours = expected == 48 ? 2 : 48;
            var changed = new ConfigurationSnapshot(config);
            Assert.Equal(snapshot.Key, changed.Key);
            Assert.Equal(snapshot.DiscoveryKey, changed.DiscoveryKey);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(49)]
        public void InvalidDiscoveryDeadlinesAreRejectedServerSide(int hours)
        {
            var config = Ready();
            config.DiscoveryDeadlineHours = hours;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(101)]
        public void InvalidImportDeadlinesAreRejectedServerSide(int hours)
        {
            var config = Ready();
            config.ImportDeadlineHours = hours;
            var error = Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            Assert.Equal("TuneIn import deadline must be between 1 and 100 hours.", error.Message);
        }

        [Fact]
        public async Task DiscoveryCoalescesIdenticalInFlightPagesWithoutMergingDifferentQueries()
        {
            var requests = new List<bool>();
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow,
                requested: hit => requests.Add(hit), timings: new TuneInRefreshTimings());
            var request = new DirectoryRequest();
            request.Parameters.Add("id", "r10");
            request.Parameters.Add("filter", "s:popular");
            var page = new TaskCompletionSource<XDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = session.FetchAsync(request, () => page.Task, Token);
            var same = session.FetchAsync(request.Copy(), () => throw new InvalidOperationException("Duplicate fetch"), Token);
            Assert.False(same.IsCompleted);
            page.SetResult(Opml("<outline type='audio' guide_id='s1'/>"));
            await Task.WhenAll(first, same);
            foreach (var difference in new[] { "offset", "pivot", "username", "latlon" })
            {
                var other = request.Copy();
                other.Parameters[difference] = "2";
                await session.FetchAsync(other, () => Task.FromResult(Opml("<outline type='audio' guide_id='s2'/>")), Token);
            }
            Assert.Equal(new[] { false, true, false, false, false, false }, requests);
        }

        [Fact]
        public async Task CancellingACoalescedWaiterDoesNotCancelTheOwnerOrOtherWaiters()
        {
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow,
                timings: new TuneInRefreshTimings());
            var request = new DirectoryRequest();
            request.Parameters.Add("id", "r10");
            var page = new TaskCompletionSource<XDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = session.FetchAsync(request, () => page.Task, CancellationToken.None);
            using var cancellation = new CancellationTokenSource();
            var cancelled = session.FetchAsync(request.Copy(), () => throw new InvalidOperationException("Duplicate fetch"),
                cancellation.Token);
            var other = session.FetchAsync(request.Copy(), () => throw new InvalidOperationException("Duplicate fetch"),
                CancellationToken.None);
            cancellation.Cancel();
            try
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.False(first.IsCompleted);
                Assert.False(other.IsCompleted);
            }
            finally
            {
                page.TrySetResult(Opml("<outline type='audio' guide_id='s1'/>"));
            }
            await Task.WhenAll(first, other).WaitAsync(TimeSpan.FromSeconds(5));
        }

        [Fact]
        public async Task PartialImportPolicyPreservesNavigationAndDiscoveryIdentity()
        {
            var config = Ready();
            config.AllowPartialCatalogImport = false;
            config.EnableTalk = true;
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(Opml(
                "<outline type='audio' guide_id='s1' text='Radio'/>")));
            var before = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(before, "talk");
            config.AllowPartialCatalogImport = true;
            var after = directory.Snapshot();
            Assert.Equal(before.Key, after.Key);
            Assert.Equal(before.DiscoveryKey, after.DiscoveryKey);
            Assert.Equal(root.Id, browser.CategoryRoot(after, "talk").Id);
            Assert.Single((await browser.GetItemsAsync(root.Id, Token)).Items);
            Assert.True(after.Value.AllowPartialCatalogImport);
        }

        [Theory]
        [InlineData("")]
        [InlineData("<HideRegionalGenres>false</HideRegionalGenres><AllowPartialCatalogImport>false</AllowPartialCatalogImport>")]
        [InlineData("<HideRegionalGenres>true</HideRegionalGenres><AllowPartialCatalogImport>true</AllowPartialCatalogImport>")]
        public void BrowsingOptionsDefaultOnAndPreserveSavedChoices(string settings)
        {
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using var reader = new StringReader("<PluginConfiguration>" + settings + "</PluginConfiguration>");
            var config = (PluginConfiguration)serializer.Deserialize(reader);
            var expected = !settings.Contains("false");
            Assert.Equal(expected, config.HideRegionalGenres);
            Assert.Equal(expected, config.AllowPartialCatalogImport);
            using var saved = new StringWriter();
            serializer.Serialize(saved, config);
            using var reloaded = new StringReader(saved.ToString());
            var roundTrip = (PluginConfiguration)serializer.Deserialize(reloaded);
            Assert.Equal(expected, roundTrip.HideRegionalGenres);
            Assert.Equal(expected, roundTrip.AllowPartialCatalogImport);
        }

        private static CatalogSelection Selection(string id, params string[] parents) =>
            new CatalogSelection { Id = id, Name = id, AncestorIds = parents.ToList() };
        private static XDocument Opml(string rows) => TuneInDirectory.ParseCatalogue(Encoding.UTF8.GetBytes(
            "<opml><head><status>200</status></head><body>" + rows + "</body></opml>"));
        private static string Link(string id, string name = "Choice") =>
            "<outline type='link' text='" + name + "' URL='https://opml.radiotime.com/Browse.ashx?id=" + id + "'/>";
        private static readonly CancellationToken Token = CancellationToken.None;

        [Theory]
        [InlineData("talk", "g214", "c25212376", null)]
        [InlineData("sports", "c100006105", "g2723", null)]
        [InlineData("podcast", "c23980497", "c583296", "p:topic")]
        public async Task SelectedTopicsOnlyFollowOptionsFromTheirOwnRoot(string category, string selected, string other,
            string filter)
        {
            var config = Ready();
            config.EnableTalk = config.EnableSports = config.EnablePodcasts = true;
            config.TalkMode = config.SportsMode = config.PodcastsMode = "selected";
            config.TalkIds = config.SportsIds = config.PodcastIds = new List<string> { selected };
            string Context(string id) => id + (filter == null ? "" : "&amp;filter=" + filter);
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                requests.Add(request);
                if (request.Parameters.TryGetValue("c", out var classifier))
                {
                    Assert.Equal(category, classifier);
                    return Task.FromResult(Opml("<outline text='Options'>"
                        + Link(Context(other), "Other branch") + Link(Context(selected), "Selected branch")
                        + Link("c1000&amp;filter=s:popular", "Unsupported context")
                        + Link(Context("c1001") + "&amp;offset=10", "Next page")
                        + "<outline type='link' text='Mismatch' guide_id='c1003' URL='https://opml.radiotime.com/Browse.ashx?id="
                        + Context("c1002") + "'/>"
                        + "<outline type='link' text='Foreign host' URL='https://example.test/Browse.ashx?id=c1004'/>"
                        + "<outline key='related'>" + Link(Context("c1005")) + "</outline>"
                        + "<outline type='audio' guide_id='s1' text='Unselected station'/>"
                        + "</outline>"));
                }
                Assert.Equal(selected, request.Parameters["id"]);
                Assert.Equal(filter, request.Parameters.GetValueOrDefault("filter"));
                return Task.FromResult(Opml(Link(Context(other), "Other branch")
                    + "<outline type='link' text='All' URL='https://opml.radiotime.com/Browse.ashx?c=" + category + "'/>"
                    + "<outline type='audio' guide_id='s9' text='Selected station'/>"));
            });
            var browser = new TuneInBrowsing(directory, _ => null);
            Assert.Equal(3, (await browser.GetItemsAsync(null, Token)).Items.Count);
            Assert.Empty(requests);
            await Assert.ThrowsAsync<ArgumentException>(() => directory.SelectAsync(category, selected, false, Token));
            var choices = await directory.SelectAsync(category, null, false, Token);
            Assert.True(choices.ContainsStationMetadata);
            Assert.Equal("Some TuneIn links could not be shown; this branch is incomplete.", choices.Warning);
            Assert.Equal(new[] { other, selected }.OrderBy(id => id), choices.Items.Select(item => item.Id).OrderBy(id => id));
            Assert.All(choices.Items, item => { Assert.True(item.CanSelect); Assert.False(item.CanExpand); });
            await directory.SelectAsync(category, null, false, Token);
            Assert.Single(requests);

            var snapshot = directory.Snapshot();
            var root = browser.CategoryRoot(snapshot, category);
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            var branch = Assert.Single((await browser.GetItemsAsync(root.Id, Token, session)).Items);
            Assert.Equal("Selected branch", branch.Name);
            var station = Assert.Single((await browser.GetItemsAsync(branch.Id, Token, session)).Items);
            Assert.Equal("s9", directory.Resolve(snapshot, station.Id).StationId);
            Assert.Equal(3, requests.Count); // One selector call, one live session root, one selected content call.
            Assert.Single(session.SnapshotPages()); // The live root cannot be replayed from a discovery checkpoint.
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SelectedTopicDiscoveryFailsClosedForEmptyOrStaleIds(bool empty)
        {
            var config = Ready();
            config.EnablePodcasts = true;
            config.PodcastsMode = "selected";
            if (!empty) config.PodcastIds.Add("c23980497");
            var option = Link("c23980497&amp;filter=p:topic", "Tennis");
            var requests = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                Assert.Equal("podcast", request.Parameters["c"]);
                requests++;
                return Task.FromResult(Opml(option));
            });
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(directory.Snapshot(), "podcast");
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            if (!empty)
            {
                Assert.Single((await directory.SelectAsync("podcast", null, false, Token)).Items);
                Assert.Single((await browser.GetItemsAsync(root.Id, Token, session)).Items);
                // Same ID without its approved category context no longer identifies this Podcast branch.
                option = Link("c23980497", "Tennis");
                session = new TuneInCatalogueSession(session.SnapshotPages(), TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            }
            var channel = new TuneInChannel(directory);
            await Assert.ThrowsAsync<InvalidOperationException>(() => TuneInStagedImport.DiscoverAsync(channel, root,
                session, Token, (id, catalogue, _, token) => browser.GetItemsAsync(id, token, catalogue), null, null, (_, __) => false));
            Assert.Equal(empty ? 0 : 3, requests);
        }

        [Fact]
        public async Task AllSelectionCategoriesBrowseTheirFullProviderCategoryWithoutSavedChoices()
        {
            var config = Ready();
            config.EnableLanguage = config.EnableLocation = config.EnableMusic = true;
            config.LanguageMode = config.LocationMode = config.MusicMode = "all";
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                requests.Add(request);
                if (request.Parameters.GetValueOrDefault("c") == "lang"
                    && !request.Parameters.ContainsKey("filter"))
                    return Task.FromResult(Opml("<outline type='link' text='English' URL='https://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l1'/>"));
                return Task.FromResult(Opml("<outline type='audio' text='All station' guide_id='s1'/>"));
            });
            var snapshot = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            foreach (var category in new[] { "language", "location", "music" })
            {
                Assert.True(snapshot.Enabled(category));
                var root = browser.CategoryRoot(snapshot, category);
                var item = Assert.Single((await browser.GetItemsAsync(root.Id, Token)).Items);
                var request = requests.Last();
                if (category == "language") Assert.Equal("lang", request.Parameters["c"]);
                else if (category == "music") Assert.Equal("music", request.Parameters["c"]);
                else Assert.Equal("r0", request.Parameters["id"]);
                if (category == "language")
                {
                    Assert.Equal("English", item.Name);
                    var station = Assert.Single((await browser.GetItemsAsync(item.Id, Token)).Items);
                    Assert.Equal("All station", station.Name);
                    Assert.Equal("l1", requests.Last().Parameters["filter"]);
                }
                else Assert.Equal("All station", item.Name);
            }
            Assert.Empty(snapshot.Selections("language"));
            Assert.Empty(snapshot.Selections("location"));
            Assert.Empty(snapshot.Selections("music"));
            Assert.Empty(snapshot.Selections("local"));
        }

        [Fact]
        public void SelectedSelectionModeRequiresAValidSavedChoice()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.MusicMode = "selected";
            Assert.False(new ConfigurationSnapshot(config).Enabled("music"));
            config.MusicMode = "invalid";
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Fact]
        public void LegacyCoordinatesWithoutSavedRegionsRemainAvailable()
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.UseCoordinates = true;
            config.LatLon = "10,20";
            ConfigurationSnapshot.Validate(config);
            Assert.Equal("coordinates", new ConfigurationSnapshot(config).LocalSource);
        }

        [Theory]
        [InlineData("cities")]
        [InlineData(" Cities ")]
        [InlineData("\tCITIES\r\n")]
        [InlineData("REGIONS")]
        [InlineData(" regions ")]
        public void SavedLocalSourceAcceptsCaseAndWhitespaceWithoutRewritingConfiguration(string source)
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalRadioSource = source;
            config.LocalMode = "selected";
            config.LocalCities.Add(new CatalogSelection { Id = "r1", Name = "City" });
            ConfigurationSnapshot.Validate(config);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.Equal("regions", snapshot.LocalSource);
            Assert.True(snapshot.Enabled("local"));
            Assert.Single(snapshot.Selections("local"));
            Assert.Equal(source, config.LocalRadioSource);
            Assert.Equal(source, snapshot.Value.LocalRadioSource);
            Assert.Equal("r1", Assert.Single(TuneInBrowsing.StartingEntries(snapshot, "local")).Request.Parameters["id"]);
        }

        [Theory]
        [InlineData("coordinates")]
        [InlineData(" COORDINATES ")]
        [InlineData("\tCoordinates\r\n")]
        public void CoordinateSourceAcceptsCaseAndWhitespaceWithoutRewritingConfiguration(string source)
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalRadioSource = source;
            config.UseCoordinates = true;
            config.LatLon = "10,20";
            ConfigurationSnapshot.Validate(config);
            var snapshot = new ConfigurationSnapshot(config);
            Assert.True(snapshot.Enabled("local"));
            Assert.Equal("coordinates", snapshot.LocalSource);
            Assert.Equal("local", Assert.Single(TuneInBrowsing.StartingEntries(snapshot, "local")).Request.Parameters["c"]);
            Assert.Equal(source, config.LocalRadioSource);
            Assert.Equal(source, snapshot.Value.LocalRadioSource);
            config.LatLon = "invalid";
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            Assert.False(new ConfigurationSnapshot(config).Enabled("local"));
        }

        [Theory]
        [InlineData("   ", false)]
        [InlineData("   ", true)]
        [InlineData("unknown", false)]
        [InlineData("unknown", true)]
        public void UnrecognizedLocalSourceNeverFallsBackToSavedRegionsOrCoordinates(string source, bool useCoordinates)
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalRadioSource = source;
            config.UseCoordinates = useCoordinates;
            config.LatLon = "10,20";
            config.LocalCities.Add(new CatalogSelection { Id = "r1" });
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            Assert.False(new ConfigurationSnapshot(config).Enabled("local"));
        }

        [Theory]
        [InlineData("regions", null)]
        [InlineData("regions", "all")]
        [InlineData("regions", "selected")]
        [InlineData("cities", "all")]
        [InlineData(" Cities ", "all")]
        [InlineData(" REGIONS ", "selected")]
        public void SavedLocalSourceRequiresAnEnabledValidRegion(string source, string mode)
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalRadioSource = source;
            config.LocalMode = mode;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            Assert.False(new ConfigurationSnapshot(config).Enabled("local"));
            config.LocalCities.Add(new CatalogSelection { Id = "r1", Enabled = false });
            config.LocalCities.Add(new CatalogSelection { Id = "invalid", Enabled = true });
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            var snapshot = new ConfigurationSnapshot(config);
            Assert.False(snapshot.Enabled("local"));
            Assert.Throws<InvalidOperationException>(() => TuneInBrowsing.StartingEntries(snapshot, "local"));
            config.LocalCities.Clear();
            config.EnableLocalRadio = false;
            ConfigurationSnapshot.Validate(config);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("all")]
        [InlineData("selected")]
        public async Task SavedLocalSourceBrowsesOnlyEnabledSavedRegions(string mode)
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalRadioSource = "regions";
            config.LocalMode = mode;
            config.LocalCities.Add(new CatalogSelection { Id = "r10", Enabled = true });
            config.LocalCities.Add(new CatalogSelection { Id = "r20", Enabled = false });
            ConfigurationSnapshot.Validate(config);
            var requests = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                requests.Add(request.Parameters["id"]);
                return Task.FromResult(Opml("<outline type='audio' text='Local station' guide_id='s1'/>"));
            });
            var snapshot = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(snapshot, "local");
            Assert.Single((await browser.GetItemsAsync(root.Id, Token)).Items);
            Assert.Equal(new[] { "r10" }, requests);
        }

        [Fact]
        public void TopicScopesInvalidateOnlyRelatedCategoryRebindingAndKeepAllCompatible()
        {
            var config = Ready();
            config.EnableTalk = config.EnableSports = true;
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var browser = new TuneInBrowsing(directory, _ => null);
            var before = directory.Snapshot();
            var talk = browser.CategoryRoot(before, "talk").Id;
            var sports = browser.CategoryRoot(before, "sports").Id;
            config.TalkMode = "ALL";
            config.TalkIds.Add("g214");
            Assert.Equal(before.Key, directory.Snapshot().Key);
            config.TalkMode = "selected";
            config.TalkIds.Add("c25212376");
            var after = directory.Snapshot();
            Assert.NotEqual(before.Key, after.Key);
            Assert.NotEqual(before.DiscoveryKey, after.DiscoveryKey);
            Assert.Throws<InvalidOperationException>(() => directory.Resolve(after, talk));
            Assert.Throws<InvalidOperationException>(() => directory.CategoryRebinder(before, after, "talk"));
            Assert.Equal(browser.CategoryRoot(after, "sports").Id, directory.CategoryRebinder(before, after, "sports")(sports));
            config.TalkIds.Reverse();
            config.TalkIds.Add("g214");
            Assert.Equal(after.Key, directory.Snapshot().Key);
            Assert.DoesNotContain("c25212376", before.TopicIds("talk"));
            config.TalkIds.Add("https://example.test/");
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SettingsSaveHistoryDistinguishesFreshAndLegacyBrowsingWithoutChangingScope(bool browsingEnabled)
        {
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using var empty = new StringReader("<PluginConfiguration/>");
            var fresh = (PluginConfiguration)serializer.Deserialize(empty);
            Assert.False(fresh.SettingsSaved);
            var key = new ConfigurationSnapshot(fresh).Key;
            fresh.SettingsSaved = true;
            Assert.Equal(key, new ConfigurationSnapshot(fresh).Key);
            var legacyXml = "<PluginConfiguration><SchemaVersion>1</SchemaVersion><ConfigurationCompleted>"
                + XmlConvert.ToString(browsingEnabled) + "</ConfigurationCompleted>";
            using var legacy = new StringReader(legacyXml + "</PluginConfiguration>");
            var existing = (PluginConfiguration)serializer.Deserialize(legacy);
            Assert.True(existing.SettingsSaved);
            Assert.Equal("all", existing.TalkMode);
            Assert.Equal("all", existing.SportsMode);
            Assert.Equal("all", existing.PodcastsMode);
            using var explicitFalse = new StringReader(legacyXml + "<SettingsSaved>false</SettingsSaved></PluginConfiguration>");
            Assert.False(((PluginConfiguration)serializer.Deserialize(explicitFalse)).SettingsSaved);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OptionalChecksChoiceSurvivesSerializationWithoutChangingCatalogScope(bool skip)
        {
            var config = Ready();
            var key = new ConfigurationSnapshot(config).Key;
            config.SkipOptionalStartupChecks = skip;
            Assert.Equal(key, new ConfigurationSnapshot(config).Key);
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using var writer = new StringWriter();
            serializer.Serialize(writer, config);
            using var reader = new StringReader(writer.ToString());
            Assert.Equal(skip, ((PluginConfiguration)serializer.Deserialize(reader)).SkipOptionalStartupChecks);
        }

        [Fact]
        public void PersistedConfigurationRoundTripsAllDeclaredSettings()
        {
            var config = new PluginConfiguration();
            var properties = typeof(PluginConfiguration).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (var property in properties)
            {
                var type = property.PropertyType;
                object value;
                if (type == typeof(string)) value = "saved-" + property.Name;
                else if (type == typeof(bool)) value = !(bool)property.GetValue(config);
                else if (type == typeof(bool?)) value = true;
                else if (type == typeof(int) || type == typeof(int?)) value = 7;
                else if (type == typeof(DateTime?)) value = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                else if (type == typeof(List<string>)) value = new List<string> { "saved-item" };
                else if (type == typeof(List<CatalogSelection>)) value = new List<CatalogSelection>
                {
                    new CatalogSelection { Id = "g1", Name = "Saved", Path = "A/B", AncestorIds = new List<string> { "g2" }, Enabled = false }
                };
                else if (type == typeof(List<CategoryRefreshSchedule>)) value = new List<CategoryRefreshSchedule>
                {
                    new CategoryRefreshSchedule { Category = "talk", IntervalHours = 24 }
                };
                else throw new InvalidOperationException("Add a round-trip value for " + property.Name);
                property.SetValue(config, value);
            }

            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using var writer = new StringWriter();
            serializer.Serialize(writer, config);
            using var reader = new StringReader(writer.ToString());
            var restored = (PluginConfiguration)serializer.Deserialize(reader);
            foreach (var property in properties)
                Assert.Equal(System.Text.Json.JsonSerializer.Serialize(property.GetValue(config), property.PropertyType),
                    System.Text.Json.JsonSerializer.Serialize(property.GetValue(restored), property.PropertyType));
        }

        [Fact]
        public void FullSettingsSavesCannotOverwriteOrRaceTheReportingRepository()
        {
            var root = Path.Combine(Path.GetTempPath(), $"tunein-repository-save-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var paths = new Mock<MediaBrowser.Common.Configuration.IApplicationPaths>();
                paths.SetupGet(value => value.DataPath).Returns(root);
                paths.SetupGet(value => value.PluginConfigurationsPath).Returns(root);
                var serializer = new Mock<MediaBrowser.Model.Serialization.IXmlSerializer>();
                var saved = new PluginConfiguration { DiagnosticsIssueRepository = "owner/repo" };
                serializer.SetReturnsDefault<object>(saved);
                serializer.SetReturnsDefault<PluginConfiguration>(saved);
                var plugin = new Plugin(paths.Object, serializer.Object);
                typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("AssemblyFilePath").SetValue(plugin, typeof(Plugin).Assembly.Location);
                plugin.SetStartupInfo(_ => { });
                PluginConfiguration StaleTab(string repository) =>
                    new PluginConfiguration { EnableTalk = true, DiagnosticsIssueRepository = repository };

                plugin.SettingsLock.Set(false);
                plugin.UpdateConfiguration(StaleTab("stale/repo"));
                Assert.Equal("owner/repo", plugin.Configuration.DiagnosticsIssueRepository);
                Assert.True(plugin.Configuration.EnableTalk);
                Assert.True(plugin.SettingsLock.IsLocked);

                // A repository-only save works while locked, keeps the lock and leaves other settings alone.
                plugin.SaveDiagnosticsIssueRepository("MediaBrowser/TuneIn", "owner/repo");
                Assert.True(plugin.SettingsLock.IsLocked);
                Assert.True(plugin.Configuration.EnableTalk);
                Assert.Equal("MediaBrowser/TuneIn", plugin.Configuration.DiagnosticsIssueRepository);

                // A tab that loaded before that save still sends the old value in its full save.
                plugin.SettingsLock.Set(false);
                plugin.UpdateConfiguration(StaleTab("owner/repo"));
                Assert.Equal("MediaBrowser/TuneIn", plugin.Configuration.DiagnosticsIssueRepository);
                plugin.SettingsLock.Set(false);
                plugin.UpdateConfiguration(StaleTab(null));
                Assert.Equal("MediaBrowser/TuneIn", plugin.Configuration.DiagnosticsIssueRepository);
                Assert.Throws<InvalidOperationException>(() => plugin.SaveDiagnosticsIssueRepository("stale/repo", "owner/repo"));
                Assert.Equal("MediaBrowser/TuneIn", plugin.Configuration.DiagnosticsIssueRepository);

                // Concurrent saves are serialized: exactly one compare-and-swap wins and full saves never change it.
                plugin.SettingsLock.Set(false);
                var winners = new System.Collections.Concurrent.ConcurrentBag<string>();
                var saves = Enumerable.Range(0, 16).Select(index => System.Threading.Tasks.Task.Run(() =>
                {
                    if (index % 4 == 0)
                    {
                        try { plugin.UpdateConfiguration(StaleTab("stale/repo")); }
                        catch (InvalidOperationException) { }
                        return;
                    }
                    var candidate = "owner/candidate" + index;
                    try { plugin.SaveDiagnosticsIssueRepository(candidate, "MediaBrowser/TuneIn"); winners.Add(candidate); }
                    catch (InvalidOperationException) { }
                })).ToArray();
                System.Threading.Tasks.Task.WaitAll(saves);
                Assert.Equal(Assert.Single(winners), plugin.Configuration.DiagnosticsIssueRepository);
                Assert.True(plugin.Configuration.EnableTalk);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void OptionalPreferenceRequiresManualUnlockAndPreservesTheLockState()
        {
            var root = Path.Combine(Path.GetTempPath(), $"tunein-preference-lock-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var paths = new Mock<MediaBrowser.Common.Configuration.IApplicationPaths>();
                paths.SetupGet(value => value.DataPath).Returns(root);
                paths.SetupGet(value => value.PluginConfigurationsPath).Returns(root);
                var serializer = new Mock<MediaBrowser.Model.Serialization.IXmlSerializer>();
                var saved = new PluginConfiguration();
                serializer.SetReturnsDefault<object>(saved);
                serializer.SetReturnsDefault<PluginConfiguration>(saved);
                var plugin = new Plugin(paths.Object, serializer.Object);
                typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("AssemblyFilePath").SetValue(plugin, typeof(Plugin).Assembly.Location);
                plugin.SetStartupInfo(_ => { });
                var config = plugin.Configuration;
                Assert.False(plugin.LockSettingsOnPanelOpen().Locked);
                config.SchemaVersion = 1;
                config.ConfigurationCompleted = true;
                config.SettingsSaved = true;
                config.SkipOptionalStartupChecks = true;
                var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(null), () => null,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                Assert.True(plugin.LockSettingsOnPanelOpen().Locked);
                Assert.True(plugin.SettingsLock.IsLocked);
                Assert.Throws<InvalidOperationException>(() => plugin.SetOptionalStartupChecks(false, refresh));
                Assert.True(config.SkipOptionalStartupChecks);
                plugin.SettingsLock.Set(false);
                plugin.SetOptionalStartupChecks(false, refresh);
                Assert.False(config.SkipOptionalStartupChecks);
                Assert.False(plugin.SettingsLock.IsLocked);
                Assert.False(new TuneInSettingsLockStore(Path.Combine(root, "tunein-fork-settings-lock.xml")).IsLocked);
                Assert.True(plugin.LockSettingsOnPanelOpen().Locked);
                Assert.Throws<InvalidOperationException>(() => plugin.SetOptionalStartupChecks(false, refresh));
                plugin.SettingsLock.Set(false);
                plugin.UpdateConfiguration(new PluginConfiguration
                {
                    SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true
                });
                Assert.True(new TuneInSettingsLockStore(Path.Combine(root, "tunein-fork-settings-lock.xml")).IsLocked);
                Assert.Throws<InvalidOperationException>(() => plugin.SetOptionalStartupChecks(false, refresh));
                Assert.True(plugin.SettingsLock.IsLocked);
                Assert.Throws<InvalidOperationException>(() => plugin.UpdateConfiguration(new PluginConfiguration()));
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void DiscoveryRiskAcceptanceRequiresFreshServerTokenAndUnlockedSettings()
        {
            var root = Path.Combine(Path.GetTempPath(), $"tunein-discovery-consent-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var paths = new Mock<MediaBrowser.Common.Configuration.IApplicationPaths>();
                paths.SetupGet(value => value.DataPath).Returns(root);
                paths.SetupGet(value => value.PluginConfigurationsPath).Returns(root);
                var serializer = new Mock<MediaBrowser.Model.Serialization.IXmlSerializer>();
                var saved = new PluginConfiguration { EnableDiscoveryProgressiveImport = true };
                serializer.SetReturnsDefault<object>(saved);
                serializer.SetReturnsDefault<PluginConfiguration>(saved);
                var plugin = new Plugin(paths.Object, serializer.Object);
                typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("AssemblyFilePath").SetValue(plugin, typeof(Plugin).Assembly.Location);
                plugin.SetStartupInfo(_ => { });
                var directory = new TuneInDirectory(() => plugin.Configuration, (_, __) => throw new InvalidOperationException());
                var store = new TuneInRefreshStore(Path.Combine(root, "refresh.xml"));
                using var refresh = new TuneInRefresh(directory, store, () => null,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                Assert.False(new TuneInChannel(directory, null, null).DiscoveryBridgeEnabled());
                var forged = new PluginConfiguration
                {
                    EnableDiscoveryProgressiveImport = true,
                    DiscoveryImportRiskVersion = Plugin.DiscoveryImportRiskVersion,
                    DiscoveryImportRiskAcceptedUtc = DateTime.UtcNow
                };
                Assert.Throws<InvalidOperationException>(() => plugin.UpdateConfiguration(forged));
                Assert.Throws<InvalidOperationException>(() => plugin.AcknowledgeDiscoveryRisk(Plugin.DiscoveryImportRiskVersion, false, refresh));
                plugin.SettingsLock.Set(true);
                Assert.Throws<InvalidOperationException>(() => plugin.AcknowledgeDiscoveryRisk(Plugin.DiscoveryImportRiskVersion, true, refresh));
                plugin.SettingsLock.Set(false);
                store.WriteRecovery(new TuneInRefreshRecovery { ConfigurationKey = directory.Snapshot().Key });
                var token = plugin.AcknowledgeDiscoveryRisk(Plugin.DiscoveryImportRiskVersion, true, refresh);
                Assert.NotNull(store.ReadRecovery());
                var accepted = new PluginConfiguration { EnableDiscoveryProgressiveImport = true, DiscoveryImportRiskToken = token };
                plugin.UpdateConfiguration(accepted);
                Assert.Equal(Plugin.DiscoveryImportRiskVersion, accepted.DiscoveryImportRiskVersion);
                Assert.NotNull(accepted.DiscoveryImportRiskAcceptedUtc);
                Assert.Null(accepted.DiscoveryImportRiskToken);
                Assert.True(new TuneInChannel(directory, null, null).DiscoveryBridgeEnabled());
                plugin.SettingsLock.Set(false);
                plugin.UpdateConfiguration(new PluginConfiguration());
                Assert.False(new TuneInChannel(directory, null, null).DiscoveryBridgeEnabled());
                plugin.SettingsLock.Set(false);
                Assert.Throws<InvalidOperationException>(() => plugin.UpdateConfiguration(
                    new PluginConfiguration { EnableDiscoveryProgressiveImport = true, DiscoveryImportRiskToken = token }));
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void SettingsUseDefaultMenuSectionAndRemainTheMainPluginPage()
        {
            var plugin = new Plugin(Mock.Of<MediaBrowser.Common.Configuration.IApplicationPaths>(),
                Mock.Of<MediaBrowser.Model.Serialization.IXmlSerializer>());
            var pages = plugin.GetPages().ToList();
            var settings = Assert.Single(pages, page => page.EnableInMainMenu);
            Assert.Equal("tunein", settings.Name);
            Assert.Equal("TuneIn", settings.DisplayName);
            Assert.Null(settings.MenuSection);
            Assert.True(settings.IsMainConfigPage);
            Assert.False(settings.EnableInUserMenu);
            Assert.EndsWith(".Configuration.configPage.html", settings.EmbeddedResourcePath);
            var icon = XDocument.Parse(settings.MenuIcon);
            Assert.Equal("svg", icon.Root.Name.LocalName);
            Assert.Equal("1em", icon.Root.Attribute("width")?.Value);
            Assert.Equal("1em", icon.Root.Attribute("height")?.Value);
            Assert.Equal("true", icon.Root.Attribute("aria-hidden")?.Value);
            using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream("MediaBrowser.Plugins.TuneIn.Images.tunein-menu.svg"))
            using (var reader = new StreamReader(stream))
                Assert.Equal(reader.ReadToEnd(), settings.MenuIcon);
            Assert.False(pages.Single(page => page.Name == "tuneinjs").EnableInMainMenu);
        }

        [Fact]
        public void PluginAssemblyEmbedsTheCurrentControlPanel()
        {
            var assembly = typeof(Plugin).Assembly;
            using var htmlStream = assembly.GetManifestResourceStream("MediaBrowser.Plugins.TuneIn.Configuration.configPage.html");
            using var jsStream = assembly.GetManifestResourceStream("MediaBrowser.Plugins.TuneIn.Configuration.configPage.js");
            Assert.NotNull(htmlStream);
            Assert.NotNull(jsStream);
            using var htmlReader = new StreamReader(htmlStream);
            using var jsReader = new StreamReader(jsStream);
            var html = htmlReader.ReadToEnd();
            var script = jsReader.ReadToEnd();
            Assert.Contains(">Settings<span class=\"settingsSavedState\"></span></summary>", html);
            Assert.Contains("Enable TuneIn Station Filtering", html);
            Assert.Contains("TuneIn Library Content Deletion", html);
            Assert.Contains("<div class=\"tuneInPanelLayout\">", html);
            Assert.Contains("class=\"tuneInSection tuneInNeutralPanel tuneInRefresh\"", html);
            Assert.Contains("class=\"tuneInActivity maintenanceIndicator\"", html);
            Assert.Contains("class=\"tuneInActivity refreshIndicator\"", html);
            Assert.Contains("Please go to the Catalog Refresh section", script);
        }

        [Theory]
        [InlineData("MIT.txt", "The above copyright notice and this permission notice shall be included")]
        [InlineData("ThirdPartyNotices.txt", "Preserve these notices and licenses when redistributing")]
        public void StandalonePluginIncludesRequiredLicenseDocuments(string resource, string notice)
        {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(
                "MediaBrowser.Plugins.TuneIn.Licenses." + resource);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            Assert.Contains(notice, reader.ReadToEnd());
        }

        [Fact]
        public async Task LegacyConfigurationAndChannelRootNeverCrawlTheCatalog()
        {
            var config = new PluginConfiguration { Username = "legacy", LatLon = "10,20", EnableTalk = true };
            var calls = 0;
            var directory = new TuneInDirectory(() => config, (request, token) => { calls++; return Task.FromResult(Opml("")); });
            var channel = new TuneInChannel(directory);
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = "subcat_http://localhost" }, Token)).Items);
            config.SchemaVersion = 1;
            config.ConfigurationCompleted = true;
            config.EnableLanguage = true;
            config.EnableLocalRadio = true;
            var roots = (await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items;
            Assert.Equal(new[] { "By Language", "Talk" }, roots.Select(root => root.Name));
            Assert.Equal(0, calls);
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItemMediaInfo("stream_http://localhost", Token));
        }

        [Fact]
        public async Task AllEightConfiguredCategoriesAppearWithoutRequests()
        {
            var config = Ready();
            config.EnableLocalRadio = config.EnableMusic = config.EnableLanguage = config.EnableLocation = true;
            config.EnableTalk = config.EnableSports = config.EnablePodcasts = config.EnableFavorites = true;
            config.Username = "listener";
            config.LocalCities.Add(Selection("r1"));
            config.Music.Add(Selection("g1"));
            config.Languages.Add(Selection("l1"));
            config.Locations.Add(Selection("r2"));
            var directory = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected network request."));
            var root = await new TuneInChannel(directory).GetChannelItems(new InternalChannelItemQuery(), Token);
            Assert.Equal(new[] { "My Favorites", "Local Radio", "Music", "By Language", "By Location", "Talk", "Sports", "Podcasts" },
                root.Items.Select(i => i.Name));
            config.EnableFavorites = config.EnableMusic = false;
            root = await new TuneInChannel(directory).GetChannelItems(new InternalChannelItemQuery(), Token);
            Assert.Equal(new[] { "Local Radio", "By Language", "By Location", "Talk", "Sports", "Podcasts" },
                root.Items.Select(i => i.Name));
        }

        [Fact]
        public async Task SavedSelectionsAreListedLocallyBeforeBrowsingTheirExactNode()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.Music.Add(Selection("g19", "music"));
            config.Music.Add(new CatalogSelection { Id = "g20", Enabled = false });
            var calls = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            { calls.Add(request.Url); return Task.FromResult(Opml("")); });
            var channel = new TuneInChannel(directory);
            var root = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            var selection = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = root.Id }, Token)).Items);
            Assert.Equal("g19", selection.Name);
            Assert.Empty(calls);
            await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = selection.Id }, Token);
            Assert.Contains("id=g19", Assert.Single(calls));
        }

        [Fact]
        public async Task LocalRadioRequiresOneSourceAndRetainsOtherSourceValues()
        {
            var config = Ready();
            config.EnableLocalRadio = true;
            config.LocalCities.Add(Selection("r10"));
            config.LocalCities.Add(Selection("r20"));
            config.UseCoordinates = true;
            config.LatLon = " 10.00, -20.0 ";
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests.Add(request);
                return Task.FromResult(Opml("<outline type='audio' text='Station' guide_id='s1'/>"));
            });
            var channel = new TuneInChannel(directory);
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            Assert.Empty(requests);
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.LocalRadioSource = "coordinates";
            ConfigurationSnapshot.Validate(config);
            var root = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = root.Id }, Token)).Items);
            Assert.Equal("10,-20", Assert.Single(requests).Parameters["latlon"]);
            config.LocalRadioSource = "regions";
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.UseCoordinates = false;
            ConfigurationSnapshot.Validate(config);
            var regions = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = regions.Id }, Token)).Items);
            Assert.Equal(new[] { "r10", "r20" }, requests.Skip(1).Select(r => r.Parameters["id"]));
            Assert.Equal(" 10.00, -20.0 ", config.LatLon);
            config.EnableLocalRadio = false;
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            Assert.Equal(3, requests.Count);
        }

        [Theory]
        [InlineData("")]
        [InlineData("NaN,0")]
        [InlineData("Infinity,0")]
        [InlineData("0,-Infinity")]
        [InlineData("91,0")]
        [InlineData("0,181")]
        [InlineData("1,2,3")]
        [InlineData("1,")]
        public void InvalidCoordinatesAreRejectedOnlyWhenOptedIn(string coordinates)
        {
            var config = Ready();
            config.LatLon = coordinates;
            config.UseCoordinates = true;
            config.EnableLocalRadio = true;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            Assert.False(new ConfigurationSnapshot(config).Enabled("local"));
            config.EnableLocalRadio = false;
            ConfigurationSnapshot.Validate(config);
        }

        [Fact]
        public void CoordinatesNormalizeUsingInvariantCultureAndAcceptBounds()
        {
            var old = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
                Assert.True(ConfigurationSnapshot.TryCoordinates("-90.0,180.0", out var value));
                Assert.Equal("-90,180", value);
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = old; }
        }

        [Fact]
        public async Task SelectorsAreLazyCacheBranchesAndRejectUnloadedParents()
        {
            var config = Ready();
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests.Add(request);
                var id = request.Parameters.GetValueOrDefault("id");
                return Task.FromResult(Opml(id == "r0" ? Link("r2", "City") + "<outline type='audio' guide_id='s1'/>"
                    : id == "r2" ? Link("r2", "City") + Link("r3", "District") : Link("g1", "Genre")));
            });
            Assert.Empty(requests);
            await Assert.ThrowsAsync<ArgumentException>(() => directory.SelectAsync("music", "g7", false, Token));
            Assert.Empty(requests);
            var root = await directory.SelectAsync("music", null, false, Token);
            Assert.Equal("music", Assert.Single(requests).Parameters["c"]);
            Assert.Equal(new[] { "music" }, Assert.Single(root.Items).AncestorIds);
            await directory.SelectAsync("music", null, false, Token);
            Assert.Single(requests);
            await directory.SelectAsync("music", null, true, Token);
            Assert.Equal(2, requests.Count);
            var locations = await directory.SelectAsync("location", null, false, Token);
            Assert.True(locations.ContainsStationMetadata);
            var child = await directory.SelectAsync("location", "r2", false, Token);
            Assert.Equal(new[] { "r0", "r2" }, Assert.Single(child.Items).AncestorIds);
            Assert.Equal("City / District", child.Items[0].Path);
            Assert.All(requests, r => Assert.Equal("Browse.ashx", r.Method));
            await Assert.ThrowsAsync<ArgumentException>(() => directory.SelectAsync("presets", null, false, Token));
        }

        [Fact]
        public async Task LocalizedSelectorsAreIsolatedAndRetainCanonicalSavedLabels()
        {
            var requests = new List<DirectoryRequest>();
            var config = Ready();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests.Add(request);
                var locale = request.Parameters.GetValueOrDefault("locale");
                var id = request.Parameters.GetValueOrDefault("id");
                var root = id == "r0";
                var name = locale == "de-de" ? (root ? "Europa" : "Deutschland")
                    : locale == "ja-jp" ? (root ? "Europe JA" : "Germany JA")
                    : root ? "Europe" : "Germany";
                return Task.FromResult(Opml(Link(root ? "r2" : "r3", name)));
            });
            var german = Assert.Single((await directory.SelectAsync("location", null, false, Token, locale: "de-DE")).Items);
            var japanese = Assert.Single((await directory.SelectAsync("location", null, false, Token, locale: "ja-JP")).Items);
            var english = Assert.Single((await directory.SelectAsync("location", null, false, Token)).Items);
            Assert.Equal("Europa", german.Name);
            Assert.Equal("Europe JA", japanese.Name);
            Assert.Equal("Europe", german.CanonicalName);
            Assert.Equal("Europe", english.Name);
            Assert.Equal(3, requests.Count);
            Assert.Equal("en", requests[0].Parameters["locale"]);
            var child = Assert.Single((await directory.SelectAsync("location", "r2", false, Token, locale: "de-DE")).Items);
            Assert.Equal("Europa / Deutschland", child.Path);
            Assert.Equal("Europe / Germany", child.CanonicalPath);
            Assert.Equal(5, requests.Count);
            await directory.SelectAsync("location", "r2", false, Token, locale: "de-DE");
            Assert.Equal(5, requests.Count);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                directory.SelectAsync("location", null, false, Token, locale: "../de"));
        }

        [Theory]
        [InlineData("language")]
        [InlineData("local")]
        public async Task LanguageAndLocalSelectorsUseProviderTranslationsWithoutChangingCanonicalChoices(string category)
        {
            var config = Ready();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                var translated = request.Parameters.GetValueOrDefault("locale") == "ja";
                var name = translated ? "日本語" : "Japanese";
                var row = category == "language"
                    ? $"<outline type='link' text='{name}' URL='https://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l1'/>"
                    : Link("r1", name);
                return Task.FromResult(Opml(row));
            });
            var item = Assert.Single((await directory.SelectAsync(category, null, false, Token, locale: "ja")).Items);
            Assert.Equal(category == "language" ? "l1" : "r1", item.Id);
            Assert.Equal("日本語", item.Name);
            Assert.Equal("Japanese", item.CanonicalName);
            Assert.Equal("Japanese", item.CanonicalPath);
        }

        [Fact]
        public async Task LocalizedSelectorsKeepCanonicalIdsWhenProviderResultsDiffer()
        {
            var config = Ready();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                var locale = request.Parameters.GetValueOrDefault("locale");
                return Task.FromResult(Opml(locale == "de-de"
                   ? Link("r2", "Europa") + Link("r9", "Extra")
                   : Link("r2", "Europe") + Link("r3", "Asia")));
            });
            var result = await directory.SelectAsync("location", null, false, Token, locale: "de-DE");
            Assert.Equal(new[] { "r2", "r3" }, result.Items.Select(item => item.Id));
            Assert.Equal(new[] { "Europa", "Asia" }, result.Items.Select(item => item.Name));
            Assert.Equal(new[] { "Europe", "Asia" }, result.Items.Select(item => item.CanonicalName));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                directory.SelectAsync("location", "r9", false, Token, locale: "de-DE"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                directory.SelectAsync("location", "r2", false, Token, locale: "ja-JP"));
        }

        [Fact]
        public async Task LocalizedSelectorProviderFailureIsNotHidden()
        {
            var config = Ready();
            var directory = new TuneInDirectory(() => config, (request, token) =>
                request.Parameters.GetValueOrDefault("locale") == "de-de"
                   ? Task.FromException<XDocument>(new IOException("Provider unavailable"))
                   : Task.FromResult(Opml(Link("g1", "Rock"))));
            await Assert.ThrowsAsync<IOException>(() =>
                directory.SelectAsync("music", null, false, Token, locale: "de-DE"));
            Assert.Equal("Rock", Assert.Single((await directory.SelectAsync("music", null, false, Token)).Items).Name);
        }

        [Fact]
        public async Task LanguageExpandsProviderGroupsWithoutSavingThemAsLanguages()
        {
            var config = Ready();
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests.Add(request);
                var markup = request.Parameters.ContainsKey("filter")
                    ? "<outline type='link' text='Music' URL='http://opml.radiotime.com/Browse.ashx?id=c424724&amp;filter=l122'/>"
                    : "<outline type='link' text='Arabic' URL='http://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l122'/>";
                return Task.FromResult(Opml(markup));
            });
            var language = Assert.Single((await directory.SelectAsync("language", null, false, Token)).Items);
            Assert.True(language.CanExpand && language.CanSelect);
            Assert.Single(requests);
            var group = Assert.Single((await directory.SelectAsync("language", language.Id, false, Token)).Items);
            Assert.Equal("Arabic / Music", group.Path);
            Assert.False(group.CanSelect || group.CanExpand);
            Assert.Equal("l122", requests[1].Parameters["filter"]);
            await directory.SelectAsync("language", language.Id, false, Token);
            Assert.Equal(2, requests.Count);
        }

        [Fact]
        public async Task SelectorChangesInvalidateCacheAndRejectInflightResults()
        {
            var config = Ready();
            var response = new TaskCompletionSource<XDocument>();
            var directory = new TuneInDirectory(() => config, (request, token) => response.Task);
            var operation = directory.SelectAsync("music", null, false, Token);
            config.EnableTalk = true;
            response.SetResult(Opml(Link("g1")));
            await Assert.ThrowsAsync<OperationCanceledException>(() => operation);
            await Assert.ThrowsAsync<ArgumentException>(() => directory.SelectAsync("music", "g1", false, Token));
        }

        [Fact]
        public async Task SignedNavigationSurvivesSerializedRestartButRejectsChangesAndTampering()
        {
            var config = Ready();
            config.EnableTalk = true;
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(Opml("")));
            var id = directory.Register(directory.Snapshot(), new NavigationEntry { Category = "talk", StationId = "s1" });
            Assert.True(id.Length < 6000);
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, config);
                using (var reader = new StringReader(writer.ToString())) config = (PluginConfiguration)serializer.Deserialize(reader);
            }
            var restarted = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected request."));
            Assert.Equal("s1", restarted.Resolve(restarted.Snapshot(), id).StationId);
            var tampered = (id[0] == 'A' ? "B" : "A") + id.Substring(1);
            Assert.Throws<InvalidOperationException>(() => restarted.Resolve(restarted.Snapshot(), tampered));
            Assert.Throws<InvalidOperationException>(() => restarted.Resolve(restarted.Snapshot(), new string('A', 6001)));
            config.EnableTalk = false;
            var channel = new TuneInChannel(restarted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItemMediaInfo(id, Token));
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItems(new InternalChannelItemQuery { FolderId = id }, Token));
        }

        [Fact]
        public async Task RemovedSelectionInvalidatesPreviouslyPlayableStations()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.Music.Add(Selection("g1"));
            var directory = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected request."));
            var id = directory.Register(directory.Snapshot(), new NavigationEntry { Category = "music", SelectionId = "g1", StationId = "s1" });
            config.Music[0].Enabled = false;
            await Assert.ThrowsAsync<InvalidOperationException>(() => new TuneInChannel(directory).GetChannelItemMediaInfo(id, Token));
        }

        [Fact]
        public async Task ValidSignedStationsStillUseTheBasePlaybackResolver()
        {
            BaseExtensions.CryptographyProvider = new TestCryptoProvider();
            var config = Ready();
            config.EnableTalk = true;
            var directory = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected catalog request."));
            var id = directory.Register(directory.Snapshot(), new NavigationEntry { Category = "talk", StationId = "s1" });
            var client = new Mock<IHttpClient>(MockBehavior.Strict);
            string requested = null;
            client.Setup(c => c.SendAsync(It.IsAny<HttpRequestOptions>(), "GET"))
                .Callback<HttpRequestOptions, string>((request, method) => requested = request.Url)
                .ReturnsAsync(new HttpResponseInfo { StatusCode = System.Net.HttpStatusCode.OK,
                    Content = new MemoryStream(Encoding.UTF8.GetBytes("https://example.com/live.mp3\n")) });
            var host = new Mock<MediaBrowser.Controller.IServerApplicationHost>();
            host.Setup(value => value.GetLocalApiUrl(System.Net.IPAddress.Loopback)).Returns("http://127.0.0.1:8096/emby");
            var source = Assert.Single(await new TuneInChannel(directory, client.Object, Mock.Of<ILogger>(), host.Object)
                .GetChannelItemMediaInfo(id, Token));
            Assert.StartsWith("http://127.0.0.1:8096/emby/TuneIn/Playback/", source.Path);
            Assert.StartsWith("tunein-relay-v1-", source.Id);
            Assert.StartsWith("https://opml.radiotime.com/Tune.ashx?", requested);
            Assert.Contains("id=s1", requested);
            client.VerifyAll();
        }

        private sealed class TestCryptoProvider : ICryptoProvider
        {
            public Guid GetMD5(string value) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(value)));
            public async Task<byte[]> ComputeMD5Async(Stream stream, CancellationToken token) =>
                await MD5.HashDataAsync(stream, token);
            public Guid GetMD5(ReadOnlySpan<char> value) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(value.ToString())));
            public byte[] ComputeMD5(Stream stream) { using (var hash = MD5.Create()) return hash.ComputeHash(stream); }
            public ReadOnlySpan<byte> ComputeMD5(ReadOnlySpan<byte> value) => MD5.HashData(value);
            public ReadOnlySpan<byte> ComputeSHA1(ReadOnlySpan<byte> value) => SHA1.HashData(value);
        }

        [Fact]
        public async Task MusicAndGeographyRejectParentAndCrossCategoryLinks()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.Music.Add(Selection("g19", "music", "c4"));
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(Opml(
                Link("c4", "Parent") + Link("g20", "Child") + Link("r1", "Geography")
                + "<outline type='link' text='Talk' URL='https://opml.radiotime.com/Browse.ashx?c=talk'/>"
                + "<outline key='related'><outline type='audio' guide_id='s99'/></outline>")));
            var snapshot = directory.Snapshot();
            var start = TuneInBrowsing.StartingEntries(snapshot, "music").Single();
            var folder = directory.Register(snapshot, start);
            var result = await new TuneInChannel(directory).GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, Token);
            Assert.Equal("Child", Assert.Single(result.Items).Name);
        }

        [Fact]
        public async Task MusicAllListsRelatedSubgenresOnceAndKeepsSubgenrePagesLeafward()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.MusicMode = "all";
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                if (request.Parameters.GetValueOrDefault("c") == "music")
                    return Task.FromResult(Opml(Link("c57941", "Dance &amp; Electronic") + Link("g22", "World Music")));
                if (request.Parameters.GetValueOrDefault("id") == "c57941")
                    return Task.FromResult(Opml("<outline type='audio' text='Dance station' guide_id='s1'/>"
                        + "<outline key='related' text='Explore Dance &amp; Electronic'>"
                        + Link("g403", "Trance") + Link("g2757", "House") + Link("g403", "Trance again")
                        + Link("c57941&amp;filter=s:popular", "Most Popular")
                        + Link("c57941&amp;pivot=country&amp;filter=s", "By Location")
                        + Link("c57941", "Self") + Link("r10", "Wrong id")
                        + "<outline type='link' text='Other category' URL='https://opml.radiotime.com/Browse.ashx?c=talk'/>"
                        + "<outline type='link' text='Playback' URL='https://opml.radiotime.com/Tune.ashx?id=s77'/>"
                        + "<outline text='Nested'>" + Link("g9999", "Nested genre") + "</outline>"
                        + "</outline>"));
                if (request.Parameters.GetValueOrDefault("id") == "g403")
                    return Task.FromResult(Opml("<outline type='audio' text='Trance station' guide_id='s2'/>"
                        + "<outline key='related'>" + Link("c57941", "Back") + Link("g2757", "House") + "</outline>"));
                if (request.Parameters.GetValueOrDefault("id") == "g2757")
                    return Task.FromResult(Opml("<outline type='audio' text='House station' guide_id='s3'/>"));
                if (request.Parameters.GetValueOrDefault("id") == "g22")
                    return Task.FromResult(Opml("<outline type='audio' text='World station' guide_id='s4'/>"));
                throw new InvalidOperationException("Unexpected request " + request.Url);
            });
            var snapshot = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(snapshot, "music");
            var genres = (await browser.GetItemsAsync(root.Id, Token)).Items;
            Assert.Equal(new[] { "Dance & Electronic", "World Music" }, genres.Select(i => i.Name).OrderBy(n => n));
            var dance = genres.Single(i => i.Name == "Dance & Electronic");
            Assert.False(directory.Resolve(snapshot, dance.Id).MusicSubgenre);
            var danceItems = (await browser.GetItemsAsync(dance.Id, Token)).Items;
            Assert.Single(danceItems, i => i.Type == ChannelItemType.Media && i.Name == "Dance station");
            var subgenres = danceItems.Where(i => i.Type == ChannelItemType.Folder).ToList();
            Assert.Equal(new[] { "House", "Trance" }, subgenres.Select(i => i.Name).OrderBy(n => n));
            var trance = subgenres.Single(i => i.Name == "Trance");
            var tranceEntry = directory.Resolve(snapshot, trance.Id);
            Assert.True(tranceEntry.MusicSubgenre);
            Assert.Equal(new[] { "id" }, tranceEntry.Request.Parameters.Keys.ToArray());
            Assert.Equal("g403", tranceEntry.Request.Parameters["id"]);
            // The subgenre page repeats its parent and sibling in related; the flagged entry stays a leaf.
            var tranceItems = (await browser.GetItemsAsync(trance.Id, Token)).Items;
            Assert.Equal("Trance station", Assert.Single(tranceItems).Name);
        }

        [Fact]
        public async Task MusicRelatedSubgenresStayOffFilteredPagesAndAboveSelectedGenres()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.MusicMode = "selected";
            config.Music.Add(Selection("c57941", "music", "g2757"));
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                if (request.Parameters.GetValueOrDefault("id") == "c57941" && !request.Parameters.ContainsKey("filter"))
                    return Task.FromResult(Opml("<outline type='audio' text='Dance station' guide_id='s1'/>"
                        + "<outline key='related'>" + Link("g403", "Trance") + Link("g2757", "House")
                        + Link("c57941", "Again") + "</outline>"));
                if (request.Parameters.GetValueOrDefault("id") == "c57941")
                    return Task.FromResult(Opml("<outline type='audio' text='Paged station' guide_id='s2'/>"
                        + "<outline key='related'>" + Link("g4577", "Breakbeats") + "</outline>"));
                throw new InvalidOperationException("Unexpected request " + request.Url);
            });
            var snapshot = directory.Snapshot();
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(snapshot, "music");
            var selection = Assert.Single((await browser.GetItemsAsync(root.Id, Token)).Items);
            var items = (await browser.GetItemsAsync(selection.Id, Token)).Items;
            Assert.Single(items, i => i.Type == ChannelItemType.Media && i.Name == "Dance station");
            Assert.Equal("Trance", Assert.Single(items, i => i.Type == ChannelItemType.Folder).Name);
            var paged = directory.Register(snapshot, new NavigationEntry
            {
                Category = "music", SelectionId = "c57941",
                Request = DirectoryRequest.ParseLink("https://opml.radiotime.com/Browse.ashx?id=c57941&filter=s"),
                Name = "More Stations"
            });
            Assert.Equal("Paged station", Assert.Single((await browser.GetItemsAsync(paged, Token)).Items).Name);
        }

        [Fact]
        public async Task LocalizedRefreshKeepsCanonicalIdentityAndFallsBackForMissingOrAmbiguousLabels()
        {
            var config = Ready();
            config.EnableTalk = true;
            var requests = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var locale = request.Parameters.GetValueOrDefault("locale");
                requests.Add(locale ?? "canonical");
                return Task.FromResult(locale == "de"
                    ? Opml("<outline type='audio' text='Eins' guide_id='s1'/>"
                        + "<outline type='audio' text='Zwei A' guide_id='s2'/>"
                        + "<outline type='audio' text='Zwei B' guide_id='s2'/>")
                    : Opml("<outline type='audio' text='One' guide_id='s1'/>"
                        + "<outline type='audio' text='Two' guide_id='s2'/>"
                        + "<outline type='audio' text='Three' guide_id='s3'/>"));
            });
            var snapshot = directory.Snapshot();
            var canonical = new TuneInBrowsing(directory, _ => null);
            var localized = new TuneInBrowsing(directory, _ => null, libraryLanguage: "de");
            var root = canonical.CategoryRoot(snapshot, "talk");
            var english = (await canonical.GetItemsAsync(root.Id, Token)).Items;
            var german = (await localized.GetItemsAsync(root.Id, Token)).Items;
            Assert.Equal(english.Select(item => item.Id), german.Select(item => item.Id));
            Assert.Equal(new[] { "Eins", "Two", "Three" }, german.Select(item => item.Name));
            Assert.Equal(new[] { "canonical", "canonical", "de" }, requests);
        }

        [Fact]
        public async Task LocalizedSelectionsKeepCanonicalNavigationIds()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.MusicMode = "selected";
            config.Music.Add(new CatalogSelection
            { Id = "g79", Name = "Rock", AncestorIds = new List<string> { "music" } });
            var directory = new TuneInDirectory(() => config, (request, _) =>
                Task.FromResult(Opml(Link("g79", request.Parameters.GetValueOrDefault("locale") == "de" ? "Rockmusik" : "Rock"))));
            var snapshot = directory.Snapshot();
            var plain = new TuneInBrowsing(directory, _ => null);
            var localized = new TuneInBrowsing(directory, _ => null, libraryLanguage: "de");
            var root = plain.CategoryRoot(snapshot, "music");
            var original = Assert.Single((await plain.GetItemsAsync(root.Id, Token)).Items);
            var translated = Assert.Single((await localized.GetItemsAsync(root.Id, Token)).Items);
            Assert.Equal(original.Id, translated.Id);
            Assert.Equal("Rockmusik", translated.Name);
            Assert.Equal("Rock", directory.Resolve(snapshot, translated.Id).Name);
        }

        [Fact]
        public async Task LocalizedProviderFailureDoesNotReturnASuccessfulCatalog()
        {
            var config = Ready();
            config.EnableTalk = true;
            var directory = new TuneInDirectory(() => config, (request, _) =>
                request.Parameters.ContainsKey("locale")
                    ? Task.FromException<XDocument>(new IOException("Provider unavailable"))
                    : Task.FromResult(Opml("<outline type='audio' text='Radio' guide_id='s1'/>")));
            var browser = new TuneInBrowsing(directory, _ => null, libraryLanguage: "de");
            var root = browser.CategoryRoot(directory.Snapshot(), "talk");
            await Assert.ThrowsAsync<IOException>(() => browser.GetItemsAsync(root.Id, Token));
        }

        [Fact]
        public async Task LocalizedSelectedTopicKeepsCanonicalIdentity()
        {
            var config = Ready();
            config.EnableTalk = true;
            config.TalkMode = "selected";
            config.TalkIds.Add("g214");
            var directory = new TuneInDirectory(() => config, (request, _) =>
                Task.FromResult(Opml(Link("g214", request.Parameters.GetValueOrDefault("locale") == "de" ? "Nachrichten" : "News"))));
            var snapshot = directory.Snapshot();
            var canonical = new TuneInBrowsing(directory, _ => null);
            var translated = new TuneInBrowsing(directory, _ => null, libraryLanguage: "de");
            var root = canonical.CategoryRoot(snapshot, "talk");
            var original = Assert.Single((await canonical.GetItemsAsync(root.Id, Token)).Items);
            var localized = Assert.Single((await translated.GetItemsAsync(root.Id, Token)).Items);
            Assert.Equal(original.Id, localized.Id);
            Assert.Equal("Nachrichten", localized.Name);
        }

        [Fact]
        public void LibraryLanguageDoesNotChangeNavigationIdentity()
        {
            var config = Ready();
            config.EnableMusic = true;
            var english = new ConfigurationSnapshot(config);
            config.LibraryLanguage = "de";
            var german = new ConfigurationSnapshot(config);
            Assert.Equal(english.Key, german.Key);
            Assert.NotEqual(english.DiscoveryKey, german.DiscoveryKey);
            Assert.Equal("Musik", TuneInLocalizationService.BundledCategoryName("de", "Music"));
            config.LibraryLanguage = "invalid";
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Theory]
        [InlineData("nl-NL")]
        [InlineData("fr-FR")]
        [InlineData("de-DE")]
        [InlineData("hi-IN")]
        [InlineData("it-IT")]
        [InlineData("ja-JP")]
        [InlineData("ko-KR")]
        [InlineData("pt-PT")]
        [InlineData("ru-RU")]
        [InlineData("zh-CN")]
        [InlineData("es-ES")]
        [InlineData("sv-SV")]
        [InlineData("zh-TW")]
        [InlineData("tr-TR")]
        [InlineData("en-GB")]
        [InlineData("en-US")]
        public async Task AdvertisedLibraryLocalesAreValidatedAndForwardedWithoutChangingIdentity(string locale)
        {
            var config = Ready();
            config.EnableTalk = true;
            config.LibraryLanguage = locale;
            ConfigurationSnapshot.Validate(config);
            var requests = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var requested = request.Parameters.GetValueOrDefault("locale");
                requests.Add(requested);
                return Task.FromResult(Opml("<outline type='audio' text='"
                    + (requested == locale ? "Translated" : "Canonical") + "' guide_id='s1'/>"));
            });
            var snapshot = directory.Snapshot();
            var canonical = new TuneInBrowsing(directory, _ => null);
            var localized = new TuneInBrowsing(directory, _ => null, libraryLanguage: locale);
            var root = canonical.CategoryRoot(snapshot, "talk");
            var original = Assert.Single((await canonical.GetItemsAsync(root.Id, Token)).Items);
            var translated = Assert.Single((await localized.GetItemsAsync(root.Id, Token)).Items);
            Assert.Equal(original.Id, translated.Id);
            Assert.Equal("Translated", translated.Name);
            Assert.Contains(locale, requests);
        }

        [Theory]
        [InlineData("de-DE", "Musik")]
        [InlineData("ja-JP", "音楽")]
        [InlineData("fr-FR", "Musique")]
        [InlineData("zh-TW", "音樂")]
        [InlineData("en-GB", "Music")]
        public void LibraryCategoryNamesUseBundledCatalogOrCanonicalFallback(string locale, string expected)
        {
            Assert.Equal(expected, TuneInLocalizationService.BundledCategoryName(locale, "Music"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("fr")]
        [InlineData("en-AU")]
        [InlineData("zh-HK")]
        [InlineData("../ja-JP")]
        public void UnsupportedLibraryLocalesAreRejected(string locale)
        {
            var config = Ready();
            config.LibraryLanguage = locale;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Fact]
        public async Task DisablingSubgenresKeepsExplicitSelectionsAndOrdinaryContent()
        {
            var config = Ready();
            config.EnableMusic = true;
            config.IncludeMusicSubgenres = false;
            config.MusicMode = "selected";
            config.Music.Add(Selection("c57941", "music"));
            config.Music.Add(Selection("g403", "music"));
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(Opml(
                "<outline type='audio' text='Radio' guide_id='s1'/>"
                + Link("g2757", "Ordinary folder")
                + "<outline key='related'>" + Link("g2758", "Related folder") + "</outline>")));
            var browser = new TuneInBrowsing(directory, _ => null);
            var root = browser.CategoryRoot(directory.Snapshot(), "music");
            var selected = (await browser.GetItemsAsync(root.Id, Token)).Items;
            Assert.Equal(2, selected.Count());
            var parent = selected.Single(item => directory.Resolve(directory.Snapshot(), item.Id).SelectionId == "c57941");
            var items = (await browser.GetItemsAsync(parent.Id, Token)).Items;
            Assert.Contains(items, item => item.Name == "Radio");
            Assert.Contains(items, item => item.Name == "Ordinary folder");
            Assert.DoesNotContain(items, item => item.Name == "Related folder");
        }

        [Fact]
        public void MusicSubgenresDefaultOnAndPreserveExplicitOffAcrossXmlCloning()
        {
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            PluginConfiguration Deserialize(string xml) =>
                (PluginConfiguration)serializer.Deserialize(new StringReader(xml));
            var legacy = Deserialize("<PluginConfiguration />");
            Assert.True(legacy.IncludeMusicSubgenres);
            legacy.IncludeMusicSubgenres = false;
            var clone = new ConfigurationSnapshot(legacy);
            Assert.False(clone.Value.IncludeMusicSubgenres);
            var oldKey = clone.Key;
            var oldDiscovery = clone.DiscoveryKey;
            legacy.IncludeMusicSubgenres = true;
            var enabled = new ConfigurationSnapshot(legacy);
            Assert.Equal(oldKey, enabled.Key);
            Assert.NotEqual(oldDiscovery, enabled.DiscoveryKey);
        }

        [Fact]
        public async Task MusicDiscoveryStagesRelatedSubgenresWithoutCycles()
        {
            var config = Ready();
            config.EnableMusic = true;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                if (request.Parameters.GetValueOrDefault("c") == "music")
                    return Task.FromResult(Opml(Link("c57941", "Dance &amp; Electronic")));
                if (request.Parameters.GetValueOrDefault("id") == "c57941")
                    return Task.FromResult(Opml("<outline type='audio' text='Dance station' guide_id='s1'/>"
                        + "<outline key='related'>" + Link("g403", "Trance") + "</outline>"));
                if (request.Parameters.GetValueOrDefault("id") == "g403")
                    return Task.FromResult(Opml("<outline type='audio' text='Trance station' guide_id='s2'/>"
                        + "<outline key='related'>" + Link("c57941", "Back") + Link("g2757", "House") + "</outline>"));
                if (request.Parameters.GetValueOrDefault("id") == "g2757")
                    return Task.FromResult(Opml("<outline type='audio' text='House station' guide_id='s3'/>"));
                throw new InvalidOperationException("Unexpected request " + request.Url);
            });
            var browser = new TuneInBrowsing(directory, _ => null);
            var channel = new TuneInChannel(directory);
            var snapshot = directory.Snapshot();
            var root = browser.CategoryRoot(snapshot, "music");
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root, session, Token,
                (id, catalogue, _, token) => browser.GetItemsAsync(id, token, catalogue), null, null, (_, __) => false);
            var discovered = staged.CreateSnapshot("music");
            Assert.Equal(3, discovered.Folders.Count);
            var genre = Assert.Single(discovered.Folders.Single(folder => folder.Id == root.Id).Items,
                item => item.Type == "Folder");
            Assert.Equal("Dance & Electronic", genre.Name);
            var genreFolder = discovered.Folders.Single(folder => folder.Id == genre.Id);
            Assert.Equal(new[] { "Dance station", "Trance" }, genreFolder.Items.Select(item => item.Name).ToArray());
            var subgenre = Assert.Single(genreFolder.Items, item => item.Type == "Folder");
            Assert.Equal("Trance station",
                Assert.Single(discovered.Folders.Single(folder => folder.Id == subgenre.Id).Items).Name);
        }

        [Fact]
        public async Task LanguageMusicUsesSavedGenresAndKeepsLanguageAndGenreScopesAtEveryDepth()
        {
            var config = Ready();
            config.EnableLanguage = config.EnableMusic = true;
            config.Languages.Add(Selection("l122", "lang"));
            config.Music.Add(Selection("g19", "music", "c4"));
            var requests = new List<DirectoryRequest>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests.Add(request);
                if (!request.Parameters.ContainsKey("filter"))
                    return Task.FromResult(Opml("<outline type='link' text='English' URL='https://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l122'/>"));
                if (request.Parameters.ContainsKey("id"))
                {
                    Assert.Contains("l122", request.Parameters["filter"].Split(':'));
                    return Task.FromResult(Opml("<outline type='audio' text='Allowed station' guide_id='s1'/>"
                        + Link("c4", "Parent") + Link("g50", "Deeper")
                        + "<outline type='link' text='Other content' URL='https://opml.radiotime.com/Browse.ashx?c=sports'/>"));
                }
                return Task.FromResult(Opml(Link("c424724", "Music") + Link("c424725", "Talk") + Link("c424726", "Sports")));
            });
            var channel = new TuneInChannel(directory);
            var snapshot = directory.Snapshot();
            var language = directory.Register(snapshot, TuneInBrowsing.StartingEntries(snapshot, "language").Single());
            var hubs = (await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = language }, Token)).Items;
            Assert.Equal(new[] { "Music", "Talk", "Sports" }, hubs.Select(h => h.Name).ToArray());
            var hub = hubs[0];
            var calls = requests.Count;
            var genre = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = hub.Id }, Token)).Items);
            Assert.Equal("g19", genre.Name);
            Assert.Equal(calls, requests.Count);
            var items = (await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = genre.Id }, Token)).Items;
            Assert.Equal(2, items.Count);
            var station = items.Single(i => i.Type == ChannelItemType.Media);
            var entry = directory.Resolve(directory.Snapshot(), station.Id);
            Assert.Equal("l122", entry.SelectionId);
            Assert.Equal("g19", entry.MusicSelectionId);
            Assert.Equal("music", entry.ContentCategory);
            var deeper = items.Single(i => i.Type == ChannelItemType.Folder);
            var nested = (await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = deeper.Id }, Token)).Items;
            Assert.Equal(2, nested.Count);
            config.EnableMusic = false;
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItemMediaInfo(station.Id, Token));
        }

        [Fact]
        public async Task LanguageIncludesMusicAndTalkBranchesWhileThoseCategoriesAreDisabled()
        {
            var config = Ready();
            config.EnableLanguage = true;
            config.EnableMusic = config.EnableTalk = config.EnableSports = false;
            config.Languages.Add(Selection("l178", "lang"));
            config.Music.Add(Selection("g19", "music", "c4"));
            config.MusicMode = "selected";
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                if (!request.Parameters.ContainsKey("filter"))
                    return Task.FromResult(Opml("<outline type='link' text='Japanese' URL='https://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l178'/>"));
                if (request.Parameters.GetValueOrDefault("c") == "music")
                    return Task.FromResult(Opml("<outline type='audio' text='J-Pop' guide_id='s1'/>"));
                if (request.Parameters.GetValueOrDefault("c") == "talk")
                    return Task.FromResult(Opml("<outline type='audio' text='J-Talk' guide_id='s2'/>"));
                return Task.FromResult(Opml(Link("c424724", "Music") + Link("c424725", "Talk")));
            });
            var channel = new TuneInChannel(directory);
            var key = directory.Snapshot().CategoryScopeKey("language");
            config.EnableTalk = true;
            Assert.Equal(key, directory.Snapshot().CategoryScopeKey("language"));
            config.EnableTalk = false;
            var snapshot = directory.Snapshot();
            var language = directory.Register(snapshot, TuneInBrowsing.StartingEntries(snapshot, "language").Single());
            var groups = (await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = language }, Token)).Items;
            Assert.Equal(new[] { "Music", "Talk" }, groups.Select(g => g.Name).ToArray());
            var stations = new List<string>();
            foreach (var group in groups)
                stations.AddRange((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = group.Id }, Token)).Items
                    .Where(i => i.Type == ChannelItemType.Media).Select(i => i.Name));
            Assert.Equal(new[] { "J-Pop", "J-Talk" }, stations.ToArray());
        }

        [Fact]
        public void InvalidAdminConfigurationIsRejectedServerSide()
        {
            var config = Ready();
            Assert.Equal(3, new PluginConfiguration().ApiRequestIntervalSeconds);
            Assert.Equal(2, new PluginConfiguration().MaximumSimultaneousCatalogRequests);
            config.MaximumSimultaneousCatalogRequests = 0;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.MaximumSimultaneousCatalogRequests = 5;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.MaximumSimultaneousCatalogRequests = 1;
            ConfigurationSnapshot.Validate(config);
            config.MaximumSimultaneousCatalogRequests = 4;
            ConfigurationSnapshot.Validate(config);
            config.ApiRequestIntervalSeconds = 0;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.ApiRequestIntervalSeconds = 31;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.ApiRequestIntervalSeconds = 1;
            ConfigurationSnapshot.Validate(config);
            config.ApiRequestIntervalSeconds = 30;
            ConfigurationSnapshot.Validate(config);
            config.Languages.Add(Selection("r1"));
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.Languages.Clear();
            config.Music.Add(Selection("g1", "r0"));
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.Music.Clear();
            config.Music.AddRange(Enumerable.Range(1, 101).Select(i => Selection("g" + i)));
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.Music.Clear();
            config.SchemaVersion = 2;
            Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
        }

        [Fact]
        public void LanguageDescendantsCannotBypassGroupOrSavedMusicAncestry()
        {
            var config = Ready();
            config.EnableLanguage = config.EnableMusic = true;
            config.Languages.Add(Selection("l122"));
            config.Music.Add(Selection("g19"));
            var directory = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected request."));
            var snapshot = directory.Snapshot();
            foreach (var entry in new[]
            {
                new NavigationEntry { Category = "language", SelectionId = "l122", StationId = "s1" },
                new NavigationEntry { Category = "language", SelectionId = "l122", ContentCategory = "music", StationId = "s1" },
                new NavigationEntry { Category = "language", SelectionId = "l122", ContentCategory = "music",
                    MusicSelectionId = "g54", StationId = "s1" },
                new NavigationEntry { Category = "language", SelectionId = "l122",
                    Request = DirectoryRequest.ParseLink("https://opml.radiotime.com/Browse.ashx?c=lang&id=g54") },
                new NavigationEntry { Category = "language", SelectionId = "l122", ContentCategory = "language",
                    Request = DirectoryRequest.ParseLink("https://opml.radiotime.com/Browse.ashx?c=lang&id=g54") }
            })
                Assert.Throws<InvalidOperationException>(() => directory.Register(snapshot, entry));
            Assert.Throws<InvalidDataException>(() => directory.Register(snapshot,
                new NavigationEntry { Category = "music", SelectionId = "g19", Name = new string('A', 4096) }));
        }

        [Fact]
        public async Task UnknownLanguagesCannotFallBackToUnfilteredStations()
        {
            var config = Ready();
            config.EnableLanguage = true;
            config.Languages.Add(Selection("l999"));
            var requests = 0;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                requests++;
                Assert.Equal("lang", request.Parameters["c"]);
                Assert.False(request.Parameters.ContainsKey("filter"));
                return Task.FromResult(Opml("<outline type='link' text='Known' URL='https://opml.radiotime.com/Browse.ashx?c=lang&amp;filter=l1'/>"));
            });
            var id = directory.Register(directory.Snapshot(), TuneInBrowsing.StartingEntries(directory.Snapshot(), "language").Single());
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new TuneInChannel(directory).GetChannelItems(new InternalChannelItemQuery { FolderId = id }, Token));
            Assert.Equal(1, requests);
        }

        [Fact]
        public async Task SelectorsDeclareNativeAdministratorAuthorizationAndValidateInput()
        {
            var auth = typeof(GetTuneInSelectors).GetCustomAttribute<AuthenticatedAttribute>();
            Assert.Equal("Admin", auth.Roles);
            var directory = new TuneInDirectory(Ready, (_, __) => throw new Exception("Unexpected request."));
            var service = new TuneInSelectorService(directory);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Get(new GetTuneInSelectors()));
            service.Request = Mock.Of<IRequest>();
            await Assert.ThrowsAsync<ArgumentException>(() => service.Get(new GetTuneInSelectors { Category = "invalid" }));
            await Assert.ThrowsAsync<ArgumentException>(() => service.Get(new GetTuneInSelectors { Category = "location", Parent = "r999" }));
        }

        [Fact]
        public async Task SelectorServiceReturnsPendingAndCachedResultsAsHostCompatibleTasks()
        {
            var upstream = new TaskCompletionSource<XDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var config = Ready();
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                calls++;
                return upstream.Task;
            });
            var service = new TuneInSelectorService(directory) { Request = Mock.Of<IRequest>() };
            var request = new GetTuneInSelectors { Category = "location" };
            var first = Assert.IsAssignableFrom<Task<object>>(service.Get(request));
            Assert.False(first.IsCompleted);
            upstream.SetResult(Opml("<outline type='link' text='Region' URL='https://opml.radiotime.com/Browse.ashx?id=r1'/>"));
            var result = Assert.IsType<SelectorResult>(await first);
            Assert.Equal("r1", Assert.Single(result.Items).Id);
            var cached = Assert.IsAssignableFrom<Task<object>>(service.Get(request));
            Assert.Same(result, await cached);
            Assert.Equal(1, calls);
        }

        [Theory]
        [InlineData("http://127.0.0.1/Browse.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com:444/Browse.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com/Other.ashx?id=g1")]
        [InlineData("https://opml.radiotime.com/Browse.ashx?id=g1&id=g2")]
        public void ArbitraryDestinationsCannotBeStoredInNavigation(string link) =>
            Assert.Throws<InvalidDataException>(() => DirectoryRequest.ParseLink(link));

        [Theory]
        [InlineData("<opml><body/><body/></opml>")]
        [InlineData("<opml><head><status>404</status></head><body/></opml>")]
        [InlineData("<opml><body><unexpected/></body></opml>")]
        public void InvalidCatalogueResponsesFailVisibly(string xml) =>
            Assert.Throws<InvalidDataException>(() => TuneInDirectory.ParseCatalogue(Encoding.UTF8.GetBytes(xml)));
    }
}
