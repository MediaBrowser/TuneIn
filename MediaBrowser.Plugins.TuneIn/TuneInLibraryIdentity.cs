using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Library;
using System;
using System.Linq;

namespace MediaBrowser.Plugins.TuneIn
{
    internal static class TuneInLibraryIdentity
    {
        internal const string ProviderName = "TuneIn";

        internal static Channel Find(ILibraryManager library)
        {
            if (library == null) throw new ArgumentNullException(nameof(library));
            var id = library.GetNewItemId("Channel " + ProviderName, typeof(Channel));
            if (id == Guid.Empty) throw new InvalidOperationException("The TuneIn channel identity is unavailable.");
            var item = library.GetItemById(id);
            if (item == null) return null;
            if (!(item is Channel channel))
                throw new InvalidOperationException("The TuneIn channel identity belongs to an unexpected item.");
            return channel;
        }

        internal static Channel Require(ILibraryManager library) =>
            Find(library) ?? throw new InvalidOperationException("The TuneIn channel is unavailable. Refresh channels and try again.");

        internal static string Rename(ILibraryManager library, string expectedName, string requestedName, bool reset)
        {
            if (expectedName == null) throw new ArgumentException("The current library name is required.");
            var name = reset ? ProviderName : requestedName?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Any(char.IsControl))
                throw new ArgumentException("Use a library name of 1 to 100 characters without control characters.");
            var channel = Require(library);
            if (!string.Equals(channel.Name, expectedName, StringComparison.Ordinal))
                throw new InvalidOperationException("The library name changed. Reload it before saving.");
            if (channel.Name == name) return name;
            var previous = channel.Name;
            channel.Name = name;
            try { library.UpdateItem(channel, library.GetItemById(channel.ParentId), ItemUpdateType.MetadataEdit); }
            catch { channel.Name = previous; throw; }
            return name;
        }
    }
}
