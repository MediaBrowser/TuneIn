using MediaBrowser.Common;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Channels;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;
using MediaBrowser.Model.Tasks;
using System;

namespace MediaBrowser.Plugins.TuneIn
{
    [Route("/TuneIn/Library/Name", "GET")]
    [Authenticated(Roles = "Admin")]
    public sealed class GetTuneInLibraryName : IReturn<TuneInLibraryName> { }

    [Route("/TuneIn/Library/Name", "POST")]
    [Authenticated(Roles = "Admin")]
    public sealed class SetTuneInLibraryName : IReturn<TuneInLibraryName>
    {
        public string ExpectedName { get; set; }
        public string Name { get; set; }
        public bool Reset { get; set; }
    }

    public sealed class TuneInLibraryName
    {
        public string Name { get; set; }
    }

    public sealed class TuneInLibraryNameService : IService, IRequiresRequest
    {
        private readonly ILibraryManager library;
        private readonly TuneInRefresh refresh;
        public IRequest Request { get; set; }

        public TuneInLibraryNameService(IHttpClient client, IApplicationHost host, IApplicationPaths paths,
            IChannelManager manager, ILogManager logManager, ILibraryManager library, ITaskManager tasks)
        {
            this.library = library ?? throw new ArgumentNullException(nameof(library));
            refresh = TuneInRefreshService.GetShared(client, host, paths, manager, logManager, library, tasks);
        }

        public TuneInLibraryName Get(GetTuneInLibraryName request)
        {
            EnsureAdmin();
            return new TuneInLibraryName { Name = TuneInLibraryIdentity.Require(library).Name };
        }

        public TuneInLibraryName Post(SetTuneInLibraryName request)
        {
            EnsureAdmin();
            if (request == null) throw new ArgumentNullException(nameof(request));
            string name = null;
            refresh.WithIdleSettings(() => Plugin.Instance.SettingsLock.WithUnlockedSettings(() =>
                name = TuneInLibraryIdentity.Rename(library, request.ExpectedName, request.Name, request.Reset)));
            return new TuneInLibraryName { Name = name };
        }

        private void EnsureAdmin()
        {
            if (Request == null) throw new UnauthorizedAccessException("TuneIn library naming requires administrator access.");
        }
    }
}
