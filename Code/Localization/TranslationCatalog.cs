using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace AutoLaneBalance.Localization;

// Loaded once. This class has no game dependency, and never performs I/O when
// the player changes language. English is the authoritative key set.
internal sealed class TranslationCatalog
{
    internal const string FallbackLocale = "en-US";
    internal const string ResourcePrefix = "AutoLaneBalance.Locales.";
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> locales =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlyDictionary<string, string> English { get; }

    internal static TranslationCatalog FromAssembly(Assembly assembly, Action<string> warning = null)
    {
        var ids = new List<string>();
        foreach (string name in assembly.GetManifestResourceNames())
            if (name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
                ids.Add(name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - 5));
        return new TranslationCatalog(ids, id => assembly.GetManifestResourceStream(ResourcePrefix + id + ".json"), warning);
    }

    internal TranslationCatalog(IEnumerable<string> ids, Func<string, Stream> open, Action<string> warning = null)
    {
        var english = Read(open, FallbackLocale);
        if (english.Count == 0) throw new InvalidDataException("The English localization resource is empty.");
        foreach (var entry in english)
            if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value))
                throw new InvalidDataException("The English localization resource contains an empty entry.");
        English = new ReadOnlyDictionary<string, string>(english);
        locales.Add(FallbackLocale, English);
        foreach (string id in ids)
        {
            if (string.IsNullOrWhiteSpace(id) || locales.ContainsKey(id)) continue;
            var merged = new Dictionary<string, string>(english, StringComparer.Ordinal);
            try
            {
                foreach (var entry in Read(open, id))
                    if (english.ContainsKey(entry.Key) && !string.IsNullOrWhiteSpace(entry.Value)) merged[entry.Key] = entry.Value;
            }
            catch (Exception ex) when (ex is SerializationException || ex is IOException || ex is ArgumentException)
            {
                warning?.Invoke($"Could not load localization {id}; using English: {ex.Message}");
            }
            locales.Add(id, new ReadOnlyDictionary<string, string>(merged));
        }
    }

    internal IReadOnlyDictionary<string, string> GetEntries(string locale) =>
        locale != null && locales.TryGetValue(locale, out var entries) ? entries : English;

    private static Dictionary<string, string> Read(Func<string, Stream> open, string id)
    {
        using (var stream = open(id))
        {
            if (stream == null) throw new FileNotFoundException("Localization resource not found.", id);
            var serializer = new DataContractJsonSerializer(typeof(Dictionary<string, string>),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            var entries = (Dictionary<string, string>)serializer.ReadObject(stream);
            if (entries == null) throw new SerializationException("Localization resource is null.");
            return entries;
        }
    }
}
