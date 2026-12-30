using System;
using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Plugins.TuneIn.Configuration;
using System.IO;
using MediaBrowser.Model.Drawing;

namespace MediaBrowser.Plugins.TuneIn
{
    /// <summary>
    /// Class Plugin
    /// </summary>
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage
    {
        internal const int DiscoveryImportRiskVersion = 2;
        private readonly object configurationGate = new object();
        
        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            SettingsLock = new TuneInSettingsLockStore(string.IsNullOrEmpty(applicationPaths.DataPath)
                ? null : Path.Combine(applicationPaths.DataPath, "tunein-fork-settings-lock.xml"),
                () => Configuration.SettingsSaved);
            RefreshStatePath = string.IsNullOrEmpty(applicationPaths.PluginConfigurationsPath)
                ? null : Path.Combine(applicationPaths.PluginConfigurationsPath, "TuneIn.refresh.xml");
            var artworkRoot = string.IsNullOrEmpty(applicationPaths.PluginConfigurationsPath)
                ? null : Path.Combine(applicationPaths.PluginConfigurationsPath, "TuneInArtwork");
            TuneInCategoryArtwork.GenreFolder = artworkRoot == null ? null : Path.Combine(artworkRoot, "genres");
            TuneInCategoryArtwork.LanguageFolder = artworkRoot == null ? null : Path.Combine(artworkRoot, "languages");
            TuneInCategoryArtwork.LocationFolder = artworkRoot == null ? null : Path.Combine(artworkRoot, "locations");
            TuneInCategoryArtwork.CategoryFolder = artworkRoot == null ? null : Path.Combine(artworkRoot, "categories");
            TuneInRefreshService.ArtworkStatusCache.Invalidate();
            ArtworkRoot = artworkRoot;
            if (artworkRoot != null)
                foreach (var scope in TuneInCategoryArtwork.Scopes) TuneInArtworkInstall.Recover(artworkRoot, scope);
            Instance = this;
        }

        internal TuneInSettingsLockStore SettingsLock { get; }
        internal string RefreshStatePath { get; }
        internal string ArtworkRoot { get; }

        internal TuneInSettingsLock LockSettingsOnPanelOpen()
        {
            lock (configurationGate)
                return SettingsLock.OnPanelOpen(Configuration.SettingsSaved);
        }

        public IEnumerable<PluginPageInfo> GetPages()
        {
            return new[]
            {
                new PluginPageInfo
                {
                    Name = "tunein",
                    DisplayName = "TuneIn",
                    EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html",
                    IsMainConfigPage = true,
                    EnableInMainMenu = true,
                    EnableInUserMenu = false,
                    MenuIcon = ReadMenuIcon()
                },
                new PluginPageInfo
                {
                    Name = "tuneinjs",
                    EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.js"
                },
                new PluginPageInfo
                {
                    Name = "tuneinlocalization",
                    EmbeddedResourcePath = GetType().Namespace + ".Configuration.localization.js"
                }
            };
        }

        private static string ReadMenuIcon()
        {
            using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream("MediaBrowser.Plugins.TuneIn.Images.tunein-menu.svg")
                ?? throw new InvalidOperationException("The TuneIn menu icon is missing."))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        public override void UpdateConfiguration(BasePluginConfiguration configuration)
        {
            var value = (PluginConfiguration)configuration;
            ConfigurationSnapshot.Validate(value);
            lock (configurationGate)
            {
                // These values are server-owned; clients cannot replace them when saving settings.
                value.NavigationSecret = Configuration.NavigationSecret;
                value.HasStartedCatalogRefresh = Configuration.HasStartedCatalogRefresh;
                value.SkipOptionalStartupChecks = Configuration.SkipOptionalStartupChecks;
                // Only SaveDiagnosticsIssueRepository (compare-and-swap under this gate) may change the reporting
                // destination, so a full save from a stale tab cannot overwrite or race a newer repository save.
                value.DiagnosticsIssueRepository = Configuration.DiagnosticsIssueRepository;
                TuneInRefreshService.UpdateConfiguration(() =>
                {
                    var accepted = ApplyDiscoveryRiskAcceptance(Configuration, value, DateTime.UtcNow);
                    SettingsLock.SaveConfiguration(() =>
                    {
                        var previousSaved = value.SettingsSaved;
                        value.SettingsSaved = true;
                        try { base.UpdateConfiguration(value); }
                        catch
                        {
                            value.SettingsSaved = previousSaved;
                            throw;
                        }
                        TuneInRequests.Pacer.ConfigurationChanged();
                        discoveryRiskToken = null;
                        if (!value.CaptureCatalogErrorResponse) TuneInResponseDiagnostics.Clear();
                        if (accepted) TuneInRefreshService.LogDiscoveryRiskAcceptance();
                        TuneInPlayback.CancelChangedScopes();
                    });
                });
            }
        }

        private string discoveryRiskToken;
        private DateTime discoveryRiskTokenExpiresUtc;

        internal string AcknowledgeDiscoveryRisk(int version, bool accepted, TuneInRefresh refresh)
        {
            if (!accepted || version != DiscoveryImportRiskVersion)
                throw new InvalidOperationException("Accept the current experimental discovery import risk notice.");
            lock (configurationGate)
            {
                string token = null;
                refresh.WithIdleSettings(() => SettingsLock.WithUnlockedSettings(() =>
                {
                    token = Guid.NewGuid().ToString("N");
                    discoveryRiskToken = token;
                    discoveryRiskTokenExpiresUtc = DateTime.UtcNow.AddMinutes(10);
                }));
                return token;
            }
        }

        private bool ApplyDiscoveryRiskAcceptance(PluginConfiguration previous, PluginConfiguration value, DateTime now)
        {
            var token = value.DiscoveryImportRiskToken;
            value.DiscoveryImportRiskToken = null;
            var alreadyAccepted = previous.EnableDiscoveryProgressiveImport
                && previous.DiscoveryImportRiskVersion == DiscoveryImportRiskVersion
                && previous.DiscoveryImportRiskAcceptedUtc.HasValue;
            if (!value.EnableDiscoveryProgressiveImport)
            {
                value.DiscoveryImportRiskVersion = 0;
                value.DiscoveryImportRiskAcceptedUtc = null;
                return false;
            }
            if (alreadyAccepted)
            {
                value.DiscoveryImportRiskVersion = previous.DiscoveryImportRiskVersion;
                value.DiscoveryImportRiskAcceptedUtc = previous.DiscoveryImportRiskAcceptedUtc;
                return false;
            }
            if (string.IsNullOrEmpty(token) || token != discoveryRiskToken || now >= discoveryRiskTokenExpiresUtc)
                throw new InvalidOperationException("Accept the experimental discovery import risk notice before enabling it.");
            value.DiscoveryImportRiskVersion = DiscoveryImportRiskVersion;
            value.DiscoveryImportRiskAcceptedUtc = now;
            return true;
        }

        internal void SaveDiagnosticsIssueRepository(string repository, string expected)
        {
            lock (configurationGate)
            {
                var value = Configuration;
                var previous = value.DiagnosticsIssueRepository;
                if (!string.Equals(string.IsNullOrEmpty(previous) ? null : previous, expected, StringComparison.Ordinal))
                    throw new InvalidOperationException("The reporting destination changed in another session. Reload settings and choose it again.");
                // Only the reporting destination changes, so the settings lock and all other saved values stay as they are.
                value.DiagnosticsIssueRepository = repository;
                try { base.UpdateConfiguration(value); }
                catch
                {
                    value.DiagnosticsIssueRepository = previous;
                    throw;
                }
            }
        }

        internal void MarkCatalogRefreshStarted()
        {
            lock (configurationGate)
            {
                if (Configuration.HasStartedCatalogRefresh) return;
                var value = Configuration;
                value.HasStartedCatalogRefresh = true;
                // Persist server-owned history without resetting active refresh state or requiring unlocked settings.
                base.UpdateConfiguration(value);
            }
        }

        internal void SetOptionalStartupChecks(bool skip, TuneInRefresh refresh)
        {
            lock (configurationGate)
            {
                refresh.SetSettingsLock(() =>
                {
                    var value = Configuration;
                    if (skip && !(value.SchemaVersion == 1 && value.ConfigurationCompleted && value.SettingsSaved
                        && refresh.Status().HasSuccessfulCategoryRefresh))
                        throw new InvalidOperationException("Save complete settings and finish a successful category refresh before skipping optional checks.");
                    SettingsLock.WithUnlockedSettings(() =>
                    {
                        var previous = value.SkipOptionalStartupChecks;
                        value.SkipOptionalStartupChecks = skip;
                        try { base.UpdateConfiguration(value); }
                        catch
                        {
                            value.SkipOptionalStartupChecks = previous;
                            throw;
                        }
                    });
                    return true;
                });
            }
        }

        private Guid _id = new Guid("10b82431-f939-4507-a8e2-9509dd3fd6ae");
        public override Guid Id
        {
            get { return _id; }
        }

        /// <summary>
        /// Gets the name of the plugin
        /// </summary>
        /// <value>The name.</value>
        public override string Name
        {
            get { return "TuneIn"; }
        }

        /// <summary>
        /// Gets the description.
        /// </summary>
        /// <value>The description.</value>
        public override string Description
        {
            get
            {
                return "TuneIn streams in your collection.";
            }
        }

        public Stream GetThumbImage() => TuneInCategoryArtwork.Open(TuneInCategoryArtwork.ChannelArtwork);

        public ImageFormat ThumbImageFormat
        {
            get
            {
                return ImageFormat.Png;
            }
        }

        /// <summary>
        /// Gets the instance.
        /// </summary>
        /// <value>The instance.</value>
        public static Plugin Instance { get; private set; }
    }
}
