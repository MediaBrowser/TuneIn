using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Channels;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;

namespace MediaBrowser.Plugins.TuneIn
{
    public class TuneInChannel : IChannel, IRequiresMediaInfoCallback, IHasChannelFeatures
    {
        private readonly IHttpClient _httpClient;
        private readonly ILogger _logger;
        private readonly TuneInDirectory directory;
        private readonly IServerApplicationHost serverHost;
        private readonly object catalogueGate = new object();
        private string browseKey;
        private TuneInCatalogueSession browseCache;

        public TuneInChannel(IHttpClient httpClient, ILogManager logManager, IApplicationHost appHost,
            IServerApplicationHost serverHost)
            : this(TuneInRequests.Directory(httpClient, appHost), null, logManager.GetLogger(typeof(TuneInChannel).Name),
                serverHost ?? throw new ArgumentNullException(nameof(serverHost)))
        {
        }

        internal TuneInChannel(TuneInDirectory directory, IHttpClient httpClient = null, ILogger logger = null,
            IServerApplicationHost serverHost = null)
        {
            this.directory = directory;
            _httpClient = httpClient;
            _logger = logger;
            this.serverHost = serverHost;
        }

        public string DataVersion => "49";
        public ChannelFeatures Features => new ChannelFeatures { ShowRootFoldersAtTopLevel = false };
        public string Description => "Listen to online radio, find streaming music radio and streaming talk radio with TuneIn.";
        public bool IsEnabledFor(string userId) => true;

        public Task<ChannelItemResult> GetChannelItems(InternalChannelItemQuery query, CancellationToken cancellationToken)
        {
            var snapshot = directory.Snapshot();
            directory.CheckCurrent(snapshot, cancellationToken);
            TuneInCatalogueSession session;
            lock (catalogueGate)
            {
                if (browseKey != snapshot.Key)
                {
                    browseKey = snapshot.Key;
                    browseCache = new TuneInCatalogueSession(null, TimeSpan.FromSeconds(30), () => DateTime.UtcNow, strictBudget: false);
                }
                session = browseCache;
            }
            return new TuneInBrowsing(directory, GetDefaultImages).GetItemsAsync(query.FolderId, cancellationToken, session, snapshot);
        }

        public Task<IEnumerable<MediaSourceInfo>> GetChannelItemMediaInfo(string id, CancellationToken cancellationToken) =>
            new TuneInPlayback(directory, _httpClient, message => _logger?.Warn(message))
                .GetSourcesAsync(id, serverHost, cancellationToken);

        public Task<DynamicImageResponse> GetChannelImage(ImageType type, CancellationToken cancellationToken)
        {
            switch (type)
            {
                case ImageType.Thumb:
                case ImageType.Backdrop:
                case ImageType.Primary:
                    {
                        var path = GetType().Namespace + ".Images." + type.ToString().ToLower() + ".png";

                        return Task.FromResult(new DynamicImageResponse
                        {
                            Format = ImageFormat.Png,
                            Stream = GetType().Assembly.GetManifestResourceStream(path)
                        });
                    }
                default:
                    throw new ArgumentException("Unsupported image type: " + type);
            }
        }

        public IEnumerable<ImageType> GetSupportedChannelImages()
        {
            return new List<ImageType>
            {
                ImageType.Thumb,
                ImageType.Backdrop,
                ImageType.Primary
            };
        }

        public string Name
        {
            get { return "TuneIn"; }
        }

        public string HomePageUrl
        {
            get { return "http://www.tunein.com/"; }
        }

        public ChannelParentalRating ParentalRating
        {
            get { return ChannelParentalRating.GeneralAudience; }
        }

        public String GetDefaultImages(String name)
        {
            if (name == "Local Radio")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-localradio.png";
            if (name == "By Language")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-bylanguage.png";
            if (name == "By Location")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-bylocation.png";
            if (name == "Music")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-music.png";
            if (name == "My Favorites")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-myfavs.png";
            if (name == "Podcasts")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-podcasts.png";
            if (name == "Sports")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-sports.png";
            if (name == "Talk")
                return "https://raw.githubusercontent.com/snazy2000/MediaBrowser.Channels/master/MediaBrowser.Plugins.TuneIn/Images/tunein-talk.png";
            return "";
        }
    }
}
