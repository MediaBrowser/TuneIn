using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Model.Channels;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class AlphabetFolderIdentityTests
    {
        [Fact]
        public async Task EmptyNulRowSharesHashFolderWithoutChangingOtherLabels()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true };
            config.Music.Add(new CatalogSelection { Id = "c57951", Enabled = true });
            var directory = new TuneInDirectory(() => config, (request, token) => Task.FromResult(XDocument.Parse(
                "<opml><body>"
                + "<outline type='link' text='' URL='https://opml.radiotime.com/Browse.ashx?id=c57951&amp;filter=s:~%00'/>"
                + "<outline type='link' text='#' URL='https://opml.radiotime.com/Browse.ashx?id=c57951&amp;filter=s:~%23'/>"
                + "<outline type='link' text='' URL='https://opml.radiotime.com/Browse.ashx?id=c57951&amp;filter=s:~A'/>"
                + "<outline type='link' text='Other' URL='https://opml.radiotime.com/Browse.ashx?id=c57951&amp;filter=s:~B'/>"
                + "</body></opml>")));
            var snapshot = directory.Snapshot();
            var parent = directory.Register(snapshot, Assert.Single(TuneInBrowsing.StartingEntries(snapshot, "music")));

            var items = (await new TuneInChannel(directory).GetChannelItems(
                new InternalChannelItemQuery { FolderId = parent }, CancellationToken.None)).Items;

            Assert.Equal(new[] { "#", "", "Other" }, items.Select(item => item.Name).ToArray());
            Assert.Equal(3, items.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count());

            var root = new ChannelItemInfo { Id = parent, Name = "Music", Type = ChannelItemType.Folder };
            var staged = await TuneInStagedImport.DiscoverAsync(new TuneInChannel(directory), root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(new ChannelItemResult
                {
                    Items = id == parent ? items.ToList() : new System.Collections.Generic.List<ChannelItemInfo>()
                }), null, null, (_, _) => false);
            var previous = new TuneInCategorySnapshot { Category = "music", RootId = parent };
            previous.Folders.Add(new TuneInFolderSnapshot { Id = parent });
            var merged = staged.MergeRetainedCategory("music", previous, id => directory.MembershipKey(snapshot, id), false);
            Assert.Single(merged.Folders);
        }
    }
}
