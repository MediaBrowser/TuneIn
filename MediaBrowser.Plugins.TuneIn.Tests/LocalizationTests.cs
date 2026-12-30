using MediaBrowser.Controller.Net;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Services;
using MediaBrowser.Plugins.TuneIn;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class LocalizationTests
    {
        [Theory]
        [InlineData("en")]
        [InlineData("DE")]
        [InlineData("ja")]
        [InlineData("nl")]
        [InlineData("fr")]
        [InlineData("hi")]
        [InlineData("it")]
        [InlineData("ko")]
        [InlineData("pt-pt")]
        [InlineData("ru")]
        [InlineData("zh-cn")]
        [InlineData("zh-hans")]
        [InlineData("es")]
        [InlineData("sv")]
        [InlineData("zh-tw")]
        [InlineData("zh-hant")]
        [InlineData("tr")]
        public void BundledCatalogsAreAvailable(string locale)
        {
            using (var stream = TuneInLocalizationService.OpenBundledCatalog(locale))
            using (var reader = new StreamReader(stream))
                Assert.Contains("\"schemaVersion\": 1", reader.ReadToEnd());
        }

        [Theory]
        [InlineData("../en")]
        [InlineData("en.json")]
        [InlineData("zz")]
        [InlineData("")]
        public void InvalidOrUnavailableCatalogsAreRejected(string locale)
        {
            Assert.Throws<ArgumentException>(() => TuneInLocalizationService.OpenBundledCatalog(locale));
        }

        [Fact]
        public void CatalogEndpointRequiresAnAdministratorRequest()
        {
            var attribute = (AuthenticatedAttribute)Attribute.GetCustomAttribute(
                typeof(GetTuneInLocalization), typeof(AuthenticatedAttribute));
            Assert.Equal("Admin", attribute.Roles);
            var service = new TuneInLocalizationService(Mock.Of<IHttpResultFactory>(), Mock.Of<IApplicationPaths>());
            Assert.Throws<UnauthorizedAccessException>(() => service.Get(new GetTuneInLocalization { Locale = "en" }));
        }

        [Theory]
        [InlineData("de-CH", "de")]
        [InlineData("ja-JP", "ja")]
        [InlineData("fr-CA", "fr")]
        [InlineData("pt-PT", "pt-pt")]
        [InlineData("pt-BR", "en")]
        [InlineData("zh-CN", "zh-cn")]
        [InlineData("zh-TW", "zh-tw")]
        [InlineData("zh-Hans-CN", "zh-hans")]
        [InlineData("zh-Hant-TW", "zh-hant")]
        [InlineData("zh-Hani-CN", "en")]
        public void CatalogEndpointFallsBackToBundledLanguageOrEnglish(string requested, string expected)
        {
            byte[] expectedBytes;
            using (var stream = TuneInLocalizationService.OpenBundledCatalog(expected))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                expectedBytes = buffer.ToArray();
            }
            var request = Mock.Of<IRequest>();
            var factory = new Mock<IHttpResultFactory>();
            factory.Setup(item => item.GetResult(request,
                It.Is<ReadOnlyMemory<byte>>(bytes => bytes.ToArray().SequenceEqual(expectedBytes)),
                "application/json", null)).Returns("fallback");
            var service = new TuneInLocalizationService(factory.Object, Mock.Of<IApplicationPaths>())
            {
                Request = request
            };
            Assert.Equal("fallback", service.Get(new GetTuneInLocalization { Locale = requested }));
            Assert.Equal("fallback", service.Get(new GetTuneInLocalization { Locale = requested, Bundled = true }));
        }

        [Theory]
        [InlineData("de-CH", new[] { "de-ch", "de", "en" })]
        [InlineData("zh-Hant-TW", new[] { "zh-hant-tw", "zh-hant", "en" })]
        [InlineData("en", new[] { "en" })]
        [InlineData("en-US", new[] { "en-us", "en" })]
        public void LocaleFallbackDoesNotDropAnExplicitScript(string requested, string[] expected)
        {
            Assert.Equal(expected, TuneInLocalizationStore.FallbackLocales(requested));
        }

        [Fact]
        public void ExplicitScriptDoesNotUseAnAmbiguousInstalledBaseLanguage()
        {
            var root = Path.Combine(Path.GetTempPath(), "tunein-localization-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInLocalizationStore(root, new Dictionary<string, string> { ["greeting"] = "Hello" });
            try
            {
                store.Install("zh", Encoding.UTF8.GetBytes(
                    "{\"schemaVersion\":1,\"locale\":\"zh\",\"strings\":{\"greeting\":\"Generic\"}}"));
                byte[] response = null;
                var request = Mock.Of<IRequest>();
                var factory = new Mock<IHttpResultFactory>();
                factory.Setup(item => item.GetResult(request, It.IsAny<ReadOnlyMemory<byte>>(), "application/json", null))
                    .Callback<IRequest, ReadOnlyMemory<byte>, string, IDictionary<string, string>>(
                        (unused, bytes, type, headers) => response = bytes.ToArray())
                    .Returns("ok");
                var service = new TuneInLocalizationService(factory.Object, store) { Request = request };
                Assert.Equal("ok", service.Get(new GetTuneInLocalization { Locale = "zh-Hani-CN" }));
                Assert.Equal("en", TuneInLocalizationStore.Parse(response).Locale);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Fact]
        public void InvalidUpdateDoesNotReplaceThePreviousCatalog()
        {
            var root = Path.Combine(Path.GetTempPath(), "tunein-localization-" + Guid.NewGuid().ToString("N"));
            var store = new TuneInLocalizationStore(root, new Dictionary<string, string>
            {
                ["greeting"] = "Hello {name}"
            });
            try
            {
                var valid = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"locale\":\"de\",\"strings\":{\"greeting\":\"Hallo {name}\"}}");
                var invalid = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"locale\":\"de\",\"strings\":{\"greeting\":\"Hallo\"}}");
                Assert.Null(store.Read("de"));
                store.Install("de", valid);
                Assert.Equal(valid, store.Read("DE"));
                Assert.Throws<InvalidDataException>(() => store.Install("de", invalid));
                Assert.Equal(valid, store.Read("de"));
                Assert.Throws<ArgumentException>(() => store.Install("../de", valid));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Fact]
        public void CatalogValidationRejectsUnexpectedKeysLocalesAndOversizedData()
        {
            var store = new TuneInLocalizationStore(null, new Dictionary<string, string> { ["greeting"] = "Hello {name}" });
            byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);
            Assert.Throws<InvalidDataException>(() => store.Validate("de",
                Bytes("{\"schemaVersion\":1,\"locale\":\"de\",\"strings\":{\"other\":\"Hallo\"}}")));
            Assert.Throws<InvalidDataException>(() => store.Validate("de",
                Bytes("{\"schemaVersion\":1,\"locale\":\"ja\",\"strings\":{\"greeting\":\"Hallo {name}\"}}")));
            Assert.Throws<ArgumentException>(() => store.Validate("de", new byte[TuneInLocalizationStore.MaximumCatalogBytes + 1]));
            Assert.ThrowsAny<Exception>(() => store.Validate("de",
                Bytes("{\"schemaVersion\":1,\"locale\":\"de\",\"strings\":{\"greeting\":\"Hallo {name}\",\"greeting\":\"Hallo\"}}")));
        }

        [Fact]
        public void AdditionalPluralFormsMustMatchTheirEnglishOtherForm()
        {
            var store = new TuneInLocalizationStore(null, new Dictionary<string, string>
            {
                ["pages.other"] = "{count} pages",
                ["removal.other_other"] = "{folders} folders and {stations} stations"
            });
            byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);
            store.Validate("pl", Bytes("{\"schemaVersion\":1,\"locale\":\"pl\",\"strings\":{\"pages.few\":\"{count} strony\",\"removal.few_many\":\"{folders} foldery i {stations} stacji\"}}"));
            Assert.Throws<InvalidDataException>(() => store.Validate("pl", Bytes("{\"schemaVersion\":1,\"locale\":\"pl\",\"strings\":{\"pages.few\":\"strony\"}}")));
            Assert.Throws<InvalidDataException>(() => store.Validate("pl", Bytes("{\"schemaVersion\":1,\"locale\":\"pl\",\"strings\":{\"missing.few\":\"{count}\"}}")));
        }

        [Theory]
        [InlineData("de")]
        [InlineData("ja")]
        [InlineData("nl")]
        [InlineData("fr")]
        [InlineData("hi")]
        [InlineData("it")]
        [InlineData("ko")]
        [InlineData("pt-pt")]
        [InlineData("ru")]
        [InlineData("zh-cn")]
        [InlineData("zh-hans")]
        [InlineData("es")]
        [InlineData("sv")]
        [InlineData("zh-tw")]
        [InlineData("zh-hant")]
        [InlineData("tr")]
        public void BundledTranslationsPassServerValidation(string locale)
        {
            byte[] Read(string name)
            {
                using (var stream = TuneInLocalizationService.OpenBundledCatalog(name))
                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    return buffer.ToArray();
                }
            }
            var english = TuneInLocalizationStore.Parse(Read("en"));
            var store = new TuneInLocalizationStore(null, english.Strings);
            store.Validate(locale, Read(locale));
            var translated = TuneInLocalizationStore.Parse(Read(locale));
            foreach (var key in new[] { "overlap.hint", "overlap.guide", "changes.title", "changes.selections.label",
                "changes.selections.text", "changes.names.label", "changes.names.text", "changes.cancel.label",
                "changes.cancel.text", "changes.recovery.label", "changes.recovery.text" })
                Assert.True(translated.Strings.ContainsKey(key), locale + " is missing " + key);
        }

    }
}
