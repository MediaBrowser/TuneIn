using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace MediaBrowser.Plugins.TuneIn
{
    [DataContract]
    internal sealed class TuneInLocalizationCatalog
    {
        [DataMember(Name = "schemaVersion", IsRequired = true)]
        public int SchemaVersion { get; set; }

        [DataMember(Name = "locale", IsRequired = true)]
        public string Locale { get; set; }

        [DataMember(Name = "strings", IsRequired = true)]
        public Dictionary<string, string> Strings { get; set; }
    }

    internal sealed class TuneInLocalizationStore
    {
        internal const int MaximumCatalogBytes = 512 * 1024;
        private static readonly object Gate = new object();
        private static readonly Regex LocalePattern = new Regex(
            @"\A[a-z]{2,3}(?:-[a-z0-9]{2,8})*\z", RegexOptions.CultureInvariant);
        private static readonly Regex PlaceholderPattern = new Regex(
            @"\{([a-zA-Z][a-zA-Z0-9_]*)\}", RegexOptions.CultureInvariant);
        private static readonly Regex PluralKeyPattern = new Regex(
            @"\A(.+)\.(zero|one|two|few|many|other)(?:_(zero|one|two|few|many|other))?\z",
            RegexOptions.CultureInvariant);
        private readonly string root;
        private readonly IReadOnlyDictionary<string, string> english;

        internal TuneInLocalizationStore(string root, IReadOnlyDictionary<string, string> english)
        {
            this.root = root;
            this.english = english ?? throw new ArgumentNullException(nameof(english));
        }

        internal static string NormalizeLocale(string locale)
        {
            if (string.IsNullOrEmpty(locale) || locale.Length > 64)
                throw new ArgumentException("Invalid translation locale.", nameof(locale));
            var normalized = locale.ToLowerInvariant();
            if (!LocalePattern.IsMatch(normalized))
                throw new ArgumentException("Invalid translation locale.", nameof(locale));
            return normalized;
        }

        internal static IEnumerable<string> FallbackLocales(string requested)
        {
            var locale = NormalizeLocale(requested);
            var hasScript = Regex.IsMatch(locale, @"\A[a-z]{2,3}-[a-z]{4}(?:-|\z)",
                RegexOptions.CultureInvariant);
            while (locale != null)
            {
                yield return locale;
                if (locale == "en") yield break;
                var separator = locale.LastIndexOf('-');
                locale = separator < 0 || (hasScript && locale.IndexOf('-') == separator)
                    ? null : locale.Substring(0, separator);
            }
            yield return "en";
        }

        internal static TuneInLocalizationCatalog Parse(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumCatalogBytes)
                throw new ArgumentException("Translation catalog size is invalid.", nameof(bytes));
            new UTF8Encoding(false, true).GetString(bytes);
            using (var stream = new MemoryStream(bytes, false))
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(stream, new XmlDictionaryReaderQuotas
            {
                MaxDepth = 8,
                MaxStringContentLength = 10000,
                MaxArrayLength = 4096,
                MaxBytesPerRead = 4096,
                MaxNameTableCharCount = MaximumCatalogBytes
            }))
                return (TuneInLocalizationCatalog)new DataContractJsonSerializer(
                    typeof(TuneInLocalizationCatalog),
                    new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).ReadObject(reader);
        }

        internal void Validate(string locale, byte[] bytes)
        {
            var expectedLocale = NormalizeLocale(locale);
            var catalog = Parse(bytes);
            if (catalog == null || catalog.SchemaVersion != 1
                || NormalizeLocale(catalog.Locale) != expectedLocale
                || catalog.Strings == null || catalog.Strings.Count == 0 || catalog.Strings.Count > 4096)
                throw new InvalidDataException("Translation catalog metadata is invalid.");
            foreach (var item in catalog.Strings)
            {
                if (!english.TryGetValue(item.Key, out var source))
                {
                    var match = PluralKeyPattern.Match(item.Key);
                    var fallback = match.Success
                        ? match.Groups[1].Value + ".other" + (match.Groups[3].Success ? "_other" : "")
                        : null;
                    if (fallback == null || !english.TryGetValue(fallback, out source))
                        throw new InvalidDataException("Unknown translation key: " + item.Key);
                }
                if (string.IsNullOrEmpty(item.Value) || item.Value.Length > 10000
                    || !SamePlaceholders(source, item.Value))
                    throw new InvalidDataException("Invalid translation value or placeholders: " + item.Key);
            }
        }

        internal void Install(string locale, byte[] bytes)
        {
            var normalized = NormalizeLocale(locale);
            Validate(normalized, bytes);
            lock (Gate)
            {
                EnsureRoot();
                var destination = Path.Combine(root, normalized + ".json");
                RejectReparsePoint(destination);
                var temporary = Path.Combine(root, ".translation-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    if (File.Exists(destination)) File.Replace(temporary, destination, null);
                    else File.Move(temporary, destination);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
        }

        internal byte[] Read(string locale)
        {
            var normalized = NormalizeLocale(locale);
            if (string.IsNullOrWhiteSpace(root)) return null;
            lock (Gate)
            {
                if (!Directory.Exists(root)) return null;
                RejectReparsePoint(root);
                var path = Path.Combine(root, normalized + ".json");
                if (!File.Exists(path)) return null;
                RejectReparsePoint(path);
                byte[] bytes;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var buffer = new MemoryStream())
                {
                    if (stream.Length <= 0 || stream.Length > MaximumCatalogBytes)
                        throw new InvalidDataException("Stored translation catalog size is invalid.");
                    var block = new byte[8192];
                    int count;
                    while ((count = stream.Read(block, 0, block.Length)) > 0)
                    {
                        if (buffer.Length + count > MaximumCatalogBytes)
                            throw new InvalidDataException("Stored translation catalog size is invalid.");
                        buffer.Write(block, 0, count);
                    }
                    bytes = buffer.ToArray();
                }
                Validate(normalized, bytes);
                return bytes;
            }
        }

        private void EnsureRoot()
        {
            if (string.IsNullOrWhiteSpace(root))
                throw new InvalidOperationException("Translation storage is unavailable.");
            Directory.CreateDirectory(root);
            RejectReparsePoint(root);
        }

        private static void RejectReparsePoint(string path)
        {
            if ((File.Exists(path) || Directory.Exists(path))
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Translation storage cannot use symbolic links or reparse points.");
        }

        private static bool SamePlaceholders(string source, string value)
        {
            var expected = PlaceholderPattern.Matches(source).Cast<Match>()
                .Select(match => match.Groups[1].Value).OrderBy(name => name, StringComparer.Ordinal);
            var actual = PlaceholderPattern.Matches(value).Cast<Match>()
                .Select(match => match.Groups[1].Value).OrderBy(name => name, StringComparer.Ordinal);
            return expected.SequenceEqual(actual, StringComparer.Ordinal);
        }
    }
}
