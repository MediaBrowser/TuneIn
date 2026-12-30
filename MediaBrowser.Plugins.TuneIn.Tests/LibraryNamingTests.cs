using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Plugins.TuneIn;
using Moq;
using System;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class LibraryNamingTests
    {
        [Fact]
        public void IdentityIgnoresDisplayNameAndRenamingCanBeReset()
        {
            var id = Guid.NewGuid();
            var channel = new Channel { InternalId = 12, Name = "Existing custom name" };
            var library = new Mock<ILibraryManager>(MockBehavior.Strict);
            library.Setup(item => item.GetNewItemId("Channel TuneIn", typeof(Channel))).Returns(id);
            library.Setup(item => item.GetItemById(id)).Returns(channel);
            library.Setup(item => item.GetItemById(channel.ParentId)).Returns((BaseItem)null);
            library.Setup(item => item.UpdateItem(channel, null, ItemUpdateType.MetadataEdit));
            Assert.Same(channel, TuneInLibraryIdentity.Require(library.Object));
            Assert.Equal("Radio", TuneInLibraryIdentity.Rename(library.Object, "Existing custom name", " Radio ", false));
            Assert.Equal("Radio", channel.Name);
            Assert.Equal("TuneIn", TuneInLibraryIdentity.Rename(library.Object, "Radio", null, true));
            Assert.Equal("TuneIn", channel.Name);
            library.Verify(item => item.UpdateItem(channel, null, ItemUpdateType.MetadataEdit), Times.Exactly(2));
        }

        [Fact]
        public void MissingOrWrongTypeIdentityFailsWithoutMutatingAnotherLibrary()
        {
            var id = Guid.NewGuid();
            var library = new Mock<ILibraryManager>();
            library.Setup(item => item.GetNewItemId("Channel TuneIn", typeof(Channel))).Returns(id);
            Assert.Null(TuneInLibraryIdentity.Find(library.Object));
            Assert.Throws<InvalidOperationException>(() => TuneInLibraryIdentity.Rename(library.Object, "TuneIn", "Radio", false));
            library.Setup(item => item.GetItemById(id)).Returns(new Folder { InternalId = 12, Name = "Other" });
            Assert.Throws<InvalidOperationException>(() => TuneInLibraryIdentity.Find(library.Object));
            library.Verify(item => item.UpdateItem(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>()), Times.Never);
        }

        [Fact]
        public void RenameRejectsStaleOrInvalidNamesAndRollsBackFailedWrites()
        {
            var id = Guid.NewGuid();
            var channel = new Channel { InternalId = 12, Name = "Radio" };
            var library = new Mock<ILibraryManager>();
            library.Setup(item => item.GetNewItemId("Channel TuneIn", typeof(Channel))).Returns(id);
            library.Setup(item => item.GetItemById(id)).Returns(channel);
            Assert.Throws<InvalidOperationException>(() => TuneInLibraryIdentity.Rename(library.Object, "stale", "New", false));
            foreach (var invalid in new[] { "", "  ", "Bad\nname", new string('x', 101) })
                Assert.Throws<ArgumentException>(() => TuneInLibraryIdentity.Rename(library.Object, "Radio", invalid, false));
            library.Setup(item => item.UpdateItem(channel, It.IsAny<BaseItem>(), ItemUpdateType.MetadataEdit))
                .Throws(new InvalidOperationException("Write failed"));
            Assert.Throws<InvalidOperationException>(() => TuneInLibraryIdentity.Rename(library.Object, "Radio", "New", false));
            Assert.Equal("Radio", channel.Name);
        }

        [Fact]
        public void NamingEndpointsRequireAdminAuthorization()
        {
            Assert.Single(typeof(GetTuneInLibraryName).GetCustomAttributes(typeof(AuthenticatedAttribute), false));
            Assert.Single(typeof(SetTuneInLibraryName).GetCustomAttributes(typeof(AuthenticatedAttribute), false));
            Assert.Equal("Admin", ((AuthenticatedAttribute)Attribute.GetCustomAttribute(
                typeof(SetTuneInLibraryName), typeof(AuthenticatedAttribute))).Roles);
        }
    }
}
