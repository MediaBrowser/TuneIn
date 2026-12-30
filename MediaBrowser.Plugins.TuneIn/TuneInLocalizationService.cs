using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using System;
using System.Collections.Generic;
using System.IO;

namespace MediaBrowser.Plugins.TuneIn
{
    [Route("/TuneIn/Localization/{Locale}", "GET")]
    [Authenticated(Roles = "Admin")]
    public sealed class GetTuneInLocalization
    {
        public string Locale { get; set; }
        public bool Bundled { get; set; }
    }

    public sealed class TuneInLocalizationService : IService, IRequiresRequest
    {
        private static readonly HashSet<string> LibraryLanguages = new HashSet<string>(StringComparer.Ordinal)
        {
            "en", "de", "ja",
            "nl-NL", "fr-FR", "de-DE", "hi-IN", "it-IT", "ja-JP", "ko-KR", "pt-PT",
            "ru-RU", "zh-CN", "es-ES", "sv-SV", "zh-TW", "tr-TR", "en-GB", "en-US"
        };

        internal static bool IsSupportedLibraryLanguage(string locale) => LibraryLanguages.Contains(locale);

        private readonly IHttpResultFactory resultFactory;
        private readonly TuneInLocalizationStore store;

        public TuneInLocalizationService(IHttpResultFactory resultFactory, IApplicationPaths paths)
            : this(resultFactory, CreateStore(paths))
        {
        }

        internal TuneInLocalizationService(IHttpResultFactory resultFactory, TuneInLocalizationStore store)
        {
            this.resultFactory = resultFactory ?? throw new ArgumentNullException(nameof(resultFactory));
            this.store = store ?? throw new ArgumentNullException(nameof(store));
        }

        public IRequest Request { get; set; }

        public object Get(GetTuneInLocalization request)
        {
            if (Request == null) throw new UnauthorizedAccessException("TuneIn localization requires administrator access.");
            if (request == null) throw new ArgumentNullException(nameof(request));
            Request.CancellationToken.ThrowIfCancellationRequested();
            byte[] bytes = null;
            foreach (var locale in TuneInLocalizationStore.FallbackLocales(request.Locale))
            {
                bytes = request.Bundled ? null : store.Read(locale);
                if (bytes == null)
                {
                    using (var stream = TryOpenBundledCatalog(locale))
                    {
                        if (stream != null)
                        {
                            using (var buffer = new MemoryStream())
                            {
                                stream.CopyTo(buffer);
                                bytes = buffer.ToArray();
                            }
                        }
                    }
                }
                if (bytes != null) break;
            }
            if (bytes == null) throw new InvalidOperationException("The bundled English translation catalog is missing.");
            Request.CancellationToken.ThrowIfCancellationRequested();
            return resultFactory.GetResult(Request, new ReadOnlyMemory<byte>(bytes), "application/json", null);
        }

        private static TuneInLocalizationStore CreateStore(IApplicationPaths paths)
        {
            if (paths == null) throw new ArgumentNullException(nameof(paths));
            using (var stream = OpenBundledCatalog("en"))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                var english = TuneInLocalizationStore.Parse(buffer.ToArray());
                var root = string.IsNullOrEmpty(paths.PluginConfigurationsPath) ? null
                    : Path.Combine(paths.PluginConfigurationsPath, "TuneInLocalization");
                return new TuneInLocalizationStore(root, english.Strings);
            }
        }

        internal static Stream OpenBundledCatalog(string locale)
        {
            return TryOpenBundledCatalog(locale)
                ?? throw new ArgumentException("The requested translation is not bundled.", nameof(locale));
        }

        internal static string BundledCategoryName(string locale, string canonical)
        {
            if (string.IsNullOrEmpty(locale) || locale == "en") return canonical;
            foreach (var fallback in TuneInLocalizationStore.FallbackLocales(locale))
            {
                using (var stream = TryOpenBundledCatalog(fallback))
                {
                    if (stream == null) continue;
                    using (var buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        var catalog = TuneInLocalizationStore.Parse(buffer.ToArray());
                        if (catalog.Strings.TryGetValue("categoryLabels." + canonical, out var translated))
                            return translated;
                    }
                }
            }
            return canonical;
        }

        private static Stream TryOpenBundledCatalog(string locale)
        {
            var normalized = TuneInLocalizationStore.NormalizeLocale(locale);
            var name = "MediaBrowser.Plugins.TuneIn.Localization." + normalized + ".json";
            return typeof(TuneInLocalizationService).Assembly.GetManifestResourceStream(name);
        }
    }
}
