using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace StatisticsAnalysisTool.Localization;

// Albion's localization.xml carries every game text in about 13 languages. The client only
// shows the interface language and falls back to English, so it keeps just those languages,
// one compact read-only table per language (language -> key -> text). Keeping all languages
// in nested immutable dictionaries cost hundreds of megabytes of resident memory.
internal sealed class GameLocalizationStore
{
    internal static readonly StringComparer KeyComparer = StringComparer.OrdinalIgnoreCase;

    private readonly FrozenDictionary<string, FrozenDictionary<string, string>> _byLanguage;

    internal static readonly GameLocalizationStore Empty = new(FrozenDictionary<string, FrozenDictionary<string, string>>.Empty);

    private GameLocalizationStore(FrozenDictionary<string, FrozenDictionary<string, string>> byLanguage) =>
        _byLanguage = byLanguage;

    internal IReadOnlyCollection<string> Languages => _byLanguage.Keys;

    internal int Count => _byLanguage.Values.Sum(table => table.Count);

    internal bool HasLanguage(string language) =>
        !string.IsNullOrEmpty(language) && _byLanguage.ContainsKey(language);

    internal bool TryGet(string language, string key, out string text)
    {
        text = string.Empty;
        if (string.IsNullOrEmpty(language) || string.IsNullOrEmpty(key) ||
            !_byLanguage.TryGetValue(language, out var table) ||
            !table.TryGetValue(key, out var value) || string.IsNullOrEmpty(value))
            return false;

        text = value;
        return true;
    }

    internal IReadOnlyCollection<string> AllTranslations(string key)
    {
        if (string.IsNullOrEmpty(key))
            return [];

        var result = new List<string>(_byLanguage.Count);
        foreach (var table in _byLanguage.Values)
        {
            if (table.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) &&
                !result.Contains(value, KeyComparer))
                result.Add(value);
        }
        return result;
    }

    internal static ISet<string> LanguagesToKeep(params string[] languages) =>
        new HashSet<string>(languages.Where(language => !string.IsNullOrWhiteSpace(language)), KeyComparer);

    // From the extractor's tu -> (language -> text) map, keeping only the wanted languages.
    internal static GameLocalizationStore FromUnits(
        IReadOnlyDictionary<string, Dictionary<string, string>> units, ISet<string> languages)
    {
        if (units is null || units.Count == 0 || languages.Count == 0)
            return Empty;

        var tables = NewTables(languages);
        foreach (var (key, translations) in units)
        {
            if (string.IsNullOrEmpty(key) || translations is null)
                continue;
            foreach (var (language, text) in translations)
            {
                if (language is not null && tables.TryGetValue(language, out var table))
                    table[key] = text ?? string.Empty;
            }
        }
        return Freeze(tables);
    }

    // Streams localization.xml and never materializes the languages it does not keep.
    internal static async Task<GameLocalizationStore> FromXmlAsync(
        Stream stream, ISet<string> languages, CancellationToken cancellationToken = default)
    {
        if (languages.Count == 0)
            return Empty;

        var tables = NewTables(languages);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            IgnoreWhitespace = true,
            DtdProcessing = DtdProcessing.Ignore
        });

        string currentKey = null;
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element && reader.Name == "tu")
            {
                currentKey = reader.GetAttribute("tuid") ?? string.Empty;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Name == "tuv" && currentKey != null)
            {
                var language = reader.GetAttribute("xml:lang");
                if (string.IsNullOrEmpty(language) || !tables.TryGetValue(language, out var table))
                    continue;
                if (await reader.ReadAsync().ConfigureAwait(false) && reader.Name == "seg")
                    table[currentKey] = await reader.ReadElementContentAsStringAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.Name == "tu")
            {
                currentKey = null;
            }
        }
        return Freeze(tables);
    }

    private static Dictionary<string, Dictionary<string, string>> NewTables(ISet<string> languages) =>
        languages.ToDictionary(language => language, _ => new Dictionary<string, string>(KeyComparer), KeyComparer);

    private static GameLocalizationStore Freeze(Dictionary<string, Dictionary<string, string>> tables) =>
        new(tables
            .Where(pair => pair.Value.Count > 0)
            .ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToFrozenDictionary(KeyComparer), KeyComparer));
}
