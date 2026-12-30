using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Channels;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Moq;
using System;
using System.Collections.Concurrent;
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
    public sealed class ScopedRefreshTests
    {
        [Fact]
        public void UnreadableIdentityStateLeavesStatusAvailableAndBlocksCatalogUntilRestart()
        {
            var path = Path.Combine(Path.GetTempPath(), "tunein-unreadable-" + Guid.NewGuid().ToString("N") + ".xml");
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var snapshot = directory.Snapshot();
            var id = directory.Register(snapshot, new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" });
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = snapshot.Key });
                var backup = File.ReadAllBytes(path);
                File.WriteAllText(path, "<broken");
                Assert.NotNull(directory.LoadItemKeys(store));
                using (var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, _, _, _, _) => throw new InvalidOperationException(),
                    (_, _, _, _) => throw new InvalidOperationException(), null))
                {
                    Assert.True(refresh.Status().IdentityStateUnavailable);
                    Assert.Throws<InvalidOperationException>(() => directory.Resolve(directory.Snapshot(), id));
                    Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
                    Assert.Throws<InvalidOperationException>(() => refresh.PreviewCleanup());
                    var updated = false;
                    Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => updated = true));
                    Assert.False(updated);
                    Assert.Equal("<broken", File.ReadAllText(path));
                    File.WriteAllBytes(path, backup);
                    Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
                }
                var restarted = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
                Assert.Null(restarted.LoadItemKeys(store));
                Assert.Equal("s1", restarted.Resolve(restarted.Snapshot(), id).StationId);
            }
            finally { store.Clear(); }
        }

        [Fact]
        public void LockedIdentityStateBlocksCatalogWithoutModifyingCheckpoint()
        {
            var path = Path.Combine(Path.GetTempPath(), "tunein-locked-" + Guid.NewGuid().ToString("N") + ".xml");
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = directory.Snapshot().Key });
                var before = File.ReadAllBytes(path);
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsAssignableFrom<IOException>(directory.LoadItemKeys(store));
                    Assert.True(directory.IdentityStateUnavailable);
                    Assert.Throws<InvalidOperationException>(() => directory.Register(directory.Snapshot(),
                        new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" }));
                }
                Assert.Equal(before, File.ReadAllBytes(path));
            }
            finally { store.Clear(); }
        }

        [Fact]
        public void SettingsFailureWithUnreadableCheckpointBlocksIdentityAndPreservesOriginalError()
        {
            var path = Path.Combine(Path.GetTempPath(), "tunein-save-corrupt-" + Guid.NewGuid().ToString("N") + ".xml");
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = directory.Snapshot().Key });
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, _, _, _, _) => throw new InvalidOperationException(),
                    (_, _, _, _) => throw new InvalidOperationException(), null);
                var error = Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() =>
                {
                    File.WriteAllText(path, "<broken");
                    throw new InvalidOperationException("save failed");
                }));
                Assert.Equal("save failed", error.Message);
                Assert.True(refresh.Status().IdentityStateUnavailable);
                Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
                Assert.Equal("<broken", File.ReadAllText(path));
            }
            finally { store.Clear(); }
        }

        [Fact]
        public void RefreshStatusReportsRunningPluginVersionAndCommit()
        {
            var status = new TuneInRefreshStatus();
            Assert.Equal(PluginBuild.Display, status.PluginVersion);
            Assert.Equal(PluginBuild.Display, status.Copy().PluginVersion);
            var version = System.Text.RegularExpressions.Regex.Escape(typeof(Plugin).Assembly.GetName().Version.ToString());
            Assert.Matches("^v" + version + @"( \([0-9a-f]{1,7}\))?$", status.PluginVersion);
        }

        [Fact]
        public async Task OptionalCheckEligibilityRequiresPersistedSuccessfulCompletion()
        {
            using var fixture = new ExperimentalImportFixture();
            using (var refresh = fixture.Create(allowScoped: true))
            {
                Assert.False(refresh.Status().HasSuccessfulCategoryRefresh);
                fixture.BrokenTalk = true;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Partial", refresh.Status().State);
                Assert.False(refresh.Status().HasSuccessfulCategoryRefresh);
                fixture.BrokenTalk = false;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.True(refresh.Status().HasSuccessfulCategoryRefresh);
            }

            using (var restarted = fixture.Create(allowScoped: true))
                Assert.True(restarted.Status().HasSuccessfulCategoryRefresh);
            var legacy = fixture.Store.Read();
            legacy.SuccessfulCategories.Clear();
            fixture.Store.Write(legacy);
            using (var legacyRefresh = fixture.Create(allowScoped: true))
            {
                Assert.True(legacyRefresh.Status().HasCompleteBaseline);
                Assert.False(legacyRefresh.Status().HasSuccessfulCategoryRefresh);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task InterruptedLegacyRefreshDoesNotCreateSuccessEvidence(bool cancel)
        {
            using var fixture = new ExperimentalImportFixture();
            using (var initial = fixture.Create(allowScoped: true))
            {
                initial.Start();
                await WaitUntilIdle(initial);
                Assert.Equal("Completed", initial.Status().State);
            }
            var legacy = fixture.Store.Read();
            legacy.SuccessfulCategories.Clear();
            fixture.Store.Write(legacy);
            fixture.Version++;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeSports = async token =>
            {
                entered.TrySetResult(true);
                if (!cancel) throw new InvalidOperationException("Simulated failure");
                await Task.Delay(Timeout.Infinite, token);
            };
            using (var refresh = fixture.Create(allowScoped: true))
            {
                refresh.Start();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (cancel) refresh.Cancel();
                await WaitUntilIdle(refresh);
                Assert.Equal(cancel ? "Cancelled" : "Error", refresh.Status().State);
                Assert.False(refresh.Status().HasSuccessfulCategoryRefresh);
            }
            using var restarted = fixture.Create(allowScoped: true);
            Assert.False(restarted.Status().HasSuccessfulCategoryRefresh);
        }

        [Fact]
        public async Task ChangingSelectedGenresRetainsOnlyAllowedEntriesAndKeepsMissingStations()
        {
            var config = new PluginConfiguration
            { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, MusicMode = "selected" };
            config.Music.Add(new CatalogSelection { Id = "g71", Enabled = true });
            config.Music.Add(new CatalogSelection { Id = "g79", Enabled = true });
            var secondRun = false;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var genre = request.Parameters["id"];
                var rows = secondRun && genre == "g79" ? ""
                    : "<outline type='audio' guide_id='" + (genre == "g71" ? "s1" : genre == "g79" ? "s2" : "s3") + "' text='Radio'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + rows + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), "tunein-retained-filters-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            using var refresh = new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, _, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null);
            try
            {
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                refresh.UpdateConfiguration(() =>
                {
                    config.Music.RemoveAll(selection => selection.Id == "g71");
                    config.Music.Add(new CatalogSelection { Id = "g133", Enabled = true });
                });
                var snapshot = directory.Snapshot();
                var remaining = store.Read().Categories.Single().Folders.SelectMany(folder => folder.Items)
                    .Where(item => item.Type == "Media").Select(item => directory.Resolve(snapshot, item.Id).StationId);
                Assert.Equal(new[] { "s2" }, remaining);
                secondRun = true;
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { "s2", "s3" }, store.Read().Categories.Single().Folders.SelectMany(folder => folder.Items)
                    .Where(item => item.Type == "Media").Select(item => directory.Resolve(snapshot, item.Id).StationId).OrderBy(id => id));
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public void LibraryInventoryRetainsUncachedStationsButRejectsUnverifiedDescendants()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = channel.GetCategoryRoot(snapshot, "talk");
            var stationId = directory.Register(snapshot, new NavigationEntry { Category = "talk", StationId = "s1", Name = "Uncached" });
            var station = new MediaBrowser.Controller.Entities.Audio.Audio { InternalId = 3, ParentId = 2, ExternalId = stationId, Name = "Uncached" };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) => query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                    ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                    : query.Recursive ? new BaseItem[] { station }
                    : new BaseItem[] { new Folder { InternalId = 2, ParentId = 1, ExternalId = root.Id } });
            var retained = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None);
            Assert.Equal(stationId, Assert.Single(Assert.Single(retained.Folders).Items).Id);
            station.ExternalId = "unverified";
            Assert.Throws<InvalidOperationException>(() => channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None));
        }

        [Fact]
        public async Task InventoryAndImportPreserveEditedAndLockedNamesAcrossRefreshes()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = channel.GetCategoryRoot(snapshot, "talk");
            string Id(string station, string name) => directory.Register(snapshot,
                new NavigationEntry { Category = "talk", StationId = station, Name = name });
            var ids = new[] { Id("s1", "Original one"), Id("s2", "Original two"), Id("s3", "Original three") };
            var stations = ids.Select((id, index) => new MediaBrowser.Controller.Entities.Audio.Audio
            {
                InternalId = index + 3, ParentId = 2, ExternalId = id,
                Name = index == 0 ? "Custom name" : index == 1 ? "Original two" : "Original three",
                LockedFields = index == 1 ? new[] { MetadataFields.Name } : Array.Empty<MetadataFields>()
            }).ToArray();
            var storedRoot = new Folder
            {
                InternalId = 2, ParentId = 1, ExternalId = root.Id, Name = "My Talk",
                LockedFields = new[] { MetadataFields.Name }
            };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) => query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                    ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                    : query.Recursive ? stations.Cast<BaseItem>().ToArray()
                    : new BaseItem[] { storedRoot });
            var previous = new TuneInCategorySnapshot
            {
                Category = "talk", RootId = root.Id,
                Folders = new List<TuneInFolderSnapshot> { new TuneInFolderSnapshot
                {
                    Id = root.Id,
                    Items = ids.Select((id, index) => new TuneInItemSnapshot
                    {
                        Id = id, Name = new[] { "Original one", "Original two", "Original three" }[index],
                        Type = "Media", ContentType = "Song", MediaType = "Audio"
                    }).ToList()
                } }
            };
            var inventory = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, previous);
            Assert.True(inventory.PreserveRootName);
            var observed = inventory.Folders.Single().Items;
            Assert.True(observed[0].PreserveName);
            Assert.True(observed[1].PreserveName);
            Assert.False(observed[2].PreserveName);
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (_, __, ___, ____) => Task.FromResult(new ChannelItemResult
                {
                    Items = Enumerable.Range(1, 3).Select(index => new ChannelItemInfo
                    {
                        Id = Id("s" + index, "Updated " + index), Name = "Updated " + index,
                        Type = ChannelItemType.Media, ContentType = ChannelMediaContentType.Song,
                        MediaType = ChannelMediaType.Audio
                    }).ToList()
                }),
                null, null, (_, _) => false);
            var merged = staged.MergeRetainedCategory("talk", inventory,
                id => directory.MembershipKey(snapshot, id), false);
            var result = merged.Folders.Single().Items;
            Assert.Equal(ids, result.Select(item => item.Id));
            Assert.Equal(new[] { "Custom name", "Original two", "Updated 3" }, result.Select(item => item.Name));
            Assert.Equal(new[] { "Updated 1", "Updated 2", "Updated 3" }, result.Select(item => item.ManagedName));
            Assert.Equal(new[] { MetadataFields.Name }, result[1].LockedFields);
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(TuneInCategorySnapshot));
            using var xml = new StringWriter();
            serializer.Serialize(xml, merged);
            var recovered = (TuneInCategorySnapshot)serializer.Deserialize(new StringReader(xml.ToString()));
            var import = TuneInStagedImport.ForChannel(new[] { root }, new[] { recovered }, CancellationToken.None, null, null);
            import.Read(null, CancellationToken.None);
            Assert.Equal(new[] { MetadataFields.Name }, import.Read(root.Id, CancellationToken.None).Items[1].LockedFields);
            stations[2].Name = "Updated 3";
            var secondInventory = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, recovered);
            Assert.True(secondInventory.Folders.Single().Items[0].PreserveName);
            Assert.True(secondInventory.Folders.Single().Items[1].PreserveName);
            Assert.False(secondInventory.Folders.Single().Items[2].PreserveName);
            stations[2].Name = "Edited after discovery";
            var beforeImport = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, recovered);
            TuneInStagedImport.ReconcileExistingNames(merged, beforeImport);
            Assert.Equal("My Talk", merged.RootName);
            Assert.Equal(new[] { MetadataFields.Name }, merged.RootLockedFields);
            Assert.Equal("Edited after discovery", merged.Folders.Single().Items[2].Name);
            Assert.Equal("Updated 3", merged.Folders.Single().Items[2].ManagedName);
            Assert.True(merged.Folders.Single().Items[2].PreserveName);
            var translatedRoot = new TuneInCategorySnapshot { RootId = root.Id, RootName = "Translated" };
            channel.ApplyCategoryRootName(snapshot, translatedRoot, beforeImport, CancellationToken.None);
            Assert.Equal("My Talk", translatedRoot.RootName);
            library.Verify(api => api.UpdateItem(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>()), Times.Never);
            storedRoot.LockedFields = Array.Empty<MetadataFields>();
            storedRoot.Name = "Talk";
            translatedRoot.RootName = "Translated";
            channel.ApplyCategoryRootName(snapshot, translatedRoot,
                new TuneInCategorySnapshot { RootName = "Talk" }, CancellationToken.None);
            Assert.Equal("Translated", storedRoot.Name);
            library.Verify(api => api.UpdateItem(storedRoot, It.IsAny<BaseItem>(), ItemUpdateType.MetadataEdit), Times.Once);
            storedRoot.Name = "Concurrent edit";
            translatedRoot.RootName = "Other translation";
            channel.ApplyCategoryRootName(snapshot, translatedRoot,
                new TuneInCategorySnapshot { RootName = "Translated" }, CancellationToken.None);
            Assert.Equal("Concurrent edit", translatedRoot.RootName);
            Assert.True(translatedRoot.PreserveRootName);
        }

        [Fact]
        public async Task ProviderNameVariantsOfOneStationReconcileInsteadOfBecomingUserEdits()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = channel.GetCategoryRoot(snapshot, "talk");
            const string al = "Station (Huntsville, AL)", tn = "Station (Huntsville, TN)";
            var alId = directory.Register(snapshot, new NavigationEntry { Category = "talk", StationId = "s1", Name = al });
            var tnId = directory.Register(snapshot, new NavigationEntry { Category = "talk", StationId = "s1", Name = tn });
            var genreId = directory.Register(snapshot, new NavigationEntry
                { Category = "talk", Name = "Genre", Request = DirectoryRequest.ParseLink("https://opml.radiotime.com/Browse.ashx?id=c1") });
            var renamed = new MediaBrowser.Controller.Entities.Audio.Audio
                { InternalId = 3, ParentId = 2, ExternalId = alId, Name = tn };
            var browsed = new MediaBrowser.Controller.Entities.Audio.Audio
                { InternalId = 5, ParentId = 4, ExternalId = alId, Name = al };
            var storedRoot = new Folder { InternalId = 2, ParentId = 1, ExternalId = root.Id, Name = root.Name };
            var genre = new Folder { InternalId = 4, ParentId = 2, ExternalId = genreId, Name = "Genre" };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) => query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                    ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                    : query.Recursive ? new BaseItem[] { renamed, genre, browsed }
                    : new BaseItem[] { storedRoot });
            var previous = new TuneInCategorySnapshot
            {
                Category = "talk", RootId = root.Id,
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot { Id = root.Id, Items = new List<TuneInItemSnapshot>
                    {
                        new TuneInItemSnapshot { Id = alId, Name = tn, ManagedName = tn, Type = "Media", ContentType = "Song", MediaType = "Audio" },
                        new TuneInItemSnapshot { Id = genreId, Name = "Genre", Type = "Folder", ContentType = "Song", MediaType = "Audio" }
                    } },
                    new TuneInFolderSnapshot { Id = genreId }
                }
            };
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(new ChannelItemResult { Items = id == root.Id
                    ? new List<ChannelItemInfo>
                    {
                        new ChannelItemInfo { Id = tnId, Name = tn, Type = ChannelItemType.Media },
                        new ChannelItemInfo { Id = genreId, Name = "Genre", Type = ChannelItemType.Folder }
                    }
                    : new List<ChannelItemInfo> { new ChannelItemInfo { Id = alId, Name = al, Type = ChannelItemType.Media } } }),
                null, null, (_, _) => false);
            TuneInCategorySnapshot Refresh(TuneInCategorySnapshot saved)
            {
                var inventory = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, saved);
                Assert.All(inventory.Folders.SelectMany(folder => folder.Items), item => Assert.False(item.PreserveName));
                var merged = staged.MergeRetainedCategory("talk", inventory, id => directory.MembershipKey(snapshot, id), false,
                    id => directory.Resolve(snapshot, id).Name);
                TuneInStagedImport.ReconcileExistingNames(merged,
                    channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, saved));
                return merged;
            }

            var first = Refresh(previous);
            var placements = first.Folders.SelectMany(folder => folder.Items).Where(item => item.Type == "Media").ToArray();
            Assert.Equal(2, placements.Length);
            Assert.All(placements, item => { Assert.Equal(al, item.Name); Assert.True(item.ForceUpdate); });
            renamed.Name = al;
            var second = Refresh(first);
            Assert.All(second.Folders.SelectMany(folder => folder.Items).Where(item => item.Type == "Media"),
                item => Assert.Equal(al, item.Name));

            // An edit to one folder's copy stays on that copy, across later imports too.
            renamed.Name = "My station";
            renamed.IsLocked = true;
            var third = second;
            for (var import = 0; import < 2; import++)
            {
                var inventory = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, third);
                var merged = staged.MergeRetainedCategory("talk", inventory, id => directory.MembershipKey(snapshot, id), false,
                    id => directory.Resolve(snapshot, id).Name);
                TuneInStagedImport.ReconcileExistingNames(merged,
                    channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, third));
                var edited = Assert.Single(merged.Folders.Single(folder => folder.Id == root.Id).Items, item => item.Type == "Media");
                Assert.Equal("My station", edited.Name);
                Assert.True(edited.PreserveName);
                var other = Assert.Single(merged.Folders.Single(folder => folder.Id == genreId).Items);
                Assert.Equal(al, other.Name);
                Assert.False(other.PreserveName);
                third = merged;
            }
        }

        [Theory]
        [InlineData("Other", true, false)]
        [InlineData("Original", true, false)]
        [InlineData("Original", false, true)]
        public void ConflictingDuplicateMetadataStopsImportBeforeSelectingAStoredName(
            string otherName, bool preserveName, bool lockName)
        {
            var target = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Items = new List<TuneInItemSnapshot>
                        {
                            new TuneInItemSnapshot { Id = "station", Name = "Discovered" }
                        }
                    }
                }
            };
            var inventory = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Items = new List<TuneInItemSnapshot>
                        {
                            new TuneInItemSnapshot { Id = "station", Name = "Original" },
                            new TuneInItemSnapshot
                            {
                                Id = "station", Name = otherName, PreserveName = preserveName,
                                LockedFields = lockName ? new[] { MetadataFields.Name } : Array.Empty<MetadataFields>()
                            }
                        }
                    }
                }
            };

            var error = Assert.Throws<InvalidOperationException>(
                () => TuneInStagedImport.ReconcileExistingNames(target, inventory));
            Assert.Contains("ambiguous", error.Message);
            Assert.Equal("Discovered", target.Folders[0].Items[0].Name);
        }

        [Fact]
        public void EquivalentDuplicateLockedFieldsDoNotBlockImport()
        {
            var target = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Items = new List<TuneInItemSnapshot> { new TuneInItemSnapshot { Id = "station", Name = "Discovered" } }
                    }
                }
            };
            var inventory = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Items = new List<TuneInItemSnapshot>
                        {
                            new TuneInItemSnapshot { Id = "station", Name = "Original",
                                LockedFields = new[] { MetadataFields.Name, MetadataFields.Overview } },
                            new TuneInItemSnapshot { Id = "station", Name = "Original",
                                LockedFields = new[] { MetadataFields.Overview, MetadataFields.Name } }
                        }
                    }
                }
            };

            TuneInStagedImport.ReconcileExistingNames(target, inventory);
            Assert.Equal(2, Assert.Single(Assert.Single(target.Folders).Items).LockedFields.Length);
        }

        [Theory]
        [InlineData(4, false)]
        [InlineData(5, true)]
        [InlineData(600, true)]
        [InlineData(601, false)]
        public void StoredLibraryObservationWaitIsBoundedWhenEnabled(int seconds, bool valid)
        {
            var config = new PluginConfiguration
            {
                VerifyStoredLibraryAfterImport = true, StoredLibraryObservationSeconds = seconds
            };
            if (valid) ConfigurationSnapshot.Validate(config);
            else Assert.Throws<ArgumentException>(() => ConfigurationSnapshot.Validate(config));
            config.VerifyStoredLibraryAfterImport = false;
            ConfigurationSnapshot.Validate(config);
        }

        [Fact]
        public void StoredLibraryObservationRejectsAmbiguousRoots()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = channel.GetCategoryRoot(snapshot, "talk");
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) => query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                    ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                    : new BaseItem[] { new Folder { InternalId = 2, ParentId = 1, ExternalId = root.Id },
                        new Folder { InternalId = 3, ParentId = 1, ExternalId = root.Id } });
            Assert.Throws<InvalidOperationException>(() => channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None,
                requireExactInventory: true));
        }

        [Theory]
        [InlineData(false, false, "name", false)]
        [InlineData(false, false, "locked", false)]
        [InlineData(false, false, "fields", false)]
        [InlineData(true, false, "name", false)]
        [InlineData(true, false, "locked", false)]
        [InlineData(true, false, "fields", false)]
        [InlineData(false, true, "name", false)]
        [InlineData(false, true, "locked", false)]
        [InlineData(false, true, "fields", false)]
        [InlineData(true, true, "name", false)]
        [InlineData(true, true, "locked", false)]
        [InlineData(true, true, "fields", false)]
        [InlineData(false, false, "none", false)]
        [InlineData(true, true, "none", false)]
        [InlineData(false, false, "name", true)]
        [InlineData(false, false, "locked", true)]
        [InlineData(false, false, "fields", true)]
        [InlineData(true, false, "name", true)]
        [InlineData(false, false, "none", true)]
        public void StoredInventoryChecksDuplicateMetadata(bool exact, bool duplicateRoot, string conflict, bool distinctInternalId)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var rootId = channel.GetCategoryRoot(snapshot, "talk").Id;
            var stationId = directory.Register(snapshot,
                new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" });
            var root = new Folder { InternalId = 2, ParentId = 1, ExternalId = rootId, Name = "Talk" };
            var station = new MediaBrowser.Controller.Entities.Audio.Audio
                { InternalId = 3, ParentId = 2, ExternalId = stationId, Name = "Radio" };
            BaseItem duplicate = duplicateRoot
                ? (BaseItem)new Folder { InternalId = 2, ParentId = 1, ExternalId = rootId, Name = "Talk" }
                : new MediaBrowser.Controller.Entities.Audio.Audio
                    { InternalId = distinctInternalId ? 4 : 3, ParentId = 2, ExternalId = stationId, Name = "Radio" };
            if (conflict == "name") duplicate.Name = "Edited";
            if (conflict == "locked") duplicate.IsLocked = true;
            if (conflict == "fields") duplicate.LockedFields = new[] { MetadataFields.Name };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                {
                    if (query.IncludeItemTypes?.Contains(nameof(Channel)) == true)
                        return new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } };
                    if (!query.Recursive) return new BaseItem[] { root };
                    return new[] { station, duplicate };
                });

            if (conflict == "none")
            {
                var saved = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, requireExactInventory: exact);
                Assert.Equal("Radio", Assert.Single(Assert.Single(saved.Folders).Items).Name);
            }
            else
            {
                var error = Assert.Throws<InvalidOperationException>(() =>
                    channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, requireExactInventory: exact));
                Assert.Contains("ambiguous", error.Message);
            }
        }

        [Theory]
        [InlineData("name")]
        [InlineData("managedName")]
        [InlineData("preserveName")]
        [InlineData("lockedFields")]
        [InlineData("image")]
        [InlineData("mediaType")]
        [InlineData("contentType")]
        [InlineData("type")]
        [InlineData("forceUpdate")]
        [InlineData("none")]
        public void StoredInventoryRejectsConflictingSavedMetadataBeforeSelectingARow(string conflict)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var rootId = channel.GetCategoryRoot(snapshot, "talk").Id;
            var stationId = directory.Register(snapshot,
                new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" });
            var root = new Folder { InternalId = 2, ParentId = 1, ExternalId = rootId, Name = "Talk" };
            var station = new MediaBrowser.Controller.Entities.Audio.Audio
                { InternalId = 3, ParentId = 2, ExternalId = stationId, Name = "Radio" };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                    query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                        ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                        : query.Recursive ? new BaseItem[] { station } : new BaseItem[] { root });
            TuneInItemSnapshot Item() => new TuneInItemSnapshot
            {
                Id = stationId, Name = "Radio", ManagedName = "Radio", Type = "Media",
                MediaType = "Audio", ContentType = "Song", ImageUrl = "first"
            };
            var first = Item();
            var second = Item();
            switch (conflict)
            {
                case "name": second.Name = "Edited"; break;
                case "managedName": second.ManagedName = "Other"; break;
                case "preserveName": second.PreserveName = true; break;
                case "lockedFields": second.LockedFields = new[] { MetadataFields.Name }; break;
                case "image": second.ImageUrl = "second"; break;
                case "mediaType": second.MediaType = "Other"; break;
                case "contentType": second.ContentType = "Other"; break;
                case "type": second.Type = "Folder"; break;
                case "forceUpdate": second.ForceUpdate = true; break;
                case "none": second.LockedFields = Array.Empty<MetadataFields>(); break;
            }
            var previous = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot { Id = rootId, Items = new List<TuneInItemSnapshot> { first, second } }
                }
            };

            if (conflict == "none")
            {
                var saved = channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, previous);
                Assert.Equal("first", Assert.Single(Assert.Single(saved.Folders).Items).ImageUrl);
            }
            else
            {
                var error = Assert.Throws<InvalidOperationException>(() =>
                    channel.ReadCategorySnapshot(snapshot, "talk", CancellationToken.None, previous));
                Assert.Contains("ambiguous", error.Message);
            }
        }

        [Fact]
        public async Task ConflictingStoredMetadataStopsRefreshBeforeHostImport()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var version = 1;
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse($"<opml><body><outline type='audio' guide_id='s{version}' text='Radio'/></body></opml>")));
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            BaseItem root = null;
            BaseItem station = null;
            var conflicting = false;
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                {
                    if (query.IncludeItemTypes?.Contains(nameof(Channel)) == true)
                        return new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } };
                    if (!query.Recursive) return root == null ? Array.Empty<BaseItem>() : new[] { root };
                    if (station == null) return Array.Empty<BaseItem>();
                    return conflicting
                        ? new[] { station, new MediaBrowser.Controller.Entities.Audio.Audio
                            { InternalId = station.InternalId, ParentId = station.ParentId, ExternalId = station.ExternalId, Name = "Edited" } }
                        : new[] { station };
                });
            var channel = new TuneInChannel(directory, library: library.Object);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-conflicting-inventory-{Guid.NewGuid():N}.xml"));
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        var category = Assert.Single(staged.Read(null, token).Items);
                        var item = Assert.Single(staged.Read(category.Id, token).Items);
                        root = new Folder { InternalId = 2, ParentId = 1, ExternalId = category.Id, Name = category.Name };
                        station = new MediaBrowser.Controller.Entities.Audio.Audio
                            { InternalId = 3, ParentId = 2, ExternalId = item.Id, Name = item.Name };
                        return Task.CompletedTask;
                    }, null, countStations: (_, __, ___) => null);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var fingerprint = Assert.Single(store.Read().Categories).Fingerprint;

                conflicting = true;
                version++;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);

                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(1, imports);
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(fingerprint, Assert.Single(store.Read().Categories).Fingerprint);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData("de")]
        [InlineData("fr-FR")]
        [InlineData("zh-CN")]
        [InlineData("zh-TW")]
        [InlineData("en-GB")]
        public void LocalizedCommittedTreeRemainsAvailableUntilThatCategoryIsRefreshed(string locale)
        {
            var config = new PluginConfiguration
            { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, LibraryLanguage = locale };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var channel = new TuneInChannel(directory);
            var root = channel.GetCategoryRoot(snapshot, "talk");
            var id = directory.Register(snapshot, new NavigationEntry { Category = "talk", StationId = "s1", Name = "Radio" });
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-locale-{Guid.NewGuid():N}.xml"));
            try
            {
                var checkpoint = new TuneInRefreshCheckpoint
                {
                    ConfigurationKey = snapshot.Key,
                    Categories = new List<TuneInCategorySnapshot> { new TuneInCategorySnapshot
                    {
                        Category = "talk", RootId = root.Id, RootName = "Gespräch", LibraryLanguage = locale,
                        Folders = new List<TuneInFolderSnapshot> { new TuneInFolderSnapshot
                        {
                            Id = root.Id, Items = new List<TuneInItemSnapshot> { new TuneInItemSnapshot
                            { Id = id, Name = "Sender", Type = "Media", ContentType = "Song", MediaType = "Audio" } }
                        } }
                    } }
                };
                checkpoint.Categories[0].Fingerprint = TuneInStagedImport.Fingerprint(checkpoint.Categories[0].Folders);
                store.Write(checkpoint);
                Assert.Equal(locale, Assert.Single(store.Read().Categories).LibraryLanguage);
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                Assert.True(refresh.TryGetCommitted(snapshot, root.Id, out var saved));
                Assert.Equal("Sender", Assert.Single(saved.Items).Name);
                Assert.True(refresh.TryGetCommitted(snapshot, null, out var roots));
                Assert.Equal("Gespräch", Assert.Single(roots.Items).Name);
                config.LibraryLanguage = "en";
                var pending = directory.Snapshot();
                Assert.Equal(snapshot.Key, pending.Key);
                Assert.NotEqual(snapshot.DiscoveryKey, pending.DiscoveryKey);
                Assert.True(refresh.TryGetCommitted(pending, root.Id, out saved));
                Assert.Equal("Sender", Assert.Single(saved.Items).Name);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public void CommittedBrowsingUsesCurrentStoredNamesAndRejectsAmbiguousItems()
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, __) => throw new InvalidOperationException());
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = new Folder { InternalId = 2, ParentId = 1, ExternalId = "root" };
            var station = new MediaBrowser.Controller.Entities.Audio.Audio
            { InternalId = 3, ParentId = 2, ExternalId = "station", Name = "Later edit", LockedFields = new[] { MetadataFields.Name } };
            var duplicate = false;
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                    query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                        ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                        : query.ExternalId == "root" ? new BaseItem[] { root }
                        : duplicate ? new BaseItem[] { station, station } : new BaseItem[] { station });
            ChannelItemResult Saved() => new ChannelItemResult
            { Items = new List<ChannelItemInfo> { new ChannelItemInfo { Id = "station", Name = "Old translation" } } };
            var result = channel.PreserveStoredNames("root", Saved(), CancellationToken.None);
            Assert.Equal("Later edit", Assert.Single(result.Items).Name);
            Assert.Equal(new[] { MetadataFields.Name }, result.Items[0].LockedFields);
            duplicate = true;
            Assert.Throws<InvalidOperationException>(() => channel.PreserveStoredNames("root", Saved(), CancellationToken.None));
        }

        [Fact]
        public async Task LanguageChangeRequiresRefreshAndKeepsImportedIds()
        {
            var config = new PluginConfiguration
            { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, MusicMode = "all" };
            var directory = new TuneInDirectory(() => config, (request, _) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='"
                    + (request.Parameters.GetValueOrDefault("locale") == "de" ? "Sender" : "Station")
                    + "'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-switch-language-{Guid.NewGuid():N}.xml"));
            var imports = new List<(string RootId, string RootName, string ItemId, string ItemName)>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        var root = Assert.Single(staged.Read(null, token).Items);
                        var item = Assert.Single(staged.Read(root.Id, token).Items);
                        imports.Add((root.Id, root.Name, item.Id, item.Name));
                        return Task.CompletedTask;
                    }, null);
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(("Music", "Station"), (imports[0].RootName, imports[0].ItemName));
                refresh.UpdateConfiguration(() => config.LibraryLanguage = "de");
                Assert.Single(imports);
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(("Musik", "Sender"), (imports[1].RootName, imports[1].ItemName));
                Assert.Equal((imports[0].RootId, imports[0].ItemId), (imports[1].RootId, imports[1].ItemId));
                Assert.Equal("de", Assert.Single(store.Read().Categories).LibraryLanguage);
                refresh.UpdateConfiguration(() => config.LibraryLanguage = "en");
                Assert.Equal(2, imports.Count);
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(("Music", "Station"), (imports[2].RootName, imports[2].ItemName));
                Assert.Equal((imports[0].RootId, imports[0].ItemId), (imports[2].RootId, imports[2].ItemId));
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LanguageChangeAppliesLimitedDiscoveryButNotSkippedLinks(bool skipped)
        {
            var config = new PluginConfiguration
            { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, MaxStationCount = 5 };
            var many = false;
            var directory = new TuneInDirectory(() => config, (request, __) =>
                Task.FromResult(XDocument.Parse("<opml><body>" + string.Concat(
                    (many ? Enumerable.Range(1, 6) : new[] { 1, 7 })
                        .Select(id => $"<outline type='audio' guide_id='s{id}' text='{(request.Parameters.GetValueOrDefault("locale") == "de" ? "Sender" : "Station")} {id}'/>"))
                    + (many && skipped ? "<outline type='link' text='Bad' URL='https://opml.radiotime.com/Browse.ashx?id=c123&amp;filter=invalid%2Fvalue'/>" : "")
                    + "</body></opml>")));
            var channel = new TuneInChannel(directory);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-limited-language-{Guid.NewGuid():N}.xml"));
            var imports = new List<Dictionary<string, (string Id, string Name)>>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        var root = Assert.Single(staged.Read(null, token).Items);
                        var items = staged.Read(root.Id, token).Items;
                        var snapshot = directory.Snapshot();
                        imports.Add(items.ToDictionary(item => directory.Resolve(snapshot, item.Id).StationId,
                            item => (item.Id, item.Name)));
                        return Task.CompletedTask;
                    }, null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                refresh.UpdateConfiguration(() => config.LibraryLanguage = "de");
                many = true;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(skipped ? "Partial" : "Limited", refresh.Status().State);
                Assert.Equal(skipped ? 1 : 2, imports.Count);
                Assert.Equal(skipped ? "en" : "de", Assert.Single(store.Read().Categories).LibraryLanguage);
                if (!skipped)
                {
                    Assert.Equal("Sender 1", imports[1]["s1"].Name);
                    Assert.Equal("Station 7", imports[1]["s7"].Name);
                    Assert.Equal(imports[0]["s1"].Id, imports[1]["s1"].Id);
                    Assert.Equal(imports[0]["s7"].Id, imports[1]["s7"].Id);
                    refresh.UpdateConfiguration(() => config.LibraryLanguage = "en");
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Limited", refresh.Status().State);
                    Assert.Equal("Station 1", imports[2]["s1"].Name);
                    Assert.Equal("Station 7", imports[2]["s7"].Name);
                    var saved = Assert.Single(store.Read().Categories);
                    Assert.True(saved.UseCommittedBrowsing);
                    Assert.True(refresh.TryGetCommitted(directory.Snapshot(), saved.RootId, out var browsing));
                    Assert.Contains(browsing.Items, item => item.Id == imports[0]["s7"].Id);
                    using var restarted = new TuneInRefresh(directory, store, () => channel,
                        (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                        (_, __, ___, ____) => throw new InvalidOperationException(), null);
                    Assert.True(restarted.TryGetCommitted(directory.Snapshot(), saved.RootId, out browsing));
                    Assert.Contains(browsing.Items, item => item.Id == imports[0]["s7"].Id);
                }
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public void StoredLibraryObservationComparesEachFolderNotGlobalStationIds()
        {
            TuneInCategorySnapshot Snapshot() => new TuneInCategorySnapshot
            {
                RootId = "root",
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot { Id = "root" },
                    new TuneInFolderSnapshot { Id = "one" },
                    new TuneInFolderSnapshot { Id = "two" }
                }
            };
            var expected = Snapshot();
            var actual = Snapshot();
            expected.Folders[1].Items.Add(new TuneInItemSnapshot { Id = "station", Type = "Media" });
            actual.Folders[2].Items.Add(new TuneInItemSnapshot { Id = "station", Type = "Media" });
            Assert.False(TuneInRefresh.SameFolderMembership(expected, actual));
            actual.Folders[2].Items.Clear();
            actual.Folders[1].Items.Add(new TuneInItemSnapshot { Id = "station", Type = "Media" });
            Assert.True(TuneInRefresh.SameFolderMembership(expected, actual));
        }

        [Theory]
        [InlineData("talk")]
        [InlineData("sports")]
        public void LegacyRecoveryMigrationPreservesTheSidecar(string recoveryCategory)
        {
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-migrate-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var key = new string('b', 64);
            try
            {
                store.Write(new TuneInRefreshCheckpoint
                {
                    ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                    DirtyDiscoveryPreview = true
                });
                store.WriteRecovery(new TuneInRefreshRecovery
                {
                    ConfigurationKey = key, RequestedCategory = recoveryCategory, Phase = "import", Retries = 2
                });
                var debt = Assert.Single(store.MigrateLegacyRecovery().RecoveryDebts);
                Assert.Equal("talk", debt.Category);
                Assert.True(debt.ImportWasScoped);
                Assert.True(debt.DiscoveryPreview);
                var checkpoint = store.MigrateLegacyRecovery();
                var savedRecovery = recoveryCategory == "talk" ? debt.Recovery : checkpoint.UnassociatedLegacyRecovery;
                Assert.Equal(recoveryCategory, savedRecovery.RequestedCategory);
                Assert.Equal(2, savedRecovery.Retries);
                Assert.Equal(debt.Id, Assert.Single(checkpoint.RecoveryDebts).Id);
                Assert.Equal(recoveryCategory, store.ReadRecovery().RequestedCategory);
            }
            finally { store.Clear(); store.ClearRecovery(); }
        }

        [Fact]
        public void SettingsCannotDiscardUnassociatedActiveRecovery()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-settings-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var key = directory.Snapshot().Key;
            try
            {
                store.Write(new TuneInRefreshCheckpoint
                {
                    ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                    RecoveryDebts = new List<TuneInRefreshDebt>
                    {
                        new TuneInRefreshDebt
                        {
                            Id = Guid.NewGuid().ToString("N"), Category = "talk", ImportWasScoped = true,
                            AffectedCategories = new List<string> { "talk" },
                            Recovery = new TuneInRefreshRecovery { ConfigurationKey = key, RequestedCategory = "talk", Phase = "import" }
                        }
                    }
                });
                store.WriteRecovery(new TuneInRefreshRecovery
                {
                    ConfigurationKey = key, RequestedCategory = "sports", Phase = "import", Retries = 1
                });
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => config.EnableSports = false));
                Assert.True(config.EnableSports);
                Assert.Equal("sports", store.ReadRecovery().RequestedCategory);
                Assert.Equal("talk", Assert.Single(store.Read().RecoveryDebts).Category);
            }
            finally { store.Clear(); store.ClearRecovery(); }
        }

        [Fact]
        public void LegacyRecoveryPreviewIsReadOnlyAndIncludesDisabledUnknownScope()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableSports = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-preview-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var key = directory.Snapshot().Key;
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = key, DirtyCategory = "talk" });
                store.WriteRecovery(new TuneInRefreshRecovery { ConfigurationKey = key, RequestedCategory = "sports", Phase = "import" });
                var checkpointBefore = File.ReadAllText(path);
                var recoveryBefore = File.ReadAllText(path + ".recovery");
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                var status = refresh.Status();
                var debt = Assert.Single(status.RecoveryDebts);
                Assert.Equal("talk", debt.Category);
                Assert.False(debt.CategoryEnabled);
                Assert.False(debt.ImportWasScoped);
                Assert.Empty(debt.AffectedCategories);
                Assert.True(status.HasUnassociatedRecovery);
                Assert.Equal(checkpointBefore, File.ReadAllText(path));
                Assert.Equal(recoveryBefore, File.ReadAllText(path + ".recovery"));
            }
            finally { store.Clear(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task ChangingOneCategoryRetainsOtherIdentitiesAcrossRestartAndImportsOnlyThatCategory()
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            using (var refresh = fixture.Create(allowScoped: true))
            {
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var saved = fixture.Store.Read();
                var talkRoot = saved.Categories.Single(category => category.Category == "talk").RootId;
                var sportsRoot = saved.Categories.Single(category => category.Category == "sports").RootId;
                var musicRoot = saved.Categories.Single(category => category.Category == "music").RootId;
                refresh.UpdateConfiguration(() =>
                {
                    fixture.Config.Music.RemoveAll(selection => selection.Id == "g1");
                    fixture.Config.Music.Add(new CatalogSelection { Id = "g2", Enabled = true });
                });
                var updated = fixture.Store.Read();
                Assert.False(updated.ConfigurationChangePending);
                Assert.False(updated.NeedsImport);
                Assert.Equal(new[] { "music" }, updated.NeedsImportCategories);
                Assert.Equal(talkRoot, updated.Categories.Single(category => category.Category == "talk").RootId);
                Assert.Equal(sportsRoot, updated.Categories.Single(category => category.Category == "sports").RootId);
                Assert.NotEqual(musicRoot, updated.Categories.Single(category => category.Category == "music").RootId);
            }
            fixture.Manager.Restrictions.Clear();
            using var restarted = fixture.Create(allowScoped: true);
            var snapshot = fixture.Directory.Snapshot();
            var state = fixture.Store.Read();
            Assert.Equal(state.Categories.Single(category => category.Category == "talk").RootId,
                fixture.Channel.GetCategoryRoot(snapshot, "talk").Id);
            var coldDirectory = new TuneInDirectory(() => fixture.Config, (_, __) => throw new InvalidOperationException());
            coldDirectory.RestoreItemKeys(fixture.Store.Read());
            var coldChannel = new TuneInChannel(coldDirectory);
            Assert.Equal(state.Categories.Single(category => category.Category == "talk").RootId,
                coldChannel.GetCategoryRoot(coldDirectory.Snapshot(), "talk").Id);
            var changedRoot = state.Categories.Single(category => category.Category == "music").RootId;
            restarted.Start("music");
            await WaitUntilIdle(restarted);
            Assert.Equal("Completed", restarted.Status().State);
            Assert.Equal(new[] { changedRoot }, fixture.Manager.Restrictions);
            Assert.Empty(fixture.Store.Read().NeedsImportCategories);
        }

        [Fact]
        public void ConfigurationMismatchShowsRecoveryAndRejectsRefreshWithoutChangingEvidence()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-config-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var oldKey = directory.Snapshot().Key;
            try
            {
                store.Write(new TuneInRefreshCheckpoint
                {
                    ConfigurationKey = oldKey, DirtyCategory = "talk", DirtyImportWasScoped = true,
                    RecoveryDebts = new List<TuneInRefreshDebt>
                    {
                        new TuneInRefreshDebt
                        {
                            Id = Guid.NewGuid().ToString("N"), Category = "talk", ImportWasScoped = true,
                            AffectedCategories = new List<string> { "talk" }
                        }
                    }
                });
                store.WriteRecovery(new TuneInRefreshRecovery { ConfigurationKey = oldKey, RequestedCategory = "talk", Phase = "import" });
                var checkpointBefore = File.ReadAllText(path);
                var recoveryBefore = File.ReadAllText(path + ".recovery");
                config.EnableTalk = false;
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                var status = refresh.Status();
                Assert.True(status.RecoveryConfigurationMismatch);
                Assert.False(Assert.Single(status.RecoveryDebts).CategoryEnabled);
                Assert.Throws<InvalidOperationException>(() => refresh.Start("sports"));
                Assert.Equal(checkpointBefore, File.ReadAllText(path));
                Assert.Equal(recoveryBefore, File.ReadAllText(path + ".recovery"));
            }
            finally { store.Clear(); store.ClearRecovery(); }
        }

        [Fact]
        public void FailedConfigurationCheckpointWriteBlocksRefreshUntilOriginalSettingsAreRestored()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-config-transaction-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var oldKey = directory.Snapshot().Key;
            FileStream locked = null;
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                (_, __, ___, ____) => throw new InvalidOperationException(), null);
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = oldKey });
                using (var refresh = Create())
                {
                    Assert.ThrowsAny<IOException>(() => refresh.UpdateConfiguration(() =>
                    {
                        config.EnableTalk = false;
                        Assert.Throws<InvalidOperationException>(() =>
                            channel.GetCategoryRoot(directory.Snapshot(), "sports"));
                        locked = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    }));
                    locked.Dispose();
                    locked = null;
                    if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                    Assert.True(refresh.Status().RecoveryConfigurationMismatch);
                    Assert.True(refresh.Status().ConfigurationChangeInterrupted);
                    Assert.True(store.Read().ConfigurationChangePending);
                    Assert.Equal(oldKey, store.Read().ConfigurationKey);
                    Assert.Throws<InvalidOperationException>(() => refresh.Start("sports"));
                }

                using (var restarted = Create())
                {
                    Assert.True(restarted.Status().RecoveryConfigurationMismatch);
                    Assert.True(restarted.Status().ConfigurationChangeInterrupted);
                    Assert.Throws<InvalidOperationException>(() => restarted.Start("sports"));
                    Assert.Throws<InvalidOperationException>(() => channel.GetCategoryRoot(directory.Snapshot(), "sports"));
                    var coldDirectory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
                    coldDirectory.RestoreItemKeys(store.Read());
                    var coldChannel = new TuneInChannel(coldDirectory);
                    Assert.Throws<InvalidOperationException>(() =>
                        coldChannel.GetCategoryRoot(coldDirectory.Snapshot(), "sports"));
                    restarted.UpdateConfiguration(() => config.EnableTalk = true);
                    Assert.False(restarted.Status().RecoveryConfigurationMismatch);
                    Assert.False(restarted.Status().ConfigurationChangeInterrupted);
                    Assert.False(store.Read().ConfigurationChangePending);
                    Assert.Equal(oldKey, store.Read().ConfigurationKey);
                    Assert.NotNull(channel.GetCategoryRoot(directory.Snapshot(), "sports"));
                }
            }
            finally
            {
                locked?.Dispose();
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Fact]
        public void ConfigurationUpdateDoesNotRunWhenPreparingCheckpointFails()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-config-prepare-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = directory.Snapshot().Key });
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                using (var locked = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    Assert.ThrowsAny<IOException>(() => refresh.UpdateConfiguration(() => config.EnableTalk = false));
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                Assert.True(config.EnableTalk);
                Assert.False(store.Read().ConfigurationChangePending);
            }
            finally
            {
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StartingAnotherRefreshPreservesUnassociatedRecovery(bool hasCheckpoint)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body/></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-other-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var key = directory.Snapshot().Key;
            try
            {
                if (hasCheckpoint) store.Write(new TuneInRefreshCheckpoint { ConfigurationKey = key });
                store.WriteRecovery(new TuneInRefreshRecovery
                {
                    ConfigurationKey = key, RequestedCategory = "sports", Phase = "discovery", Retries = 1
                });
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                var saved = store.Read().UnassociatedLegacyRecovery;
                Assert.Equal("sports", saved.RequestedCategory);
                Assert.Equal(1, saved.Retries);
            }
            finally { store.Clear(); store.ClearRecovery(); store.ClearDiscovery(); }
        }

        [Fact]
        public async Task FailedDiscoveryRetainsRecoveryWithoutACheckpoint()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='link' URL='https://invalid.example/Browse.ashx?id=c1'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-discovery-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using (var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null))
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Error", refresh.Status().State);
                    Assert.Equal("talk", store.ReadRecovery().RequestedCategory);
                    refresh.UpdateConfiguration(() => { });
                    Assert.Equal("talk", store.ReadRecovery().RequestedCategory);
                    refresh.UpdateConfiguration(() => config.EnableSports = true);
                    Assert.Null(store.ReadRecovery());
                    Assert.False(refresh.Status().HasUnassociatedRecovery);
                }
                Assert.Contains("<RequestedCategory>talk</RequestedCategory>", File.ReadAllText(Assert.Single(Retired(path))));
            }
            finally
            {
                foreach (var file in Retired(path)) File.Delete(file);
                store.Clear(); store.ClearRecovery(); store.ClearDiscovery();
            }
        }

        private static string[] Retired(string path) =>
            Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".recovery.retired-*");

        [Theory]
        [InlineData(false, "discovery", true)]
        [InlineData(true, "discovery", true)]
        [InlineData(true, "import", false)]
        [InlineData(false, "import", false)]
        public async Task CancelledDiscoveryAllowsAScopeChangeAndRestartWithoutLosingEvidence(
            bool setAside, string phase, bool allowed)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true
            };
            var block = false;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, async (_, token) =>
            {
                if (block)
                {
                    entered.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, token);
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-cancel-scope-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Make() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null);
            try
            {
                using (var refresh = Make())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    block = true;
                    refresh.Start();
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    refresh.Cancel();
                    await WaitUntilIdle(refresh);
                    if (setAside)
                    {
                        var checkpoint = store.Read();
                        checkpoint.UnassociatedLegacyRecovery = store.ReadRecovery();
                        checkpoint.UnassociatedLegacyRecovery.Phase = phase;
                        store.Write(checkpoint);
                        store.ClearRecovery();
                    }
                    if (!allowed && !setAside)
                    {
                        var record = store.ReadRecovery();
                        record.Phase = phase;
                        store.WriteRecovery(record);
                        Assert.Throws<InvalidOperationException>(() =>
                            refresh.UpdateConfiguration(() => config.EnableSports = true));
                        Assert.False(config.EnableSports);
                        Assert.Equal(phase, store.ReadRecovery().Phase);
                        Assert.Empty(Retired(path));
                        return;
                    }
                    if (!allowed)
                    {
                        refresh.UpdateConfiguration(() => config.EnableSports = true);
                        Assert.True(refresh.Status().RecoveryConfigurationMismatch
                            || store.Read().UnassociatedLegacyRecovery != null);
                        Assert.Empty(Retired(path));
                        return;
                    }
                    refresh.UpdateConfiguration(() => config.EnableSports = true);
                    Assert.Null(store.ReadRecovery());
                    Assert.Null(store.Read().UnassociatedLegacyRecovery);
                    Assert.Single(Retired(path));
                }
                block = false;
                using (var restarted = Make())
                {
                    restarted.Start("sports");
                    await WaitUntilIdle(restarted);
                    Assert.Equal("Completed", restarted.Status().State);
                    Assert.False(restarted.Status().HasUnassociatedRecovery);
                    Assert.Equal(2, store.Read().Categories.Count);
                }
            }
            finally
            {
                foreach (var file in Retired(path)) File.Delete(file);
                store.Clear(); store.ClearRecovery(); store.ClearDiscovery();
            }
        }

        [Fact]
        public void RecoveryDebtCheckpointRejectsInconsistentOrDuplicateRecords()
        {
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recovery-debts-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var key = new string('a', 64);
            var checkpoint = new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt
                    {
                        Id = Guid.NewGuid().ToString("N"), Category = "talk", ImportWasScoped = true,
                        Recovery = new TuneInRefreshRecovery { ConfigurationKey = key, RequestedCategory = "talk", Retries = 2 }
                    },
                    new TuneInRefreshDebt
                    {
                        Id = Guid.NewGuid().ToString("N"), Category = "sports", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "sports" },
                        Recovery = new TuneInRefreshRecovery { ConfigurationKey = key, RequestedCategory = "sports", Phase = "import" }
                    }
                }
            };
            try
            {
                store.Write(checkpoint);
                var restored = store.Read();
                Assert.Equal(new[] { "talk", "sports" }, restored.RecoveryDebts.Select(debt => debt.Category));
                Assert.Equal(2, restored.RecoveryDebts[0].Recovery.Retries);
                Assert.Equal(new[] { "sports" }, restored.RecoveryDebts[1].AffectedCategories);
                restored.RecoveryDebts[1].Id = restored.RecoveryDebts[0].Id;
                Assert.Throws<InvalidDataException>(() => store.Write(restored));
                Assert.Equal(2, store.Read().RecoveryDebts.Count);
                restored.RecoveryDebts[1].Id = Guid.NewGuid().ToString("N");
                restored.DirtyCategory = "sports";
                Assert.Throws<InvalidDataException>(() => store.Write(restored));
                restored.DirtyCategory = "talk";
                restored.RecoveryDebts[1].AffectedCategories = new List<string> { "talk" };
                Assert.Throws<InvalidDataException>(() => store.Write(restored));
                restored.RecoveryDebts[1].AffectedCategories = new List<string> { "sports", "talk" };
                Assert.Throws<InvalidDataException>(() => store.Write(restored));
                restored.RecoveryDebts[1].AffectedCategories = new List<string> { "sports" };
                restored.RecoveryDebts[1].Recovery.ConfigurationKey = new string('b', 64);
                Assert.Throws<InvalidDataException>(() => store.Write(restored));
                Assert.Equal(key, store.Read().RecoveryDebts[1].Recovery.ConfigurationKey);
            }
            finally { store.Clear(); }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MatchingRecoveryRevisionsResumeNewestStateWithoutDiscardingEvidence(bool sidecarIsNewer)
        {
            using var fixture = new ExperimentalImportFixture();
            var key = new ConfigurationSnapshot(fixture.Config).Key;
            var id = Guid.NewGuid().ToString("N");
            TuneInRefreshRecovery Recovery(long revision, int passes) => new TuneInRefreshRecovery
            {
                ConfigurationKey = key, RequestedCategory = "talk", DebtId = id, Revision = revision,
                Phase = "import", DiscoveryImports = new List<TuneInDiscoveryImportPacing>
                {
                    new TuneInDiscoveryImportPacing { Category = "talk", Passes = passes, Entries = passes }
                }
            };
            fixture.Store.Write(new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt { Id = id, Category = "talk", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "talk" },
                        Recovery = sidecarIsNewer ? Recovery(1, 1) : Recovery(2, 2) }
                }
            });
            fixture.Store.WriteRecovery(sidecarIsNewer ? Recovery(2, 2) : Recovery(1, 1));
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("BaselineRequired", refresh.Status().State);
            var saved = Assert.Single(fixture.Store.Read().RecoveryDebts);
            Assert.Equal(id, saved.Recovery.DebtId);
            Assert.True(saved.Recovery.Revision > 2);
            Assert.Equal(2, Assert.Single(saved.Recovery.DiscoveryImports).Passes);
            Assert.Equal(1, saved.Recovery.Retries);
            Assert.Null(fixture.Store.ReadRecovery());
        }

        [Fact]
        public async Task CheckpointedImportTransitionResumesWhenSidecarStillContainsItsExactPredecessor()
        {
            using var fixture = new ExperimentalImportFixture();
            var key = new ConfigurationSnapshot(fixture.Config).Key;
            var id = Guid.NewGuid().ToString("N");
            var before = new TuneInRefreshRecovery
            {
                ConfigurationKey = key, RequestedCategory = "talk", Phase = "discovery", Revision = 3
            };
            fixture.Store.Write(new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt
                    {
                        Id = id, Category = "talk", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "talk" },
                        PreviousRecovery = before,
                        Recovery = new TuneInRefreshRecovery
                        {
                            ConfigurationKey = key, RequestedCategory = "talk", DebtId = id,
                            Phase = "import"
                        }
                    }
                }
            });
            fixture.Store.WriteRecovery(before);
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            Assert.Null(checkpoint.UnassociatedLegacyRecovery);
            var debt = Assert.Single(checkpoint.RecoveryDebts);
            Assert.Equal(id, debt.Recovery.DebtId);
            Assert.Equal(1, debt.Recovery.Retries);
            Assert.Null(debt.PreviousRecovery);
            Assert.False(refresh.Status().HasUnassociatedRecovery);
        }

        [Fact]
        public async Task PlainDiscoveryDoesNotCreateImportDebtWhenPredecessorCannotBeSaved()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            FileStream locked = null;
            try
            {
                fixture.BeforeTalk = _ =>
                {
                    if (locked == null)
                        locked = new FileStream(fixture.RecoveryPath + ".tmp", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    return Task.CompletedTask;
                };
                fixture.Version++;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.NotEqual("Completed", refresh.Status().State);
                Assert.Empty(fixture.Store.Read().RecoveryDebts);
                Assert.Null(fixture.Store.Read().UnassociatedLegacyRecovery);
            }
            finally
            {
                locked?.Dispose();
                if (File.Exists(fixture.RecoveryPath + ".tmp")) File.Delete(fixture.RecoveryPath + ".tmp");
            }
        }

        [Fact]
        public void ConflictingSameRevisionRecoveryIsNotReconciled()
        {
            using var fixture = new ExperimentalImportFixture();
            var key = new ConfigurationSnapshot(fixture.Config).Key;
            var id = Guid.NewGuid().ToString("N");
            fixture.Store.Write(new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt { Id = id, Category = "talk", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "talk" }, Recovery = new TuneInRefreshRecovery
                        {
                            ConfigurationKey = key, RequestedCategory = "talk", DebtId = id, Revision = 1, Phase = "import"
                        } }
                }
            });
            fixture.Store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = key, RequestedCategory = "talk", DebtId = id, Revision = 1, Phase = "discovery"
            });
            using var refresh = fixture.Create(allowScoped: true);
            Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
            Assert.Equal("import", Assert.Single(fixture.Store.Read().RecoveryDebts).Recovery.Phase);
            Assert.Equal("discovery", fixture.Store.ReadRecovery().Phase);
        }

        [Fact]
        public void NewerRecoveryWithRegressedPacingIsNotReconciled()
        {
            using var fixture = new ExperimentalImportFixture();
            var key = new ConfigurationSnapshot(fixture.Config).Key;
            var id = Guid.NewGuid().ToString("N");
            TuneInRefreshRecovery Recovery(long revision, int passes) => new TuneInRefreshRecovery
            {
                ConfigurationKey = key, RequestedCategory = "talk", DebtId = id, Revision = revision,
                Phase = "import", DiscoveryImports = new List<TuneInDiscoveryImportPacing>
                {
                    new TuneInDiscoveryImportPacing { Category = "talk", Passes = passes, Entries = passes }
                }
            };
            fixture.Store.Write(new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt { Id = id, Category = "talk", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "talk" }, Recovery = Recovery(1, 2) }
                }
            });
            fixture.Store.WriteRecovery(Recovery(2, 1));
            using var refresh = fixture.Create(allowScoped: true);
            Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
            Assert.Equal(2, Assert.Single(Assert.Single(fixture.Store.Read().RecoveryDebts).Recovery.DiscoveryImports).Passes);
            Assert.Equal(1, Assert.Single(fixture.Store.ReadRecovery().DiscoveryImports).Passes);
        }

        [Fact]
        public async Task SidecarIdAloneDoesNotAssociateWithAnUnidentifiedDebt()
        {
            using var fixture = new ExperimentalImportFixture();
            var key = new ConfigurationSnapshot(fixture.Config).Key;
            var id = Guid.NewGuid().ToString("N");
            fixture.Store.Write(new TuneInRefreshCheckpoint
            {
                ConfigurationKey = key, DirtyCategory = "talk", DirtyImportWasScoped = true,
                RecoveryDebts = new List<TuneInRefreshDebt>
                {
                    new TuneInRefreshDebt { Id = id, Category = "talk", ImportWasScoped = true,
                        AffectedCategories = new List<string> { "talk" } }
                }
            });
            fixture.Store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = key, RequestedCategory = "talk", DebtId = id, Revision = 1, Phase = "import"
            });
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            Assert.Null(Assert.Single(checkpoint.RecoveryDebts).Recovery);
            Assert.Equal(id, checkpoint.UnassociatedLegacyRecovery.DebtId);
            Assert.Equal(id, fixture.Store.ReadRecovery().DebtId);
            Assert.True(refresh.Status().HasUnassociatedRecovery);
        }

        [Fact]
        public async Task ImportDoesNotOverwriteUnassociatedSidecarForSameCategory()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            var id = Guid.NewGuid().ToString("N");
            checkpoint.DirtyCategory = "talk";
            checkpoint.DirtyImportWasScoped = true;
            checkpoint.RecoveryDebts.Add(new TuneInRefreshDebt
            {
                Id = id, Category = "talk", ImportWasScoped = true, AffectedCategories = new List<string> { "talk" }
            });
            fixture.Store.Write(checkpoint);
            fixture.Store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = checkpoint.ConfigurationKey, RequestedCategory = "talk",
                DebtId = id, Revision = 1, Phase = "import"
            });
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var archived = fixture.Store.Read().UnassociatedLegacyRecovery;
            Assert.NotNull(archived);
            Assert.Equal(id, archived.DebtId);
            Assert.Equal(1, archived.Revision);
            Assert.Equal(0, archived.Retries);
        }

        [Theory]
        [InlineData("discovery", null)]
        [InlineData("discovery", "sports")]
        [InlineData("import", null)]
        public async Task OnlyRecoveryThatReachedImportBlocksADifferentRequest(string phase, string setAside)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            checkpoint.UnassociatedLegacyRecovery = new TuneInRefreshRecovery
            {
                ConfigurationKey = checkpoint.ConfigurationKey, RequestedCategory = setAside, Revision = 1, Phase = phase
            };
            fixture.Store.Write(checkpoint);
            fixture.Store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = checkpoint.ConfigurationKey, RequestedCategory = "talk", Revision = 1, Phase = phase
            });
            fixture.Version++;

            if (phase == "import")
            {
                var error = Assert.Throws<InvalidOperationException>(() => refresh.Start());
                Assert.Contains("Multiple unassociated", error.Message);
                Assert.Equal("talk", fixture.Store.ReadRecovery().RequestedCategory);
                return;
            }
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            // A matching request takes its record back; an unrelated one stays set aside.
            Assert.Equal(setAside, fixture.Store.Read().UnassociatedLegacyRecovery?.RequestedCategory);
            // Nothing was imported, so the retained record is not reported as outstanding recovery.
            Assert.False(refresh.Status().HasUnassociatedRecovery);
            Assert.DoesNotContain("outstanding recovery remains", refresh.Status().Phase);
        }

        [Theory]
        [InlineData(false, true, true, null)]
        [InlineData(true, true, true, "matched")]
        [InlineData(true, true, false, "unconfirmed")]
        [InlineData(true, false, false, "unavailable")]
        public async Task StoredLibraryObservationIsOptionalAndNeverRepairs(bool enabled, bool available, bool matches, string result)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                VerifyStoredLibraryAfterImport = enabled
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            BaseItem root = null;
            BaseItem station = null;
            var inventoryReads = 0;
            var postImportRecursiveReads = 0;
            var importCompleted = false;
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                {
                    inventoryReads++;
                    if (query.IncludeItemTypes?.Contains(nameof(Channel)) == true)
                        return new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } };
                    if (!query.Recursive) return root == null ? Array.Empty<BaseItem>() : new[] { root };
                    if (importCompleted && matches && ++postImportRecursiveReads < 3)
                        return Array.Empty<BaseItem>();
                    return station == null ? Array.Empty<BaseItem>() : new[] { station };
                });
            var channel = new TuneInChannel(directory, library: available ? library.Object : null);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-observe-inventory-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        var category = Assert.Single(staged.Read(null, token).Items);
                        var item = Assert.Single(staged.Read(category.Id, token).Items);
                        root = new Folder { InternalId = 2, ParentId = 1, ExternalId = category.Id };
                        if (matches) station = new MediaBrowser.Controller.Entities.Audio.Audio
                            { InternalId = 3, ParentId = 2, ExternalId = item.Id };
                        inventoryReads = 0;
                        importCompleted = true;
                        return Task.CompletedTask;
                    }, null, countStations: (_, __, ___) => null,
                    inventoryWait: TimeSpan.FromMilliseconds(matches ? 1000 : 100), inventoryPoll: TimeSpan.FromMilliseconds(10));
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(result, Assert.Single(refresh.Status().Categories).StoredLibraryVerification);
                Assert.Equal(1, imports);
                Assert.Null(store.Read().DirtyCategory);
                if (enabled && available && matches) Assert.True(postImportRecursiveReads >= 3);
                if (!enabled) Assert.Equal(0, inventoryReads);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task MatchingStoredLibraryCannotReplaceIncompleteImportTraversal()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                VerifyStoredLibraryAfterImport = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            BaseItem root = null;
            BaseItem station = null;
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) =>
                {
                    if (query.IncludeItemTypes?.Contains(nameof(Channel)) == true)
                        return new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } };
                    if (!query.Recursive) return root == null ? Array.Empty<BaseItem>() : new[] { root };
                    return station == null ? Array.Empty<BaseItem>() : new[] { station };
                });
            var channel = new TuneInChannel(directory, library: library.Object);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-observe-incomplete-{Guid.NewGuid():N}.xml"));
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        var category = Assert.Single(staged.Read(null, token).Items);
                        if (imports == 1)
                        {
                            var item = Assert.Single(staged.Read(category.Id, token).Items);
                            root = new Folder { InternalId = 2, ParentId = 1, ExternalId = category.Id };
                            station = new MediaBrowser.Controller.Entities.Audio.Audio
                                { InternalId = 3, ParentId = 2, ExternalId = item.Id };
                        }
                        return Task.CompletedTask;
                    }, null, countStations: (_, __, ___) => null,
                    inventoryWait: TimeSpan.FromMilliseconds(100), inventoryPoll: TimeSpan.FromMilliseconds(10));
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal("matched", Assert.Single(refresh.Status().Categories).StoredLibraryVerification);

                var checkpoint = store.Read();
                checkpoint.NeedsImport = true;
                store.Write(checkpoint);
                refresh.Start();
                await WaitUntilIdle(refresh);

                Assert.Equal(2, imports);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Null(Assert.Single(refresh.Status().Categories).StoredLibraryVerification);
                Assert.NotNull(store.Read().DirtyCategory);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task CancellingStoredLibraryObservationDoesNotDirtyVerifiedImport()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                VerifyStoredLibraryAfterImport = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-observe-cancel-{Guid.NewGuid():N}.xml"));
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null, inventoryWait: TimeSpan.FromSeconds(30), inventoryPoll: TimeSpan.FromSeconds(1));
                refresh.Start();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (refresh.Status().Categories?.Single().StoredLibraryVerification != "unavailable")
                    await Task.Delay(10, timeout.Token);
                refresh.Cancel();
                await WaitUntilIdle(refresh);
                Assert.Equal("Cancelled", refresh.Status().State);
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(1, imports);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task StoredLibraryObservationUsesConfiguredWait()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                VerifyStoredLibraryAfterImport = true, StoredLibraryObservationSeconds = 5
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-observe-wait-{Guid.NewGuid():N}.xml"));
            var started = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        ReadStagedTree(staged, token);
                        started.SetResult(DateTime.UtcNow);
                        return Task.CompletedTask;
                    }, null, inventoryPoll: TimeSpan.FromMilliseconds(20));
                refresh.Start();
                var importFinished = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitUntilIdle(refresh);
                var elapsed = DateTime.UtcNow - importFinished;
                Assert.InRange(elapsed.TotalSeconds, 4.5, 14);
                Assert.Equal("unavailable", Assert.Single(refresh.Status().Categories).StoredLibraryVerification);
                Assert.Equal("Completed", refresh.Status().State);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData("local")]
        [InlineData("music")]
        [InlineData("language")]
        [InlineData("location")]
        [InlineData("talk")]
        [InlineData("sports")]
        [InlineData("podcast")]
        [InlineData("presets")]
        public void LibraryInventoryIgnoresRepeatedItemsInEveryCategory(string category)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, Username = "listener", EnableLocalRadio = true, EnableMusic = true,
                EnableLanguage = true, EnableLocation = true, EnableTalk = true, EnableSports = true, EnablePodcasts = true,
                EnableFavorites = true, LocalRadioSource = "coordinates", UseCoordinates = true, LatLon = "40.7,-74.0"
            };
            var directory = new TuneInDirectory(() => config, (_, _) => throw new InvalidOperationException());
            var snapshot = directory.Snapshot();
            var library = new Mock<ILibraryManager>();
            ConfigureLibraryIdentity(library);
            var channel = new TuneInChannel(directory, library: library.Object);
            var root = channel.GetCategoryRoot(snapshot, category);
            var stationId = directory.Register(snapshot, new NavigationEntry
            {
                Category = category, StationId = "s1", Name = "Repeated",
                SelectionId = category == "local" ? "coordinates" : null, ContentCategory = category == "language" ? "talk" : null
            });
            var rootFolder = new Folder { InternalId = 2, ParentId = 1, ExternalId = root.Id };
            var station = new MediaBrowser.Controller.Entities.Audio.Audio { InternalId = 3, ParentId = 2, ExternalId = stationId, Name = "Repeated" };
            library.Setup(api => api.GetItemList(It.IsAny<InternalItemsQuery>(), It.IsAny<CancellationToken>()))
                .Returns((InternalItemsQuery query, CancellationToken _) => query.IncludeItemTypes?.Contains(nameof(Channel)) == true
                    ? new BaseItem[] { new Channel { InternalId = 1, Name = "TuneIn" } }
                    : query.Recursive ? new BaseItem[] { station, rootFolder, station }
                    : new BaseItem[] { rootFolder });
            var retained = channel.ReadCategorySnapshot(snapshot, category, CancellationToken.None);
            Assert.Equal(stationId, Assert.Single(Assert.Single(retained.Folders).Items).Id);
        }

        private static void ConfigureLibraryIdentity(Mock<ILibraryManager> library)
        {
            var id = Guid.NewGuid();
            library.Setup(api => api.GetNewItemId("Channel TuneIn", typeof(Channel))).Returns(id);
            library.Setup(api => api.GetItemById(id)).Returns(new Channel { InternalId = 1, Name = "Renamed TuneIn" });
        }

        [Theory]
        [InlineData(2, 2, 3)]
        [InlineData(null, 3, 4)]
        public async Task DiscoveryCountsDistinctStationsAcrossMusicGenres(int? cap, int unique, int placements)
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, _) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            ChannelItemInfo Item(string id, ChannelItemType type) => new ChannelItemInfo { Id = id, Name = id, Type = type };
            var graph = new Dictionary<string, ChannelItemResult>
            {
                ["root"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("genre-a", ChannelItemType.Folder), Item("genre-b", ChannelItemType.Folder) } },
                ["genre-a"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("s1:a", ChannelItemType.Media), Item("s2:a", ChannelItemType.Media) } },
                ["genre-b"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("s1:b", ChannelItemType.Media), Item("s3:b", ChannelItemType.Media) } }
            };
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(graph[id]), null, null, (_, _) => false,
                maxStationCount: cap, stationId: id => id.Split(':')[0]);
            Assert.Equal(unique, staged.CountStations(id => id.Split(':')[0]));
            var snapshot = staged.CreateSnapshot("music");
            Assert.Equal(placements, snapshot.Folders.Sum(folder => folder.Items.Count(item => item.Type == "Media")));
            Assert.Equal(cap.HasValue, snapshot.DiscoveryLimitReason != null);
            if (cap.HasValue)
            {
                var limit = Assert.Single(snapshot.DiscoveryLimits);
                Assert.Equal("StationCount", limit.Code);
                Assert.Equal(cap.Value, limit.Value);
            }
            else Assert.Empty(snapshot.DiscoveryLimits);
            var import = TuneInStagedImport.ForChannel(new[] { root }, new[] { snapshot }, CancellationToken.None, null, null);
            ReadStagedTree(import, CancellationToken.None);
            import.Verify();
        }

        [Fact]
        public async Task MoreStationsPagesAreListedInTheirGenreInsteadOfAsFolders()
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, _) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            ChannelItemInfo Item(string id, ChannelItemType type) => new ChannelItemInfo { Id = id, Name = id, Type = type };
            var graph = new Dictionary<string, ChannelItemResult>
            {
                ["root"] = new ChannelItemResult { Items = new List<ChannelItemInfo> { Item("genre", ChannelItemType.Folder) } },
                ["genre"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("s1", ChannelItemType.Media), Item("sub", ChannelItemType.Folder), Item("page-1", ChannelItemType.Folder) } },
                ["sub"] = new ChannelItemResult { Items = new List<ChannelItemInfo> { Item("s4", ChannelItemType.Media) } },
                ["page-1"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("s2", ChannelItemType.Media), Item("page-2", ChannelItemType.Folder) } },
                ["page-2"] = new ChannelItemResult { Items = new List<ChannelItemInfo>
                    { Item("s1", ChannelItemType.Media), Item("s3", ChannelItemType.Media) } }
            };
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(graph[id]), null, null,
                (parent, child) => child.StartsWith("page", StringComparison.Ordinal) || child == "old-page");
            var snapshot = staged.CreateSnapshot("music");
            Assert.Equal(new[] { "genre", "root", "sub" }, snapshot.Folders.Select(folder => folder.Id));
            Assert.Equal(new[] { "s1", "sub", "s2", "s3" },
                snapshot.Folders.Single(folder => folder.Id == "genre").Items.Select(item => item.Id));

            var old = new TuneInCategorySnapshot { Category = "music", RootId = "root" };
            old.Folders.Add(new TuneInFolderSnapshot { Id = "root", Items = new List<TuneInItemSnapshot>
                { new TuneInItemSnapshot { Id = "genre", Name = "genre", Type = "Folder", ContentType = "Song", MediaType = "Audio" } } });
            old.Folders.Add(new TuneInFolderSnapshot { Id = "genre", Items = new List<TuneInItemSnapshot>
                { new TuneInItemSnapshot { Id = "old-page", Name = "More Stations", Type = "Folder", ContentType = "Song", MediaType = "Audio" } } });
            old.Folders.Add(new TuneInFolderSnapshot { Id = "old-page", Items = new List<TuneInItemSnapshot>
                { new TuneInItemSnapshot { Id = "s9", Name = "s9", Type = "Media", ContentType = "Song", MediaType = "Audio" } } });
            var merged = staged.MergeRetainedCategory("music", old, id => id, false);
            Assert.DoesNotContain(merged.Folders, folder => folder.Id.Contains("page"));
            Assert.Contains(merged.Folders.Single(folder => folder.Id == "genre").Items, item => item.Id == "s9");
            var import = TuneInStagedImport.ForChannel(new[] { root }, new[] { merged }, CancellationToken.None, null, null);
            ReadStagedTree(import, CancellationToken.None);
            import.Verify();
        }

        [Fact]
        public async Task RetentionKeepsMissingStationsAndDeepFoldersAndUpdatesMetadataWithoutMovingIds()
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, _) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            var old = new TuneInCategorySnapshot { Category = "music", RootId = "root" };
            old.Folders.Add(new TuneInFolderSnapshot { Id = "root", Items = new List<TuneInItemSnapshot>
            {
                new TuneInItemSnapshot { Id = "s1:old", Name = "Old", Type = "Media", ContentType = "Song", MediaType = "Audio", ImageUrl = "https://old.test/image.png" },
                new TuneInItemSnapshot { Id = "deep-1", Name = "More Stations", Type = "Folder", ContentType = "Song", MediaType = "Audio" }
            } });
            for (var depth = 1; depth <= 7; depth++)
                old.Folders.Add(new TuneInFolderSnapshot { Id = "deep-" + depth, Items = new List<TuneInItemSnapshot>
                { new TuneInItemSnapshot { Id = depth == 7 ? "s2:old" : "deep-" + (depth + 1), Name = "Retained",
                    Type = depth == 7 ? "Media" : "Folder", ContentType = "Song", MediaType = "Audio" } } });

            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(new ChannelItemResult { Items = id == "root"
                    ? new List<ChannelItemInfo> { new ChannelItemInfo { Id = "page-new", Name = "More Stations", Type = ChannelItemType.Folder } }
                    : new List<ChannelItemInfo>
                    { new ChannelItemInfo { Id = "s1:new", Name = "Updated", Type = ChannelItemType.Media,
                        ImageUrl = "https://new.test/image.png" },
                      new ChannelItemInfo { Id = "s3:new", Name = "New", Type = ChannelItemType.Media } } }),
                null, null, (_, _) => false, maxStationCount: 1, traversalDepthLimit: 3,
                stationId: id => id.Split(':')[0]);
            var merged = staged.MergeRetainedCategory("music", old, id => id.Split(':')[0], false);
            var updated = merged.Folders.Single(folder => folder.Id == "root").Items.Single(item => item.Type == "Media");
            Assert.Equal("s1:old", updated.Id);
            Assert.Equal("Updated", updated.Name);
            Assert.True(updated.ForceUpdate);
            Assert.Equal("https://new.test/image.png", updated.ImageUrl);
            Assert.Contains(merged.Folders.SelectMany(folder => folder.Items), item => item.Id == "s2:old");
            Assert.DoesNotContain(merged.Folders.SelectMany(folder => folder.Items), item => item.Id == "s3:new");
            Assert.DoesNotContain(merged.Folders, folder => folder.Id == "page-new");
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(TuneInCategorySnapshot));
            using var xml = new StringWriter();
            serializer.Serialize(xml, merged);
            var recovered = (TuneInCategorySnapshot)serializer.Deserialize(new StringReader(xml.ToString()));
            var import = TuneInStagedImport.ForChannel(new[] { root }, new[] { recovered }, CancellationToken.None, null, null);
            Assert.True(import.ImportRefreshLevel >= 9);
            Assert.Equal(2, ReadStagedTree(import, CancellationToken.None)["Music"].Length);
            Assert.True(import.Read("root", CancellationToken.None).Items.Single(item => item.Type == ChannelItemType.Media).ForceUpdate);
            import.Verify();
        }

        [Theory]
        [InlineData(2, 1)]
        [InlineData(1, 2)]
        [InlineData(0, 2)]
        public async Task RetentionNeverPicksOneOfSeveralFolderIdentities(int retained, int discovered)
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, _) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            var retainedIds = Enumerable.Range(1, retained).Select(i => "genre:old-" + i).ToArray();
            var discoveredIds = Enumerable.Range(1, discovered).Select(i => "genre:new-" + i).ToArray();
            var old = new TuneInCategorySnapshot
            {
                Category = "music", RootId = root.Id,
                Folders = new[] { new TuneInFolderSnapshot
                {
                    Id = root.Id,
                    Items = retainedIds.Select(id => new TuneInItemSnapshot
                    { Id = id, Name = "Genre " + id, PreserveName = true, LockedFields = new[] { MetadataFields.Name },
                        Type = "Folder", ContentType = "Song", MediaType = "Audio" }).ToList()
                } }.Concat(retainedIds.Select(id => new TuneInFolderSnapshot { Id = id, Items = new List<TuneInItemSnapshot>
                    { new TuneInItemSnapshot { Id = "station-" + id.Replace(':', '-'), Name = "Kept", Type = "Media",
                        ContentType = "Song", MediaType = "Audio" } } })).ToList()
            };
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(new ChannelItemResult
                {
                    Items = id == root.Id
                        ? discoveredIds.Select(folder => new ChannelItemInfo
                        { Id = folder, Name = "Genre", Type = ChannelItemType.Folder }).ToList()
                        : new List<ChannelItemInfo> { new ChannelItemInfo
                            { Id = "station-" + id.Replace(':', '-'), Name = "Fresh", Type = ChannelItemType.Media } }
                }),
                null, null, (_, _) => false);

            var merged = staged.MergeRetainedCategory("music", old, id => id.Split(':')[0], false);

            var expected = retained == 1 ? retainedIds : retainedIds.Concat(discoveredIds).ToArray();
            var rootItems = merged.Folders.Single(folder => folder.Id == root.Id).Items;
            Assert.Equal(expected, rootItems.Select(item => item.Id));
            Assert.All(rootItems.Where(item => retainedIds.Contains(item.Id)), item =>
            {
                Assert.Equal("Genre " + item.Id, item.Name);
                Assert.True(item.PreserveName);
                Assert.Equal(new[] { MetadataFields.Name }, item.LockedFields);
            });
            Assert.Equal(retainedIds.Concat(discoveredIds).Select(id => "station-" + id.Replace(':', '-')).OrderBy(id => id),
                merged.Folders.SelectMany(folder => folder.Items).Where(item => item.Type == "Media")
                    .Select(item => item.Id).OrderBy(id => id));
        }

        [Theory]
        [InlineData(ChannelItemType.Media, ChannelItemType.Folder)]
        [InlineData(ChannelItemType.Folder, ChannelItemType.Media)]
        public async Task RetentionRejectsConflictingTypesForSameMembership(
            ChannelItemType retainedType, ChannelItemType discoveredType)
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, _) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            var old = new TuneInCategorySnapshot
            {
                Category = "music", RootId = root.Id,
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Id = root.Id,
                        Items = new List<TuneInItemSnapshot>
                        {
                            new TuneInItemSnapshot
                            {
                                Id = "item:old", Name = "Retained", Type = retainedType.ToString(),
                                ContentType = "Song", MediaType = "Audio"
                            }
                        }
                    }
                }
            };
            if (retainedType == ChannelItemType.Folder)
                old.Folders.Add(new TuneInFolderSnapshot { Id = "item:old" });
            var staged = await TuneInStagedImport.DiscoverAsync(channel, root,
                new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow), CancellationToken.None,
                (id, _, _, _) => Task.FromResult(new ChannelItemResult
                {
                    Items = id == root.Id
                        ? new List<ChannelItemInfo> { new ChannelItemInfo
                            { Id = "item:new", Name = "Discovered", Type = discoveredType } }
                        : new List<ChannelItemInfo>()
                }),
                null, null, (_, _) => false);

            var error = Assert.Throws<InvalidOperationException>(() =>
                staged.MergeRetainedCategory("music", old, id => id.Split(':')[0], false));
            Assert.Contains("ambiguous", error.Message);
            Assert.Equal("Retained", old.Folders[0].Items[0].Name);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StagedImportIsIsolatedFromInputAndReturnedItemMutations(bool scoped)
        {
            var root = new ChannelItemInfo { Id = "root", Name = "Talk", Type = ChannelItemType.Folder,
                LockedFields = new[] { MetadataFields.Name } };
            var station = new TuneInItemSnapshot { Id = "station", Name = "Radio", Type = "Media",
                ContentType = "Song", MediaType = "Audio", LockedFields = new[] { MetadataFields.Name } };
            var category = new TuneInCategorySnapshot
            {
                RootId = root.Id,
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot { Id = root.Id, Items = new List<TuneInItemSnapshot> { station } }
                }
            };
            var staged = TuneInStagedImport.ForChannel(new[] { root }, new[] { category }, CancellationToken.None,
                null, null, scoped ? root.Id : null);
            root.Name = "changed";
            root.Id = "changed-root";
            root.LockedFields[0] = MetadataFields.Overview;
            station.Name = "changed";
            station.Id = "changed-station";
            station.LockedFields[0] = MetadataFields.Overview;
            var returnedRoot = Assert.Single(staged.Read(null, CancellationToken.None).Items);
            Assert.Equal("root", returnedRoot.Id);
            Assert.Equal("Talk", returnedRoot.Name);
            Assert.Equal(MetadataFields.Name, Assert.Single(returnedRoot.LockedFields));
            returnedRoot.Name = "changed again";
            returnedRoot.LockedFields[0] = MetadataFields.Overview;
            var freshRoot = Assert.Single(staged.Read(null, CancellationToken.None).Items);
            Assert.Equal("Talk", freshRoot.Name);
            Assert.Equal(MetadataFields.Name, Assert.Single(freshRoot.LockedFields));
            var returnedStation = Assert.Single(staged.Read("root", CancellationToken.None).Items);
            Assert.Equal("station", returnedStation.Id);
            Assert.Equal("Radio", returnedStation.Name);
            Assert.Equal(MetadataFields.Name, Assert.Single(returnedStation.LockedFields));
            returnedStation.Name = "changed again";
            returnedStation.LockedFields[0] = MetadataFields.Overview;
            var freshStation = Assert.Single(staged.Read("root", CancellationToken.None).Items);
            Assert.Equal("Radio", freshStation.Name);
            Assert.Equal(MetadataFields.Name, Assert.Single(freshStation.LockedFields));
            staged.Verify();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ImportContentsIdentifyRemainingFoldersWithoutCountingRepeatedReads(bool verbose)
        {
            var root = new ChannelItemInfo { Id = "private-root", Name = "Music", Type = ChannelItemType.Folder };
            TuneInItemSnapshot Item(string id, string name, string type) => new TuneInItemSnapshot
            {
                Id = id, Name = name, Type = type, ContentType = "Song", MediaType = "Audio"
            };
            var category = new TuneInCategorySnapshot
            {
                RootId = root.Id,
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot { Id = root.Id, Items = new List<TuneInItemSnapshot>
                    {
                        Item("private-station", "Radio", "Media"),
                        Item("private-page-1", "More Stations", "Folder"),
                        Item("private-page-2", "More Stations\nhttps://private.invalid/secret token=secret", "Folder")
                    } },
                    new TuneInFolderSnapshot { Id = "private-page-1", Items = new List<TuneInItemSnapshot>
                    {
                        Item("private-station", "Radio", "Media"), Item("private-other-station", "Other", "Media")
                    } },
                    new TuneInFolderSnapshot { Id = "private-page-2" }
                }
            };
            var updates = new List<TuneInImportProgress>();
            using var cancellation = new CancellationTokenSource();
            var staged = TuneInStagedImport.ForChannel(new[] { root }, new[] { category }, cancellation.Token,
                null, null, reportProgress: updates.Add, verboseDiagnostics: verbose);
            Assert.Equal(3, updates.Last().StationEntriesTotal);
            Assert.Equal(3, updates.Last().SubfolderEntriesTotal);
            Assert.Null(updates.Last().LastFolderStationEntries);
            staged.Read(null, cancellation.Token);
            staged.Read(root.Id, cancellation.Token);
            var progress = updates.Last();
            Assert.Equal(1, progress.StationEntriesServed);
            Assert.Equal(3, progress.SubfolderEntriesServed);
            Assert.Equal(1, progress.LastFolderStationEntries);
            Assert.Equal(2, progress.LastFolderSubfolderEntries);
            if (verbose)
            {
                Assert.Equal(2, progress.PendingFolders.Length);
                Assert.Equal(new[] { 2, 0 }, progress.PendingFolders.Select(folder => folder.StationEntries));
                Assert.Equal(2, progress.PendingFolders.Select(folder => folder.Reference).Distinct().Count());
                Assert.Contains("TuneIn > Music > More Stations", progress.PendingFolders[0].Path);
                var description = string.Join("\n", TuneInImportStallDiagnostics.DescribePending(progress));
                Assert.DoesNotContain("secret", description);
                Assert.DoesNotContain("private-", description);
                Assert.DoesNotContain("https", description);
                Assert.DoesNotContain("\nhttps", progress.PendingFolders[1].Name);
            }
            else
            {
                Assert.Null(progress.PendingFolders);
                Assert.Empty(TuneInImportStallDiagnostics.DescribePending(progress));
            }
            var count = updates.Count;
            staged.Read(root.Id, cancellation.Token);
            Assert.Equal(count, updates.Count);
            Assert.Same(progress, updates.Last());
            staged.Read("private-page-1", cancellation.Token);
            Assert.Equal(3, updates.Last().StationEntriesServed);
            if (verbose) Assert.Single(updates.Last().PendingFolders);
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() => staged.Read("private-page-2", CancellationToken.None));
            Assert.Equal(0, progress.PendingFoldersOmitted);
            Assert.Equal(3, updates.Last().StationEntriesServed);
        }

        [Fact]
        public void ScopedImportBoundsPendingDetailsAndDoesNotCountSyntheticChannelRoot()
        {
            var root = new ChannelItemInfo { Id = "root", Name = "Talk", Type = ChannelItemType.Folder };
            var pages = Enumerable.Range(0, 60).Select(index => new TuneInItemSnapshot
            {
                Id = "page-" + index, Name = "Page " + index, Type = "Folder", ContentType = "Song", MediaType = "Audio"
            }).ToList();
            var category = new TuneInCategorySnapshot
            {
                RootId = root.Id,
                Folders = new[] { new TuneInFolderSnapshot { Id = root.Id, Items = pages } }
                    .Concat(pages.Select(page => new TuneInFolderSnapshot { Id = page.Id })).ToList()
            };
            var updates = new List<TuneInImportProgress>();
            var staged = TuneInStagedImport.ForChannel(new[] { root }, new[] { category }, CancellationToken.None,
                null, null, root.Id, updates.Add, true);
            Assert.Equal(50, updates.Last().PendingFolders.Length);
            Assert.Equal(11, updates.Last().PendingFoldersOmitted);
            Assert.Equal("Talk", updates.Last().PendingFolders[0].Path);
            staged.Read(null, CancellationToken.None);
            Assert.Single(updates);
            Assert.Equal(0, updates.Last().SubfolderEntriesServed);
            staged.Read(root.Id, CancellationToken.None);
            Assert.Equal(60, updates.Last().SubfolderEntriesServed);
            foreach (var page in pages) staged.Read(page.Id, CancellationToken.None);
            Assert.Empty(updates.Last().PendingFolders);
            Assert.Equal(0, updates.Last().PendingFoldersOmitted);
            staged.Verify();
        }

        [Fact]
        public void DeepPaginationDiagnosticsBoundPathsAndKeepTheLeafIdentifiable()
        {
            var root = new ChannelItemInfo { Id = "root", Name = "Music", Type = ChannelItemType.Folder };
            var folders = Enumerable.Range(0, 8).Select(index => new TuneInFolderSnapshot
            {
                Id = index == 0 ? root.Id : "page-" + index,
                Items = index == 7 ? new List<TuneInItemSnapshot>() : new List<TuneInItemSnapshot>
                {
                    new TuneInItemSnapshot
                    {
                        Id = "page-" + (index + 1),
                        Name = "More Stations " + new string('x', 70) + " " + new string('y', 70),
                        Type = "Folder", ContentType = "Song", MediaType = "Audio"
                    }
                }
            }).ToList();
            TuneInImportProgress progress = null;
            var staged = TuneInStagedImport.ForChannel(new[] { root },
                new[] { new TuneInCategorySnapshot { RootId = root.Id, Folders = folders } },
                CancellationToken.None, null, null, reportProgress: value => progress = value, verboseDiagnostics: true);
            staged.Read(null, CancellationToken.None);
            foreach (var folder in folders.Take(7)) staged.Read(folder.Id, CancellationToken.None);
            var leaf = Assert.Single(progress.PendingFolders);
            Assert.StartsWith("... ", leaf.Path);
            Assert.True(leaf.Path.Length <= 512);
            Assert.True(leaf.Name.Length <= 128);
            Assert.EndsWith(leaf.Name, leaf.Path);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ImportTimeoutRetainsPendingContentsAndGatesVerboseReports(bool verbose)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableCatalogIdentityDiagnostics = verbose
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-pending-diagnostics-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var logger = new Mock<ILogger>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    async (_, staged, __, token) =>
                    {
                        staged.Read(null, token);
                        await Task.Delay(Timeout.Infinite, token);
                    }, logger.Object, timeoutOverride: TimeSpan.FromSeconds(1));
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                var stopped = refresh.Status();
                Assert.Equal("TimedOut", stopped.State);
                Assert.Equal(1, stopped.ImportFoldersServed);
                Assert.Equal(2, stopped.ImportFoldersTotal);
                Assert.Equal(1, stopped.ImportProgress.StationEntriesTotal);
                Assert.Equal(0, stopped.ImportProgress.StationEntriesServed);
                Assert.Equal(1, stopped.ImportProgress.SubfolderEntriesServed);
                var report = refresh.GetFailureLog().Text;
                var verboseCalls = logger.Invocations.Where(invocation =>
                    invocation.Method.Name == nameof(ILogger.Warn)
                    && ((string)invocation.Arguments[0]) == "{0}"
                    && ((string)((object[])invocation.Arguments[1])[0]).StartsWith("TuneIn unserved folder", StringComparison.Ordinal));
                if (verbose)
                {
                    var pending = Assert.Single(stopped.ImportProgress.PendingFolders);
                    Assert.Contains("Talk", pending.Path);
                    Assert.Equal(1, pending.StationEntries);
                    Assert.Contains("TuneIn unserved folder", report);
                    Assert.NotEmpty(verboseCalls);
                    Assert.DoesNotContain(channel.GetCategoryRoot(directory.Snapshot(), "talk").Id, report);
                }
                else
                {
                    Assert.Null(stopped.ImportProgress.PendingFolders);
                    Assert.DoesNotContain("TuneIn unserved folder", report);
                    Assert.Empty(verboseCalls);
                }
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public void IdentityDiagnosticsSeparateStationChangesFromFolderMembershipChanges()
        {
            var ids = new Dictionary<string, string>
            {
                ["old-name-id"] = "s1", ["new-name-id"] = "s1",
                ["stable-id"] = "s2", ["removed-id"] = "s3", ["added-id"] = "s4"
            };
            TuneInItemSnapshot Item(string id, string name, string type = "Song") =>
                new TuneInItemSnapshot
                {
                    Id = id, Name = name, Type = "Media", ContentType = type, MediaType = "Audio"
                };
            TuneInCategorySnapshot Catalog(params TuneInFolderSnapshot[] folders) =>
                new TuneInCategorySnapshot { Folders = folders.ToList() };
            var saved = Catalog(
                new TuneInFolderSnapshot
                {
                    Id = "parent-a",
                    Items = new List<TuneInItemSnapshot>
                    {
                        Item("old-name-id", "private old label"),
                        Item("stable-id", "unchanged"), Item("removed-id", "removed")
                    }
                },
                new TuneInFolderSnapshot
                {
                    Id = "parent-b", Items = new List<TuneInItemSnapshot> { Item("stable-id", "unchanged") }
                });
            var fresh = Catalog(
                new TuneInFolderSnapshot
                {
                    Id = "parent-a",
                    Items = new List<TuneInItemSnapshot>
                    {
                        Item("new-name-id", "private new label", "Podcast"),
                        Item("added-id", "https://private.example/secret")
                    }
                },
                new TuneInFolderSnapshot
                {
                    Id = "parent-b",
                    Items = new List<TuneInItemSnapshot> { Item("stable-id", "unchanged") }
                });
            var result = TuneInIdentityDiagnostics.Compare(saved, fresh, id => ids[id], CancellationToken.None);
            Assert.True(result.HasSavedBaseline);
            Assert.Equal(3, result.SavedStations);
            Assert.Equal(3, result.FreshStations);
            Assert.Equal(2, result.RetainedStations);
            Assert.Equal(1, result.AddedStations);
            Assert.Equal(1, result.RemovedStations);
            Assert.Equal(1, result.ChangedIdentities);
            Assert.Equal(1, result.ChangedNames);
            Assert.Equal(1, result.ChangedTypes);
            Assert.Equal(1, result.ChangedParents);
            Assert.Equal(2, result.AddedMemberships);
            Assert.Equal(3, result.RemovedMemberships);
            Assert.DoesNotContain("private", result.ToString());
            Assert.DoesNotContain("old-name-id", result.ToString());
            Assert.DoesNotContain("parent-a", result.ToString());
        }

        [Fact]
        public void IdentityDiagnosticsTreatUnchangedListingsAsRetainedAndLabelMissingBaseline()
        {
            var catalog = new TuneInCategorySnapshot
            {
                Folders = new List<TuneInFolderSnapshot>
                {
                    new TuneInFolderSnapshot
                    {
                        Id = "folder",
                        Items = new List<TuneInItemSnapshot>
                        {
                            new TuneInItemSnapshot { Id = "child", Type = "Folder" },
                            new TuneInItemSnapshot { Id = "signed-id", Type = "Media", Name = "Radio" }
                        }
                    }
                }
            };
            var retained = TuneInIdentityDiagnostics.Compare(catalog, catalog, _ => "s1", CancellationToken.None);
            Assert.Equal(1, retained.RetainedStations);
            Assert.Equal(0, retained.ChangedIdentities);
            Assert.Equal(0, retained.ChangedParents);
            Assert.Equal(0, retained.AddedMemberships);
            Assert.Equal(0, retained.RemovedMemberships);
            var initial = TuneInIdentityDiagnostics.Compare(null, catalog, _ => "s1", CancellationToken.None);
            Assert.False(initial.HasSavedBaseline);
            Assert.Equal(1, initial.AddedStations);
            Assert.Equal(0, initial.RemovedStations);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                TuneInIdentityDiagnostics.Compare(null, catalog, _ => "s1", cancelled.Token));
        }

        [Fact]
        public async Task CatalogIdentityLoggingRunsOncePerCategoryWithoutForcingUnchangedImports()
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.EnableCatalogIdentityDiagnostics = true;
            var logger = new Mock<ILogger>();
            using var refresh = fixture.Create(allowScoped: true, logger: logger.Object);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var imports = fixture.Manager.Restrictions.Count;
            logger.Invocations.Clear();
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Equal(imports, fixture.Manager.Restrictions.Count);
            var call = Assert.Single(logger.Invocations, invocation =>
                invocation.Method.Name == nameof(ILogger.Info)
                && ((string)invocation.Arguments[0]).StartsWith("TuneIn catalog identity comparison", StringComparison.Ordinal));
            var arguments = (object[])call.Arguments[1];
            Assert.Equal("talk", arguments[0]);
            var comparison = Assert.IsType<TuneInIdentityDiagnostics>(arguments[1]);
            Assert.True(comparison.HasSavedBaseline);
            Assert.Equal(1, comparison.RetainedStations);
            Assert.Equal(0, comparison.ChangedIdentities);
            Assert.Equal(0, comparison.RemovedMemberships);
            fixture.Config.EnableCatalogIdentityDiagnostics = false;
            logger.Invocations.Clear();
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Equal(imports, fixture.Manager.Restrictions.Count);
            Assert.DoesNotContain(logger.Invocations, invocation =>
                invocation.Method.Name == nameof(ILogger.Info)
                && ((string)invocation.Arguments[0]).StartsWith("TuneIn catalog identity comparison", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RestrictedImportUsesTheEmbyArgumentAndOnlyRequiresItsCategory(bool enumerateChannelRoot)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Null(Assert.Single(fixture.Manager.Restrictions));
            var oldSports = fixture.Category("sports").Fingerprint;
            fixture.Artwork.Clear();
            fixture.Inventory.Clear();
            fixture.Manager.EnumerateChannelRoot = enumerateChannelRoot;
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Equal(fixture.Category("talk").RootId, fixture.Manager.Restrictions.Last());
            Assert.Equal(oldSports, fixture.Category("sports").Fingerprint);
            Assert.Equal(new[] { "talk" }, fixture.Artwork);
            Assert.Equal(new[] { "talk", "talk" }, fixture.Inventory);
            Assert.Equal(2, refresh.Status().ImportFoldersServed);
            Assert.Equal(2, refresh.Status().ImportFoldersTotal);
        }

        [Fact]
        public async Task StatusDistinguishesSharedAndSingleCategoryImports()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
            };
            refresh.Start();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(refresh.Status().SharedImport);
            }
            finally { release.TrySetResult(true); }
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);

            entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Version++;
            refresh.Start("talk");
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var status = refresh.Status();
                Assert.False(status.SharedImport);
                Assert.Equal("talk", status.Category);
            }
            finally { release.TrySetResult(true); }
            await WaitUntilIdle(refresh);
        }

        [Fact]
        public async Task CategoryDiscoveryRejectsSettingsAndLockChangesUntilItStops()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeSports = async token =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
            };
            refresh.Start("sports");
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => fixture.Config.EnableTalk = false));
                Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => false));
                Assert.True(fixture.Config.EnableTalk);
            }
            finally { release.TrySetResult(true); }
            await WaitUntilIdle(refresh);
            Assert.False(refresh.SetSettingsLock(() => false));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefreshPersistsSettingsLockThroughCompletionAndCancellation(bool cancel)
        {
            using var fixture = new ExperimentalImportFixture();
            var path = Path.Combine(Path.GetTempPath(), $"tunein-refresh-lock-{Guid.NewGuid():N}.xml");
            var settings = new TuneInSettingsLockStore(path);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeSports = async token =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
            };
            using var refresh = fixture.Create(lockSettings: settings.EnsureLocked);
            try
            {
                refresh.Start();
                Assert.True(settings.IsLocked);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => settings.Set(false)));
                Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => settings.SaveConfiguration(() => { })));
                if (cancel) refresh.Cancel();
            }
            finally { release.TrySetResult(true); }
            try
            {
                await WaitUntilIdle(refresh);
                Assert.True(new TuneInSettingsLockStore(path).IsLocked);
                Assert.Throws<InvalidOperationException>(() => settings.WithUnlockedSettings(() => fixture.Config.SkipOptionalStartupChecks = true));
                refresh.SetSettingsLock(() => settings.Set(false));
                settings.WithUnlockedSettings(() => fixture.Config.SkipOptionalStartupChecks = false);
                Assert.False(settings.IsLocked);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task MaintenanceRejectsSettingsAndRefreshAndStaysLockedAfterSuccessOrFailure(bool fail)
        {
            using var fixture = new ExperimentalImportFixture();
            var path = Path.Combine(Path.GetTempPath(), $"tunein-maintenance-lock-{Guid.NewGuid():N}.xml");
            var settings = new TuneInSettingsLockStore(path);
            using var refresh = fixture.Create(lockSettings: settings.EnsureLocked);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = refresh.RunMaintenance(async () =>
            {
                await release.Task;
                if (fail) throw new IOException("Maintenance fixture failure");
            });
            try
            {
                Assert.True(refresh.Status().MaintenanceBusy);
                Assert.True(settings.IsLocked);
                Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => settings.Set(false)));
                Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => { }));
                Assert.Throws<InvalidOperationException>(() => refresh.Start());
                Assert.Throws<InvalidOperationException>(() => refresh.InstallArtwork(() => true));
                await Assert.ThrowsAsync<InvalidOperationException>(() => refresh.RefreshArtwork(new[] { "talk" }));
            }
            finally { release.TrySetResult(true); }
            try
            {
                if (fail) await Assert.ThrowsAsync<IOException>(() => task);
                else await task;
                Assert.False(refresh.Status().MaintenanceBusy);
                Assert.True(new TuneInSettingsLockStore(path).IsLocked);
                refresh.SetSettingsLock(() => settings.Set(false));
                Assert.False(settings.IsLocked);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task ArtworkReapplyUsesMaintenanceWithoutCatalogDiscoveryOrChannelImport()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);

            var categories = await refresh.RefreshArtwork(new[] { "talk" });

            Assert.Equal(new[] { "talk" }, categories);
            Assert.Equal(new[] { "talk" }, fixture.Artwork);
            Assert.Equal(0, fixture.Fetches);
            Assert.Empty(fixture.Manager.Restrictions);
            Assert.False(refresh.Status().MaintenanceBusy);
        }

        [Fact]
        public async Task ArtworkReapplyRejectsInvalidOrDisabledCategories()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);

            foreach (var categories in new[]
            {
                new[] { "talk", "talk" }, new[] { "music" }, new[] { "unknown" }, Array.Empty<string>()
            })
                await Assert.ThrowsAsync<ArgumentException>(() => refresh.RefreshArtwork(categories));

            Assert.Empty(fixture.Artwork);
            Assert.Equal(0, fixture.Fetches);
        }

        [Fact]
        public void ArtworkInstallationRejectsLockedSettingsAndLocksAfterAuthorization()
        {
            using var fixture = new ExperimentalImportFixture();
            var path = Path.Combine(Path.GetTempPath(), $"tunein-artwork-lock-{Guid.NewGuid():N}.xml");
            var settings = new TuneInSettingsLockStore(path);
            using var refresh = fixture.Create(lockSettings: settings.EnsureLocked);
            try
            {
                settings.Set(true);
                var installed = false;
                Assert.Throws<InvalidOperationException>(() => refresh.InstallArtwork(() => installed = true, settings.LockForArtworkInstallation));
                Assert.False(installed);
                settings.Set(false);
                Assert.True(refresh.InstallArtwork(() => installed = true, settings.LockForArtworkInstallation));
                Assert.True(settings.IsLocked);
                Assert.True(new TuneInSettingsLockStore(path).IsLocked);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task ArtworkInstallationRejectsConcurrentUnlockAndSettingsWritesRatherThanQueuingThem()
        {
            using var fixture = new ExperimentalImportFixture();
            var locked = false;
            using var refresh = fixture.Create(lockSettings: () => locked = true);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var install = Task.Run(() => refresh.InstallArtwork(() =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return true;
            }));
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                Assert.True(locked);
                Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => locked = false));
                Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => locked = false));
            }
            finally { release.Set(); }
            Assert.True(await install);
            Assert.True(locked);
            refresh.SetSettingsLock(() => locked = false);
            Assert.False(locked);
        }

        [Fact]
        public void ObservedExternalBackupLocksSettingsAndBlocksChanges()
        {
            using var fixture = new ExperimentalImportFixture();
            var locked = false;
            var backupBusy = true;
            using var refresh = fixture.Create(lockSettings: () => locked = true, backupBusy: () => backupBusy);
            Assert.True(refresh.Status().MaintenanceBusy);
            Assert.True(locked);
            Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => locked = false));
            Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => { }));
            Assert.Throws<InvalidOperationException>(() => refresh.Start());
            backupBusy = false;
            Assert.False(refresh.Status().MaintenanceBusy);
            Assert.True(locked);
            refresh.SetSettingsLock(() => locked = false);
            Assert.False(locked);
        }

        [Fact]
        public async Task ScopedCleanupRetainsSiblingBaselineAcrossRestartAndRebuildsOnlyTheRemovedCategory()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk");
            string sportsFingerprint;
            using (var refresh = fixture.Create(allowScoped: true, cleanup: cleanup))
            {
                refresh.Start();
                await WaitUntilIdle(refresh);
                sportsFingerprint = fixture.Category("sports").Fingerprint;
                var preview = refresh.PreviewCleanup("talk");
                refresh.StartCleanup(preview.Token);
                await WaitUntilCleanupIdle(refresh);
                Assert.Equal("Completed", refresh.Status().Cleanup.State);
                Assert.Equal(new[] { "talk" }, fixture.Store.Read().CleanedCategories);
                Assert.Equal(sportsFingerprint, fixture.Category("sports").Fingerprint);
                Assert.Equal("Incomplete (cleanup needs refresh)", refresh.Status().Categories.Single(c => c.Category == "talk").State);
            }
            using (var refresh = fixture.Create(allowScoped: true, cleanup: cleanup))
            {
                Assert.Equal("Incomplete (cleanup needs refresh)", refresh.Status().Categories.Single(c => c.Category == "talk").State);
                fixture.Version++;
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(fixture.Category("sports").RootId, fixture.Manager.Restrictions.Last());
                Assert.Equal(new[] { "talk" }, fixture.Store.Read().CleanedCategories);
                var refreshedSports = fixture.Category("sports").Fingerprint;
                var fetches = fixture.Requests.Count;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Null(fixture.Manager.Restrictions.Last());
                Assert.Equal(new[] { "talk", "c1" }, fixture.Requests.Skip(fetches));
                Assert.Equal(refreshedSports, fixture.Category("sports").Fingerprint);
                Assert.Empty(fixture.Store.Read().CleanedCategories);
            }
        }

        [Fact]
        public async Task MultipleCleanedCategoriesCannotBeReplayedFromStaleSnapshots()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk", "sports");
            using var refresh = fixture.Create(allowScoped: true, cleanup: cleanup);
            refresh.Start();
            await WaitUntilIdle(refresh);
            foreach (var category in new[] { "talk", "sports" })
            {
                refresh.StartCleanup(refresh.PreviewCleanup(category).Token);
                await WaitUntilCleanupIdle(refresh);
            }
            var imports = fixture.Manager.Restrictions.Count;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal(imports, fixture.Manager.Restrictions.Count);
            Assert.Equal(2, fixture.Store.Read().CleanedCategories.Count);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Empty(fixture.Store.Read().CleanedCategories);
        }

        [Fact]
        public async Task IncompleteDiscoveryCannotRestoreACleanedCategoryFromItsOldSnapshot()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk");
            using var refresh = fixture.Create(allowScoped: true, cleanup: cleanup);
            refresh.Start();
            await WaitUntilIdle(refresh);
            refresh.StartCleanup(refresh.PreviewCleanup("talk").Token);
            await WaitUntilCleanupIdle(refresh);
            var imports = fixture.Manager.Restrictions.Count;
            fixture.BrokenTalk = true;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Partial", refresh.Status().State);
            Assert.Equal(imports, fixture.Manager.Restrictions.Count);
            Assert.Equal(new[] { "talk" }, fixture.Store.Read().CleanedCategories);
            fixture.BrokenTalk = false;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Empty(fixture.Store.Read().CleanedCategories);
        }

        [Fact]
        public async Task ScopedCleanupPersistsTheMarkerBeforeTheFirstRemoval()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk");
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            fixture.CleanupLibrary.BeforeDelete = () =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            };
            using var refresh = fixture.Create(allowScoped: true, cleanup: cleanup);
            refresh.Start();
            await WaitUntilIdle(refresh);
            try
            {
                refresh.StartCleanup(refresh.PreviewCleanup("talk").Token);
                Assert.True(await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(5))));
                Assert.Equal(new[] { "talk" }, fixture.Store.Read().CleanedCategories);
                Assert.Empty(fixture.CleanupLibrary.Removed);
            }
            finally { release.Set(); }
            await WaitUntilCleanupIdle(refresh);
            Assert.Equal("Completed", refresh.Status().Cleanup.State);
        }

        [Fact]
        public async Task InterruptedRebuildCanRetryItsFreshStagedListing()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk");
            using var refresh = fixture.Create(allowScoped: true, cleanup: cleanup);
            refresh.Start();
            await WaitUntilIdle(refresh);
            refresh.StartCleanup(refresh.PreviewCleanup("talk").Token);
            await WaitUntilCleanupIdle(refresh);
            var attempts = 0;
            fixture.Manager.BeforeImport = (_, __) =>
            {
                if (++attempts == 1) throw new IOException("Interrupted import.");
                return Task.CompletedTask;
            };
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal(2, attempts);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Empty(fixture.Store.Read().CleanedCategories);
        }

        [Fact]
        public async Task DisablingACleanedCategoryDropsItsMarkerAndRetainsOtherSnapshots()
        {
            using var fixture = new ExperimentalImportFixture();
            var cleanup = fixture.Cleanup("talk");
            using var refresh = fixture.Create(allowScoped: true, cleanup: cleanup);
            refresh.Start();
            await WaitUntilIdle(refresh);
            refresh.StartCleanup(refresh.PreviewCleanup("talk").Token);
            await WaitUntilCleanupIdle(refresh);
            refresh.UpdateConfiguration(() => fixture.Config.EnableTalk = false);
            var saved = fixture.Store.Read();
            Assert.Empty(saved.CleanedCategories);
            Assert.Equal("sports", Assert.Single(saved.Categories).Category);
            Assert.DoesNotContain(refresh.Status().Categories, category => category.Category == "talk");
        }

        [Fact]
        public async Task MusicSubgenreChangesAndLegacySnapshotsRequireOnlyMusicRediscovery()
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            using (var initial = fixture.Create(allowScoped: true))
            {
                initial.Start();
                await WaitUntilIdle(initial);
                Assert.True(fixture.Category("music").MusicSubgenres);
            }
            var checkpoint = fixture.Store.Read();
            checkpoint.Categories.Single(category => category.Category == "music").MusicSubgenres = null;
            fixture.Store.Write(checkpoint);
            var sports = fixture.Category("sports").Fingerprint;
            using var refresh = fixture.Create(allowScoped: true);
            Assert.StartsWith("Needs refresh", refresh.Status().Categories.Single(category => category.Category == "music").State);
            refresh.Start("sports");
            await WaitUntilIdle(refresh);
            Assert.Null(fixture.Category("music").MusicSubgenres);
            Assert.Equal(sports, fixture.Category("sports").Fingerprint);
            refresh.Start("music");
            await WaitUntilIdle(refresh);
            Assert.True(fixture.Category("music").MusicSubgenres);
            Assert.Equal(sports, fixture.Category("sports").Fingerprint);
            refresh.UpdateConfiguration(() => fixture.Config.IncludeMusicSubgenres = false);
            Assert.StartsWith("Needs refresh", refresh.Status().Categories.Single(category => category.Category == "music").State);
            refresh.Start("music");
            await WaitUntilIdle(refresh);
            Assert.False(fixture.Category("music").MusicSubgenres);
            refresh.UpdateConfiguration(() => fixture.Config.IncludeMusicSubgenres = true);
            Assert.StartsWith("Needs refresh", refresh.Status().Categories.Single(category => category.Category == "music").State);
            refresh.Start("music");
            await WaitUntilIdle(refresh);
            Assert.True(fixture.Category("music").MusicSubgenres);
            Assert.Equal(sports, fixture.Category("sports").Fingerprint);
        }

        [Fact]
        public async Task ChangingMusicSubgenresPreservesInterruptedImportAndSavedSiblings()
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            var sports = checkpoint.Categories.Single(category => category.Category == "sports").Fingerprint;
            checkpoint.DirtyCategory = "music";
            checkpoint.DirtyImportWasScoped = true;
            fixture.Store.Write(checkpoint);
            refresh.UpdateConfiguration(() => fixture.Config.IncludeMusicSubgenres = false);
            checkpoint = fixture.Store.Read();
            Assert.Equal("music", checkpoint.DirtyCategory);
            Assert.True(checkpoint.DirtyImportWasScoped);
            Assert.Equal(sports, checkpoint.Categories.Single(category => category.Category == "sports").Fingerprint);
            Assert.True(checkpoint.Categories.Single(category => category.Category == "music").MusicSubgenres);
            refresh.Start("music");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Null(fixture.Store.Read().DirtyCategory);
            Assert.False(fixture.Category("music").MusicSubgenres);
            Assert.Equal(sports, fixture.Category("sports").Fingerprint);
        }

        [Fact]
        public async Task PartialMusicDiscoveryDoesNotClearSubgenreRefreshRequirement()
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            fixture.Config.IncludeMusicSubgenres = false;
            using (var refresh = fixture.Create(allowScoped: true))
            {
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.False(fixture.Category("music").MusicSubgenres);
                refresh.UpdateConfiguration(() => fixture.Config.IncludeMusicSubgenres = true);
                fixture.BrokenMusic = true;
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Partial", refresh.Status().State);
                Assert.False(fixture.Category("music").MusicSubgenres);
            }
            using var restarted = fixture.Create(allowScoped: true);
            Assert.StartsWith("Needs refresh", restarted.Status().Categories.Single(category => category.Category == "music").State);
        }

        [Fact]
        public async Task CategoryLastRefreshDatesPersistPerCategoryAndSurviveRestart()
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var initialMusic = fixture.Category("music").LastRefreshUtc;
            var initialTalk = fixture.Category("talk").LastRefreshUtc;
            Assert.NotNull(initialMusic);
            Assert.NotNull(initialTalk);
            Assert.Equal(initialMusic, refresh.Status().Categories.Single(category => category.Category == "music").LastRefreshUtc);

            refresh.Start("music");
            await WaitUntilIdle(refresh);
            var refreshedMusic = fixture.Category("music").LastRefreshUtc;
            Assert.NotNull(refreshedMusic);
            Assert.True(refreshedMusic.Value >= initialMusic.Value);
            Assert.Equal(initialTalk, fixture.Category("talk").LastRefreshUtc);

            using var restarted = fixture.Create(allowScoped: true);
            Assert.Equal(refreshedMusic, restarted.Status().Categories.Single(category => category.Category == "music").LastRefreshUtc);
            Assert.Equal(initialTalk, restarted.Status().Categories.Single(category => category.Category == "talk").LastRefreshUtc);
        }

        [Fact]
        public async Task LimitedMusicDiscoveryRecordsSubgenreSettingAndClearsRefreshRequirement()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true,
                TraversalDepthLimit = 5, IncludeMusicSubgenres = true
            };
            const string genre = "g71";
            config.Music.Add(new CatalogSelection { Id = genre, Enabled = true });
            var fetches = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var index = ++fetches;
                var id = request.Parameters.GetValueOrDefault("id");
                var nextId = id == genre ? "c100002515" : id;
                var row = index < 12
                    ? $"<outline type='link' key='nextStations' text='More' URL='https://opml.radiotime.com/Browse.ashx?id={nextId}&amp;offset={index}&amp;filter=s'/>"
                    : "<outline type='audio' guide_id='s1' text='Radio'/>";
                return Task.FromResult(XDocument.Parse($"<opml><body>{row}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-subgenre-limited-{Guid.NewGuid():N}.xml");
            try
            {
                var store = new TuneInRefreshStore(path);
                TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        var stations = ReadStagedTree(staged, token, staged.ImportRefreshLevel)[TuneInBrowsing.CategoryName("music")];
                        Assert.Empty(stations);
                        staged.Verify();
                        return Task.CompletedTask;
                    }, null);
                using (var refresh = Create())
                {
                    refresh.Start("music");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Limited", refresh.Status().State);
                    Assert.Contains("depth limit 5", refresh.Status().Categories.Single().LimitReason);
                    var limit = Assert.Single(refresh.Status().Categories.Single().Limits);
                    Assert.Equal("TraversalDepth", limit.Code);
                    Assert.Equal(5, limit.Value);
                    Assert.True(store.Read().Categories.Single(category => category.Category == "music").MusicSubgenres);
                }
                using var restarted = Create();
                var music = restarted.Status().Categories.Single(category => category.Category == "music");
                Assert.Equal("Limited (imported)", music.State);
                Assert.StartsWith("TuneIn traversal depth limit 5", music.LimitReason);
                var persistedLimit = Assert.Single(music.Limits);
                Assert.Equal("TraversalDepth", persistedLimit.Code);
                Assert.Equal(5, persistedLimit.Value);
            }
            finally { File.Delete(path); }
        }

        private static async Task WaitUntilCleanupIdle(TuneInRefresh refresh)
        {
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(
                () => refresh.Status().Cleanup.State != "Running", TimeSpan.FromSeconds(5))));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task IncompleteOrOutOfScopeReadLeavesDirtyStateAndRetriesWithTheSameRestriction(bool readSibling)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var originalTalk = fixture.Category("talk").Fingerprint;
            var talkId = fixture.Category("talk").RootId;
            fixture.Manager.SkipDescendants = !readSibling;
            fixture.Manager.ReadSibling = readSibling;
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
            Assert.True(fixture.Store.Read().DirtyImportWasScoped);
            Assert.Equal(originalTalk, fixture.Category("talk").Fingerprint);
            Assert.Equal(new[] { null, talkId }, fixture.Manager.Restrictions);
            fixture.Manager.SkipDescendants = fixture.Manager.ReadSibling = false;
            var reads = fixture.Fetches;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Equal(reads, fixture.Fetches);
            Assert.Equal(new[] { null, talkId, talkId }, fixture.Manager.Restrictions);
            Assert.Null(fixture.Store.Read().DirtyCategory);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ConcurrentEmbyChannelTraversalCannotFailOrCompleteAScopedImport(bool importSkipsDescendants)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var talkId = fixture.Category("talk").RootId;
            var sportsId = fixture.Category("sports").RootId;
            var talkFolders = fixture.Category("talk").Folders.Select(folder => folder.Id).ToArray();
            var foreignReads = new List<string>();
            fixture.Manager.SkipDescendants = importSkipsDescendants;
            fixture.Manager.BeforeImport = async (restriction, token) =>
            {
                // Emby's Refresh Internet Channels task and client browsing pass their own tokens.
                using var foreign = new CancellationTokenSource();
                foreach (var folder in new string[] { null, sportsId }.Concat(talkFolders))
                {
                    var listing = await fixture.Channel.GetChannelItems(
                        new InternalChannelItemQuery { FolderId = folder }, foreign.Token);
                    Assert.NotNull(listing.Items);
                    foreignReads.Add(folder);
                }
            };
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal(2 + talkFolders.Length, foreignReads.Count);
            Assert.Equal(new[] { null, talkId }, fixture.Manager.Restrictions);
            if (importSkipsDescendants)
            {
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
            }
            else
            {
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Null(fixture.Store.Read().DirtyCategory);
            }
        }

        [Theory]
        [InlineData("default")]
        [InlineData("topology")]
        [InlineData("unrelated dirty")]
        public async Task DoesNotRestrictWhenTheBaselineOrOptInDoesNotPermitIt(string reason)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create();
            refresh.Start();
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            checkpoint.NeedsImport = reason == "topology";
            if (reason == "unrelated dirty") checkpoint.DirtyCategory = "sports";
            fixture.Store.Write(checkpoint);
            fixture.Version++;
            var recovery = refresh.Start("talk");
            if (recovery.RecoveryChoiceRequired) refresh.Start("talk", recovery.RecoveryId, false);
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Equal(new string[] { null, null }, fixture.Manager.Restrictions);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RefreshAllKeepsTheEarlierCommitWhenLaterDiscoveryOrImportFails(bool failDuringImport)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var oldTalk = fixture.Category("talk").Fingerprint;
            var oldSports = fixture.Category("sports").Fingerprint;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Fail(CancellationToken token)
            {
                entered.SetResult(true);
                await release.Task.WaitAsync(token);
                throw new InvalidDataException("A later provider page failed.");
            }
            if (failDuringImport)
            {
                var sportsId = fixture.Category("sports").RootId;
                fixture.Manager.BeforeImport = (restriction, token) => restriction == sportsId
                    ? Fail(token) : Task.CompletedTask;
            }
            else fixture.BeforeSports = Fail;
            fixture.Version++;
            refresh.Start();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotEqual(oldTalk, fixture.Category("talk").Fingerprint);
                Assert.Equal(oldSports, fixture.Category("sports").Fingerprint);
                Assert.Equal(failDuringImport ? "sports" : null, fixture.Store.Read().DirtyCategory);
                Assert.Equal(failDuringImport, fixture.Store.Read().DirtyImportWasScoped);
                Assert.Equal(fixture.Category(failDuringImport ? "sports" : "talk").RootId,
                    fixture.Manager.Restrictions.Last());
            }
            finally { release.TrySetResult(true); }
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.NotEqual(oldTalk, fixture.Category("talk").Fingerprint);
            Assert.Equal(oldSports, fixture.Category("sports").Fingerprint);
            Assert.Equal("Imported", refresh.Status().Categories.Single(category => category.Category == "talk").State);
            Assert.Equal(failDuringImport ? "sports" : null, fixture.Store.Read().DirtyCategory);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ProgressiveRefreshUsesConfiguredOrderUnlessCategoryNeedsRepair(bool repairSports)
        {
            using var fixture = new ExperimentalImportFixture(includeMusic: true);
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Null(Assert.Single(fixture.Manager.Restrictions));
            if (repairSports)
            {
                var checkpoint = fixture.Store.Read();
                checkpoint.DirtyCategory = "sports";
                checkpoint.DirtyImportWasScoped = true;
                fixture.Store.Write(checkpoint);
            }
            fixture.Version++;
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var expected = repairSports ? new[] { "sports", "music", "talk" } : new[] { "music", "talk", "sports" };
            Assert.Equal(expected.Select(category => fixture.Category(category).RootId),
                fixture.Manager.Restrictions.Skip(1));
            Assert.Equal(new[] { "music", "talk", "sports" }, refresh.Status().Categories.Select(category => category.Category));
        }

        [Fact]
        public async Task ProgressiveImportTimeoutStopsBeforeProceedingToSibling()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true, timeout: TimeSpan.FromSeconds(1));
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var talk = fixture.Category("talk").RootId;
            fixture.Manager.BeforeImport = async (restriction, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
            };
            fixture.Version++;
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("TimedOut", refresh.Status().State);
            Assert.Equal(1, refresh.Status().ImportTimeouts);
            Assert.Equal(new[] { null, talk }, fixture.Manager.Restrictions);
            Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
            Assert.Null(refresh.Status().AutomaticRetry);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task OutOfRangeSavedDiscoverySettingsStopRefreshWithoutChangingValues(bool invalidDeadline)
        {
            using var fixture = new ExperimentalImportFixture();
            if (invalidDeadline) fixture.Config.DiscoveryDeadlineHours = 1;
            else fixture.Config.MaxStationCount = 4;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Contains("Correct", refresh.Status().Phase);
            Assert.Equal(0, fixture.Fetches);
            Assert.Empty(fixture.Manager.Restrictions);
            if (invalidDeadline) Assert.Equal(1, fixture.Config.DiscoveryDeadlineHours);
            else Assert.Equal(4, fixture.Config.MaxStationCount);
        }

        [Theory]
        [InlineData(true, true, 4)]
        [InlineData(false, true, 1)]
        [InlineData(true, false, 1)]
        public async Task DiscoveryPassesAreOptInAndKeepDirtyStateUntilCompletion(bool enabled, bool partial, int expectedImports)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = enabled, AllowPartialCatalogImport = partial,
                ProgressiveFirstEntries = 2, ProgressiveMinimumNewEntries = 2,
                ProgressiveMinimumGrowthPercent = 25, ProgressiveMinimumIntervalSeconds = 1,
                ProgressiveMaximumPasses = 2
            };
            var now = DateTime.UtcNow;
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                now = now.AddSeconds(2);
                var id = request.Parameters.GetValueOrDefault("id");
                var page = id == null ? 0 : id == "c1" ? 1 : 2;
                var stations = string.Concat(Enumerable.Range(page * 3 + 1, 3)
                    .Select(n => $"<outline type='audio' guide_id='s{n}' text='Station {n}'/>"));
                var next = page < 2
                    ? $"<outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c{page + 1}'/>"
                    : "";
                return Task.FromResult(XDocument.Parse("<opml><body>" + stations + next + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var imports = new List<int>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        Assert.Equal("talk", store.Read().DirtyCategory);
                        imports.Add(ReadStagedTree(staged, token)["Talk"].Length);
                        return Task.CompletedTask;
                    }, null, clock: () => now, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(expectedImports, imports.Count);
                if (enabled && partial) Assert.Equal(new[] { 3, 6, 9, 9 }, imports);
                else Assert.Equal(new[] { 9 }, imports);
                Assert.Null(store.Read().DirtyCategory);
                Assert.True(store.Read().CompleteBaseline);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task ProvisionalImportResetsPhaseToDiscoveringBeforeLaterTimeout()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, AllowPartialCatalogImport = true,
                ProgressiveFirstEntries = 1, ProgressiveMaximumPasses = 1
            };
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-phase-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var fetches = 0;
            var phaseDuringSecondFetch = (string)null;
            TuneInRefresh refresh = null;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                if (++fetches == 1)
                    return Task.FromResult(XDocument.Parse("<opml><body>"
                        + "<outline type='audio' guide_id='s1' text='First'/>"
                        + "<outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                        + "</body></opml>"));
                phaseDuringSecondFetch = refresh.Status().Phase;
                throw new TuneInCatalogTimeoutException();
            });
            var channel = new TuneInChannel(directory);
            try
            {
                refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; },
                    null, allowScopedImport: true);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(2, fetches);
                Assert.Equal("Discovering", phaseDuringSecondFetch);
                Assert.Equal("TimedOut", refresh.Status().State);
                Assert.Equal(1, refresh.Status().DiscoveryTimeouts);
                Assert.StartsWith("Discovery timed out; checkpoint saved", refresh.Status().Phase);
                Assert.Contains("Stopped during: Discovering", refresh.GetFailureLog().Text);
                Assert.DoesNotContain("Stopped during: Importing", refresh.GetFailureLog().Text);
            }
            finally
            {
                refresh?.Dispose();
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task InterruptedDiscoveryImportIsReconciledBeforeBuildingFirstBaseline()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, AllowPartialCatalogImport = true,
                ProgressiveFirstEntries = 1
            };
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-recovery-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, token) =>
                Task.FromResult(XDocument.Parse(request.Parameters.ContainsKey("id")
                    ? "<opml><body><outline type='audio' guide_id='s2' text='Second'/></body></opml>"
                    : "<opml><body><outline type='audio' guide_id='s1' text='First'/><outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var fail = true;
            var restrictions = new List<string>();
            TuneInRefresh Make() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, restriction, token) =>
                {
                    ReadStagedTree(staged, token);
                    restrictions.Add(restriction);
                    if (fail) throw new InvalidOperationException("Import interrupted");
                    return Task.CompletedTask;
                }, null, allowScopedImport: true);
            try
            {
                using (var refresh = Make())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Error", refresh.Status().State);
                    Assert.Equal("talk", store.Read().DirtyCategory);
                    Assert.True(store.Read().DirtyImportWasScoped);
                }
                fail = false;
                using (var refresh = Make())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Null(store.Read().DirtyCategory);
                    Assert.True(store.Read().CompleteBaseline);
                    Assert.NotNull(restrictions[1]);
                    Assert.Null(restrictions.Last());
                }
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task RefreshAllResumesInterruptedDiscoveryCategoryBeforeDefaultOrder()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var fetched = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                fetched.Add(request.Parameters["c"]);
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-discovery-order-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var now = DateTime.UtcNow;
            store.WriteDiscovery(new TuneInDiscoveryCheckpoint
            {
                ConfigurationKey = directory.Snapshot().DiscoveryKey, CurrentCategory = "sports",
                StartedUtc = now.AddMinutes(-1), SavedUtc = now.AddSeconds(-1),
                Pages = new List<TuneInCachedPage> { new TuneInCachedPage
                {
                    Key = new string('0', 64), SavedUtc = now.AddSeconds(-1),
                    Bytes = System.Text.Encoding.UTF8.GetBytes("<opml><body/></opml>")
                } }
            });
            var channel = new TuneInChannel(directory);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { "sports", "talk" }, fetched);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryPreviewRetainsExistingStationsAndOtherCategorySnapshots()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true,
                ProgressiveFirstEntries = 1
            };
            var secondRun = false;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                var category = request.Parameters.GetValueOrDefault("c");
                var id = request.Parameters.GetValueOrDefault("id");
                var body = id != null ? "<outline type='audio' guide_id='s3' text='New third'/>"
                    : category == "sports" ? "<outline type='audio' guide_id='s200' text='Saved sport'/>"
                    : secondRun
                        ? "<outline type='audio' guide_id='s1' text='New first'/><outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                        : "<outline type='audio' guide_id='s100' text='Saved talk'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + body + "</body></opml>"));
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-retain-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var previewNames = new List<string[]>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        if (restriction == null) ReadStagedTree(staged, token, names: true);
                        else
                        {
                            staged.Read(null, token);
                            string[] Read(string id) => staged.Read(id, token).Items.SelectMany(item =>
                                item.Type == ChannelItemType.Folder ? Read(item.Id) : new[] { item.Name }).ToArray();
                            var names = Read(restriction);
                            if (secondRun && names.Contains("New first") && !names.Contains("New third"))
                            {
                                previewNames.Add(names);
                                Assert.Equal("talk", store.Read().DirtyCategory);
                                Assert.Contains(store.Read().Categories, category => category.Category == "sports");
                            }
                        }
                        return Task.CompletedTask;
                    }, null, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                refresh.UpdateConfiguration(() => config.EnableDiscoveryProgressiveImport = true);
                secondRun = true;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Single(previewNames);
                Assert.Contains("Saved talk", previewNames[0]);
                Assert.Contains("New first", previewNames[0]);
                Assert.Equal(2, store.Read().Categories.Count);
                Assert.Null(store.Read().DirtyCategory);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryPreviewRequiresBothGrowthAndElapsedTimeAndHonorsPassCap()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, AllowPartialCatalogImport = true,
                ProgressiveFirstEntries = 2, ProgressiveMinimumNewEntries = 3,
                ProgressiveMinimumGrowthPercent = 50, ProgressiveMinimumIntervalSeconds = 5,
                ProgressiveMaximumPasses = 2
            };
            var now = DateTime.UtcNow;
            var page = 0;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                now = now.AddSeconds(page < 3 ? 1 : 3);
                var start = page * 2 + 1;
                var next = page < 6
                    ? $"<outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c{page + 1}'/>"
                    : "";
                page++;
                return Task.FromResult(XDocument.Parse($"<opml><body><outline type='audio' guide_id='s{start}' text='First'/><outline type='audio' guide_id='s{start + 1}' text='Second'/>{next}</body></opml>"));
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-pacing-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var imports = new List<int>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token)["Talk"].Length);
                        if (imports.Count == 3)
                        {
                            var debts = store.Read().RecoveryDebts;
                            Assert.Equal(3, debts.Count);
                            Assert.Equal("discovery", debts[0].Recovery.Phase);
                            Assert.Equal("discovery", debts[1].Recovery.Phase);
                            Assert.Equal("import", debts[2].Recovery.Phase);
                            Assert.Equal(2, debts[0].Recovery.DiscoveryImports.Single().Passes);
                            Assert.Equal(2, debts[1].Recovery.DiscoveryImports.Single().Passes);
                        }
                        return Task.CompletedTask;
                    }, null, clock: () => now, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { 2, 8, 14, 14 }, imports);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryPreviewForNewCategoryKeepsExistingSiblingAndPendingRecovery()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                ProgressiveFirstEntries = 1, EnableDiscoveryProgressiveImport = true
            };
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                var category = request.Parameters.GetValueOrDefault("c");
                var id = request.Parameters.GetValueOrDefault("id");
                var body = id != null ? "<outline type='audio' guide_id='s3' text='New second'/>"
                    : category == "sports"
                        ? "<outline type='audio' guide_id='s2' text='New first'/><outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                        : "<outline type='audio' guide_id='s1' text='Saved talk'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + body + "</body></opml>"));
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-new-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var previews = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        if (restriction == null) ReadStagedTree(staged, token);
                        else
                        {
                            staged.Read(null, token);
                            void Read(string id)
                            {
                                foreach (var item in staged.Read(id, token).Items)
                                    if (item.Type == ChannelItemType.Folder) Read(item.Id);
                            }
                            Read(restriction);
                            if (store.Read().PendingCategories.Contains("sports"))
                            {
                                previews++;
                                Assert.Equal("sports", store.Read().DirtyCategory);
                                Assert.Contains(store.Read().Categories, category => category.Category == "talk");
                            }
                        }
                        return Task.CompletedTask;
                    }, null, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                refresh.UpdateConfiguration(() => config.EnableSports = true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, previews);
                Assert.Empty(store.Read().PendingCategories);
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(2, store.Read().Categories.Count);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryCancellationAfterPreviewLeavesRecoveryMarkerAndCheckpoint()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, AllowPartialCatalogImport = true,
                ProgressiveFirstEntries = 1
            };
            var cancel = true;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                if (request.Parameters.ContainsKey("id"))
                {
                    if (cancel)
                    {
                        entered.TrySetResult(true);
                        await Task.Delay(Timeout.Infinite, token);
                    }
                    return XDocument.Parse("<opml><body><outline type='audio' guide_id='s2' text='Second'/></body></opml>");
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='First'/><outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>");
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-cancel-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            TuneInRefresh Make() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, restriction, token) =>
                {
                    ReadStagedTree(staged, token);
                    return Task.CompletedTask;
                }, null, allowScopedImport: true);
            try
            {
                using (var refresh = Make())
                {
                    refresh.Start();
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    refresh.Cancel();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Cancelled", refresh.Status().State);
                    Assert.Equal("talk", store.Read().DirtyCategory);
                    Assert.True(store.Read().DirtyDiscoveryPreview);
                    Assert.NotNull(store.ReadDiscovery(directory.Snapshot().DiscoveryKey, null,
                        DateTime.UtcNow, TimeSpan.FromHours(48)));
                }
                cancel = false;
                using (var refresh = Make())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Null(store.Read().DirtyCategory);
                    Assert.False(store.Read().DirtyDiscoveryPreview);
                }
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryPreviewPassCapSurvivesAutomaticImportRetry()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, ProgressiveFirstEntries = 1,
                ProgressiveMaximumPasses = 1
            };
            var directory = new TuneInDirectory(() => config, (request, token) =>
                Task.FromResult(XDocument.Parse(request.Parameters.ContainsKey("id")
                    ? "<opml><body><outline type='audio' guide_id='s2' text='Second'/></body></opml>"
                    : "<opml><body><outline type='audio' guide_id='s1' text='First'/><outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>")));
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-retry-cap-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var imports = new List<int>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token)["Talk"].Length);
                        if (imports.Count == 1) throw new IOException("Synthetic interrupted import");
                        return Task.CompletedTask;
                    }, null, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { 1, 2, 2 }, imports);
                Assert.Null(store.Read().DirtyCategory);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryPreviewUsesPercentageGrowthWhenItExceedsMinimumEntries()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableDiscoveryProgressiveImport = true, ProgressiveFirstEntries = 2,
                ProgressiveMinimumNewEntries = 1, ProgressiveMinimumGrowthPercent = 100,
                ProgressiveMinimumIntervalSeconds = 1
            };
            var now = DateTime.UtcNow;
            var page = 0;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                now = now.AddSeconds(2);
                var start = page * 2 + 1;
                var next = page < 4
                    ? $"<outline type='link' text='Next' URL='https://opml.radiotime.com/Browse.ashx?id=c{page + 1}'/>"
                    : "";
                page++;
                return Task.FromResult(XDocument.Parse($"<opml><body><outline type='audio' guide_id='s{start}' text='First'/><outline type='audio' guide_id='s{start + 1}' text='Second'/>{next}</body></opml>"));
            });
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preview-growth-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var channel = new TuneInChannel(directory);
            var imports = new List<int>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, restriction, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token)["Talk"].Length);
                        return Task.CompletedTask;
                    }, null, clock: () => now, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { 2, 4, 8, 10, 10 }, imports);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        private sealed class ExperimentalImportFixture : IDisposable
        {
            private readonly string path = Path.Combine(Path.GetTempPath(), $"tunein-experimental-{Guid.NewGuid():N}.xml");
            private readonly TuneInDirectory directory;
            private readonly TuneInChannel channel;
            private readonly IChannelManager manager;
            internal readonly ExperimentalChannelManager Manager;
            internal readonly TuneInRefreshStore Store;
            internal readonly List<string> Artwork = new List<string>();
            internal readonly List<string> Inventory = new List<string>();
            internal int Version = 1;
            internal int Fetches;
            internal readonly ConcurrentQueue<string> Requests = new ConcurrentQueue<string>();
            internal Func<CancellationToken, Task> BeforeTalk;
            internal Func<CancellationToken, Task> BeforeSports;
            internal bool BrokenTalk;
            internal bool BrokenSports;
            internal bool BrokenMusic;
            internal LibraryCleanupTests.LibraryProxy CleanupLibrary;
            internal readonly PluginConfiguration Config;
            internal TuneInChannel Channel => channel;
            internal TuneInDirectory Directory => directory;
            internal string RecoveryPath => path + ".recovery";

            internal ExperimentalImportFixture(bool includeMusic = false)
            {
                var config = new PluginConfiguration
                {
                    SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true,
                    EnableMusic = includeMusic
                };
                Config = config;
                if (includeMusic) config.Music.Add(new CatalogSelection { Id = "g1", Name = "Genre" });
                directory = new TuneInDirectory(() => config, async (request, token) =>
                {
                    Interlocked.Increment(ref Fetches);
                    Requests.Enqueue(request.Parameters.GetValueOrDefault("c") ?? request.Parameters.GetValueOrDefault("id"));
                    if (BeforeTalk != null && request.Parameters.GetValueOrDefault("c") == "talk")
                        await BeforeTalk(token);
                    if (BeforeSports != null && request.Parameters.GetValueOrDefault("c") == "sports")
                        await BeforeSports(token);
                    if (BrokenTalk && request.Parameters.GetValueOrDefault("c") == "talk")
                        return XDocument.Parse("<opml><body><outline type='link' text='Bad' "
                            + "URL='https://opml.radiotime.com/Browse.ashx?id=c1&amp;filter=bad%20value'/></body></opml>");
                    if (BrokenSports && request.Parameters.GetValueOrDefault("c") == "sports")
                        return XDocument.Parse("<opml><body><outline type='link' text='Bad' "
                            + "URL='https://opml.radiotime.com/Browse.ashx?id=c1&amp;filter=bad%20value'/></body></opml>");
                    if (BrokenMusic && request.Parameters.GetValueOrDefault("id") == "g1")
                        return XDocument.Parse("<opml><body><outline key='related'><outline type='link' text='Bad' "
                            + "URL='https://opml.radiotime.com/Browse.ashx?id=g2&amp;filter=bad%20value'/></outline></body></opml>");
                    if (!request.Parameters.ContainsKey("id"))
                        return XDocument.Parse("<opml><body><outline type='link' text='Subfolder' "
                            + "URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>");
                    return XDocument.Parse($"<opml><body><outline type='audio' guide_id='s{Version}' text='Radio'/></body></opml>");
                });
                channel = new TuneInChannel(directory);
                manager = DispatchProxy.Create<IChannelManager, ExperimentalChannelManager>();
                Manager = (ExperimentalChannelManager)manager;
                if (includeMusic) Manager.ExpectedRoots = new[] { "Music", "Talk", "Sports" };
                Store = new TuneInRefreshStore(path);
            }

            internal TuneInCategorySnapshot Category(string category) =>
                Store.Read().Categories.Single(saved => saved.Category == category);

            internal TuneInLibraryCleanup Cleanup(params string[] categories)
            {
                var api = DispatchProxy.Create<ILibraryManager, LibraryCleanupTests.LibraryProxy>();
                var library = (LibraryCleanupTests.LibraryProxy)api;
                CleanupLibrary = library;
                var root = new Channel { InternalId = 1, Name = "TuneIn" };
                library.Items.Add(1, root);
                var snapshot = directory.Snapshot();
                for (var i = 0; i < categories.Length; i++)
                    library.Items.Add(i + 2, new Folder { InternalId = i + 2, ParentId = 1,
                        ExternalId = channel.GetCategoryRoot(snapshot, categories[i]).Id });
                return new TuneInLibraryCleanup(api, () => root, null);
            }

            internal TuneInRefresh Create(bool allowScoped = false, TimeSpan? timeout = null,
                TuneInLibraryCleanup cleanup = null, ILogger logger = null, Action lockSettings = null,
                Func<bool> backupBusy = null, bool experimentalBridge = false, Func<DateTime> clock = null) => new TuneInRefresh(directory, Store, () => channel,
                (source, folder, session, strict, token) => source.GetRefreshChannelItems(folder, session, strict, token),
                (source, staged, restriction, token) => experimentalBridge
                    ? source.ImportAsync(staged, token, () =>
                        manager.RefreshChannelContent(source, staged.ImportRefreshLevel, restriction, token), allowChangedToken: true)
                    : TuneInRefreshService.ImportChannel(manager, source, staged, restriction, token),
                logger, timeoutOverride: timeout ?? TimeSpan.FromSeconds(10), allowScopedImport: allowScoped, libraryCleanup: cleanup,
                lockSettings: lockSettings, backupBusy: backupBusy, clock: clock,
                updateArtwork: (_, folder, token) => Artwork.Add(directory.Resolve(directory.Snapshot(), folder).Category),
                countStations: (_, folder, token) =>
                {
                    Inventory.Add(directory.Resolve(directory.Snapshot(), folder).Category);
                    return 1;
                });

            public void Dispose()
            {
                Store.Clear();
                Store.ClearDiscovery();
                Store.ClearRecovery();
            }
        }

        public class ExperimentalChannelManager : DispatchProxy
        {
            internal readonly List<string> Restrictions = new List<string>();
            internal bool EnumerateChannelRoot = true;
            internal bool SkipDescendants;
            internal bool ReadSibling;
            internal bool UseSeparateTokens;
            internal string[] ExpectedRoots = new[] { "Talk", "Sports" };
            internal Func<string, CancellationToken, Task> BeforeImport;

            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name != "RefreshChannelContent") throw new NotSupportedException(method.Name);
                return Refresh((IChannel)args[0], (int)args[1], (string)args[2], (CancellationToken)args[3]);
            }

            private async Task Refresh(IChannel channel, int depth, string restriction, CancellationToken token)
            {
                Restrictions.Add(restriction);
                if (BeforeImport != null) await BeforeImport(restriction, token);
                async Task<ChannelItemResult> Read(string id) =>
                    await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = id },
                        UseSeparateTokens && id != null ? CancellationToken.None : token);
                async Task Walk(string id, int level)
                {
                    if (level > depth) throw new InvalidOperationException("The delegated depth did not cover the staged tree.");
                    var listing = await Read(id);
                    if (restriction != null && SkipDescendants) return;
                    foreach (var child in listing.Items.Where(item => item.Type == ChannelItemType.Folder))
                        await Walk(child.Id, level + 1);
                }
                if (restriction == null || EnumerateChannelRoot || ReadSibling)
                {
                    var roots = await Read(null);
                    Assert.Equal(ExpectedRoots, roots.Items.Select(item => item.Name));
                    if (ReadSibling)
                        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                            await Read(roots.Items.Single(root => root.Id != restriction).Id));
                }
                await Walk(restriction, restriction == null ? 1 : 2);
            }
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        public async Task OverlapDiscoversNextCategoryOnlyWhenEnabledWhileImportsStaySerialized(
            bool enabled, bool discoveryImports, bool completeBaseline)
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            if (!completeBaseline)
            {
                var checkpoint = fixture.Store.Read();
                checkpoint.CompleteBaseline = false;
                fixture.Store.Write(checkpoint);
            }
            fixture.Manager.Restrictions.Clear();
            fixture.Version++;
            fixture.Config.EnableOverlappedCategoryDiscovery = enabled;
            fixture.Config.EnableDiscoveryProgressiveImport = discoveryImports;
            var importStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseImport = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sportsStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseSports = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var imports = 0;
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                if (Interlocked.Increment(ref imports) == 1)
                {
                    importStarted.TrySetResult(true);
                    await releaseImport.Task.WaitAsync(token);
                }
            };
            fixture.BeforeSports = async token =>
            {
                sportsStarted.TrySetResult(true);
                await releaseSports.Task.WaitAsync(token);
            };
            refresh.Start();
            try
            {
                await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (enabled && !discoveryImports && completeBaseline) await sportsStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                else Assert.False(sportsStarted.Task.IsCompleted);
                Assert.Single(fixture.Manager.Restrictions);
                Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
                var browsing = await fixture.Channel.GetChannelItems(new InternalChannelItemQuery(), CancellationToken.None);
                Assert.Equal(new[] { "Talk", "Sports" }, browsing.Items.Select(item => item.Name));
                releaseImport.TrySetResult(true);
                await sportsStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                releaseSports.TrySetResult(true);
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(2, fixture.Manager.Restrictions.Count);
                Assert.Empty(fixture.Store.Read().RecoveryDebts);
            }
            finally
            {
                releaseImport.TrySetResult(true);
                releaseSports.TrySetResult(true);
            }
        }

        [Fact]
        public async Task OverlapWaitsUntilOutstandingRecoveryHasBeenReconciled()
        {
            using var fixture = new ExperimentalImportFixture();
            using (var baseline = fixture.Create(allowScoped: true))
            {
                baseline.Start();
                await WaitUntilIdle(baseline);
            }
            var checkpoint = fixture.Store.Read();
            checkpoint.DirtyCategory = "talk";
            checkpoint.DirtyImportWasScoped = true;
            fixture.Store.Write(checkpoint);
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            fixture.Version++;
            var importStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseImport = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sportsStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                importStarted.TrySetResult(true);
                await releaseImport.Task.WaitAsync(token);
            };
            fixture.BeforeSports = _ =>
            {
                sportsStarted.TrySetResult(true);
                return Task.CompletedTask;
            };
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            try
            {
                await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(sportsStarted.Task.IsCompleted);
                releaseImport.TrySetResult(true);
                await WaitUntilIdle(refresh);
                Assert.True(sportsStarted.Task.IsCompleted);
                Assert.Equal("Completed", refresh.Status().State);
            }
            finally { releaseImport.TrySetResult(true); }
        }

        [Fact]
        public async Task OverlapCancellationDrainsBothActivitiesAndRetainsImportDebt()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            fixture.Manager.Restrictions.Clear();
            fixture.Version++;
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            var importStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sportsStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                importStarted.TrySetResult(true);
                await never.Task.WaitAsync(token);
            };
            fixture.BeforeSports = async token =>
            {
                sportsStarted.TrySetResult(true);
                await never.Task.WaitAsync(token);
            };
            refresh.Start();
            await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await sportsStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            refresh.Cancel();
            await WaitUntilIdle(refresh);
            Assert.Equal("Cancelled", refresh.Status().State);
            Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
            Assert.Single(fixture.Manager.Restrictions);
        }

        [Fact]
        public async Task FailedImportCancelsAndDrainsOverlappingDiscovery()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            fixture.Manager.Restrictions.Clear();
            fixture.Version++;
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            var sportsStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sportsDrained = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var never = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeSports = async token =>
            {
                sportsStarted.TrySetResult(true);
                try { await never.Task.WaitAsync(token); }
                finally { sportsDrained.TrySetResult(true); }
            };
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                await sportsStarted.Task.WaitAsync(token);
                throw new InvalidDataException("Import failed");
            };
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.True(sportsDrained.Task.IsCompleted);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
            Assert.Single(fixture.Manager.Restrictions);
        }

        [Fact]
        public async Task PrefetchRejectsSnapshotsAboveItsAdditionalMemoryBudget()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var root = channel.GetCategoryRoot(directory.Snapshot(), "talk");
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            await Assert.ThrowsAsync<TuneInPrefetchCapacityException>(() => TuneInStagedImport.DiscoverAsync(
                channel, root, session, CancellationToken.None,
                (_, __, ___, ____) => Task.FromResult(new ChannelItemResult
                {
                    Items = new List<ChannelItemInfo> { new ChannelItemInfo { Id = "station", Name = "Radio" } }
                }), null, null, null, maxEstimatedBytes: 1));
        }

        [Fact]
        public async Task OverlapFallsBackForSkippedLinksWithoutDoubleCountingThem()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            fixture.Version++;
            fixture.BrokenSports = true;
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Partial", refresh.Status().State);
            Assert.Equal(1, refresh.Status().SkippedBrowseLinks);
        }

        [Fact]
        public async Task CompletedPrefetchDoesNotTimeOutWhileImportContinues()
        {
            using var fixture = new ExperimentalImportFixture();
            using (var baseline = fixture.Create(allowScoped: true))
            {
                baseline.Start();
                await WaitUntilIdle(baseline);
            }
            fixture.Version++;
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            fixture.BeforeTalk = token => Task.Delay(TimeSpan.FromMilliseconds(1500), token);
            var sportsStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.BeforeSports = _ =>
            {
                sportsStarted.TrySetResult(true);
                return Task.CompletedTask;
            };
            fixture.Manager.BeforeImport = async (_, token) =>
            {
                await sportsStarted.Task.WaitAsync(token);
                await Task.Delay(TimeSpan.FromMilliseconds(3000), token);
                fixture.Manager.BeforeImport = null;
            };
            using var refresh = fixture.Create(allowScoped: true, timeout: TimeSpan.FromSeconds(4));
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
        }

        [Fact]
        public async Task OverlapDiscoveryFailureDoesNotEraseSuccessfullyVerifiedImport()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            fixture.Manager.Restrictions.Clear();
            fixture.Version++;
            fixture.Config.EnableOverlappedCategoryDiscovery = true;
            fixture.BeforeSports = _ => throw new InvalidDataException("Discovery failed");
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Single(fixture.Manager.Restrictions);
            Assert.Empty(fixture.Store.Read().RecoveryDebts);
            Assert.Contains(fixture.Category("talk").Folders.SelectMany(folder => folder.Items),
                item => item.Name == "Radio");
        }

        [Fact]
        public async Task EmbyHttpTimeoutIsClassifiedAsCatalogTimeoutWithInnerException()
        {
            var emby = new MediaBrowser.Model.Net.HttpException("Connection to https://opml.radiotime.com/Browse.ashx timed out")
            {
                IsTimedOut = true
            };
            var error = await Assert.ThrowsAsync<TuneInCatalogTimeoutException>(() => TuneInRequests.ReadCatalogAsync(
                new TuneInRequestPacer(), _ => throw emby, 3, CancellationToken.None, TimeSpan.FromSeconds(90)));
            Assert.Same(emby, error.InnerException);
        }

        [Fact]
        public async Task EmbyHttpFailureWithoutTimeoutStillPropagatesFromCatalogRead()
        {
            var emby = new MediaBrowser.Model.Net.HttpException("private-host") { StatusCode = HttpStatusCode.Forbidden };
            var error = await Assert.ThrowsAsync<MediaBrowser.Model.Net.HttpException>(() => TuneInRequests.ReadCatalogAsync(
                new TuneInRequestPacer(), _ => throw emby, 3, CancellationToken.None, TimeSpan.FromSeconds(90)));
            Assert.Same(emby, error);
        }

        [Fact]
        public void CatalogClientTimeoutOutlastsPluginResponseDeadline()
        {
            var request = TuneInRequests.CreateCatalogRequest("https://opml.radiotime.com/Browse.ashx?id=r100388", CancellationToken.None);
            Assert.Equal(100000, request.TimeoutMs);
            Assert.True(request.TimeoutMs > TuneInRequests.CatalogResponseTimeout.TotalMilliseconds);
            Assert.False(request.ThrowOnErrorResponse);
            Assert.False(request.BufferContent);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DifferentNestedTokensFailVerificationAndRetainDirtyState(bool discoveryImports)
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.EnableDiscoveryProgressiveImport = discoveryImports;
            fixture.Config.ProgressiveFirstEntries = 1;
            fixture.Manager.UseSeparateTokens = true;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.NotNull(fixture.Store.Read().DirtyCategory);
            Assert.False(fixture.Store.Read().CompleteBaseline);
        }

        [Fact]
        public async Task ExperimentalBridgeSupportsDifferentNestedTokensWithinImportContext()
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Manager.UseSeparateTokens = true;
            using var refresh = fixture.Create(allowScoped: true, experimentalBridge: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Null(fixture.Store.Read().DirtyCategory);
            Assert.True(fixture.Store.Read().CompleteBaseline);
        }

        [Fact]
        public async Task ProductionBridgeRequiresEnabledAndAcknowledgedSettings()
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.EnableDiscoveryProgressiveImport = true;
            fixture.Config.DiscoveryImportRiskVersion = Plugin.DiscoveryImportRiskVersion;
            fixture.Config.DiscoveryImportRiskAcceptedUtc = DateTime.UtcNow;
            fixture.Manager.UseSeparateTokens = true;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.True(fixture.Store.Read().CompleteBaseline);
        }

        [Fact]
        public async Task ExperimentalBridgeDoesNotCountForeignSuppressedContextReads()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true, experimentalBridge: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var folders = fixture.Category("talk").Folders.Select(folder => folder.Id).ToArray();
            fixture.Manager.UseSeparateTokens = true;
            fixture.Manager.SkipDescendants = true;
            fixture.Manager.BeforeImport = async (_, __) =>
            {
                Task reads;
                using (ExecutionContext.SuppressFlow())
                    reads = Task.Run(async () =>
                    {
                        foreach (var folder in folders)
                            await fixture.Channel.GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, CancellationToken.None);
                    });
                await reads;
            };
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
        }

        [Fact]
        public async Task ExperimentalBridgeRejectsForeignReadsThatInheritContext()
        {
            // Inherited execution context is not proof of participation. A read that jumps into
            // the staged tree is declined, so skipped descendants cannot make verification succeed.
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true, experimentalBridge: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            var folders = fixture.Category("talk").Folders.Select(folder => folder.Id).ToArray();
            fixture.Manager.UseSeparateTokens = true;
            fixture.Manager.SkipDescendants = true;
            fixture.Manager.BeforeImport = async (_, __) =>
            {
                foreach (var folder in folders)
                    await fixture.Channel.GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, CancellationToken.None);
            };
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
        }

        [Fact]
        public async Task ExperimentalBridgeRejectsContextFromAnEarlierImport()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true, experimentalBridge: true);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task staleReads = null;
            string[] folders = null;
            fixture.Manager.BeforeImport = (_, __) =>
            {
                staleReads = Task.Run(async () =>
                {
                    await release.Task;
                    foreach (var folder in folders)
                        await fixture.Channel.GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, CancellationToken.None);
                });
                return Task.CompletedTask;
            };
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            folders = fixture.Category("talk").Folders.Select(folder => folder.Id).ToArray();
            fixture.Manager.UseSeparateTokens = true;
            fixture.Manager.SkipDescendants = true;
            fixture.Manager.BeforeImport = async (_, __) => { release.SetResult(true); await staleReads; };
            fixture.Version++;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
        }

        [Fact]
        public async Task ManualRestartAfterServerShutdownRecoversOriginalCompleteRequest()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var requests = 0;
            var imports = 0;
            var importing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-restart-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (c, staged, _, token) => c.ImportAsync(staged, token, async () =>
                {
                    imports++;
                    Assert.Equal(new[] { "Talk", "Sports" }, ReadStagedTree(staged, token).Keys);
                    if (imports == 1)
                    {
                        importing.SetResult(true);
                        await Task.Delay(Timeout.Infinite, token);
                    }
                }), null);
            try
            {
                using (var refresh = Create())
                {
                    refresh.Start();
                    await importing.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    refresh.Dispose();
                }
                var interrupted = store.ReadRecovery();
                Assert.NotNull(interrupted);
                Assert.Null(interrupted.RequestedCategory);
                Assert.Equal("import", interrupted.Phase);
                Assert.NotNull(store.Read().DirtyCategory);
                using var restarted = Create();
                restarted.CheckSchedules();
                Assert.Equal(1, imports);
                Assert.NotNull(store.ReadRecovery());
                restarted.Start();
                await WaitUntilIdle(restarted);
                Assert.Equal("Completed", restarted.Status().State);
                Assert.Equal(2, imports);
                Assert.Equal(4, requests);
                Assert.Null(store.ReadRecovery());
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(2, store.Read().Categories.Count);
            }
            finally
            {
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Theory]
        [InlineData("discovery", 0, true)]
        [InlineData("import", 1, true)]
        [InlineData("discovery", 3, true)]
        [InlineData("import", 0, false)]
        public async Task RequestedRecoveryUsesCompatibleMarkerAndPreservesRetryBudget(string phase, int retries, bool compatible)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var imports = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-startup-recovery-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = compatible ? directory.Snapshot().Key : new string('0', 64),
                RequestedCategory = "talk", Phase = phase, Retries = retries
            });
            TuneInRefresh runningRefresh = null;
            var recovers = compatible && retries < 3;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        Assert.Equal(recovers ? retries + 1 : 0, store.ReadRecovery().Retries);
                        Assert.Equal(recovers ? retries + 1 : (int?)null, runningRefresh.Status().AutomaticRetry);
                        Assert.Equal(recovers ? phase : null, runningRefresh.Status().AutomaticRetryPhase);
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null);
                runningRefresh = refresh;
                refresh.CheckSchedules();
                Assert.Equal(0, imports);
                Assert.NotNull(store.ReadRecovery());
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(1, imports);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Null(store.ReadRecovery());
                refresh.CheckSchedules();
                await WaitUntilIdle(refresh);
                Assert.Equal(1, imports);
            }
            finally
            {
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task RepeatedImportFolderRequestsDoNotAdvanceUniqueProgress()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var now = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Utc);
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-progress-{Guid.NewGuid():N}.xml");
            TuneInRefresh runningRefresh = null;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        now = now.AddMinutes(1);
                        var root = Assert.Single(staged.Read(null, token).Items);
                        var firstProgress = runningRefresh.Status().LastProgressUtc;
                        Assert.Equal(now, firstProgress);
                        Assert.Equal(1, runningRefresh.Status().ImportFoldersServed);

                        now = now.AddMinutes(1);
                        Assert.Equal(root.Id, Assert.Single(staged.Read(string.Empty, token).Items).Id);
                        var repeated = runningRefresh.Status();
                        Assert.Equal(firstProgress, repeated.LastProgressUtc);
                        Assert.Equal(1, repeated.ImportFoldersServed);
                        Assert.NotNull(new TuneInImportStallDiagnostics().TryCreate(now, repeated.LastProgressUtc,
                            repeated.ImportFoldersTotal, repeated.ImportFoldersServed, false));

                        now = now.AddMinutes(1);
                        var station = Assert.Single(staged.Read(root.Id, token).Items);
                        var nextProgress = runningRefresh.Status().LastProgressUtc;
                        Assert.Equal(now, nextProgress);
                        Assert.Equal(2, runningRefresh.Status().ImportFoldersServed);
                        now = now.AddMinutes(1);
                        Assert.Equal(station.Id, Assert.Single(staged.Read(root.Id, token).Items).Id);
                        Assert.Equal(nextProgress, runningRefresh.Status().LastProgressUtc);
                        Assert.Equal(2, runningRefresh.Status().ImportFoldersServed);
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                runningRefresh = refresh;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ImportInterruptionDrainsAndReplaysCompleteTreeWithPartialStatus(bool partial)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, EnableTalk = true,
                AllowPartialCatalogImport = true
            };
            config.Music.Add(new CatalogSelection { Id = "g71", Enabled = true });
            var changed = false;
            var requests = new List<string>();
            var imports = 0;
            var retryImports = 0;
            var drained = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDrain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            TuneInStagedImport timedOutTree = null;
            TuneInRefresh runningRefresh = null;
            string[] savedTalk = null;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var scope = request.Parameters.GetValueOrDefault("id") ?? request.Parameters["c"];
                requests.Add(scope);
                var malformed = changed && partial && scope == "g71"
                    ? "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1&amp;filter=bad%20value'/>" : "";
                return Task.FromResult(XDocument.Parse("<opml><body>"
                    + $"<outline type='audio' guide_id='s1' text='{(changed ? "Changed" : "Original")}'/>"
                    + malformed + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-replay-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (c, staged, _, token) => c.ImportAsync(staged, token, async () =>
                    {
                        imports++;
                        if (changed)
                        {
                            retryImports++;
                            Assert.Equal(0, runningRefresh.Status().ImportFoldersServed);
                            if (retryImports == 2)
                            {
                                Assert.NotSame(timedOutTree, staged);
                                Assert.Equal(1, runningRefresh.Status().AutomaticRetry);
                                Assert.Equal(3, runningRefresh.Status().AutomaticRetryLimit);
                                Assert.Equal("import", runningRefresh.Status().AutomaticRetryPhase);
                            }
                        }
                        var tree = ReadStagedTree(staged, token);
                        Assert.Equal(new[] { "Music", "Talk" }, tree.Keys);
                        if (!changed) savedTalk = tree["Talk"];
                        else Assert.Equal(savedTalk, tree["Talk"]);
                        if (changed && retryImports == 1)
                        {
                            timedOutTree = staged;
                            try { throw new OperationCanceledException("Emby interrupted the import without cancelling the refresh."); }
                            catch (OperationCanceledException)
                            {
                                drained.TrySetResult(true);
                                await releaseDrain.Task;
                                throw;
                            }
                        }
                    }), null, timeoutOverride: TimeSpan.FromSeconds(5),
                    countStations: (_, __, ___) => 0);
                runningRefresh = refresh;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var savedMusic = store.Read().Categories.Single(category => category.Category == "music").Fingerprint;
                requests.Clear();
                changed = true;
                refresh.Start("music");
                try
                {
                    await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(refresh.Status().Busy);
                    Assert.Equal(1, retryImports);
                    Assert.Equal("Importing", refresh.Status().Phase);
                    Assert.Null(refresh.Status().AutomaticRetry);
                    var pending = store.Read();
                    Assert.Equal("music", pending.DirtyCategory);
                    Assert.Equal(savedMusic, pending.Categories.Single(category => category.Category == "music").Fingerprint);
                }
                finally { releaseDrain.TrySetResult(true); }
                await WaitUntilIdle(refresh);
                Assert.Equal(partial ? "Partial" : "Completed", refresh.Status().State);
                Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(0, refresh.Status().ImportTimeouts);
                Assert.Equal(3, imports);
                Assert.Equal(new[] { "g71" }, requests);
                Assert.False(refresh.Status().ImportMayHavePartiallyApplied);
                Assert.True(refresh.Status().ReportAvailable);
                Assert.Equal(partial ? 1 : 0, refresh.Status().SkippedBrowseLinks);
                Assert.Contains("Automatic interruption retries: 1", refresh.GetFailureLog().Text);
                var saved = store.Read();
                Assert.Null(saved.DirtyCategory);
                Assert.Equal(partial, saved.Categories.Single(category => category.Category == "music").DiscoveryPartial);
                Assert.False(saved.Categories.Single(category => category.Category == "talk").DiscoveryPartial);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Fact]
        public async Task DiscoveryRetriesInterruptionsOnlyThreeTimesAndKeepsExistingLibrary()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var block = false;
            var attempts = 0;
            var activeRetries = new List<(int? Number, int? Limit)>();
            TuneInRefresh runningRefresh = null;
            var directory = new TuneInDirectory(() => config, async (_, token) =>
            {
                if (block)
                {
                    attempts++;
                    var active = runningRefresh.Status();
                    activeRetries.Add((active.AutomaticRetry, active.AutomaticRetryLimit));
                    await Task.Yield();
                    throw new IOException("Provider connection interrupted.");
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-discovery-timeout-{Guid.NewGuid():N}.xml");
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        ReadStagedTree(staged, token);
                        imports++;
                        return Task.CompletedTask;
                    }, null, timeoutOverride: TimeSpan.FromSeconds(1));
                runningRefresh = refresh;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var checkpoint = File.ReadAllText(path);

                block = true;
                refresh.Start("talk");
                await WaitUntilIdle(refresh, TimeSpan.FromSeconds(30));
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(4, attempts);
                Assert.Equal((null, null), activeRetries[0]);
                Assert.Equal(Enumerable.Range(1, 3).Select(n => ((int?)n, (int?)3)), activeRetries.Skip(1));
                Assert.Null(refresh.Status().AutomaticRetry);
                Assert.Contains("interruption retry limit reached", refresh.Status().Phase);
                Assert.Null(refresh.Status().DiscoveryCheckpointUtc);
                Assert.Equal(1, imports);
                Assert.Equal(checkpoint, File.ReadAllText(path));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(true, 429)]
        [InlineData(false, 403)]
        public async Task EmbyHttpFailureIsCapturedWithoutChangingRefreshRetryBehavior(bool timedOut, int statusCode)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var calls = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                calls++;
                throw new MediaBrowser.Model.Net.HttpException("private-host-and-token")
                {
                    IsTimedOut = timedOut, StatusCode = (System.Net.HttpStatusCode)statusCode
                };
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-http-diagnostics-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => throw new InvalidOperationException("Import must not run."), null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(1, calls);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal("HttpException", refresh.Status().ErrorCode);
                var latest = refresh.LatestDiagnosticRun();
                var pack = refresh.CaptureDiagnostics(latest.RunId, false, DateTime.UtcNow, "4.10.2.0");
                Assert.Equal(1, pack.Refresh.EmbyHttpExceptionCount);
                Assert.Equal(timedOut, pack.Refresh.EmbyHttpIsTimedOut);
                Assert.Equal(statusCode, pack.Refresh.EmbyHttpStatusCode);
                Assert.DoesNotContain("private-", Encoding.UTF8.GetString(TuneInDiagnosticFormat.Serialize(pack)));
            }
            finally { File.Delete(path); store.ClearDiscovery(); }
        }

        [Fact]
        public async Task EmbyHttpMetadataSurvivesExistingInterruptionRetryAndResetsOnNextRun()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var calls = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                if (++calls == 1) throw new IOException("private-wrapper",
                    new MediaBrowser.Model.Net.HttpException("private-transport") { IsTimedOut = true });
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-http-retry-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(2, calls);
                var latest = refresh.LatestDiagnosticRun();
                Assert.Equal(1, latest.EmbyHttpExceptionCount);
                Assert.True(latest.EmbyHttpIsTimedOut);
                Assert.Null(latest.EmbyHttpStatusCode);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(0, refresh.LatestDiagnosticRun().EmbyHttpExceptionCount);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task CommittedListingIsAvailableOnlyDuringRefreshAndFreshDiscoverySkipsUnchangedScope()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var calls = 0;
            var imports = 0;
            var artworkUpdates = 0;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, async (_, token) =>
            {
                if (Interlocked.Increment(ref calls) == 2)
                {
                    entered.TrySetResult(true);
                    await release.Task.WaitAsync(token);
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(AppContext.BaseDirectory, $"refresh-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, folder, token) =>
                    {
                        Interlocked.Increment(ref imports);
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null, timeoutOverride: TimeSpan.FromSeconds(5),
                    updateArtwork: (_, __, ___) => Interlocked.Increment(ref artworkUpdates));
                var snapshot = directory.Snapshot();
                var folderId = directory.Register(snapshot, new NavigationEntry { Category = "talk", Name = "Talk" });

                Assert.True(refresh.Start().Busy);
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.True(refresh.Status().HasRefreshBeenStarted);
                Assert.False(refresh.TryGetCommitted(snapshot, folderId, out _));
                refresh.Start();
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(refresh.TryGetCommitted(snapshot, folderId, out var saved));
                    Assert.Equal("Radio", Assert.Single(saved.Items).Name);
                }
                finally { release.TrySetResult(true); }
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, refresh.Status().CategoriesSkipped);
                Assert.Equal(1, imports);
                Assert.Equal(2, artworkUpdates);
                Assert.False(refresh.TryGetCommitted(snapshot, folderId, out _));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData("no baseline")]
        [InlineData("saved parent")]
        [InlineData("new parent")]
        public async Task MalformedMusicLinkImportsValidResultsAndRetainsSavedBranchesWhenAvailable(string baseline)
        {
            var withBaseline = baseline != "no baseline";
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, EnableTalk = true,
                AllowPartialCatalogImport = true
            };
            config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            const string privateMarker = "not-for-diagnostics";
            var skip = false;
            var healed = false;
            var requests = new List<string>();
            string Link(string id, string filter = "") =>
                $"<outline type='link' text='{privateMarker}' URL='https://opml.radiotime.com/Browse.ashx?id={id}{filter}'/>";
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var scope = request.Parameters.TryGetValue("id", out var id) ? id : request.Parameters["c"];
                requests.Add(scope);
                var invalid = string.Concat(Enumerable.Repeat(Link("c123", "#" + privateMarker), 4))
                    + Link("c123", "&amp;filter=private%2F" + privateMarker)
                    + "<outline type='link' URL='https://opml.radiotime.com/Tune.ashx?id=s1#invalid'/>";
                var rows = scope == "g2698"
                    ? (healed ? "" : !skip ? Link("c123") : baseline == "new parent" ? Link("c125") : invalid)
                        + Link("c124", "&amp;filter=s:~A")
                    : scope == "c125" ? invalid
                    : scope == "c123" ? Link("c126")
                    : $"<outline type='audio' guide_id='s1' text='{(scope == "c126" ? "Retained" : skip ? "Changed" : "Original")}'/>";
                return Task.FromResult(XDocument.Parse($"<opml><body>{rows}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-partial-{Guid.NewGuid():N}.xml");
            var imports = 0;
            var artworkUpdates = 0;
            Dictionary<string, string[]> imported = null;
            Dictionary<string, string[]> importedNames = null;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        imported = ReadStagedTree(staged, token);
                        importedNames = ReadStagedTree(staged, token, names: true);
                        return Task.CompletedTask;
                    }, null, updateArtwork: (_, __, ___) => artworkUpdates++);
                if (withBaseline)
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Contains("c123", requests);
                }
                var savedMusic = withBaseline ? imported["Music"] : null;
                var savedTalk = withBaseline ? imported["Talk"] : null;
                requests.Clear();
                skip = true;
                refresh.Start(withBaseline ? "music" : null);
                await WaitUntilIdle(refresh);

                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.Contains("valid updates applied, rejected entries excluded", status.Phase);
                Assert.Equal(withBaseline ? 0 : 1, status.CategoriesCompleted);
                Assert.False(status.ImportMayHavePartiallyApplied);
                Assert.Null(status.DirtyCategory);
                Assert.Equal(5, status.SkippedBrowseLinks);
                Assert.Equal("4 x Music: Invalid catalog fragment; 1 x Music: Invalid catalog link parameter: filter",
                    status.SkippedBrowseLinkDetails);
                Assert.DoesNotContain(privateMarker, status.SkippedBrowseLinkDetails);
                Assert.Contains(status.Categories, category => category.Category == "music"
                    && category.State == "Partial (applied)");
                Assert.Contains(status.Categories, category => category.Category == "talk"
                    && category.State == "Imported");
                Assert.Contains("c124", requests);
                Assert.Equal(!withBaseline, requests.Contains("talk"));
                Assert.DoesNotContain("c123", requests);
                Assert.DoesNotContain("c126", requests);
                Assert.Equal(withBaseline ? 2 : 1, imports);
                Assert.True(artworkUpdates > 0);

                var after = importedNames["Music"];
                Assert.Equal(withBaseline ? new[] { "Changed", "Changed" } : new[] { "Changed" },
                    after.OrderBy(name => name));
                if (withBaseline)
                {
                    var before = savedMusic.Select(id => directory.Resolve(directory.Snapshot(), id).Name).ToArray();
                    Assert.Equal(new[] { "Original", "Retained" }, before.OrderBy(name => name));
                    Assert.Equal(savedTalk, imported["Talk"]);
                }
                var savedPartialMusic = imported["Music"];
                var checkpoint = new TuneInRefreshStore(path).Read();
                Assert.True(checkpoint.Categories.Single(category => category.Category == "music").DiscoveryPartial);
                if (!withBaseline)
                {
                    Assert.False(refresh.Status().HasCompleteBaseline);
                    using (var restarted = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                        (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                        (_, __, ___, ____) => Task.CompletedTask, null))
                        Assert.False(restarted.Status().HasCompleteBaseline);
                    requests.Clear();
                    refresh.Start("music");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("BaselineRequired", refresh.Status().State);
                    Assert.Empty(requests);
                    healed = true;
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.True(refresh.Status().HasCompleteBaseline);
                    Assert.True(new TuneInRefreshStore(path).Read().CompleteBaseline);
                    return;
                }
                var previousImports = imports;
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Partial", refresh.Status().State);
                Assert.Contains("merged library unchanged", refresh.Status().Phase);
                Assert.Equal(previousImports, imports);

                requests.Clear();
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(0, refresh.Status().SkippedBrowseLinks);
                Assert.Equal(new[] { "talk" }, requests);
                Assert.Equal(previousImports + (withBaseline ? 1 : 0), imports);
                Assert.Equal(savedPartialMusic, imported["Music"]);
                if (withBaseline) Assert.Equal(Assert.Single(savedTalk), Assert.Single(imported["Talk"]));

                healed = true;
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.All(importedNames["Music"], name => Assert.Equal("Changed", name));
                Assert.False(new TuneInRefreshStore(path).Read().Categories.Single(category => category.Category == "music").DiscoveryPartial);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData("music", false, false)]
        [InlineData("music", false, true)]
        [InlineData("music", true, false)]
        [InlineData("music", true, true)]
        [InlineData("talk", false, false)]
        [InlineData("talk", false, true)]
        [InlineData("talk", true, false)]
        [InlineData("talk", true, true)]
        [InlineData("sports", false, false)]
        [InlineData("sports", false, true)]
        [InlineData("sports", true, false)]
        [InlineData("sports", true, true)]
        [InlineData("location", false, false)]
        [InlineData("location", false, true)]
        [InlineData("location", true, false)]
        [InlineData("location", true, true)]
        public async Task AdminPartialImportPolicyControlsExclusionsAcrossCategories(string category, bool allow, bool withBaseline)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, AllowPartialCatalogImport = allow,
                EnableMusic = category == "music", EnableTalk = category == "talk",
                EnableSports = category == "sports", EnableLocation = category == "location"
            };
            if (category == "music") config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            if (category == "location") config.Locations.Add(new CatalogSelection { Id = "r10", Enabled = true });
            var childId = category == "location" ? "r11" : "c123";
            var skipped = false;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var child = request.Parameters.TryGetValue("id", out var id) && id == childId;
                var rows = child ? "<outline type='audio' guide_id='s1' text='Retained'/>"
                    : "<outline type='link' text='Branch' URL='https://opml.radiotime.com/Browse.ashx?id="
                        + childId + (skipped ? "&amp;filter=invalid%2Fvalue" : "") + "'/>"
                        + "<outline type='audio' guide_id='s2' text='" + (skipped ? "Updated" : "Original") + "'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + rows + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-admin-partial-{Guid.NewGuid():N}.xml");
            var imports = new List<string[]>();
            try
            {
                var store = new TuneInRefreshStore(path);
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token, names: true)[TuneInBrowsing.CategoryName(category)]
                            .OrderBy(name => name, StringComparer.Ordinal).ToArray());
                        return Task.CompletedTask;
                    }, null);
                if (withBaseline)
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                }
                var before = withBaseline ? File.ReadAllText(path) : null;
                skipped = true;
                refresh.Start(category);
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.Equal(category, status.Category);
                Assert.Equal(allow, status.PartialImportAllowed);
                Assert.Equal(1, status.SkippedBrowseLinks);
                var applied = allow || category == "music" && withBaseline;
                Assert.Equal((withBaseline ? 1 : 0) + (applied ? 1 : 0), imports.Count);
                if (applied)
                {
                    Assert.Contains("valid updates applied", status.Phase);
                    Assert.Equal(withBaseline ? new[] { "Retained", "Updated" } : new[] { "Updated" }, imports.Last());
                    Assert.True(Assert.Single(store.Read().Categories).DiscoveryPartial);
                }
                else
                {
                    Assert.Contains("existing library left unchanged", status.Phase);
                    if (withBaseline) Assert.Equal(before, File.ReadAllText(path));
                    else Assert.False(File.Exists(path));
                }

                if (!allow && !applied)
                {
                    config.AllowPartialCatalogImport = true;
                    refresh.Start(category);
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Partial", refresh.Status().State);
                    Assert.Contains("valid updates applied", refresh.Status().Phase);
                    Assert.Equal((withBaseline ? 1 : 0) + 1, imports.Count);
                }
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public async Task PartialImportPolicyAppliesToRefreshAllWithACompatibleBaseline(bool refreshAll, bool allow)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                AllowPartialCatalogImport = allow, EnableDiscoveryProgressiveImport = false
            };
            var skipped = false;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var child = request.Parameters.GetValueOrDefault("id") == "c123";
                var rows = child ? "<outline type='audio' guide_id='s1' text='Retained'/>"
                    : "<outline type='link' text='Branch' URL='https://opml.radiotime.com/Browse.ashx?id=c123"
                        + (skipped ? "&amp;filter=invalid%2Fvalue" : "") + "'/>"
                        + "<outline type='audio' guide_id='s2' text='" + (skipped ? "Updated" : "Original") + "'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + rows + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-refresh-all-partial-policy-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var imports = new List<string[]>();
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token, names: true)["Talk"]
                            .OrderBy(name => name, StringComparer.Ordinal).ToArray());
                        return Task.CompletedTask;
                    }, null, allowScopedImport: true);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.True(store.Read().CompleteBaseline);
                Assert.Equal(new[] { "Original", "Retained" }, Assert.Single(imports));
                skipped = true;
                refresh.Start(refreshAll ? null : "talk");
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.Equal(1, status.SkippedBrowseLinks);
                Assert.Equal(allow, status.PartialImportAllowed);
                Assert.Equal(allow ? 2 : 1, imports.Count);
                Assert.Equal(allow ? new[] { "Retained", "Updated" } : new[] { "Original", "Retained" }, imports.Last());
                Assert.Equal(allow, Assert.Single(store.Read().Categories).DiscoveryPartial);
                Assert.Contains(allow ? "valid updates applied" : "left unchanged", status.Phase);
                Assert.True(status.CategoriesSkipped >= 0);
                Assert.Null(store.Read().DirtyCategory);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Theory]
        [InlineData("complete")]
        [InlineData("unserved")]
        [InlineData("cancel")]
        public async Task RefreshAllPartialImportPreservesSiblingsAndRequiresVerifiedCompletion(string stop)
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.AllowPartialCatalogImport = true;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var oldTalk = fixture.Category("talk").Fingerprint;
            var oldSports = fixture.Category("sports").Fingerprint;
            var talkId = fixture.Category("talk").RootId;
            var sportsId = fixture.Category("sports").RootId;
            var entered = false;
            fixture.Manager.BeforeImport = (restriction, token) =>
            {
                if (restriction == talkId)
                {
                    entered = true;
                    Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
                    Assert.True(fixture.Store.Read().DirtyImportWasScoped);
                    Assert.Equal(oldTalk, fixture.Category("talk").Fingerprint);
                    Assert.Equal(oldSports, fixture.Category("sports").Fingerprint);
                    if (stop == "cancel") refresh.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                return Task.CompletedTask;
            };
            fixture.Manager.SkipDescendants = stop == "unserved";
            fixture.BrokenTalk = true;
            fixture.Version++;
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.True(entered);
            if (stop != "complete")
            {
                Assert.Equal(stop == "cancel" ? "Cancelled" : "Error", refresh.Status().State);
                Assert.Equal("talk", fixture.Store.Read().DirtyCategory);
                Assert.Equal(oldTalk, fixture.Category("talk").Fingerprint);
                Assert.Equal(oldSports, fixture.Category("sports").Fingerprint);
                fixture.Manager.BeforeImport = null;
                fixture.Manager.SkipDescendants = false;
                refresh.Start();
                await WaitUntilIdle(refresh);
            }
            Assert.Equal("Partial", refresh.Status().State);
            Assert.Contains("valid updates applied", refresh.Status().Phase);
            Assert.Equal("Partial (applied)", refresh.Status().Categories.Single(category => category.Category == "talk").State);
            Assert.Equal("Imported", refresh.Status().Categories.Single(category => category.Category == "sports").State);
            Assert.True(fixture.Category("talk").DiscoveryPartial);
            Assert.NotEqual(oldSports, fixture.Category("sports").Fingerprint);
            Assert.Equal(sportsId, fixture.Manager.Restrictions.Last());
            Assert.Equal(0, refresh.Status().CategoriesSkipped);
            Assert.Equal(stop == "complete" ? null : "talk", fixture.Store.Read().DirtyCategory);
        }

        [Fact]
        public async Task InterruptedScopedImportsRetainIndependentDebtsAcrossRestart()
        {
            using var fixture = new ExperimentalImportFixture();
            using (var refresh = fixture.Create(allowScoped: true))
            {
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);

                fixture.Version++;
                fixture.Manager.SkipDescendants = true;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);

                var choice = refresh.Start("sports");
                Assert.True(choice.RecoveryChoiceRequired);
                refresh.Start("sports", choice.RecoveryId, false);
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(new[] { "talk", "sports" }, fixture.Store.Read().RecoveryDebts.Select(debt => debt.Category));
                Assert.Equal(new[] { "talk", "sports" }, refresh.Status().RecoveryDebts.Select(debt => debt.Category));
                Assert.Equal(fixture.Category("sports").RootId, fixture.Manager.Restrictions.Last());
            }

            fixture.Manager.SkipDescendants = false;
            using (var restarted = fixture.Create(allowScoped: true))
            {
                var choice = restarted.Start("sports");
                Assert.True(choice.RecoveryChoiceRequired);
                restarted.Start("sports", choice.RecoveryId, false);
                await WaitUntilIdle(restarted);
                Assert.Equal("Completed", restarted.Status().State);
                Assert.Contains("outstanding recovery remains", restarted.Status().Phase);
                Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);

                restarted.Start("talk");
                await WaitUntilIdle(restarted);
                Assert.Equal("Completed", restarted.Status().State);
                Assert.Empty(fixture.Store.Read().RecoveryDebts);
                Assert.Null(fixture.Store.Read().DirtyCategory);
            }
        }

        [Fact]
        public async Task UnrelatedPartialRefreshCannotWidenAcrossAnOutstandingScopedDebt()
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.AllowPartialCatalogImport = true;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);

            fixture.Version++;
            fixture.Manager.SkipDescendants = true;
            refresh.Start("sports");
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal("sports", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
            fixture.Manager.SkipDescendants = false;
            fixture.BrokenTalk = true;
            var count = fixture.Manager.Restrictions.Count;
            var status = refresh.Start("talk");
            Assert.True(status.RecoveryChoiceRequired);
            refresh.Start("talk", status.RecoveryId, resumeFirst: false);
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Equal(count, fixture.Manager.Restrictions.Count);
            Assert.Equal("sports", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
        }

        [Fact]
        public async Task DisablingCategoryWithDebtPreservesCheckpointUntilSettingsAreRestored()
        {
            using var fixture = new ExperimentalImportFixture();
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            fixture.Version++;
            fixture.Manager.SkipDescendants = true;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
            var before = fixture.Store.Read();
            var fingerprint = before.Categories.Single(category => category.Category == "talk").Fingerprint;

            refresh.UpdateConfiguration(() => fixture.Config.EnableTalk = false);
            var retained = fixture.Store.Read();
            Assert.Equal(before.ConfigurationKey, retained.ConfigurationKey);
            Assert.Equal(fingerprint, retained.Categories.Single(category => category.Category == "talk").Fingerprint);
            var status = refresh.Status();
            Assert.True(status.RecoveryConfigurationMismatch);
            Assert.False(Assert.Single(status.RecoveryDebts).CategoryEnabled);
            Assert.Throws<InvalidOperationException>(() => refresh.Start("sports"));

            refresh.UpdateConfiguration(() => fixture.Config.EnableTalk = true);
            Assert.False(refresh.Status().RecoveryConfigurationMismatch);
            fixture.Manager.SkipDescendants = false;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Empty(fixture.Store.Read().RecoveryDebts);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FullRefreshPreservesLegacyUnknownScopeDebtAcrossRestart(bool unassociated)
        {
            using var fixture = new ExperimentalImportFixture();
            using (var baseline = fixture.Create(allowScoped: true))
            {
                baseline.Start();
                await WaitUntilIdle(baseline);
                Assert.Equal("Completed", baseline.Status().State);
            }

            var checkpoint = fixture.Store.Read();
            checkpoint.DirtyCategory = "talk";
            checkpoint.DirtyImportWasScoped = false;
            fixture.Store.Write(checkpoint);
            if (unassociated)
                fixture.Store.WriteRecovery(new TuneInRefreshRecovery
                {
                    ConfigurationKey = checkpoint.ConfigurationKey,
                    RequestedCategory = "sports",
                    Phase = "import",
                    Retries = 1
                });

            using (var refresh = fixture.Create(allowScoped: true))
            {
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Contains("outstanding recovery remains", refresh.Status().Phase);
                var debt = Assert.Single(fixture.Store.Read().RecoveryDebts);
                Assert.Equal("talk", debt.Category);
                Assert.False(debt.ImportWasScoped);
                Assert.Empty(debt.AffectedCategories);
                var legacyRecovery = fixture.Store.Read().UnassociatedLegacyRecovery;
                Assert.Equal(unassociated, legacyRecovery != null);
                if (unassociated)
                {
                    Assert.Equal("sports", legacyRecovery.RequestedCategory);
                    Assert.Equal("import", legacyRecovery.Phase);
                    Assert.Equal(1, legacyRecovery.Retries);
                }
            }

            using var restarted = fixture.Create(allowScoped: true);
            var status = restarted.Status();
            var retained = Assert.Single(status.RecoveryDebts);
            Assert.Equal("talk", retained.Category);
            Assert.False(retained.ImportWasScoped);
            Assert.Empty(retained.AffectedCategories);
            Assert.Equal(unassociated, status.HasUnassociatedRecovery);
            restarted.UpdateConfiguration(() => fixture.Config.EnableSports = false);
            Assert.True(restarted.Status().RecoveryConfigurationMismatch);
            Assert.Throws<InvalidOperationException>(() => restarted.Start("talk"));
            Assert.Equal(unassociated, fixture.Store.Read().UnassociatedLegacyRecovery != null);
            Assert.Single(fixture.Store.Read().RecoveryDebts);
            restarted.UpdateConfiguration(() => fixture.Config.EnableSports = true);
            Assert.False(restarted.Status().RecoveryConfigurationMismatch);
            Assert.Equal(unassociated, fixture.Store.Read().UnassociatedLegacyRecovery != null);
            Assert.Single(fixture.Store.Read().RecoveryDebts);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public async Task RefreshSupportsMoreThanFiveThousandPages(bool musicOnly, bool aboveOldLimit)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, EnableTalk = !musicOnly
            };
            config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            var folderCount = 5000 - (musicOnly ? 1 : 2) + (aboveOldLimit ? 1 : 0);
            var now = DateTime.UtcNow;
            var fetches = 0;
            var leaf = "<outline type='audio' guide_id='s1' text='Radio'/><!--" + new string('x', 1800) + "-->";
            var path = Path.Combine(Path.GetTempPath(), $"tunein-page-limit-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                fetches++;
                var rows = request.Parameters.TryGetValue("id", out var id) && id == "g2698"
                    ? string.Concat(Enumerable.Range(1, folderCount).Select(n =>
                        $"<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c{n}'/>"))
                    : leaf;
                return Task.FromResult(XDocument.Parse($"<opml><body>{rows}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        Assert.Equal(folderCount, ReadStagedTree(staged, token)["Music"].Length);
                        imports++;
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                refresh.Start(musicOnly ? "music" : null);
                await WaitUntilIdle(refresh, TimeSpan.FromSeconds(60));
                Assert.True(fetches == 5000 + (aboveOldLimit ? 1 : 0), $"Unexpected fetch count {fetches}. " +
                    (refresh.Status().State == "Error" ? refresh.GetFailureLog().Text : refresh.Status().State));
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, imports);
                Assert.Equal(folderCount + 2, store.Read().Categories.Single(category => category.Category == "music").Folders.Count);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Theory]
        [InlineData("music")]
        [InlineData("talk")]
        public async Task LongDiscoveryReusesPagesFetchedBeforeThePreviousTimeout(string category)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = category == "music", EnableTalk = category == "talk"
            };
            config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            var now = DateTime.UtcNow;
            var childFetches = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                request.Parameters.TryGetValue("id", out var id);
                var rows = id != "c1"
                    ? "<outline type='link' text='One' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                        + "<outline type='link' text='Two' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                    : "<outline type='audio' guide_id='s1' text='Radio'/>";
                if (id == "c1") childFetches++;
                return Task.FromResult(XDocument.Parse($"<opml><body>{rows}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-long-music-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) =>
                    {
                        if (childFetches == 1) now = now.AddMinutes(21);
                        return c.GetRefreshChannelItems(folder, session, strict, token);
                    },
                    (_, staged, __, token) =>
                    {
                        Assert.Equal(2, ReadStagedTree(staged, token)[TuneInBrowsing.CategoryName(category)].Length);
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                refresh.Start(category);
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, childFetches);
                Assert.Equal(1, refresh.Status().CacheHits);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task CatalogDeadlineCancelsAStalledResponseButNotPacerWaits()
        {
            var now = DateTime.UtcNow;
            var pacer = new TuneInRequestPacer(() => now, async (wait, token) =>
            {
                await Task.Delay(150, token);
                now += wait;
            });
            using var initial = await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                { StatusCode = (HttpStatusCode)429 }), 3, CancellationToken.None, catalogueRequest: true);
            var timings = new TuneInRefreshTimings();
            var sentAt = DateTime.MinValue;
            await Assert.ThrowsAsync<TuneInCatalogTimeoutException>(() => TuneInRequests.ReadCatalogAsync(pacer,
                async token =>
                {
                    sentAt = now;
                    Assert.Equal(1, Volatile.Read(ref timings.ActiveResponses));
                    Assert.False(token.IsCancellationRequested);
                    await Task.Delay(Timeout.Infinite, token);
                    return null;
                }, 3, CancellationToken.None, TimeSpan.FromMilliseconds(100), timings));
            Assert.True(sentAt != DateTime.MinValue);
            Assert.True(timings.Backoff > TimeSpan.Zero);
            Assert.Equal(0, Volatile.Read(ref timings.ActiveResponses));
            Assert.Null(timings.DescribeWait());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ParallelDiscoveryTimeoutStopsAndManualRefreshReusesCompletedSibling(bool responseDeadline)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var firstSlowRead = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slowReads = 0;
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                var id = request.Parameters.GetValueOrDefault("id") ?? "root";
                requests.Enqueue(id);
                if (id == "root")
                    return XDocument.Parse("<opml><body>"
                        + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/>"
                        + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c2'/></body></opml>");
                if (id == "c1")
                {
                    if (++slowReads == 1)
                    {
                        firstSlowRead.TrySetResult(true);
                        if (responseDeadline)
                        {
                            await Task.Delay(100, token);
                            throw new TuneInCatalogTimeoutException();
                        }
                        await Task.Delay(Timeout.Infinite, token);
                    }
                }
                else Assert.True(firstSlowRead.Task.IsCompleted);
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-parallel-retry-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        Assert.Equal(2, ReadStagedTree(staged, token)["Talk"].Length);
                        return Task.CompletedTask;
                    }, null, timeoutOverride: TimeSpan.FromSeconds(2));
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("TimedOut", refresh.Status().State);
                Assert.Equal(1, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(new[] { "root", "c1", "c2" }, requests);
                Assert.Null(refresh.Status().AutomaticRetry);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Null(store.ReadRecovery());
                Assert.Equal(2, refresh.Status().CacheHits);
                Assert.Equal(new[] { "root", "c1", "c2", "c1" }, requests);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DiscoveryDeadlineBeforeImportStopsWithoutRetry(bool cancel)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, AllowPartialCatalogImport = true
            };
            config.Music.Add(new CatalogSelection { Id = "g71", Enabled = true });
            TuneInRefresh runningRefresh = null;
            CancellationToken attemptToken = default;
            var delayed = false;
            var requests = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() =>
            {
                if (!delayed && runningRefresh?.Status().Categories.Single().StationCounts?.AvailableStations == 1)
                {
                    delayed = true;
                    if (cancel) runningRefresh.Cancel();
                    else Assert.True(attemptToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)));
                }
                return config;
            }, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body>"
                    + "<outline type='audio' guide_id='s1' text='Radio'/>"
                    + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1&amp;filter=bad%20value'/>"
                    + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-preimport-timeout-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        Assert.Single(ReadStagedTree(staged, token)["Music"]);
                        return Task.CompletedTask;
                    }, null, timeoutOverride: TimeSpan.FromSeconds(1),
                    countStations: (_, __, token) => { attemptToken = token; return 0; });
                runningRefresh = refresh;
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                Assert.True(delayed);
                Assert.Equal(1, requests);
                if (cancel)
                {
                    Assert.Equal("Cancelled", refresh.Status().State);
                    Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                    Assert.Equal(0, imports);
                    Assert.Null(store.Read());
                    return;
                }
                Assert.Equal("TimedOut", refresh.Status().State);
                Assert.Equal(1, refresh.Status().DiscoveryTimeouts);
                Assert.Null(refresh.Status().AutomaticRetry);
                Assert.Equal(0, refresh.Status().CacheHits);
                Assert.Equal(1, refresh.Status().SkippedBrowseLinks);
                Assert.Equal(0, imports);
                Assert.Null(store.Read());
                Assert.NotNull(store.ReadDiscovery(directory.Snapshot().DiscoveryKey, "music", DateTime.UtcNow, TimeSpan.FromHours(48)));
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Fact]
        public async Task ImportDeadlineStopsAfterOneAttemptAndReportsTheStoppedPhase()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var requests = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-timeout-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    async (_, staged, __, token) =>
                    {
                        imports++;
                        ReadStagedTree(staged, token);
                        await Task.Delay(Timeout.Infinite, token);
                    }, null, timeoutOverride: TimeSpan.FromSeconds(1));
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("TimedOut", refresh.Status().State);
                Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(1, refresh.Status().ImportTimeouts);
                Assert.Equal(1, requests);
                Assert.Equal(1, imports);
                Assert.Null(store.ReadRecovery());
                Assert.Null(refresh.Status().AutomaticRetry);
                Assert.True(refresh.Status().ImportMayHavePartiallyApplied);
                Assert.Equal("talk", store.Read().DirtyCategory);
                var report = refresh.GetFailureLog().Text;
                Assert.Contains("Stopped during: Importing", report);
                Assert.Contains("Import timeouts: 1 (no automatic timeout retries)", report);
                Assert.Contains("Import may have partially applied: True", report);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Theory]
        [InlineData("complete")]
        [InlineData("cancel")]
        [InlineData("deadline")]
        [InlineData("timeout")]
        [InlineData("invalid data")]
        public async Task TerminalImportDoesNotRecoverAutomaticallyAfterRestart(string stop)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var requests = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-terminal-restart-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh runningRefresh = null;
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                async (_, staged, __, token) =>
                {
                    imports++;
                    Assert.NotNull(store.ReadRecovery());
                    ReadStagedTree(staged, token);
                    if (stop == "cancel")
                    {
                        runningRefresh.Cancel();
                        token.ThrowIfCancellationRequested();
                    }
                    if (stop == "deadline") await Task.Delay(Timeout.Infinite, token);
                    if (stop == "timeout") throw new TimeoutException("Emby import timed out.");
                    if (stop == "invalid data") throw new InvalidDataException("Invalid import state.");
                }, null, timeoutOverride: TimeSpan.FromSeconds(1));
            try
            {
                using (var refresh = Create())
                {
                    runningRefresh = refresh;
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal(stop == "complete" ? "Completed" : stop == "cancel" ? "Cancelled"
                        : stop == "invalid data" ? "Error" : "TimedOut", refresh.Status().State);
                    Assert.Null(store.ReadRecovery());
                    Assert.Equal(1, imports);
                }
                using var restarted = Create();
                restarted.CheckSchedules();
                await WaitUntilIdle(restarted);
                Assert.Equal(1, requests);
                Assert.Equal(1, imports);
                Assert.Null(store.ReadRecovery());
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task ServerShutdownDuringImportRecoversOriginalCompleteRequest()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var requests = 0;
            var imports = 0;
            var importing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-restart-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (c, staged, _, token) => c.ImportAsync(staged, token, async () =>
                {
                    imports++;
                    Assert.Equal(new[] { "Talk", "Sports" }, ReadStagedTree(staged, token).Keys);
                    if (imports == 1)
                    {
                        importing.SetResult(true);
                        await Task.Delay(Timeout.Infinite, token);
                    }
                }), null);
            try
            {
                using (var refresh = Create())
                {
                    refresh.Start();
                    await importing.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    refresh.Dispose();
                }
                var interrupted = store.ReadRecovery();
                Assert.NotNull(interrupted);
                Assert.Null(interrupted.RequestedCategory);
                Assert.Equal("import", interrupted.Phase);
                Assert.NotNull(store.Read().DirtyCategory);
                using var restarted = Create();
                restarted.CheckSchedules();
                await WaitUntilIdle(restarted);
                Assert.Equal(1, imports);
                Assert.Equal(2, requests);
                Assert.NotNull(store.Read().DirtyCategory);
                restarted.Start();
                await WaitUntilIdle(restarted);
                Assert.Equal("Completed", restarted.Status().State);
                Assert.Equal(2, imports);
                Assert.Equal(4, requests);
                Assert.Null(store.ReadRecovery());
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(2, store.Read().Categories.Count);
            }
            finally
            {
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Theory]
        [InlineData("discovery", 0, false)]
        [InlineData("import", 1, true)]
        [InlineData("discovery", 3, true)]
        public async Task InterruptedFirstRefreshRequiresManualRequestEvenWhenScheduleIsDue(string phase, int retries, bool scheduled)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                RefreshSchedules = new List<CategoryRefreshSchedule>
                {
                    new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 }
                }
            };
            var now = DateTime.UtcNow;
            var imports = 0;
            var requests = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-startup-recovery-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = directory.Snapshot().Key,
                RequestedCategory = "talk", Phase = phase, Retries = retries
            });
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        Assert.Equal(retries < 3 ? retries + 1 : 0, store.ReadRecovery().Retries);
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                refresh.CheckSchedules();
                await WaitUntilIdle(refresh);
                now = now.AddHours(6).AddSeconds(-1);
                refresh.CheckSchedules();
                Assert.Equal(0, imports);
                Assert.Equal(0, requests);
                Assert.Equal("NeverRun", refresh.Status().State);
                Assert.Equal(retries, store.ReadRecovery().Retries);
                if (scheduled)
                {
                    now = now.AddSeconds(1);
                    refresh.CheckSchedules();
                    Assert.Equal(0, requests);
                    Assert.Equal(0, imports);
                    Assert.Equal("NeverRun", refresh.Status().State);
                }
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, imports);
                Assert.Equal(1, requests);
                Assert.Null(store.ReadRecovery());
            }
            finally
            {
                store.Clear();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task RepeatedImportFolderRequestsDoNotAdvanceProgressOrHideStalls()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var now = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Utc);
            var directory = new TuneInDirectory(() => config, (_, __) =>
                Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-progress-{Guid.NewGuid():N}.xml");
            TuneInRefresh runningRefresh = null;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        now = now.AddMinutes(1);
                        var root = Assert.Single(staged.Read(null, token).Items);
                        var firstProgress = runningRefresh.Status().LastProgressUtc;
                        Assert.Equal(now, firstProgress);
                        Assert.Equal(1, runningRefresh.Status().ImportFoldersServed);

                        now = now.AddMinutes(1);
                        Assert.Equal(root.Id, Assert.Single(staged.Read(string.Empty, token).Items).Id);
                        var repeated = runningRefresh.Status();
                        Assert.Equal(firstProgress, repeated.LastProgressUtc);
                        Assert.Equal(1, repeated.ImportFoldersServed);
                        Assert.NotNull(new TuneInImportStallDiagnostics().TryCreate(now, repeated.LastProgressUtc,
                            repeated.ImportFoldersTotal, repeated.ImportFoldersServed, false));

                        now = now.AddMinutes(1);
                        var station = Assert.Single(staged.Read(root.Id, token).Items);
                        var nextProgress = runningRefresh.Status().LastProgressUtc;
                        Assert.Equal(now, nextProgress);
                        Assert.Equal(2, runningRefresh.Status().ImportFoldersServed);
                        now = now.AddMinutes(1);
                        Assert.Equal(station.Id, Assert.Single(staged.Read(root.Id, token).Items).Id);
                        Assert.Equal(nextProgress, runningRefresh.Status().LastProgressUtc);
                        Assert.Equal(2, runningRefresh.Status().ImportFoldersServed);
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                runningRefresh = refresh;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task ImportGetsAFreshDeadlineInsteadOfDiscoveryTimeRemaining()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var requests = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() => config, async (_, token) =>
            {
                requests++;
                await Task.Delay(1300, token);
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-separate-deadlines-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    async (_, staged, __, token) =>
                    {
                        imports++;
                        await Task.Delay(1300, token);
                        ReadStagedTree(staged, token);
                    }, null, timeoutOverride: TimeSpan.FromSeconds(2));
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(0, refresh.Status().ImportTimeouts);
                Assert.Equal(1, requests);
                Assert.Equal(1, imports);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ImportInterruptionDrainsThenReplaysCompleteTreeAndPreservesPartialStatus(bool partial)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true, EnableTalk = true,
                AllowPartialCatalogImport = true
            };
            config.Music.Add(new CatalogSelection { Id = "g71", Enabled = true });
            var changed = false;
            var requests = new List<string>();
            var imports = 0;
            var retryImports = 0;
            var drained = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDrain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            TuneInStagedImport timedOutTree = null;
            TuneInRefresh runningRefresh = null;
            string[] savedTalk = null;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var scope = request.Parameters.GetValueOrDefault("id") ?? request.Parameters["c"];
                requests.Add(scope);
                var malformed = changed && partial && scope == "g71"
                    ? "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1&amp;filter=bad%20value'/>" : "";
                return Task.FromResult(XDocument.Parse("<opml><body>"
                    + $"<outline type='audio' guide_id='s1' text='{(changed ? "Changed" : "Original")}'/>"
                    + malformed + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-replay-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (c, staged, _, token) => c.ImportAsync(staged, token, async () =>
                    {
                        imports++;
                        if (changed)
                        {
                            retryImports++;
                            Assert.Equal(0, runningRefresh.Status().ImportFoldersServed);
                            if (retryImports == 2)
                            {
                                Assert.NotSame(timedOutTree, staged);
                                Assert.Equal(1, runningRefresh.Status().AutomaticRetry);
                                Assert.Equal(3, runningRefresh.Status().AutomaticRetryLimit);
                                Assert.Equal("import", runningRefresh.Status().AutomaticRetryPhase);
                            }
                        }
                        var tree = ReadStagedTree(staged, token);
                        Assert.Equal(new[] { "Music", "Talk" }, tree.Keys);
                        if (!changed) savedTalk = tree["Talk"];
                        else Assert.Equal(savedTalk, tree["Talk"]);
                        if (changed && retryImports == 1)
                        {
                            timedOutTree = staged;
                            try { throw new OperationCanceledException("Emby interrupted the import without cancelling the refresh."); }
                            catch (OperationCanceledException)
                            {
                                drained.TrySetResult(true);
                                await releaseDrain.Task;
                                throw;
                            }
                        }
                    }), null, timeoutOverride: TimeSpan.FromSeconds(5),
                    countStations: (_, __, ___) => 0);
                runningRefresh = refresh;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var savedMusic = store.Read().Categories.Single(category => category.Category == "music").Fingerprint;
                requests.Clear();
                changed = true;
                refresh.Start("music");
                try
                {
                    await drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(refresh.Status().Busy);
                    Assert.Equal(1, retryImports);
                    Assert.Equal("Importing", refresh.Status().Phase);
                    Assert.Null(refresh.Status().AutomaticRetry);
                    var pending = store.Read();
                    Assert.Equal("music", pending.DirtyCategory);
                    Assert.Equal(savedMusic, pending.Categories.Single(category => category.Category == "music").Fingerprint);
                }
                finally { releaseDrain.TrySetResult(true); }
                await WaitUntilIdle(refresh);
                Assert.Equal(partial ? "Partial" : "Completed", refresh.Status().State);
                Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(0, refresh.Status().ImportTimeouts);
                Assert.Equal(3, imports);
                Assert.Equal(new[] { "g71" }, requests);
                Assert.False(refresh.Status().ImportMayHavePartiallyApplied);
                Assert.True(refresh.Status().ReportAvailable);
                Assert.Equal(partial ? 1 : 0, refresh.Status().SkippedBrowseLinks);
                Assert.Contains("Automatic interruption retries: 1", refresh.GetFailureLog().Text);
                var saved = store.Read();
                Assert.Null(saved.DirtyCategory);
                Assert.Equal(partial, saved.Categories.Single(category => category.Category == "music").DiscoveryPartial);
                Assert.False(saved.Categories.Single(category => category.Category == "talk").DiscoveryPartial);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Theory]
        [InlineData("cancel")]
        [InlineData("scope changed")]
        [InlineData("fault after deadline")]
        public async Task ImportTimeoutRecoveryDoesNotOverrideCancellationScopeChangesOrFaults(string stop)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var imports = 0;
            var requests = 0;
            TuneInRefresh runningRefresh = null;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                requests++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-import-stop-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (c, staged, _, token) => c.ImportAsync(staged, token, async () =>
                    {
                        imports++;
                        ReadStagedTree(staged, token);
                        try { await Task.Delay(Timeout.Infinite, token); }
                        catch (OperationCanceledException)
                        {
                            if (stop == "cancel")
                            {
                                runningRefresh.Start();
                                runningRefresh.Cancel();
                            }
                            else if (stop == "scope changed") config.EnableTalk = false;
                            else throw new IOException("Import failed independently of cancellation.");
                            throw;
                        }
                    }), null, timeoutOverride: TimeSpan.FromSeconds(1));
                runningRefresh = refresh;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(stop == "fault after deadline" ? "Error" : "Cancelled", refresh.Status().State);
                Assert.Equal(1, imports);
                Assert.Equal(1, requests);
                Assert.Empty(refresh.Status().QueuedRequests);
                Assert.Equal("talk", store.Read().DirtyCategory);
                Assert.True(refresh.Status().ImportMayHavePartiallyApplied);
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Fact]
        public async Task DiscoveryCheckpointsAfterThreeThousandStationRowsWithoutWaitingFiveMinutes()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, MaxStationCount = null };
            var now = DateTime.UtcNow;
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                if (request.Parameters.ContainsKey("id"))
                {
                    entered.TrySetResult(true);
                    await release.Task.WaitAsync(token);
                    return XDocument.Parse("<opml><body/></opml>");
                }
                var stations = string.Concat(Enumerable.Range(1, 3000)
                    .Select(n => $"<outline type='audio' guide_id='s{n}' text='Radio {n}'/>"));
                return XDocument.Parse("<opml><body>" + stations
                    + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-station-checkpoint-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; },
                    null, clock: () => now, countStations: (_, __, ___) => 0);
                refresh.Start("talk");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(now, refresh.Status().DiscoveryCheckpointUtc);
                Assert.NotNull(store.ReadDiscovery(directory.Snapshot().DiscoveryKey, "talk", now, TimeSpan.FromHours(48)));
                release.TrySetResult(true);
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
            }
            finally
            {
                release.TrySetResult(true);
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task DiscoveryStartsFourIndependentSiblingFolders()
        {
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(1), () => DateTime.UtcNow);
            var started = 0;
            var allStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var root = new ChannelItemInfo { Id = "root" };
            var discovery = TuneInStagedImport.DiscoverAsync(channel, root, session, CancellationToken.None,
                async (id, _, __, token) =>
                {
                    if (id == "root")
                        return new ChannelItemResult
                        {
                            Items = Enumerable.Range(1, 4).Select(n => new ChannelItemInfo
                            { Id = "child" + n, Type = ChannelItemType.Folder }).ToList()
                        };
                    if (Interlocked.Increment(ref started) == 4) allStarted.TrySetResult(true);
                    await release.Task.WaitAsync(token);
                    return new ChannelItemResult { Items = new List<ChannelItemInfo>() };
                }, null, null, (_, __) => false);
            try { await allStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { release.TrySetResult(true); }
            var result = await discovery.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(5, result.Count);
        }

        [Fact]
        public async Task RecentSuccessfulCategoryPagesAreReusedOnlyAcrossCategoriesAndExpire()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var now = DateTime.UtcNow;
            var fetches = 0;
            var incomplete = false;
            var request = new DirectoryRequest();
            request.Parameters["id"] = "c1";
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-recent-pages-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    async (_, __, session, ___, token) =>
                    {
                        await session.FetchAsync(request, () =>
                        {
                            fetches++;
                            return Task.FromResult(XDocument.Parse("<opml><body/></opml>"));
                        }, token);
                        if (incomplete)
                            Assert.True(session.TrySkipCatalogLink("talk", "invalid catalog link", request,
                                "https://opml.radiotime.com/Browse.ashx?filter=invalid"));
                        return new ChannelItemResult { Items = new List<ChannelItemInfo>() };
                    },
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; },
                    null, clock: () => now, countStations: (_, __, ___) => 0);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(1, fetches);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(2, fetches);
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(2, fetches);
                Assert.Equal(1, refresh.Status().CacheHits);
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal(3, fetches);
                now = now.AddMinutes(10);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal(4, fetches);
                incomplete = true;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Partial", refresh.Status().State);
                Assert.Equal(5, fetches);
                incomplete = false;
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(6, fetches);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
                store.ClearRecovery();
            }
        }

        [Fact]
        public async Task IncreasingCatalogLimitWakesQueuedRequests()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var limit = 1;
            var pacer = new TuneInRequestPacer(() => now, (duration, _) =>
            {
                now += duration;
                return Task.CompletedTask;
            }, () => limit);
            var timings = new TuneInRefreshTimings();
            var first = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var one = pacer.SendAsync(() => first.Task, 1, CancellationToken.None, true, timings);
            var two = pacer.SendAsync(() =>
            {
                started.TrySetResult(true);
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 1, CancellationToken.None, true, timings);
            Assert.False(started.Task.IsCompleted);
            limit = 2;
            pacer.ConfigurationChanged();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using (await two) { }
            first.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using (await one) { }
        }

        [Fact]
        public async Task ConfiguredParallelLimitStaggersStartsAndAppliesAfterRateLimitRecovery()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var limit = 2;
            var pacer = new TuneInRequestPacer(() => now, (duration, _) =>
            {
                now += duration;
                return Task.CompletedTask;
            }, () => limit);
            var timings = new TuneInRefreshTimings();
            using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                { StatusCode = (HttpStatusCode)429 }), 3, CancellationToken.None, true, timings)) { }
            for (var i = 0; i < 20; i++)
                using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                    { StatusCode = HttpStatusCode.OK }), 3, CancellationToken.None, true, timings)) { }

            var first = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
            var one = pacer.SendAsync(() => first.Task, 3, CancellationToken.None, true, timings);
            var firstStart = now;
            var two = pacer.SendAsync(() => second.Task, 3, CancellationToken.None, true, timings);
            Assert.True(now >= firstStart.AddSeconds(3));
            var third = pacer.SendAsync(() =>
            {
                started.TrySetResult(now);
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 3, CancellationToken.None, true, timings);
            Assert.False(started.Task.IsCompleted);
            limit = 1;
            first.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using (await one) { }
            Assert.False(started.Task.IsCompleted);
            second.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using (await two) { }
            Assert.True(await started.Task.WaitAsync(TimeSpan.FromSeconds(5)) >= firstStart.AddSeconds(6));
            using (await third) { }
        }

        [Fact]
        public async Task ParallelRequestsKeepGlobalSpacingAndDrainAfterRateLimit()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var start = now;
            var pacer = new TuneInRequestPacer(() => now, (duration, _) =>
            {
                now += duration;
                return Task.CompletedTask;
            }, () => 4);
            var timings = new TuneInRefreshTimings(TimeSpan.FromSeconds(75));
            var first = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var third = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fourth = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fifthStarted = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
            var one = pacer.SendAsync(() => first.Task, 3, CancellationToken.None, true, timings);
            var two = pacer.SendAsync(() => second.Task, 3, CancellationToken.None, true, timings);
            Assert.Equal(start.AddSeconds(3), now);
            var three = pacer.SendAsync(() => third.Task, 3, CancellationToken.None, true, timings);
            var four = pacer.SendAsync(() => fourth.Task, 3, CancellationToken.None, true, timings);
            Assert.Equal(start.AddSeconds(9), now);
            var five = pacer.SendAsync(() =>
            {
                fifthStarted.SetResult(now);
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 3, CancellationToken.None, true, timings);
            var six = pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                { StatusCode = HttpStatusCode.OK }), 3, CancellationToken.None, true, timings);
            Assert.False(fifthStarted.Task.IsCompleted);
            second.SetResult(new HttpResponseInfo
            {
                StatusCode = (HttpStatusCode)429,
                Headers = new Dictionary<string, string> { ["Retry-After"] = "75" }
            });
            using var limited = await two;
            Assert.False(fifthStarted.Task.IsCompleted);
            first.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using var initial = await one;
            third.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            fourth.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using var thirdResponse = await three;
            using var fourthResponse = await four;
            Assert.Equal(start.AddSeconds(84), await fifthStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            using var recovered = await five;
            using var alsoRecovered = await six;
            Assert.Equal(TimeSpan.FromSeconds(75), timings.RateLimitWait);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        public async Task InvalidCatalogConcurrencyStopsRefresh(int value)
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.MaximumSimultaneousCatalogRequests = value;
            using var refresh = fixture.Create(allowScoped: true);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Error", refresh.Status().State);
            Assert.Contains("maximum simultaneous catalog requests", refresh.Status().Phase);
            Assert.Equal(0, fixture.Fetches);
            Assert.Equal(value, fixture.Config.MaximumSimultaneousCatalogRequests);
        }

        [Fact]
        public async Task DiscoveryStopsAfterThreeInterruptionRetriesAndLeavesExistingLibraryUntouched()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var block = false;
            var attempts = 0;
            var activeRetries = new List<(int? Number, int? Limit)>();
            TuneInRefresh runningRefresh = null;
            var directory = new TuneInDirectory(() => config, async (_, token) =>
            {
                if (block)
                {
                    attempts++;
                    var active = runningRefresh.Status();
                    activeRetries.Add((active.AutomaticRetry, active.AutomaticRetryLimit));
                    await Task.Yield();
                    throw new IOException("Provider connection interrupted.");
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-discovery-timeout-{Guid.NewGuid():N}.xml");
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        ReadStagedTree(staged, token);
                        imports++;
                        return Task.CompletedTask;
                    }, null, timeoutOverride: TimeSpan.FromSeconds(1));
                runningRefresh = refresh;
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                var checkpoint = File.ReadAllText(path);

                block = true;
                refresh.Start("talk");
                await WaitUntilIdle(refresh, TimeSpan.FromSeconds(30));
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                Assert.Equal(4, attempts);
                Assert.Equal((null, null), activeRetries[0]);
                Assert.Equal(Enumerable.Range(1, 3).Select(n => ((int?)n, (int?)3)), activeRetries.Skip(1));
                Assert.Null(refresh.Status().AutomaticRetry);
                Assert.Contains("interruption retry limit reached", refresh.Status().Phase);
                Assert.Null(refresh.Status().DiscoveryCheckpointUtc);
                Assert.Equal(1, imports);
                Assert.Equal(checkpoint, File.ReadAllText(path));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false, true, 12, 47)]
        [InlineData(true, true, 12, 47)]
        [InlineData(false, false, 12, 47)]
        [InlineData(true, true, 48, 70)]
        public async Task DiscoveryReusesCheckpointOnTimeoutOrRestart(bool restart, bool periodic, int deadlineHours, int resumeHours)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                DiscoveryDeadlineHours = deadlineHours };
            var now = DateTime.UtcNow;
            var initial = now;
            var blocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var requests = new List<string>();
            var childAttempts = 0;
            var imports = 0;
            var path = Path.Combine(Path.GetTempPath(), $"tunein-discovery-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                var id = request.Parameters.GetValueOrDefault("id");
                requests.Add(id ?? "talk");
                if (id == null)
                {
                    now = initial.AddMinutes(4);
                    return XDocument.Parse("<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>");
                }
                if (id == "c1")
                {
                    Assert.False(File.Exists(path + ".discovery"));
                    now = initial.AddMinutes(periodic ? 5 : 4);
                    return XDocument.Parse("<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c2'/></body></opml>");
                }
                if (++childAttempts == 1)
                {
                    Assert.Equal(periodic, File.Exists(path + ".discovery"));
                    Assert.False(File.Exists(path));
                    blocked.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, token);
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            TuneInRefresh NewRefresh() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) =>
                {
                    Assert.Single(ReadStagedTree(staged, token)["Talk"]);
                    imports++;
                    return Task.CompletedTask;
                }, null, clock: () => now, timeoutOverride: TimeSpan.FromSeconds(2));
            try
            {
                using (var refresh = NewRefresh())
                {
                    refresh.Start("talk");
                    await blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(periodic ? initial.AddMinutes(5) : (DateTime?)null, refresh.Status().DiscoveryCheckpointUtc);
                    var key = directory.Snapshot().DiscoveryKey;
                    Assert.Equal(periodic, store.ReadDiscovery(key, "talk", now, TimeSpan.FromHours(48)) != null);
                    Assert.Null(store.ReadDiscovery(key, null, now, TimeSpan.FromHours(48)));
                    Assert.Null(store.ReadDiscovery(new string('0', 64), "talk", now, TimeSpan.FromHours(48)));
                    Assert.Null(store.ReadDiscovery(key, "talk", initial.AddHours(48), TimeSpan.FromHours(48)));
                    if (restart) refresh.Dispose();
                    await WaitUntilIdle(refresh);
                    if (restart)
                    {
                        Assert.Equal("Cancelled", refresh.Status().State);
                        Assert.Equal(0, imports);
                    }
                    else
                    {
                        Assert.Equal("TimedOut", refresh.Status().State);
                        Assert.Equal(1, refresh.Status().DiscoveryTimeouts);
                        Assert.Contains("1 discovery timeout", refresh.Status().Phase);
                        Assert.Equal(0, imports);
                        Assert.Null(refresh.Status().AutomaticRetry);
                    }
                }
                now = initial.AddHours(resumeHours);
                using (var refresh = NewRefresh())
                {
                    refresh.CheckSchedules();
                    Assert.False(refresh.Status().Busy);
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.True(refresh.Status().Resumed);
                    Assert.Equal(0, refresh.Status().DiscoveryTimeouts);
                }
                Assert.Equal(new[] { "talk", "c1", "c2", "c2" }, requests);
                Assert.Equal(1, imports);
                Assert.True(File.Exists(path));
                Assert.False(File.Exists(path + ".discovery"));
            }
            finally
            {
                File.Delete(path);
                store.ClearDiscovery();
            }
        }

        [Theory]
        [InlineData(true, true, 5)]
        [InlineData(false, true, 5)]
        [InlineData(true, false, 5)]
        [InlineData(true, true, 50)]
        [InlineData(false, true, 50)]
        public async Task FolderAndPaginationTransitionsConsumeConfiguredDepthAndLimitedResultsImport(bool music, bool paginate, int depth)
        {
            var category = music ? "music" : "talk";
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = music, EnableTalk = !music,
                TraversalDepthLimit = depth
            };
            const string genre = "g71";
            const string canonical = "c100002515";
            config.Music.Add(new CatalogSelection { Id = genre, Enabled = true });
            var fetches = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var index = ++fetches;
                var id = request.Parameters.GetValueOrDefault("id");
                var nextId = paginate ? (id == genre ? canonical : id) : "c" + index;
                var scope = nextId == null ? "c=talk" : "id=" + nextId;
                var page = paginate ? $"&amp;offset={index}&amp;filter=s" : "";
                var key = paginate ? "nextStations" : "child";
                var row = index < 12
                    ? $"<outline type='link' key='{key}' text='More' URL='https://opml.radiotime.com/Browse.ashx?{scope}{page}'/>"
                    : "<outline type='audio' guide_id='s1' text='Radio'/>";
                return Task.FromResult(XDocument.Parse($"<opml><body>{row}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-depth-{Guid.NewGuid():N}.xml");
            var imports = 0;
            try
            {
                var store = new TuneInRefreshStore(path);
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        var stations = ReadStagedTree(staged, token, staged.ImportRefreshLevel)[TuneInBrowsing.CategoryName(category)];
                        if (depth == 5) Assert.Empty(stations);
                        else Assert.Single(stations);
                        staged.Verify();
                        imports++;
                        return Task.CompletedTask;
                    }, null);
                refresh.Start(category);
                await WaitUntilIdle(refresh);
                Assert.Equal(depth == 5 ? "Limited" : "Completed", refresh.Status().State);
                Assert.Equal(1, imports);
                Assert.Equal(depth == 5 ? music ? 5 : 6 : 12, fetches);
                if (depth == 5) Assert.Contains("depth limit 5", new TuneInRefreshStore(path).Read().Categories.Single().DiscoveryLimitReason);
                var limitReason = refresh.Status().Categories.Single(item => item.Category == category).LimitReason;
                if (depth == 5) Assert.Contains("depth limit 5", limitReason);
                else Assert.Null(limitReason);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task UnexpectedPaginationJumpIsSkippedAndImportsPartialResults()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = true };
            config.Music.Add(new CatalogSelection { Id = "g71", Enabled = true });
            var fetches = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                fetches++;
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/>"
                    + "<outline type='link' key='nextStations' text='More' URL='https://opml.radiotime.com/Browse.ashx?offset=26&amp;id=c999&amp;filter=s'/>"
                    + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-jump-{Guid.NewGuid():N}.xml");
            var imported = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imported = ReadStagedTree(staged, token, staged.ImportRefreshLevel)[TuneInBrowsing.CategoryName("music")].Count();
                        staged.Verify();
                        return Task.CompletedTask;
                    }, null);
                refresh.Start("music");
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.Equal(1, status.SkippedBrowseLinks);
                Assert.Contains("g71 to c999", status.SkippedBrowseLinkDetails);
                Assert.Equal(1, imported);
                Assert.Equal(1, fetches);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData("music", "none")]
        [InlineData("music", "saved")]
        [InlineData("music", "dirty")]
        [InlineData("music", "rebuild")]
        [InlineData("talk", "none")]
        [InlineData("talk", "saved")]
        public async Task PartialImportExcludesInvalidStationUrlsAndRetainsAvailableSavedStations(string category, string baseline)
        {
            var withBaseline = baseline != "none";
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableMusic = category == "music",
                EnableTalk = category == "talk", AllowPartialCatalogImport = true
            };
            if (category == "music") config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            var mode = 0;
            var imports = new List<string[]>();
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                var host = mode == 2 ? "example.invalid" : "opml.radiotime.com";
                var fragment = mode == 0 ? "" : "#not-for-diagnostics";
                var rows = $"<outline type='audio' text='Saved' URL='https://{host}/Tune.ashx?id=s1{fragment}'/>"
                    + $"<outline type='audio' guide_id='s2' text='{(mode == 0 ? "Original" : "Updated")}'/>"
                    + (mode == 0 ? "" : "<outline type='audio' guide_id='s3' text='New'/>");
                return Task.FromResult(XDocument.Parse($"<opml><body>{rows}</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-audio-fragment-{Guid.NewGuid():N}.xml");
            try
            {
                var store = new TuneInRefreshStore(path);
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token, names: true)[TuneInBrowsing.CategoryName(category)]
                            .OrderBy(name => name, StringComparer.Ordinal).ToArray());
                        return Task.CompletedTask;
                    }, null);
                if (withBaseline)
                {
                    refresh.Start(category);
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Equal(new[] { "Original", "Saved" }, Assert.Single(imports));
                    var checkpoint = store.Read();
                    if (baseline == "dirty") checkpoint.DirtyCategory = category;
                    if (baseline == "rebuild") checkpoint.ChannelImportVersion = 0;
                    store.Write(checkpoint);
                }

                mode = 1;
                refresh.Start(category);
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.Contains("valid updates applied", status.Phase);
                Assert.Equal(1, status.SkippedBrowseLinks);
                Assert.Contains("station URL: Invalid catalog fragment", status.SkippedBrowseLinkDetails);
                Assert.DoesNotContain("not-for-diagnostics", status.SkippedBrowseLinkDetails);
                Assert.Equal(withBaseline ? 2 : 1, imports.Count);
                Assert.Equal(withBaseline ? new[] { "New", "Saved", "Updated" } : new[] { "New", "Updated" },
                    imports.Last());
                var partialCheckpoint = store.Read();
                Assert.True(Assert.Single(partialCheckpoint.Categories).DiscoveryPartial);
                Assert.All(partialCheckpoint.Categories.SelectMany(saved => saved.Folders).SelectMany(folder => folder.Items),
                    item => Assert.False(item.ForceUpdate));
                Assert.Equal(baseline == "dirty" ? category : null, partialCheckpoint.DirtyCategory);
                var checkpointBeforeFailure = File.ReadAllText(path);

                mode = 2;
                refresh.Start(category);
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Contains("Untrusted TuneIn catalog link", refresh.GetFailureLog().Text);
                Assert.Equal(withBaseline ? 2 : 1, imports.Count);
                Assert.Equal(checkpointBeforeFailure, File.ReadAllText(path));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData("talk", "untrusted", "Error", "InvalidDataException")]
        [InlineData("talk", "transport", "Error", "IOException")]
        [InlineData("talk", "cancelled", "Cancelled", "Cancelled")]
        [InlineData("music", "untrusted", "Error", "InvalidDataException")]
        [InlineData("music", "transport", "Error", "IOException")]
        [InlineData("music", "cancelled", "Cancelled", "Cancelled")]
        public async Task UnrecoverableDiscoveryDoesNotBecomePartialAfterARejectedLink(
            string category, string failure, string state, string errorCode)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true,
                EnableTalk = category == "talk", EnableMusic = category == "music", AllowPartialCatalogImport = true
            };
            if (category == "music") config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            TuneInRefresh runningRefresh = null;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                if (request.Parameters.TryGetValue("id", out var id) && id != "g2698")
                {
                    if (failure == "transport") throw new IOException("Provider connection failed.");
                    if (failure == "cancelled")
                    {
                        runningRefresh.Cancel();
                        token.ThrowIfCancellationRequested();
                    }
                    throw new InvalidOperationException("The refused destination must not be fetched.");
                }
                var next = failure == "untrusted"
                    ? "<outline type='link' URL='https://example.invalid/Browse.ashx?id=c124'/>"
                    : failure == "pagination"
                        ? "<outline type='link' key='next' URL='https://opml.radiotime.com/Browse.ashx?id=c124&amp;offset=1'/>"
                        : "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c124'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>"
                    + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c123&amp;filter=invalid%2Ffilter'/>"
                    + next + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-fatal-{Guid.NewGuid():N}.xml");
            var imports = 0;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => { imports++; return Task.CompletedTask; }, null);
                runningRefresh = refresh;
                refresh.Start();
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal(state, status.State);
                Assert.Equal(errorCode, status.ErrorCode);
                Assert.Equal(1, status.SkippedBrowseLinks);
                Assert.Equal(0, imports);
                Assert.False(File.Exists(path));
                if (state == "Error")
                    Assert.Contains("Skipped malformed catalog links: 1. By reason: 1 x "
                        + TuneInBrowsing.CategoryName(category) + ": Invalid catalog link parameter: filter",
                        refresh.GetFailureLog().Text);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task DoesNotImportOrWriteDirtyStateWhenDiscoveryFetchesNothing()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var channel = new TuneInChannel(directory);
            var imports = 0;
            var path = Path.Combine(AppContext.BaseDirectory, $"refresh-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (_, __, ___, ____, _____) => Task.FromResult(new ChannelItemResult
                    { Items = new System.Collections.Generic.List<ChannelItemInfo>() }),
                    (_, __, ___, ____) =>
                    {
                        Interlocked.Increment(ref imports);
                        return Task.CompletedTask;
                    }, null);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.False(refresh.Status().ImportMayHavePartiallyApplied);
                Assert.Equal(0, imports);
                Assert.False(File.Exists(path));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task MissingDiscoveryCountsUseDistinctInventoryAndAreUnavailableForPartialResults()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                AllowPartialCatalogImport = true
            };
            var partial = false;
            var includeMissing = true;
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(XDocument.Parse(
                "<opml><body><outline type='audio' guide_id='s1' text='Radio'/>"
                + (partial ? "<outline type='link' text='Skipped' URL='https://opml.radiotime.com/Browse.ashx?id=c123&amp;filter=bad%2Ffilter'/>" : "")
                + "</body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-missing-{Guid.NewGuid():N}.xml");
            try
            {
                var store = new TuneInRefreshStore(path);
                using (var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null,
                    stationIds: (_, __, ___) => new HashSet<string>(
                        includeMissing ? new[] { "s1", "s2", "s2" } : new[] { "s1" }, StringComparer.Ordinal)))
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    var counts = Assert.Single(refresh.Status().Categories).StationCounts;
                    Assert.Equal(2, counts.EmbyStations);
                    Assert.Equal(1, counts.NotInLatestDiscovery);
                    includeMissing = false;
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal(0, Assert.Single(refresh.Status().Categories).StationCounts.NotInLatestDiscovery);
                }
                using (var restored = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null,
                    stationIds: (_, __, ___) => new HashSet<string>(new[] { "s1", "s2" }, StringComparer.Ordinal)))
                {
                    Assert.Equal(0, Assert.Single(restored.Status().Categories).StationCounts.NotInLatestDiscovery);
                    partial = true;
                    restored.Start("talk");
                    await WaitUntilIdle(restored);
                    var counts = Assert.Single(restored.Status().Categories).StationCounts;
                    Assert.True(counts.AvailablePartial);
                    Assert.Null(counts.NotInLatestDiscovery);
                }
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StationCountsDistinguishDiscoveryFromEmbyAndPersistOnlyAppliedSnapshots(bool allowPartial)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                AllowPartialCatalogImport = allowPartial
            };
            var skip = false;
            var inventoryReads = 0;
            var inventoryCount = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var rows = request.Parameters.ContainsKey("id")
                    ? "<outline type='audio' guide_id='s2' text='Saved station'/>"
                    : "<outline type='audio' guide_id='s1' text='First listing'/>"
                        + "<outline type='audio' guide_id='s1' text='Duplicate station, different listing'/>"
                        + "<outline type='link' text='Saved branch' URL='https://opml.radiotime.com/Browse.ashx?id=c123"
                        + (skip ? "&amp;filter=bad%2Ffilter" : "") + "'/>";
                return Task.FromResult(XDocument.Parse("<opml><body>" + rows + "</body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-counts-{Guid.NewGuid():N}.xml");
            try
            {
                using (var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        ReadStagedTree(staged, token);
                        imports++;
                        inventoryCount = 3;
                        return Task.CompletedTask;
                    }, null, countStations: (_, __, token) =>
                    {
                        token.ThrowIfCancellationRequested();
                        inventoryReads++;
                        return inventoryCount;
                    }))
                {
                    Assert.Null(Assert.Single(refresh.Status().Categories).StationCounts);
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    var counts = Assert.Single(refresh.Status().Categories).StationCounts;
                    Assert.Equal(2, counts.AvailableStations);
                    Assert.Equal(3, counts.EmbyStations);
                    Assert.False(counts.AvailablePartial);
                    Assert.NotNull(counts.AvailableCheckedUtc);
                    Assert.NotNull(counts.EmbyCheckedUtc);
                    var readsAfterImport = inventoryReads;
                    counts.AvailableStations = 99;
                    Assert.Equal(2, Assert.Single(refresh.Status().Categories).StationCounts.AvailableStations);
                    Assert.Equal(readsAfterImport, inventoryReads);
                    skip = true;
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Partial", refresh.Status().State);
                    Assert.Equal(allowPartial ? 2 : 1, imports);
                    counts = Assert.Single(refresh.Status().Categories).StationCounts;
                    Assert.Equal(1, counts.AvailableStations);
                    Assert.True(counts.AvailablePartial);
                    Assert.Equal(3, counts.EmbyStations);
                    Assert.True(refresh.Status().ReportAvailable);
                    Assert.Contains("Invalid catalog link parameter: filter", refresh.GetFailureLog().Text);
                }
                var readsBeforeRestart = inventoryReads;
                using var restored = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (_, __, ___, ____, _____) => throw new Exception("No discovery expected."),
                    (_, __, ___, ____) => throw new Exception("No import expected."), null);
                var savedCounts = Assert.Single(restored.Status().Categories).StationCounts;
                Assert.Equal(allowPartial ? 1 : 2, savedCounts.AvailableStations);
                Assert.Equal(allowPartial, savedCounts.AvailablePartial);
                Assert.Equal(3, savedCounts.EmbyStations);
                Assert.Equal(readsBeforeRestart, inventoryReads);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public async Task DirtyCountsOnlyNarrowWhenTheImportWasScoped(bool scoped, bool unassociatedRecovery)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(
                XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-dirty-counts-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; },
                null, countStations: (_, __, ___) => 1);
            try
            {
                using (var refresh = Create())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                }
                var checkpoint = store.Read();
                checkpoint.DirtyCategory = "talk";
                checkpoint.DirtyImportWasScoped = scoped;
                store.Write(checkpoint);
                if (unassociatedRecovery)
                    store.WriteRecovery(new TuneInRefreshRecovery
                    {
                        ConfigurationKey = checkpoint.ConfigurationKey, RequestedCategory = "music", Phase = "import"
                    });
                using var restored = Create();
                var status = restored.Status();
                Assert.Equal(unassociatedRecovery, status.HasUnassociatedRecovery);
                var statuses = status.Categories.ToDictionary(category => category.Category);
                Assert.Equal("Import needs reconciliation", statuses["talk"].StationCounts.EmbyCountError);
                if (scoped && !unassociatedRecovery) Assert.Null(statuses["sports"].StationCounts.EmbyCountError);
                else Assert.Equal("Import needs reconciliation", statuses["sports"].StationCounts.EmbyCountError);
                if (unassociatedRecovery) Assert.Null(statuses["sports"].StationCounts.NotInLatestDiscovery);
            }
            finally { store.Clear(); }
        }

        [Fact]
        public async Task RecoveredRateLimitIsNotReportedAsTheStoppingHttpStatus()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var now = DateTime.UtcNow;
            var pacer = new TuneInRequestPacer(() => now, (wait, _) =>
            {
                now += wait;
                return Task.CompletedTask;
            });
            var requests = 0;
            var path = Path.Combine(Environment.CurrentDirectory, "test-recovered-429-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, token, timings) =>
                TuneInRequests.ReadCatalogAsync(pacer, _ => Task.FromResult(new HttpResponseInfo
                {
                    StatusCode = ++requests == 1 ? (HttpStatusCode)429 : HttpStatusCode.OK,
                    Content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
                        "<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"))
                }), 1, token, TimeSpan.FromSeconds(10), timings));
            var channel = new TuneInChannel(directory);
            using var refresh = new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, __, ___, ____) => throw new InvalidOperationException("Import failed."), null, clock: () => now);
            try
            {
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.True(requests > 1);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Null(refresh.Status().LastHttpStatus);
                var report = refresh.GetFailureLog().Text;
                Assert.DoesNotContain("\nTuneIn HTTP status:", report);
                Assert.Contains("Earlier recovered TuneIn HTTP status (not the cause of this stop): 429", report);
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ForbiddenDiscoveryCheckpointsAndResumesWithoutImportingIncompletePages(bool retry)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableForbiddenRetries = retry, MaximumForbiddenRetries = 1 };
            var now = DateTime.UtcNow;
            var pacer = new TuneInRequestPacer(() => now, (wait, _) =>
            {
                now += wait;
                return Task.CompletedTask;
            }, forbiddenCooldownEnabled: () => retry);
            var requests = new List<string>();
            var requestTimes = new List<DateTime>();
            var fail = true;
            var imports = 0;
            var path = Path.Combine(Environment.CurrentDirectory, "test-forbidden-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, token, timings) =>
                TuneInRequests.ReadCatalogAsync(pacer, _ =>
                {
                    var id = request.Parameters.GetValueOrDefault("id");
                    requests.Add(id ?? "talk");
                    requestTimes.Add(now);
                    var status = id == "c1" && fail ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
                    var xml = id == null
                        ? "<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>"
                        : "<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>";
                    return Task.FromResult(new HttpResponseInfo { StatusCode = status,
                        Content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)) });
                }, 1, token, TimeSpan.FromSeconds(10), timings));
            var channel = new TuneInChannel(directory);
            TuneInRefresh NewRefresh() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) => { ReadStagedTree(staged, token); imports++; return Task.CompletedTask; },
                null, clock: () => now);
            try
            {
                using (var refresh = NewRefresh())
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Error", refresh.Status().State);
                    Assert.Equal(403, refresh.Status().LastHttpStatus);
                    Assert.Contains("HTTP 403", refresh.GetFailureLog().Text);
                    Assert.Equal(0, imports);
                    Assert.False(refresh.Status().HasSuccessfulCategoryRefresh);
                    Assert.Single(store.ReadDiscovery(directory.Snapshot().DiscoveryKey, "talk", now, TimeSpan.FromHours(48)).Pages);
                    Assert.Equal(retry ? 3 : 2, requests.Count);
                    if (retry) Assert.True(requestTimes[2] - requestTimes[1] >= TimeSpan.FromSeconds(60));
                }
                fail = false;
                using (var refresh = NewRefresh())
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.True(refresh.Status().Resumed);
                    Assert.Equal(1, imports);
                    Assert.Equal(1, requests.Count(id => id == "talk"));
                }
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData(408)]
        [InlineData(429)]
        [InlineData(504)]
        [InlineData(0)]
        public async Task ProviderDiscoveryFailureCheckpointsAndResumesWithoutImportingIncompletePages(int code)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                MaximumConsecutiveRateLimitRetries = code == 0 ? 1 : 0,
                MaximumRateLimitWaitMinutes = 5
            };
            var now = DateTime.UtcNow;
            var pacer = new TuneInRequestPacer(() => now, (wait, _) =>
            {
                now += wait;
                return Task.CompletedTask;
            });
            var requests = new List<string>();
            var fail = true;
            var imports = 0;
            var path = Path.Combine(Environment.CurrentDirectory, "test-provider-checkpoint-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, token, timings) =>
                TuneInRequests.ReadCatalogAsync(pacer, _ =>
                {
                    var id = request.Parameters.GetValueOrDefault("id");
                    requests.Add(id ?? "talk");
                    var status = id == "c1" && fail ? (HttpStatusCode)(code == 0 ? 429 : code) : HttpStatusCode.OK;
                    var xml = id == null
                        ? "<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>"
                        : "<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>";
                    return Task.FromResult(new HttpResponseInfo
                    {
                        StatusCode = status,
                        Headers = code == 0 && status == (HttpStatusCode)429
                            ? new Dictionary<string, string> { ["Retry-After"] = "600" } : null,
                        Content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml))
                    });
                }, 1, token, TimeSpan.FromSeconds(10), timings));
            var channel = new TuneInChannel(directory);
            TuneInRefresh NewRefresh() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) => { ReadStagedTree(staged, token); imports++; return Task.CompletedTask; },
                null, clock: () => now);
            try
            {
                using (var refresh = NewRefresh())
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Error", refresh.Status().State);
                    Assert.Equal(code == 0 ? "TuneInRateLimitWaitExceededException" : "TuneInProviderResponseException",
                        refresh.Status().ErrorCode);
                    Assert.Equal(0, imports);
                    Assert.False(refresh.Status().HasSuccessfulCategoryRefresh);
                    Assert.Single(store.ReadDiscovery(directory.Snapshot().DiscoveryKey, "talk", now, TimeSpan.FromHours(48)).Pages);
                    Assert.Equal(2, requests.Count);
                }
                fail = false;
                if (code == 0) now = now.AddMinutes(10);
                using (var refresh = NewRefresh())
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.True(refresh.Status().Resumed);
                    Assert.Equal(1, imports);
                    Assert.Equal(1, requests.Count(id => id == "talk"));
                }
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData("cancel")]
        [InlineData("scope")]
        [InlineData("other")]
        [InlineData("cancel408")]
        [InlineData("scope429")]
        [InlineData("cancel504")]
        [InlineData("scopebudget")]
        public async Task ForbiddenCheckpointHonorsCancellationScopeAndOtherFailures(string reason)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                MaximumConsecutiveRateLimitRetries = 0, EnableForbiddenRetries = false };
            var path = Path.Combine(Environment.CurrentDirectory, "test-forbidden-scope-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            TuneInRefresh refresh = null;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                if (!request.Parameters.ContainsKey("id"))
                    return Task.FromResult(XDocument.Parse("<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>"));
                if (reason.StartsWith("cancel")) refresh.Cancel();
                if (reason.StartsWith("scope")) config.EnableSports = true;
                if (reason == "other") throw new InvalidOperationException("Other discovery failure");
                if (reason.EndsWith("budget")) throw new TuneInRateLimitWaitExceededException();
                if (reason.EndsWith("408")) throw new TuneInProviderResponseException(408);
                if (reason.EndsWith("429")) throw new TuneInProviderResponseException(429);
                if (reason.EndsWith("504")) throw new TuneInProviderResponseException(504);
                throw new TuneInProviderResponseException(403);
            });
            var channel = new TuneInChannel(directory);
            try
            {
                using (refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => throw new Exception("Incomplete discovery must not import."), null))
                {
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal(reason == "other" ? "Error" : "Cancelled", refresh.Status().State);
                    Assert.False(File.Exists(path + ".discovery"));
                }
            }
            finally { store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Theory]
        [InlineData(403)]
        [InlineData(408)]
        [InlineData(429)]
        [InlineData(504)]
        [InlineData(0)]
        public async Task ForbiddenCheckpointWriteFailurePreservesProviderFailure(int code)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                MaximumConsecutiveRateLimitRetries = 0, EnableForbiddenRetries = false };
            var path = Path.Combine(Environment.CurrentDirectory, "test-forbidden-write-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                if (!request.Parameters.ContainsKey("id"))
                    return Task.FromResult(XDocument.Parse("<opml><body><outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1'/></body></opml>"));
                Directory.CreateDirectory(path + ".discovery.tmp");
                if (code == 0) throw new TuneInRateLimitWaitExceededException();
                throw new TuneInProviderResponseException(code);
            });
            var channel = new TuneInChannel(directory);
            try
            {
                var now = DateTime.UtcNow;
                store.WriteDiscovery(new TuneInDiscoveryCheckpoint
                {
                    ConfigurationKey = directory.Snapshot().DiscoveryKey, RequestedCategory = "talk",
                    CurrentCategory = "talk", StartedUtc = now, SavedUtc = now,
                    Pages = new List<TuneInCachedPage> { new TuneInCachedPage
                    {
                        Key = new string('0', 64), SavedUtc = now,
                        Bytes = System.Text.Encoding.UTF8.GetBytes("<opml><body/></opml>")
                    } }
                });
                var original = File.ReadAllText(path + ".discovery");
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => throw new Exception("Incomplete discovery must not import."), null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(code == 0 ? "TuneInRateLimitWaitExceededException" : "TuneInProviderResponseException",
                    refresh.Status().ErrorCode);
                if (code != 0) Assert.Contains("HTTP " + code, refresh.GetFailureLog().Text);
                Assert.Equal(original, File.ReadAllText(path + ".discovery"));
            }
            finally
            {
                store.Clear(); store.ClearDiscovery(); store.ClearRecovery();
                if (Directory.Exists(path + ".discovery.tmp")) Directory.Delete(path + ".discovery.tmp");
            }
        }

        [Fact]
        public async Task ForbiddenDiscoveryDrainsConcurrentReadersBeforeCheckpointingAdmittedPages()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
                EnableForbiddenRetries = false };
            var path = Path.Combine(Environment.CurrentDirectory, "test-forbidden-drain-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInRefreshStore(path);
            var good = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thirdStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thirdCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var forbidden = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                var id = request.Parameters.GetValueOrDefault("id");
                if (id == null)
                    return XDocument.Parse("<opml><body>" + string.Concat(new[] { "c1", "c2", "c3" }.Select(child =>
                        "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=" + child + "'/>")) + "</body></opml>");
                if (id == "c1")
                {
                    good.TrySetResult(true);
                    return XDocument.Parse("<opml><body/></opml>");
                }
                if (id == "c2")
                {
                    await good.Task;
                    await thirdStarted.Task;
                    forbidden.TrySetResult(true);
                    throw new TuneInProviderResponseException(403);
                }
                thirdStarted.TrySetResult(true);
                using (token.Register(() => thirdCancelled.TrySetResult(true)))
                    await release.Task;
                return XDocument.Parse("<opml><body/></opml>");
            });
            var channel = new TuneInChannel(directory);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => throw new Exception("Incomplete discovery must not import."), null);
                refresh.Start("talk");
                await forbidden.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await thirdCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(File.Exists(path + ".discovery"));
                release.TrySetResult(true);
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Equal(2, store.ReadDiscovery(directory.Snapshot().DiscoveryKey, "talk", DateTime.UtcNow,
                    TimeSpan.FromHours(48)).Pages.Count);
            }
            finally { release.TrySetResult(true); store.Clear(); store.ClearDiscovery(); store.ClearRecovery(); }
        }

        [Fact]
        public async Task CancellationStopsSharedForbiddenCooldownWait()
        {
            var now = DateTime.UtcNow;
            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pacer = new TuneInRequestPacer(() => now, (_, token) =>
            {
                waiting.TrySetResult(true);
                return Task.Delay(Timeout.Infinite, token);
            }, forbiddenCooldownEnabled: () => true);
            using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden }),
                1, CancellationToken.None, true, new TuneInRefreshTimings())) { }
            using var cancel = new CancellationTokenSource();
            var started = false;
            var queued = pacer.SendAsync(() =>
            {
                started = true;
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 1, cancel.Token, true, new TuneInRefreshTimings());
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            Assert.False(started);
        }

        [Fact]
        public async Task ForbiddenCooldownGatesQueuedCatalogButNotPlaybackAndExtendsForInflightFailures()
        {
            var start = DateTime.UtcNow;
            long ticks = start.Ticks;
            var waits = new ConcurrentQueue<TimeSpan>();
            using var waitSignal = new SemaphoreSlim(0);
            var pacer = new TuneInRequestPacer(() => new DateTime(Interlocked.Read(ref ticks), DateTimeKind.Utc),
                (duration, token) =>
                {
                    waits.Enqueue(duration);
                    waitSignal.Release();
                    return Task.Delay(Timeout.Infinite, token);
                }, () => 2, () => true);
            var timings = new TuneInRefreshTimings(TimeSpan.Zero);
            var first = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource<HttpResponseInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var queuedStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var one = pacer.SendAsync(() => first.Task, 1, CancellationToken.None, true, timings);
            Interlocked.Exchange(ref ticks, start.AddSeconds(1).Ticks);
            var two = pacer.SendAsync(() => second.Task, 1, CancellationToken.None, true, timings);
            var queued = pacer.SendAsync(() =>
            {
                queuedStarted.TrySetResult(true);
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 1, CancellationToken.None, true, timings);
            async Task WaitFor(TimeSpan expected)
            {
                while (true)
                {
                    Assert.True(await waitSignal.WaitAsync(TimeSpan.FromSeconds(5)));
                    while (waits.TryDequeue(out var duration))
                        if (duration == expected) return;
                }
            }
            first.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden });
            using (await one) { }
            await WaitFor(TimeSpan.FromSeconds(60));
            Assert.False(queuedStarted.Task.IsCompleted);
            Assert.Equal("Waiting for TuneIn retry delay", timings.DescribeWait());
            Interlocked.Exchange(ref ticks, start.AddSeconds(2).Ticks);
            using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK }),
                1, CancellationToken.None)) { }
            Interlocked.Exchange(ref ticks, start.AddSeconds(20).Ticks);
            second.SetResult(new HttpResponseInfo { StatusCode = HttpStatusCode.Forbidden });
            using (await two) { }
            await WaitFor(TimeSpan.FromSeconds(60));
            Interlocked.Exchange(ref ticks, start.AddSeconds(62).Ticks);
            pacer.ConfigurationChanged();
            await WaitFor(TimeSpan.FromSeconds(18));
            Assert.False(queuedStarted.Task.IsCompleted);
            Interlocked.Exchange(ref ticks, start.AddSeconds(80).Ticks);
            pacer.ConfigurationChanged();
            await queuedStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using (await queued) { }
            Assert.Equal(TimeSpan.Zero, timings.RateLimitWait);
        }

        [Theory]
        [InlineData(false, 403, 1)]
        [InlineData(true, 429, 30)]
        public async Task DisabledForbiddenCooldownAndRateLimitCooldownRemainIndependent(bool enabled, int status, int expectedSeconds)
        {
            var now = DateTime.UtcNow;
            var start = now;
            var pacer = new TuneInRequestPacer(() => now, (wait, _) =>
            {
                now += wait;
                return Task.CompletedTask;
            }, forbiddenCooldownEnabled: () => enabled);
            using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo { StatusCode = (HttpStatusCode)status }),
                1, CancellationToken.None, true, new TuneInRefreshTimings())) { }
            using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK }),
                1, CancellationToken.None, true, new TuneInRefreshTimings())) { }
            Assert.Equal(start.AddSeconds(expectedSeconds), now);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(10)]
        [InlineData(20)]
        public async Task ForbiddenRetriesAreBoundedAcrossPagesAndSessions(int limit)
        {
            var timings = new TuneInRefreshTimings();
            var waits = new List<TimeSpan>();
            TuneInCatalogueSession Session() => new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                timings: timings, maxForbiddenRetries: limit,
                forbiddenDelay: (duration, _) => { waits.Add(duration); return Task.CompletedTask; });
            var attempts = 0;
            var session = Session();
            for (var i = 0; i < limit; i++)
            {
                var request = new DirectoryRequest();
                request.Parameters["id"] = "page" + i;
                var first = true;
                await session.FetchAsync(request, () =>
                {
                    attempts++;
                    if (first) { first = false; throw new TuneInProviderResponseException(403); }
                    return Task.FromResult(XDocument.Parse("<opml><body/></opml>"));
                }, CancellationToken.None);
            }
            await Assert.ThrowsAsync<TuneInProviderResponseException>(() => Session().FetchAsync(new DirectoryRequest(), () =>
            {
                attempts++;
                throw new TuneInProviderResponseException(403);
            }, CancellationToken.None));
            Assert.Equal(2 * limit + 1, attempts);
            Assert.Equal(limit, waits.Count);
            Assert.All(waits, duration => Assert.Equal(TimeSpan.FromSeconds(60), duration));
        }

        [Fact]
        public async Task CancellingForbiddenWaitPreventsAnotherAttempt()
        {
            using var cancellation = new CancellationTokenSource();
            var attempts = 0;
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                timings: new TuneInRefreshTimings(), maxForbiddenRetries: 1,
                forbiddenDelay: (_, token) => { cancellation.Cancel(); return Task.Delay(1, token); });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.FetchAsync(new DirectoryRequest(), () =>
            {
                attempts++;
                throw new TuneInProviderResponseException(403);
            }, cancellation.Token));
            Assert.Equal(1, attempts);
        }

        [Fact]
        public async Task ConcurrentForbiddenFailuresShareOneRetryBudget()
        {
            var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var timings = new TuneInRefreshTimings();
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                timings: timings, maxForbiddenRetries: 1,
                forbiddenDelay: (_, __) => { waiting.TrySetResult(true); return release.Task; });
            var firstAttempts = 0;
            var firstRequest = new DirectoryRequest();
            firstRequest.Parameters["id"] = "first";
            var first = session.FetchAsync(firstRequest, () =>
            {
                if (++firstAttempts == 1) throw new TuneInProviderResponseException(403);
                return Task.FromResult(XDocument.Parse("<opml><body/></opml>"));
            }, CancellationToken.None);
            await waiting.Task;
            Assert.Equal("Waiting for TuneIn retry delay", timings.DescribeWait());
            var secondRequest = new DirectoryRequest();
            secondRequest.Parameters["id"] = "second";
            await Assert.ThrowsAsync<TuneInProviderResponseException>(() => session.FetchAsync(secondRequest,
                () => throw new TuneInProviderResponseException(403), CancellationToken.None));
            release.TrySetResult(true);
            await first;
            Assert.Equal(2, firstAttempts);
            Assert.Equal(1, timings.ForbiddenRetries);
            Assert.Null(timings.DescribeWait());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        public async Task LastKnownEmbyCountSurvivesFailedReadsRestartAndReconciliation(int inventory)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(
                XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-last-count-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var failRead = false;
            var currentInventory = inventory;
            var now = DateTime.UtcNow;
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) =>
                {
                    ReadStagedTree(staged, token);
                    return Task.CompletedTask;
                }, null, clock: () => now, countStations: (_, __, ___) => failRead
                    ? throw new IOException("Synthetic inventory failure.") : currentInventory);
            try
            {
                DateTime? checkedAt;
                using (var refresh = Create())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    var counts = Assert.Single(refresh.Status().Categories).StationCounts;
                    Assert.Equal(inventory, counts.EmbyStations);
                    checkedAt = counts.EmbyCheckedUtc;
                    Assert.NotNull(checkedAt);
                }
                failRead = true;
                now = now.AddHours(1);
                using (var reopened = Create())
                {
                    Assert.Equal(inventory, Assert.Single(reopened.Status().Categories).StationCounts.EmbyStations);
                    reopened.Start("talk");
                    await WaitUntilIdle(reopened);
                    Assert.Equal("Completed", reopened.Status().State);
                    var counts = Assert.Single(reopened.Status().Categories).StationCounts;
                    Assert.Equal(inventory, counts.EmbyStations);
                    Assert.Equal(checkedAt, counts.EmbyCheckedUtc);
                    Assert.Equal("Emby inventory read failed; check server log", counts.EmbyCountError);
                }
                var checkpoint = store.Read();
                var persisted = Assert.Single(checkpoint.Categories).StationCounts;
                Assert.Equal(inventory, persisted.EmbyStations);
                Assert.Equal(checkedAt, persisted.EmbyCheckedUtc);
                checkpoint.DirtyCategory = "talk";
                store.Write(checkpoint);
                using var restored = Create();
                var saved = Assert.Single(restored.Status().Categories).StationCounts;
                Assert.Equal(inventory, saved.EmbyStations);
                Assert.Equal(checkedAt, saved.EmbyCheckedUtc);
                Assert.Equal("Import needs reconciliation", saved.EmbyCountError);
                failRead = false;
                currentInventory = 0;
                now = now.AddHours(1);
                restored.Start();
                await WaitUntilIdle(restored);
                Assert.Equal("Completed", restored.Status().State);
                var recovered = Assert.Single(restored.Status().Categories).StationCounts;
                Assert.Equal(0, recovered.EmbyStations);
                Assert.Equal(now, recovered.EmbyCheckedUtc);
                Assert.Equal("Import needs reconciliation", recovered.EmbyCountError);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task InventoryReadFailureIsExplicitAndCancellationIsNotSwallowed(bool cancel)
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var directory = new TuneInDirectory(() => config, (_, __) => Task.FromResult(
                XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>")));
            var channel = new TuneInChannel(directory);
            var imports = 0;
            var path = Path.Combine(Path.GetTempPath(), $"tunein-inventory-failure-{Guid.NewGuid():N}.xml");
            TuneInRefresh runningRefresh = null;
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null, countStations: (_, __, token) =>
                    {
                        if (cancel)
                        {
                            runningRefresh.Cancel();
                            token.ThrowIfCancellationRequested();
                        }
                        throw new IOException("Synthetic inventory failure.");
                    });
                runningRefresh = refresh;
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal(cancel ? "Cancelled" : "Completed", refresh.Status().State);
                Assert.Equal(cancel ? 0 : 1, imports);
                if (!cancel)
                {
                    var counts = Assert.Single(refresh.Status().Categories).StationCounts;
                    Assert.Equal(1, counts.AvailableStations);
                    Assert.Null(counts.EmbyStations);
                    Assert.Null(counts.NotInLatestDiscovery);
                    Assert.Equal("Emby inventory read failed; check server log", counts.EmbyCountError);
                }
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(5)]
        [InlineData(150)]
        public async Task SkippedEntryReportCapturesReproducibleDetailsWithRedactionAndBounds(int skipped)
        {
            const string privateValue = "private-credential-marker";
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, AllowPartialCatalogImport = true
            };
            var reject = true;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                request.Parameters["username"] = privateValue;
                request.Parameters["serial"] = privateValue;
                request.Parameters["latlon"] = privateValue;
                var body = new XElement("body", new XElement("outline",
                    new XAttribute("type", "audio"), new XAttribute("guide_id", "s1"),
                    new XAttribute("text", "private-entry-label")));
                if (reject)
                    for (var index = 0; index < skipped; index++)
                        body.Add(new XElement("outline", new XAttribute("type", "link"),
                            new XAttribute("text", "private-entry-label"),
                            new XAttribute("URL", "https://opml.radiotime.com/Browse.ashx?id=c123&filter=bad%2Ffilter"
                                + "&serial=" + privateValue + "&token=" + privateValue
                                + (index == skipped - 1 ? "" : "#unsupported&token=" + privateValue))));
                return Task.FromResult(new XDocument(new XElement("opml", body)));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-skips-report-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; }, null);
                refresh.Start();
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("Partial", status.State);
                Assert.True(status.ReportAvailable);
                var report = refresh.GetFailureLog();
                Assert.Equal(status.FinishedUtc, report.FinishedUtc);
                Assert.Contains("State: Partial", report.Text);
                Assert.Contains("Source: /Browse.ashx; c[1]=\"talk\"", report.Text);
                Assert.Contains("Rejected link: /Browse.ashx; id[1]=\"c123\"; filter[1]=\"bad/filter\"", report.Text);
                Assert.Contains("fragment=\"#unsupported&token=[redacted]\"", report.Text);
                Assert.DoesNotContain(privateValue, report.Text);
                Assert.DoesNotContain("private-entry-label", report.Text);
                Assert.DoesNotContain("bad/filter", System.Text.Json.JsonSerializer.Serialize(status));
                Assert.True(report.Text.Length <= 64 * 1024);
                Assert.Equal(skipped > 100, report.Truncated);
                if (skipped > 100) Assert.Contains("Additional skipped-entry details omitted:", report.Text);
                else Assert.Contains("Invalid catalog link parameter: filter", report.Text);
                var service = new TuneInRefreshService(refresh);
                Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInRefreshFailureLog()));

                reject = false;
                refresh.Start();
                Assert.Throws<InvalidOperationException>(() => refresh.GetFailureLog());
                await WaitUntilIdle(refresh);
                Assert.False(refresh.Status().ReportAvailable);
                Assert.Throws<InvalidOperationException>(() => refresh.GetFailureLog());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void CatalogDiagnosticsPreserveDuplicateFiltersAndEscapeUntrustedFields()
        {
            var report = TuneInCatalogDiagnostics.DescribeLink("https://opml.radiotime.com/Browse.ashx?"
                + "id=c123&filter=invalid%2Ffilter&filter=s%3A~A&pivot=bad%0Aline&sid=secret-sid&partnerid=secret-partner"
                + "#bad%26token%3Dsecret-token");
            Assert.Contains("filter[2]=\"invalid/filter\", \"s:~A\"", report);
            Assert.Contains("pivot[1]=\"bad\\u000aline\"", report);
            Assert.DoesNotContain("\n", report);
            Assert.DoesNotContain("secret-", report);
            Assert.Contains("decoded for redaction", report);
            foreach (var fragment in new[] { "token=space secret-value", "filter=token=secret-value",
                "token%25253Dsecret-value" })
                Assert.DoesNotContain("secret-value", TuneInCatalogDiagnostics.DescribeLink(
                    "https://opml.radiotime.com/Browse.ashx?filter=invalid#" + fragment));
            Assert.Equal("(trusted catalog link unavailable)",
                TuneInCatalogDiagnostics.DescribeLink("https://example.invalid/?token=secret"));
            Assert.Contains("[truncated; 701 characters]", TuneInCatalogDiagnostics.DescribeLink(
                "https://opml.radiotime.com/Browse.ashx?filter=" + new string('a', 701)));
        }

        [Fact]
        public async Task RefreshFailureReportIsAdminOnlyBoundedAndTracksLatestRecoveryRun()
        {
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var fail = true;
            var successfulResponse = new TaskCompletionSource<XDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                if (fail) throw new InvalidOperationException(new string('x', 70 * 1024));
                return successfulResponse.Task;
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-report-{Guid.NewGuid():N}.xml");
            using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (c, staged, folder, token) =>
                {
                    ReadStagedTree(staged, token);
                    return Task.CompletedTask;
                }, null);
            try
            {
                Assert.Throws<InvalidOperationException>(() => refresh.GetFailureLog());
                refresh.Start();
                await WaitUntilIdle(refresh);
                var report = refresh.GetFailureLog();
                Assert.True(report.Truncated);
                Assert.Equal(64 * 1024, report.Text.Length);
                Assert.Contains("Category: talk", report.Text);
                Assert.Equal(refresh.Status().FinishedUtc, report.FinishedUtc);

                var service = new TuneInRefreshService(refresh);
                Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInRefreshFailureLog()));
                fail = false;
                refresh.Start();
                Assert.Throws<InvalidOperationException>(() => refresh.GetFailureLog());
                successfulResponse.SetResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(refresh.Status().FinishedUtc, refresh.GetFailureLog().FinishedUtc);
            }
            finally { File.Delete(path); }
        }

            [Fact]
            public async Task SingleCategoryRefreshPreservesSiblingListingsWithoutFetchingThemAgain()
            {
                var config = new PluginConfiguration
                {
                    SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
                };
                var fetched = new List<string>();
                var imported = new List<Dictionary<string, string[]>>();
                var sportsId = "s2";
                var directory = new TuneInDirectory(() => config, (request, _) =>
                {
                    fetched.Add(request.Parameters["c"]);
                    var id = request.Parameters["c"] == "sports" ? sportsId : "s1";
                    return Task.FromResult(XDocument.Parse($"<opml><body><outline type='audio' guide_id='{id}' text='Station'/></body></opml>"));
                });
                var channel = new TuneInChannel(directory);
                var path = Path.Combine(Path.GetTempPath(), $"tunein-refresh-{Guid.NewGuid():N}.xml");
                var store = new TuneInRefreshStore(path);
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (c, staged, folder, token) => c.ImportAsync(staged, token, async () =>
                    {
                        Assert.Null(folder);
                        Task<Dictionary<string, string[]>> callbacks;
                        using (ExecutionContext.SuppressFlow())
                            callbacks = Task.Run(async () =>
                            {
                                var roots = await c.GetChannelItems(new InternalChannelItemQuery(), token);
                                var listings = new Dictionary<string, string[]>();
                                foreach (var root in roots.Items)
                                {
                                    var result = await c.GetChannelItems(new InternalChannelItemQuery { FolderId = root.Id }, token);
                                    listings.Add(root.Name, result.Items.Select(item => item.Id).ToArray());
                                }
                                return listings;
                            });
                        imported.Add(await callbacks);
                    }), null);
                try
                {
                    Assert.Throws<ArgumentException>(() => refresh.Start("music"));
                    Assert.Throws<ArgumentException>(() => refresh.Start("https://example.test/"));
                    Assert.Empty(fetched);

                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal(new[] { "talk", "sports" }, fetched);
                    Assert.Equal(new[] { "Talk", "Sports" }, Assert.Single(imported).Keys);
                    var talkCheckpoint = store.Read().Categories.Single(category => category.Category == "talk");
                    var originalTalkItems = imported[0]["Talk"];

                    sportsId = "s3";
                    refresh.Start("sports");
                    await WaitUntilIdle(refresh);
                    Assert.Equal(new[] { "talk", "sports", "sports" }, fetched);
                    Assert.Equal(2, imported.Count);
                    Assert.Equal(originalTalkItems, imported[1]["Talk"]);
                    Assert.Contains(imported[0]["Sports"].Single(), imported[1]["Sports"]);
                    Assert.Equal(2, imported[1]["Sports"].Length);
                    Assert.Equal(talkCheckpoint.Fingerprint, store.Read().Categories.Single(category => category.Category == "talk").Fingerprint);

                    refresh.Start("sports");
                    await WaitUntilIdle(refresh);
                    var status = refresh.Status();
                    Assert.Equal("Completed", status.State);
                    Assert.Equal(1, status.CategoriesSkipped);
                    Assert.Collection(status.Categories,
                        talk => { Assert.Equal("talk", talk.Category); Assert.Equal("Imported", talk.State); },
                        sports => { Assert.Equal("sports", sports.Category); Assert.Equal("Unchanged", sports.State); });
                    Assert.Equal(2, imported.Count);

                    // A checkpoint from the previous RC must not let an unchanged category skip repair.
                    var olderCheckpoint = store.Read();
                    olderCheckpoint.ChannelImportVersion = 0;
                    store.Write(olderCheckpoint);
                    fetched.Clear();
                    refresh.Start("sports");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("BaselineRequired", refresh.Status().State);
                    Assert.Empty(fetched);
                    Assert.Equal(2, imported.Count);
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Equal(new[] { "Talk", "Sports" }, imported[2].Keys);
                    Assert.Equal(new[] { "talk", "sports" }, fetched);
                }
                finally { File.Delete(path); }
            }

            [Fact]
            public async Task ChangedCategoryImportsCompleteListingAndReconcilesAfterCancellationAndRestart()
            {
                var config = new PluginConfiguration
                {
                    SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
                };
                const string first = "<outline type='audio' guide_id='s1' text='Existing'/>";
                var listing = first;
                var fetched = new List<string>();
                var directory = new TuneInDirectory(() => config, (request, _) =>
                {
                    fetched.Add(request.Parameters["c"]);
                    return Task.FromResult(XDocument.Parse("<opml><body>" + listing + "</body></opml>"));
                });
                var channel = new TuneInChannel(directory);
                var path = Path.Combine(Path.GetTempPath(), $"tunein-refresh-{Guid.NewGuid():N}.xml");
                var store = new TuneInRefreshStore(path);
                var snapshot = directory.Snapshot();
                var root = directory.Register(snapshot, new NavigationEntry { Category = "talk", Name = "Talk" });
                var native = await channel.GetChannelItems(new InternalChannelItemQuery { FolderId = root }, CancellationToken.None);
                var originalId = Assert.Single(native.Items).Id;
                var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var imported = new List<string[]>();
                var interrupt = false;
                TuneInRefresh Make() => new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (c, staged, folder, token) => c.ImportAsync(staged, token, async () =>
                    {
                        Assert.Equal("talk", store.Read().DirtyCategory);
                        var roots = await c.GetChannelItems(new InternalChannelItemQuery { FolderId = folder }, token);
                        Assert.Equal(new[] { "Talk", "Sports" }, roots.Items.Select(item => item.Name));
                        foreach (var categoryRoot in roots.Items)
                        {
                            var result = await c.GetChannelItems(new InternalChannelItemQuery { FolderId = categoryRoot.Id }, token);
                            if (categoryRoot.Name == "Talk") imported.Add(result.Items.Select(item => item.Id).ToArray());
                        }
                        Assert.Contains(originalId, imported.Last());
                        if (interrupt)
                        {
                            entered.TrySetResult(true);
                            await Task.Delay(Timeout.Infinite, token);
                        }
                    }), null, timeoutOverride: TimeSpan.FromSeconds(15));
                try
                {
                    using (var refresh = Make())
                    {
                        Assert.Equal("NeverRun", refresh.Status().State);
                        refresh.Start();
                        await WaitUntilIdle(refresh);
                        Assert.Equal("Completed", refresh.Status().State);
                        Assert.Single(Assert.Single(imported));

                        listing = first + "<outline type='link' text='Invalid' url='https://invalid.example/Browse.ashx?id=s2'/>";
                        refresh.Start("talk");
                        await WaitUntilIdle(refresh);
                        Assert.Equal("Error", refresh.Status().State);
                        Assert.Null(store.Read().DirtyCategory);
                        Assert.Single(imported);

                        listing = first + "<outline type='audio' guide_id='s2' text='New'/>";
                        interrupt = true;
                        refresh.Start("talk");
                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Assert.Throws<InvalidOperationException>(() => refresh.UpdateConfiguration(() => config.EnableTalk = false));
                        Assert.Throws<InvalidOperationException>(() => refresh.SetSettingsLock(() => false));
                        Assert.Equal(new[] { "all" }, refresh.Start().QueuedRequests);
                        refresh.Cancel();
                        await WaitUntilIdle(refresh);
                        Assert.Equal("Cancelled", refresh.Status().State);
                        Assert.Empty(refresh.Status().QueuedRequests);
                        Assert.Equal("talk", store.Read().DirtyCategory);
                        Assert.Equal(2, imported.Last().Length);
                    }
                    interrupt = false;
                    listing = first; // Same as the last successful import, but a dirty category cannot skip.
                    fetched.Clear();
                    using (var restarted = Make())
                    {
                        Assert.Equal("talk", restarted.Status().DirtyCategory);
                        var choice = restarted.Start("sports");
                        Assert.True(choice.RecoveryChoiceRequired);
                        Assert.False(choice.Busy);
                        Assert.Throws<InvalidOperationException>(() => restarted.Start("sports", "stale", false));
                        restarted.Start("sports", choice.RecoveryId, false);
                        await WaitUntilIdle(restarted);
                        Assert.Equal("Completed", restarted.Status().State);
                        Assert.Equal(0, restarted.Status().CategoriesSkipped);
                        Assert.Equal("talk", store.Read().DirtyCategory);
                        Assert.Equal(3, imported.Count);
                        Assert.Equal(new[] { "sports" }, fetched);

                        fetched.Clear();
                        restarted.Start();
                        await WaitUntilIdle(restarted);
                        Assert.Equal("Completed", restarted.Status().State);
                        Assert.Null(store.Read().DirtyCategory);
                        Assert.Equal(4, imported.Count);
                        Assert.Equal(new[] { "talk", "sports" }, fetched);
                    }
                }
                finally { File.Delete(path); }
            }

            [Fact]
            public async Task RefreshRoutesRequireAdministratorAndRejectMissingRequestContext()
            {
                foreach (var route in new[] { typeof(GetTuneInRefreshStatus), typeof(StartTuneInRefresh),
                    typeof(GetTuneInRefreshFailureLog), typeof(GetTuneInResponseDiagnostics), typeof(CompareTuneInResponseDiagnostics), typeof(CancelTuneInRefresh), typeof(SetTuneInSettingsLock), typeof(OpenTuneInSettingsPanel),
                    typeof(SetTuneInOptionalChecksPreference) })
                    Assert.Equal("Admin", Assert.Single(route.GetCustomAttributes(typeof(AuthenticatedAttribute), false).Cast<AuthenticatedAttribute>()).Roles);

                var config = new PluginConfiguration();
                var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(null), () => null,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => throw new InvalidOperationException(), null);
                var service = new TuneInRefreshService(refresh);
                Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInRefreshStatus()));
                Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInRefreshFailureLog()));
                Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInResponseDiagnostics()));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Post(new CompareTuneInResponseDiagnostics()));
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new StartTuneInRefresh()));
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new StartTuneInRefresh { Category = "talk" }));
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new CancelTuneInRefresh()));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Post(new RefreshTuneInArtwork()));
                Assert.Equal("Admin", typeof(RefreshTuneInArtwork).GetCustomAttribute<AuthenticatedAttribute>().Roles);
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new SetTuneInSettingsLock { Locked = false }));
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new OpenTuneInSettingsPanel()));
                Assert.Throws<UnauthorizedAccessException>(() => service.Post(new SetTuneInOptionalChecksPreference { Skip = true }));
            }

            [Fact]
            public void PanelOpenLocksSavedSettingsButLeavesFirstSetupEditable()
            {
                var path = Path.Combine(Path.GetTempPath(), $"tunein-panel-lock-{Guid.NewGuid():N}.xml");
                try
                {
                    var store = new TuneInSettingsLockStore(path);
                    Assert.False(store.OnPanelOpen(false).Locked);
                    store.SaveConfiguration(() => { });
                    store.Set(false);
                    Assert.True(store.OnPanelOpen(true).Locked);
                    Assert.True(new TuneInSettingsLockStore(path).IsLocked);
                    Assert.Throws<InvalidOperationException>(() => store.WithUnlockedSettings(() => { }));
                    store.Set(false);
                    Assert.False(store.IsLocked);
                }
                finally { File.Delete(path); }
            }

            [Fact]
            public void SettingsLockPersistsAndRejectsConfigurationWritesUntilUnlocked()
            {
                var path = Path.Combine(Path.GetTempPath(), $"tunein-lock-{Guid.NewGuid():N}.xml");
                try
                {
                    var store = new TuneInSettingsLockStore(path);
                    var saves = 0;
                    store.SaveConfiguration(() => saves++);
                    Assert.True(store.IsLocked);
                    var reloaded = new TuneInSettingsLockStore(path);
                    Assert.Throws<InvalidOperationException>(() => reloaded.SaveConfiguration(() => saves++));
                    Assert.Equal(1, saves);
                    reloaded.Set(false);
                    new TuneInSettingsLockStore(path).SaveConfiguration(() => saves++);
                    Assert.Equal(2, saves);
                }
                finally { File.Delete(path); }
            }

            [Fact]
            public void SavedInstallationsDefaultToLockedAndPreferenceWritesPreserveExplicitLock()
            {
                var path = Path.Combine(Path.GetTempPath(), $"tunein-saved-lock-{Guid.NewGuid():N}.xml");
                try
                {
                    var settings = new TuneInSettingsLockStore(path, () => true);
                    Assert.True(settings.IsLocked);
                    Assert.Throws<InvalidOperationException>(() => settings.WithUnlockedSettings(() => { }));
                    settings.Set(false);
                    var restarted = new TuneInSettingsLockStore(path, () => true);
                    Assert.False(restarted.IsLocked);
                    var saved = false;
                    restarted.WithUnlockedSettings(() => saved = true);
                    Assert.True(saved);
                    Assert.False(restarted.IsLocked);
                    restarted.SaveConfiguration(() => saved = true);
                    Assert.True(new TuneInSettingsLockStore(path).IsLocked);
                    Assert.Throws<InvalidOperationException>(() => restarted.WithUnlockedSettings(() => saved = false));
                    Assert.True(saved);
                }
                finally { File.Delete(path); }
            }

            [Fact]
            public void FailedConfigurationSaveRemainsLockedForSafety()
            {
                var path = Path.Combine(Path.GetTempPath(), $"tunein-failed-save-{Guid.NewGuid():N}.xml");
                try
                {
                    var settings = new TuneInSettingsLockStore(path);
                    Assert.Throws<IOException>(() => settings.SaveConfiguration(() => throw new IOException("Fixture")));
                    Assert.True(new TuneInSettingsLockStore(path).IsLocked);
                }
                finally { File.Delete(path); }
            }

            [Theory]
            [InlineData(1, null, 1)]
            [InlineData(30, null, 30)]
            [InlineData(60, null, 30)]
            [InlineData(1, "45", 45)]
            public async Task CatalogRequestsHonorTheConfiguredIntervalAndProviderRetryAfter(
                int interval, string retryAfter, int expectedDelay)
            {
                var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
                var start = now;
                var pacer = new TuneInRequestPacer(() => now, (delay, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    now += delay;
                    return Task.CompletedTask;
                });
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (retryAfter != null) headers["Retry-After"] = retryAfter;
                using var first = await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                { StatusCode = retryAfter == null ? HttpStatusCode.OK : (HttpStatusCode)429, Headers = headers }),
                    interval, CancellationToken.None);
                using var second = await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                { StatusCode = HttpStatusCode.OK }), interval, CancellationToken.None);
                Assert.Equal(start.AddSeconds(expectedDelay), now);
            }

        [Theory]
        [InlineData("0", 3, 30, 12)]
        [InlineData("240", 3, 240, 12)]
        [InlineData("invalid", 30, 30, 30)]
        public async Task RateLimitsAdaptCataloguePacingWithoutChangingPlaybackInterval(
            string retryAfter, int interval, int firstCooldown, int learnedInterval)
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var start = now;
            var pacer = new TuneInRequestPacer(() => now, (duration, token) =>
            {
                token.ThrowIfCancellationRequested();
                now += duration;
                return Task.CompletedTask;
            });
            Task<HttpResponseInfo> Limited() => Task.FromResult(new HttpResponseInfo
            {
                StatusCode = (HttpStatusCode)429,
                Headers = new Dictionary<string, string> { ["Retry-After"] = retryAfter }
            });
            Task<HttpResponseInfo> Success() => Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            using var first = await pacer.SendAsync(Limited, interval, CancellationToken.None, catalogueRequest: true);
            using var second = await pacer.SendAsync(Limited, interval, CancellationToken.None, catalogueRequest: true);
            Assert.Equal(start.AddSeconds(firstCooldown), now);
            using var recovered = await pacer.SendAsync(Success, interval, CancellationToken.None, catalogueRequest: true);
            Assert.Equal(start.AddSeconds(firstCooldown + Math.Max(60, firstCooldown)), now);
            var recoveredAt = now;
            using var later = await pacer.SendAsync(Success, interval, CancellationToken.None, catalogueRequest: true);
            Assert.Equal(recoveredAt.AddSeconds(learnedInterval), now);
            var laterAt = now;
            using var playback = await pacer.SendAsync(Success, 3, CancellationToken.None);
            Assert.Equal(laterAt.AddSeconds(learnedInterval), now);
            var playbackAt = now;
            using var nextPlayback = await pacer.SendAsync(Success, 3, CancellationToken.None);
            Assert.Equal(playbackAt.AddSeconds(3), now);
            using var limitedAgain = await pacer.SendAsync(Limited, interval, CancellationToken.None, catalogueRequest: true);
            var limitedAt = now;
            using var resetCooldown = await pacer.SendAsync(Success, interval, CancellationToken.None, catalogueRequest: true);
            Assert.Equal(limitedAt.AddSeconds(firstCooldown), now);
        }

        [Fact]
        public async Task CataloguePacingRecoversGraduallyWithoutExceedingConfiguredRate()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var pacer = new TuneInRequestPacer(() => now, (duration, _) =>
            {
                now += duration;
                return Task.CompletedTask;
            });
            var timings = new TuneInRefreshTimings();
            async Task<TimeSpan> Send(int code)
            {
                var before = now;
                using var response = await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                {
                    StatusCode = (HttpStatusCode)code,
                    Headers = new Dictionary<string, string> { ["Retry-After"] = "45" }
                }), 3, CancellationToken.None, catalogueRequest: true, timings: timings);
                return now - before;
            }

            Assert.Equal(TimeSpan.Zero, await Send(429));
            Assert.Equal(TimeSpan.FromSeconds(45), await Send(200));
            for (var i = 0; i < 18; i++) Assert.Equal(TimeSpan.FromSeconds(6), await Send(200));
            Assert.Equal(TimeSpan.FromSeconds(6), await Send(500));
            for (var i = 0; i < 20; i++) Assert.Equal(TimeSpan.FromSeconds(6), await Send(200));
            for (var interval = 5; interval >= 3; interval--)
                for (var i = 0; i < 21 - (interval > 3 ? 1 : 0); i++)
                    Assert.Equal(TimeSpan.FromSeconds(interval), await Send(200));
            Assert.Equal(3, timings.MinIntervalSeconds);
            Assert.Equal(6, timings.MaxIntervalSeconds);
        }

        [Fact]
        public async Task CancellingRateLimitCooldownDoesNotSendAnotherRequest()
        {
            var now = DateTime.UtcNow;
            using var cancelled = new CancellationTokenSource();
            var pacer = new TuneInRequestPacer(() => now, (_, token) =>
            {
                cancelled.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });
            using var first = await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
            { StatusCode = (HttpStatusCode)429 }), 3, CancellationToken.None, catalogueRequest: true);
            var sent = false;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pacer.SendAsync(() =>
            {
                sent = true;
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 3, cancelled.Token, catalogueRequest: true));
            Assert.False(sent);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(10)]
        public async Task ConfiguredRateLimitRetryCountControlsAttempts(int limit)
        {
            var retries = 0;
            var attempts = 0;
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                retryRateLimit: true, rateLimitRetry: () => retries++, maxRateLimitRetries: limit);
            await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                session.FetchAsync(new DirectoryRequest(), () =>
                {
                    attempts++;
                    throw new TuneInProviderResponseException(429);
                }, CancellationToken.None));
            Assert.Equal(limit + 1, attempts);
            Assert.Equal(limit, retries);
        }

        [Fact]
        public async Task RateLimitRetryStreakResetsOnSuccessfulPagesAndDoesNotRetryOtherErrors()
        {
            var rateLimitRetries = 0;
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                retryRateLimit: true, rateLimitRetry: () => rateLimitRetries++);
            for (var page = 0; page < 3; page++)
            {
                var request = new DirectoryRequest();
                request.Parameters["id"] = "page" + page;
                var attempts = 0;
                await session.FetchAsync(request, () =>
                {
                    if (++attempts == 1) throw new TuneInProviderResponseException(429);
                    return Task.FromResult(XDocument.Parse("<opml><body/></opml>"));
                }, CancellationToken.None);
                Assert.Equal(2, attempts);
            }
            var finalAttempts = 0;
            var error = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                session.FetchAsync(new DirectoryRequest(), () =>
                {
                    finalAttempts++;
                    throw new TuneInProviderResponseException(429);
                }, CancellationToken.None));
            Assert.Equal(429, error.StatusCode);
            Assert.Equal(7, finalAttempts);
            Assert.Equal(9, rateLimitRetries);
            var otherSession = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                retryRateLimit: true);
            var otherAttempts = 0;
            var other = await Assert.ThrowsAsync<TuneInProviderResponseException>(() =>
                otherSession.FetchAsync(new DirectoryRequest(), () =>
                {
                    otherAttempts++;
                    throw new TuneInProviderResponseException(503);
                }, CancellationToken.None));
            Assert.Equal(503, other.StatusCode);
            Assert.Equal(1, otherAttempts);
        }

        [Fact]
        public async Task InFlightSuccessDoesNotResetNewerRateLimitStreak()
        {
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                retryRateLimit: true, timings: new TuneInRefreshTimings());
            var firstResponse = new TaskCompletionSource<XDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var continueSecond = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstRequest = new DirectoryRequest();
            firstRequest.Parameters["id"] = "first";
            var secondRequest = new DirectoryRequest();
            secondRequest.Parameters["id"] = "second";
            var first = session.FetchAsync(firstRequest, () => firstResponse.Task, CancellationToken.None);
            var attempts = 0;
            async Task<XDocument> Limited()
            {
                var attempt = ++attempts;
                if (attempt == 2)
                {
                    secondStarted.SetResult(true);
                    await continueSecond.Task;
                }
                if (attempt <= 7) throw new TuneInProviderResponseException(429);
                return XDocument.Parse("<opml><body/></opml>");
            }
            var second = session.FetchAsync(secondRequest, Limited, CancellationToken.None);
            await secondStarted.Task;
            firstResponse.SetResult(XDocument.Parse("<opml><body/></opml>"));
            await first;
            continueSecond.SetResult(true);
            await Assert.ThrowsAsync<TuneInProviderResponseException>(() => second);
            Assert.Equal(7, attempts);
        }

        [Fact]
        public async Task SuccessQueuedBeforeRateLimitResetsStreakWhenActuallySentAfterIt()
        {
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => DateTime.UtcNow,
                retryRateLimit: true, timings: new TuneInRefreshTimings());
            var limited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var observed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var startSuccess = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstRequest = new DirectoryRequest();
            firstRequest.Parameters["id"] = "limited";
            var secondRequest = new DirectoryRequest();
            secondRequest.Parameters["id"] = "queued";
            var attempts = 0;
            async Task<XDocument> FetchLimited()
            {
                var attempt = ++attempts;
                if (attempt == 1)
                {
                    TuneInCatalogueSession.MarkRequestStarted();
                    await limited.Task;
                }
                else if (attempt == 2) await resume.Task;
                if (attempt <= 7)
                {
                    TuneInCatalogueSession.MarkResponseReceived(429);
                    if (attempt == 1) observed.SetResult(true);
                    throw new TuneInProviderResponseException(429);
                }
                return XDocument.Parse("<opml><body/></opml>");
            }
            async Task<XDocument> FetchQueued()
            {
                await startSuccess.Task;
                TuneInCatalogueSession.MarkRequestStarted();
                return XDocument.Parse("<opml><body/></opml>");
            }
            var first = session.FetchAsync(firstRequest, FetchLimited, CancellationToken.None);
            var second = session.FetchAsync(secondRequest, FetchQueued, CancellationToken.None);
            limited.SetResult(true);
            await observed.Task;
            startSuccess.SetResult(true);
            await second;
            resume.SetResult(true);
            await first;
            Assert.Equal(8, attempts);
        }

        [Theory]
        [InlineData(301, 0)]
        [InlineData(240, 70)]
        public async Task RateLimitWaitBudgetRejectsExcessWithoutRetryingEarly(int firstDelay, int secondDelay)
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var pacer = new TuneInRequestPacer(() => now, (delay, token) =>
            {
                token.ThrowIfCancellationRequested();
                now += delay;
                return Task.CompletedTask;
            });
            var timings = new TuneInRefreshTimings(TimeSpan.FromMinutes(5));
            Task<HttpResponseInfo> Limited(int seconds) => Task.FromResult(new HttpResponseInfo
            {
                StatusCode = (HttpStatusCode)429,
                Headers = new Dictionary<string, string> { ["Retry-After"] = seconds.ToString() }
            });
            using (await pacer.SendAsync(() => Limited(firstDelay), 3, CancellationToken.None, true, timings)) { }
            if (secondDelay != 0)
            {
                using (await pacer.SendAsync(() => Task.FromResult(new HttpResponseInfo
                    { StatusCode = HttpStatusCode.OK }), 3, CancellationToken.None, true, timings)) { }
                using (await pacer.SendAsync(() => Limited(secondDelay), 3, CancellationToken.None, true, timings)) { }
            }
            var before = now;
            var sent = false;
            await Assert.ThrowsAsync<TuneInRateLimitWaitExceededException>(() => pacer.SendAsync(() =>
            {
                sent = true;
                return Task.FromResult(new HttpResponseInfo { StatusCode = HttpStatusCode.OK });
            }, 3, CancellationToken.None, true, timings));
            Assert.False(sent);
            Assert.Equal(before, now);
        }

        [Fact]
        public async Task CatalogSessionUsesSharedPacerWaitBudget()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var pacer = new TuneInRequestPacer(() => now, (delay, _) =>
            {
                now += delay;
                return Task.CompletedTask;
            });
            var timings = new TuneInRefreshTimings(TimeSpan.FromMinutes(5));
            var session = new TuneInCatalogueSession(null, TimeSpan.FromMinutes(15), () => now,
                retryRateLimit: true, timings: timings);
            var attempts = 0;
            await Assert.ThrowsAsync<TuneInRateLimitWaitExceededException>(() => session.FetchAsync(
                new DirectoryRequest(), () => TuneInRequests.ReadCatalogAsync(pacer, _ =>
                {
                    attempts++;
                    return Task.FromResult(new HttpResponseInfo
                    {
                        StatusCode = (HttpStatusCode)429,
                        Headers = new Dictionary<string, string> { ["Retry-After"] = "301" }
                    });
                }, 3, CancellationToken.None, TimeSpan.FromSeconds(90), timings), CancellationToken.None));
            Assert.Equal(1, attempts);
        }

        [Theory]
        [InlineData("45", 45, false, 1)]
        [InlineData("invalid", 30, true, 7)]
        [InlineData(null, 30, false, 2)]
        public async Task RefreshRetriesRateLimitedPageWithinRunBudget(
            string retryAfter, int seconds, bool persistent, int limitedAttempts)
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var pacer = new TuneInRequestPacer(() => now, (delay, token) =>
            {
                token.ThrowIfCancellationRequested();
                now += delay;
                return Task.CompletedTask;
            });
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var sportAttempts = new List<DateTime>();
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                if (request.Parameters["c"] == "sports")
                {
                    using var response = await pacer.SendAsync(() =>
                    {
                        sportAttempts.Add(now);
                        return Task.FromResult(new HttpResponseInfo
                        {
                            StatusCode = sportAttempts.Count <= limitedAttempts ? (HttpStatusCode)429 : HttpStatusCode.OK,
                            Headers = retryAfter == null ? null : new Dictionary<string, string> { ["Retry-After"] = retryAfter }
                        });
                    }, 3, token, catalogueRequest: true);
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new TuneInProviderResponseException((int)response.StatusCode);
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-rate-limit-{Guid.NewGuid():N}.xml");
            try
            {
                var store = new TuneInRefreshStore(path);
                var imports = 0;
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        Assert.Equal(2, ReadStagedTree(staged, token).Count);
                        imports++;
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal(persistent ? 7 : limitedAttempts + 1, sportAttempts.Count);
                Assert.Equal(TimeSpan.FromSeconds(seconds), sportAttempts[1] - sportAttempts[0]);
                if (limitedAttempts > 1)
                    Assert.Equal(TimeSpan.FromSeconds(60), sportAttempts[2] - sportAttempts[1]);
                var status = refresh.Status();
                Assert.Equal(sportAttempts.Count + 1, status.RequestsStarted);
                Assert.Equal(Math.Min(limitedAttempts, 6), status.RateLimitRetries);
                Assert.Equal(0, status.ActiveRequests);
                Assert.True(status.CatalogPagesCached > 0);
                Assert.Equal(TuneInCatalogueSession.MaxRefreshPages, status.CatalogPagesLimit);
                Assert.Equal(429, status.LastHttpStatus);
                if (persistent)
                {
                    Assert.Equal(TimeSpan.FromSeconds(120), sportAttempts[3] - sportAttempts[2]);
                    Assert.Equal("Error", status.State);
                    Assert.Contains("rate limit reached", status.Phase);
                    Assert.Null(store.Read());
                    Assert.Equal(0, imports);
                }
                else
                {
                    Assert.Equal("Completed", status.State);
                    Assert.Equal(1, imports);
                    Assert.Null(store.Read().DirtyCategory);
                }
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task ScheduledRefreshRunsAfterRestartWhenSavedDueDatePasses()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            var fetches = 0;
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                Interlocked.Increment(ref fetches);
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-scheduled-restart-{Guid.NewGuid():N}.xml");
            TuneInRefresh Create() => new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) => { ReadStagedTree(staged, token); return Task.CompletedTask; },
                null, clock: () => now, timeoutOverride: TimeSpan.FromSeconds(10));
            try
            {
                using (var first = Create())
                {
                    first.Start();
                    await WaitUntilIdle(first);
                    Assert.True(first.Status().HasCompleteBaseline);
                    first.CheckSchedules();
                }
                now = now.AddHours(6);
                using (var restarted = Create())
                {
                    restarted.CheckSchedules();
                    await WaitUntilIdle(restarted);
                    Assert.Equal("Completed", restarted.Status().State);
                    Assert.Equal(2, fetches);
                }
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".schedule");
            }
        }

        [Fact]
        public async Task DueScheduleCanRefreshUnrelatedCategoryWithoutClearingScopedDebt()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "sports", IntervalHours = 6 });
            var requests = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, token) =>
            {
                lock (requests) requests.Add(request.Parameters["c"]);
                return Task.FromResult(XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-scheduled-reconcile-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, restriction, token) =>
                {
                    if (restriction == null) ReadStagedTree(staged, token);
                    else staged.Read(restriction, token);
                    return Task.CompletedTask;
                },
                null, clock: () => now, allowScopedImport: true);
            try
            {
                using (var first = Create())
                {
                    first.Start();
                    await WaitUntilIdle(first);
                    first.CheckSchedules();
                }
                var checkpoint = store.Read();
                checkpoint.DirtyCategory = "talk";
                checkpoint.DirtyImportWasScoped = true;
                store.Write(checkpoint);
                store.WriteRecovery(new TuneInRefreshRecovery
                {
                    ConfigurationKey = directory.Snapshot().Key, RequestedCategory = "talk", Phase = "import"
                });
                now = now.AddHours(6);
                requests.Clear();
                using (var restarted = Create())
                {
                    restarted.CheckSchedules();
                    await WaitUntilIdle(restarted);
                    Assert.Equal("Completed", restarted.Status().State);
                    Assert.Equal(new[] { "sports" }, requests);
                    Assert.Equal("talk", Assert.Single(store.Read().RecoveryDebts).Category);
                    Assert.Equal(now.AddHours(6), Assert.Single(store.ReadSchedules().Slots).DueUtc);
                    restarted.Start("talk");
                    await WaitUntilIdle(restarted);
                    Assert.True(restarted.Status().State == "Completed", restarted.GetFailureLog()?.Text);
                    Assert.Null(store.Read().DirtyCategory);
                    Assert.Equal(new[] { "sports", "talk" }, requests);
                }
            }
            finally
            {
                store.Clear();
                store.ClearRecovery();
                store.ClearDiscovery();
                File.Delete(path + ".schedule");
            }
        }

        [Fact]
        public async Task DueSchedulesPrioritizeOutstandingScopedRecovery()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            fixture.Config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "sports", IntervalHours = 6 });
            using var refresh = fixture.Create(allowScoped: true, clock: () => now);
            refresh.Start();
            await WaitUntilIdle(refresh);
            refresh.CheckSchedules();
            fixture.Version++;
            fixture.Manager.SkipDescendants = true;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("talk", Assert.Single(fixture.Store.Read().RecoveryDebts).Category);
            fixture.Manager.SkipDescendants = false;
            while (fixture.Requests.TryDequeue(out _)) { }

            now = now.AddHours(6);
            refresh.CheckSchedules();
            await WaitUntilIdle(refresh);
            Assert.Equal("talk", fixture.Requests.First());
            Assert.Empty(fixture.Store.Read().RecoveryDebts);
            while (fixture.Requests.TryDequeue(out _)) { }
            refresh.CheckSchedules();
            await WaitUntilIdle(refresh);
            Assert.Equal("sports", fixture.Requests.First());
        }

        [Theory]
        [InlineData("needs-import", "sports")]
        [InlineData("root-changed", "sports")]
        [InlineData("needs-import", "talk")]
        [InlineData("root-changed", "talk")]
        public async Task DueScheduleWaitsWhenScopedImportIsNotAvailable(string reason, string scheduledCategory)
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            using var fixture = new ExperimentalImportFixture();
            fixture.Config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = scheduledCategory, IntervalHours = 6 });
            using var refresh = fixture.Create(allowScoped: true, clock: () => now);
            refresh.Start();
            await WaitUntilIdle(refresh);
            refresh.CheckSchedules();
            fixture.Version++;
            fixture.Manager.SkipDescendants = true;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            var checkpoint = fixture.Store.Read();
            Assert.Equal("talk", Assert.Single(checkpoint.RecoveryDebts).Category);
            if (reason == "needs-import") checkpoint.NeedsImport = true;
            else
            {
                var sports = checkpoint.Categories.Single(category => category.Category == "sports");
                sports.Folders.Single(folder => folder.Id == sports.RootId).Id = "changed";
                sports.RootId = "changed";
                sports.Fingerprint = TuneInStagedImport.Fingerprint(sports.Folders);
            }
            fixture.Store.Write(checkpoint);
            while (fixture.Requests.TryDequeue(out _)) { }

            now = now.AddHours(6);
            refresh.CheckSchedules();
            Assert.False(refresh.Status().Busy);
            Assert.True(refresh.Status().ScheduleWaitingForRecovery);
            Assert.Empty(fixture.Requests);
            Assert.Equal(now, Assert.Single(fixture.Store.ReadSchedules().Slots).DueUtc);
        }

        [Fact]
        public async Task BaselineRequiredPreservesResumedRecoveryEvidence()
        {
            using var fixture = new ExperimentalImportFixture();
            fixture.Store.WriteRecovery(new TuneInRefreshRecovery
            {
                ConfigurationKey = new ConfigurationSnapshot(fixture.Config).Key,
                RequestedCategory = "talk",
                Phase = "import"
            });
            using var refresh = fixture.Create(allowScoped: true);
            Assert.True(refresh.Status().HasUnassociatedRecovery);
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            Assert.Equal("BaselineRequired", refresh.Status().State);
            var recovery = fixture.Store.ReadRecovery();
            Assert.NotNull(recovery);
            Assert.Equal("talk", recovery.RequestedCategory);
            Assert.Equal("import", recovery.Phase);
            Assert.True(refresh.Status().HasUnassociatedRecovery);
        }

        [Fact]
        public async Task SavedScheduleStartsOnlyAnEnabledDueCategoryAndDoesNotOverlap()
        {
            var now = new DateTime(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            var scopeKey = new ConfigurationSnapshot(config).Key;
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "sports", IntervalHours = 6 });
            Assert.Equal(scopeKey, new ConfigurationSnapshot(config).Key);
            ConfigurationSnapshot.Validate(config);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fetches = 0;
            var directory = new TuneInDirectory(() => config, async (request, token) =>
            {
                Assert.Equal("talk", request.Parameters["c"]);
                if (Interlocked.Increment(ref fetches) > 1)
                {
                    entered.TrySetResult(true);
                    await release.Task.WaitAsync(token);
                }
                return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-scheduled-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        ReadStagedTree(staged, token);
                        return Task.CompletedTask;
                    }, null, clock: () => now, timeoutOverride: TimeSpan.FromSeconds(10));
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.True(refresh.Status().HasCompleteBaseline);
                refresh.CheckSchedules();
                now = now.AddHours(6).AddSeconds(-1);
                refresh.CheckSchedules();
                Assert.Equal("Completed", refresh.Status().State);
                now = now.AddSeconds(1);
                refresh.CheckSchedules();
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    refresh.CheckSchedules();
                    Assert.Throws<InvalidOperationException>(() => refresh.Start("talk"));
                    Assert.Equal(2, fetches);
                }
                finally { release.TrySetResult(true); }
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                refresh.CheckSchedules();
                Assert.False(refresh.Status().Busy);
                Assert.Equal(2, fetches);
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(true, "talk")]
        [InlineData(false, "sports")]
        public async Task DiscoveryFailureRequiresAChoiceAndWaitingRequestsRunInOrder(bool retry, string first)
        {
        var config = new PluginConfiguration
        {
            SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true,
            EnableSports = true, EnablePodcasts = true
        };
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fail = false;
        var pause = false;
        var fetched = new List<string>();
        var directory = new TuneInDirectory(() => config, async (request, token) =>
        {
            if (fail) throw new InvalidDataException("Discovery failed");
            var name = request.Parameters.TryGetValue("c", out var category) ? category : "(no category)";
            fetched.Add(name);
            if (pause)
            {
                entered.TrySetResult(name);
                await release.Task.WaitAsync(token);
            }
            return XDocument.Parse("<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>");
        });
        var channel = new TuneInChannel(directory);
        var path = Path.Combine(Path.GetTempPath(), $"tunein-queued-{Guid.NewGuid():N}.xml");
        try
        {
            using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) =>
                {
                    ReadStagedTree(staged, token);
                    return Task.CompletedTask;
                }, null);
            refresh.Start();
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            var baselinePodcastRequest = fetched[2];
            fetched.Clear();
            fail = true;
            refresh.Start("talk");
            await WaitUntilIdle(refresh);
            var choice = refresh.Start("sports");
            Assert.True(choice.RecoveryChoiceRequired);
            Assert.False(choice.Busy);
            Assert.Equal("talk", choice.RecoveryCategory);
            Assert.Null(choice.DirtyCategory);
            fail = false;
            pause = true;
            var started = refresh.Start("sports", choice.RecoveryId, retry);
            Assert.Equal(first, started.ActiveRequest);
            Assert.Equal(first, await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            if (!retry) refresh.Start("talk");
            var queued = refresh.Start("podcast");
            Assert.Equal(new[] { retry ? "sports" : "talk", "podcast" }, queued.QueuedRequests);
            Assert.Equal(0, queued.QueueSlotsAvailable);
            Assert.Throws<InvalidOperationException>(() => refresh.Start());
            Assert.Throws<InvalidOperationException>(() => refresh.Start("sports"));
            release.TrySetResult(true);
            await WaitUntilIdle(refresh);
            Assert.Equal("Completed", refresh.Status().State);
            Assert.Empty(refresh.Status().QueuedRequests);
            Assert.Equal(new[] { first, retry ? "sports" : "talk", baselinePodcastRequest }, fetched);
        }
        finally { File.Delete(path); }
        }

        [Fact]
        public async Task FavoritesRequiresABaselineAndThenImportsWithoutFetchingMusic()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, Username = "tester",
                EnableFavorites = true, EnableMusic = true
            };
            config.Music.Add(new CatalogSelection { Id = "g2698", Enabled = true });
            var requests = new List<string>();
            var imports = new List<Dictionary<string, string[]>>();
            var favoriteStation = "s2";
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var scope = request.Parameters.TryGetValue("id", out var id) ? id : request.Parameters["c"];
                requests.Add(scope);
                var station = scope == "presets" ? favoriteStation : "s1";
                return Task.FromResult(XDocument.Parse(
                    $"<opml><body><outline type='audio' guide_id='{station}' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-favorites-{Guid.NewGuid():N}.xml");
            try
            {
                using var refresh = new TuneInRefresh(directory, new TuneInRefreshStore(path), () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports.Add(ReadStagedTree(staged, token));
                        return Task.CompletedTask;
                    }, null);
                refresh.Start("presets");
                await WaitUntilIdle(refresh);
                var status = refresh.Status();
                Assert.Equal("presets", status.Category);
                Assert.Equal("BaselineRequired", status.State);
                Assert.False(status.HasCompleteBaseline);
                Assert.Contains("Refresh all enabled categories", status.Phase);
                Assert.Empty(requests);
                Assert.Empty(imports);
                Assert.Null(status.DirtyCategory);

                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.True(refresh.Status().HasCompleteBaseline);
                Assert.True(new TuneInRefreshStore(path).Read().CompleteBaseline);
                var store = new TuneInRefreshStore(path);
                var legacy = store.Read();
                legacy.CompleteBaseline = null;
                store.Write(legacy);
                using (var restarted = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => Task.CompletedTask, null))
                {
                    Assert.True(restarted.Status().HasCompleteBaseline);
                    Assert.True(restarted.ChannelRegistered());
                }
                using (var unregistered = new TuneInRefresh(directory, store, () => null,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, __, ___, ____) => Task.CompletedTask, null))
                    Assert.False(unregistered.ChannelRegistered());
                Assert.Equal(new[] { "presets", "g2698" }, requests);
                var baseline = Assert.Single(imports);
                requests.Clear();
                favoriteStation = "s3";

                refresh.Start("presets");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { "presets" }, requests);
                Assert.Equal(2, imports.Count);
                Assert.Equal(Assert.Single(baseline["Music"]), Assert.Single(imports[1]["Music"]));
                Assert.Contains(Assert.Single(baseline["My Favorites"]), imports[1]["My Favorites"]);
                Assert.Equal(2, imports[1]["My Favorites"].Length);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task EnablingCategoriesPreservesCompletedListingsAndAllowsIncrementalRefreshAfterRestart()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, EnableSports = true
            };
            var fetched = new List<string>();
            var failFavorites = false;
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                var category = request.Parameters["c"];
                fetched.Add(category);
                if (failFavorites && category == "presets") throw new InvalidDataException("Discovery failed");
                return Task.FromResult(XDocument.Parse(
                    "<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-add-categories-{Guid.NewGuid():N}.xml");
            var store = new TuneInRefreshStore(path);
            var imported = new List<Dictionary<string, string[]>>();
            TuneInRefresh Make() => new TuneInRefresh(directory, store, () => channel,
                (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                (_, staged, __, token) =>
                {
                    imported.Add(ReadStagedTree(staged, token));
                    return Task.CompletedTask;
                }, null);
            try
            {
                using (var refresh = Make())
                {
                    refresh.Start();
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    fetched.Clear();
                    refresh.UpdateConfiguration(() =>
                    {
                        config.Username = "tester";
                        config.EnableFavorites = true;
                        config.EnablePodcasts = true;
                    });
                    var state = refresh.Status();
                    Assert.All(state.Categories.Where(category => category.Category == "talk" || category.Category == "sports"),
                        category => Assert.Equal("Imported", category.State));
                    Assert.All(state.Categories.Where(category => category.Category == "presets" || category.Category == "podcast"),
                        category => Assert.Equal("No recorded refresh", category.State));
                    Assert.Empty(fetched);
                    Assert.Single(imported);
                }
                using (var refresh = Make())
                {
                    Assert.Equal(2, refresh.Status().Categories.Count(category => category.State == "Imported"));
                    failFavorites = true;
                    refresh.Start("presets");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Error", refresh.Status().State);
                    Assert.Single(imported);
                    Assert.Equal(2, store.Read().Categories.Count);
                    Assert.Equal(new[] { "presets", "podcast" }, store.Read().PendingCategories);

                    failFavorites = false;
                    fetched.Clear();
                    refresh.Start("presets");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Equal(new[] { "presets" }, fetched);
                    Assert.Equal(new[] { "My Favorites", "Talk", "Sports" }, imported[1].Keys);
                    var snapshot = directory.Snapshot();
                    Assert.All(imported[1]["Talk"], id => Assert.Equal("talk", directory.Resolve(snapshot, id).Category));
                    Assert.All(imported[1]["Sports"], id => Assert.Equal("sports", directory.Resolve(snapshot, id).Category));
                    Assert.Equal(new[] { "podcast" }, store.Read().PendingCategories);

                    fetched.Clear();
                    refresh.Start("podcast");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Single(fetched);
                    Assert.Equal(4, imported[2].Count);
                    Assert.All(refresh.Status().Categories, category => Assert.Equal("Imported", category.State));
                    Assert.Empty(store.Read().PendingCategories);

                    refresh.UpdateConfiguration(() => config.EnableSports = false);
                    Assert.DoesNotContain(refresh.Status().Categories, category => category.Category == "sports");
                    fetched.Clear();
                    refresh.Start("presets");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Equal(new[] { "presets" }, fetched);
                    Assert.DoesNotContain("Sports", imported[3].Keys);

                    refresh.UpdateConfiguration(() => config.Username = "different-user");
                    Assert.Equal("Imported", refresh.Status().Categories.Single(category => category.Category == "talk").State);
                    Assert.DoesNotContain(store.Read().Categories, category => category.Category == "presets");
                    Assert.DoesNotContain("presets", store.Read().PendingCategories);
                    fetched.Clear();
                    refresh.Start("talk");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("BaselineRequired", refresh.Status().State);
                    Assert.Empty(fetched);
                    refresh.Start("presets");
                    await WaitUntilIdle(refresh);
                    Assert.Equal("Completed", refresh.Status().State);
                    Assert.Equal(new[] { "presets" }, fetched);
                    Assert.Equal(3, imported[4].Count);
                }
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public async Task InterruptedFirstImportOfANewCategoryCannotBeOmittedByTheNextRefresh()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true
            };
            var fetched = new List<string>();
            var directory = new TuneInDirectory(() => config, (request, _) =>
            {
                fetched.Add(request.Parameters["c"]);
                return Task.FromResult(XDocument.Parse(
                    "<opml><body><outline type='audio' guide_id='s1' text='Radio'/></body></opml>"));
            });
            var channel = new TuneInChannel(directory);
            var path = Path.Combine(Path.GetTempPath(), $"tunein-pending-import-{Guid.NewGuid():N}.xml");
            try
            {
                var store = new TuneInRefreshStore(path);
                var failImport = false;
                var imports = 0;
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        imports++;
                        ReadStagedTree(staged, token);
                        if (failImport) throw new InvalidOperationException("Import partially applied");
                        return Task.CompletedTask;
                    }, null);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                refresh.UpdateConfiguration(() => config.EnableSports = true);
                failImport = true;
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal("sports", store.Read().DirtyCategory);
                Assert.Contains("sports", store.Read().PendingCategories);

                fetched.Clear();
                var choice = refresh.Start("talk");
                refresh.Start("talk", choice.RecoveryId, false);
                await WaitUntilIdle(refresh);
                Assert.Equal("BaselineRequired", refresh.Status().State);
                Assert.Empty(fetched);
                Assert.Equal(2, imports);
                Assert.Equal("sports", store.Read().DirtyCategory);

                failImport = false;
                refresh.Start("sports");
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Equal(new[] { "sports" }, fetched);
                Assert.Equal("sports", store.Read().DirtyCategory);
                Assert.Empty(store.Read().PendingCategories);

                fetched.Clear();
                refresh.Start();
                await WaitUntilIdle(refresh);
                Assert.Equal("Completed", refresh.Status().State);
                Assert.Null(store.Read().DirtyCategory);
                Assert.Equal(new[] { "sports", "talk" }, fetched);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void SavedItemRebindingRequiresAnUnchangedAuthorizedCategoryAndValidSignature()
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableFavorites = true, Username = "first"
            };
            var directory = new TuneInDirectory(() => config, (_, __) =>
                throw new InvalidOperationException("Rebinding must not fetch the provider."));
            var previous = directory.Snapshot();
            var id = directory.Register(previous, new NavigationEntry { Category = "presets", Name = "My Favorites" });
            config.EnableTalk = true;
            var current = directory.Snapshot();
            var rebind = directory.CategoryRebinder(previous, current, "presets");
            Assert.Equal("presets", directory.Resolve(current, rebind(id)).Category);
            Assert.Throws<InvalidOperationException>(() => rebind(id.Substring(0, id.Length - 5) + "AAAAA"));

            config.Username = "second";
            var changedUser = directory.Snapshot();
            Assert.Throws<InvalidOperationException>(() => directory.CategoryRebinder(current, changedUser, "presets"));
            config.Username = "first";
            config.EnableFavorites = false;
            var disabled = directory.Snapshot();
            Assert.Throws<InvalidOperationException>(() => directory.CategoryRebinder(current, disabled, "presets"));
            Assert.Throws<InvalidOperationException>(() => directory.Resolve(disabled, id));
        }

        private static async Task WaitUntilIdle(TuneInRefresh refresh, TimeSpan? wait = null)
        {
            using var timeout = new CancellationTokenSource(wait ?? TimeSpan.FromSeconds(15));
            while (refresh.Status().Busy) await Task.Delay(10, timeout.Token);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ManualRetryReusesFailedImportOnlyWhileDiscoveryIsFresh(bool expired)
        {
            var config = new PluginConfiguration
            {
                SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true, AllowPartialCatalogImport = true
            };
            var now = DateTime.UtcNow;
            var fetches = 0;
            var imports = 0;
            var directory = new TuneInDirectory(() => config, (_, __) =>
            {
                fetches++;
                return Task.FromResult(XDocument.Parse("<opml><body>"
                    + "<outline type='audio' guide_id='s1' text='Radio'/>"
                    + "<outline type='link' URL='https://opml.radiotime.com/Browse.ashx?id=c1#bad'/>"
                    + "</body></opml>"));
            });
            var store = new TuneInRefreshStore(Path.Combine(Path.GetTempPath(), $"tunein-manual-retry-{Guid.NewGuid():N}.xml"));
            var channel = new TuneInChannel(directory);
            try
            {
                using var refresh = new TuneInRefresh(directory, store, () => channel,
                    (c, folder, session, strict, token) => c.GetRefreshChannelItems(folder, session, strict, token),
                    (_, staged, __, token) =>
                    {
                        if (++imports == 1) staged.Read(null, token);
                        else Assert.Single(ReadStagedTree(staged, token)["Talk"]);
                        return Task.CompletedTask;
                    }, null, clock: () => now);
                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Error", refresh.Status().State);
                Assert.Contains("Folders served: 1/2", refresh.GetFailureLog().Text);
                Assert.Equal("talk", store.Read().DirtyCategory);
                if (expired) now = now.AddHours(48);

                refresh.Start("talk");
                await WaitUntilIdle(refresh);
                Assert.Equal("Partial", refresh.Status().State);
                Assert.Equal(1, refresh.Status().SkippedBrowseLinks);
                Assert.Equal(expired ? 2 : 1, fetches);
                Assert.Equal(2, imports);
                Assert.True(store.Read().Categories.Single().DiscoveryPartial);
                Assert.Equal(expired ? "talk" : null, store.Read().DirtyCategory);
            }
            finally
            {
                store.Clear();
                store.ClearDiscovery();
            }
        }

        private static Dictionary<string, string[]> ReadStagedTree(TuneInStagedImport staged, CancellationToken token,
            int maxRefreshLevel = int.MaxValue, bool names = false)
        {
            string[] ReadDescendants(string id, int level) => level > maxRefreshLevel ? Array.Empty<string>()
                : staged.Read(id, token).Items.SelectMany(item => item.Type == ChannelItemType.Folder
                    ? ReadDescendants(item.Id, level + 1) : new[] { names ? item.Name : item.Id }).ToArray();
            return staged.Read(null, token).Items.ToDictionary(root => root.Name, root => ReadDescendants(root.Id, 2));
        }
    }
}
