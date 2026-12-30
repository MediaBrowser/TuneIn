using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Entities;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class LibraryThumbnailTests
    {
        [Fact]
        public async Task PluginAndChannelUseBundledLibraryArtwork()
        {
            var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
            var directory = new TuneInDirectory(() => new PluginConfiguration(), (_, __) => throw new Exception("Unexpected provider request."));
            var channel = new TuneInChannel(directory);
            using var expected = typeof(Plugin).Assembly.GetManifestResourceStream("MediaBrowser.Plugins.TuneIn.Images.tunein-library.png");
            Assert.NotNull(expected);
            using var buffer = new MemoryStream();
            expected.CopyTo(buffer);
            var bytes = buffer.ToArray();
            Assert.NotEmpty(bytes);
            using var thumbnail = plugin.GetThumbImage();
            Assert.NotNull(thumbnail);
            using var thumbnailBytes = new MemoryStream();
            thumbnail.CopyTo(thumbnailBytes);
            Assert.Equal(bytes, thumbnailBytes.ToArray());
            foreach (var type in new[] { ImageType.Primary, ImageType.Thumb, ImageType.Backdrop })
            {
                var image = await channel.GetChannelImage(type, CancellationToken.None);
                using var actual = new MemoryStream();
                using (image.Stream) image.Stream.CopyTo(actual);
                Assert.Equal(bytes, actual.ToArray());
            }
            Assert.Equal("50", channel.DataVersion);
        }
    }
}
