using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Xml.Serialization;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class ConfiguredCoreTests
    {
        private static readonly CancellationToken Token = CancellationToken.None;
        private static XDocument EmptyCatalog() => XDocument.Parse("<opml><body/></opml>");

        [Fact]
        public async Task LegacySettingsDoNotBrowseUntilExplicitlyEnabled()
        {
            var config = new PluginConfiguration { Username = "legacy", LatLon = "10,20", EnableTalk = true };
            var calls = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                calls++;
                return Task.FromResult(EmptyCatalog());
            });
            var channel = new TuneInChannel(directory);
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            config.SchemaVersion = 1;
            config.ConfigurationCompleted = true;
            Assert.Equal("Talk", Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items).Name);
            Assert.Equal(0, calls);
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItemMediaInfo("stream_http://localhost", Token));
        }

        [Fact]
        public async Task SelectedMusicIsListedLocallyAndScopedToTheSelectedNode()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, MusicMode = "selected" };
            config.Music.Add(new CatalogSelection { Id = "g19", Name = "Rock", Enabled = true, AncestorIds = new List<string> { "music" } });
            var calls = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                calls.Add(request.Url);
                return Task.FromResult(EmptyCatalog());
            });
            var channel = new TuneInChannel(directory);
            var root = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            var selection = Assert.Single((await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = root.Id }, Token)).Items);
            Assert.Equal("Rock", selection.Name);
            Assert.Empty(calls);
            await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = selection.Id }, Token);
            Assert.Contains("id=g19", Assert.Single(calls));
            config.Music.Clear();
            Assert.Empty((await channel.GetChannelItems(new InternalChannelItemQuery(), Token)).Items);
            await Assert.ThrowsAsync<InvalidOperationException>(() => channel.GetChannelItems(
                new InternalChannelItemQuery { FolderId = selection.Id }, Token));
        }

        [Fact]
        public async Task SignedStationSurvivesRestartButRejectsTamperingAndDisabledCategory()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected request"));
            var id = directory.Register(directory.Snapshot(), new NavigationEntry { Category = "talk", StationId = "s1" });
            var serializer = new XmlSerializer(typeof(PluginConfiguration));
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, config);
                using (var reader = new StringReader(writer.ToString()))
                    config = (PluginConfiguration)serializer.Deserialize(reader);
            }
            var restarted = new TuneInDirectory(() => config, (_, __) => throw new Exception("Unexpected request"));
            Assert.Equal("s1", restarted.Resolve(restarted.Snapshot(), id).StationId);
            var tampered = (id[0] == 'A' ? "B" : "A") + id.Substring(1);
            Assert.Throws<InvalidOperationException>(() => restarted.Resolve(restarted.Snapshot(), tampered));
            config.EnableTalk = false;
            await Assert.ThrowsAsync<InvalidOperationException>(() => new TuneInChannel(restarted).GetChannelItemMediaInfo(id, Token));
        }

        [Fact]
        public async Task SelectedMusicRejectsParentAndCrossCategoryLinks()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, MusicMode = "selected" };
            config.Music.Add(new CatalogSelection { Id = "g19", Enabled = true, AncestorIds = new List<string> { "music", "c4" } });
            var catalog = "<opml><body><outline type='link' text='Parent' URL='https://opml.radiotime.com/Browse.ashx?id=c4'/>"
                + "<outline type='link' text='Child' URL='https://opml.radiotime.com/Browse.ashx?id=g20'/>"
                + "<outline type='link' text='Geography' URL='https://opml.radiotime.com/Browse.ashx?id=r1'/>"
                + "<outline key='related'><outline type='audio' guide_id='s99'/></outline></body></opml>";
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(XDocument.Parse(catalog)));
            var snapshot = directory.Snapshot();
            var folder = directory.Register(snapshot, TuneInBrowsing.StartingEntries(snapshot, "music").Single());
            var result = await new TuneInChannel(directory).GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, Token);
            Assert.Equal("Child", Assert.Single(result.Items).Name);
        }
    }
}
