using System;
using System.Collections.Generic;
using Colossal;
using Colossal.Localization;

namespace AutoLaneBalance.Localization;

internal sealed class LocalizationRegistration : IDisposable
{
    private readonly LocalizationManager manager;
    private readonly TranslationCatalog catalog;
    private readonly IReadOnlyDictionary<string, string> keys;
    private readonly Dictionary<string, IDictionarySource> sources = new Dictionary<string, IDictionarySource>(StringComparer.Ordinal);

    internal LocalizationRegistration(LocalizationManager manager, Options settings)
    {
        this.manager = manager;
        catalog = TranslationCatalog.FromAssembly(typeof(LocalizationRegistration).Assembly, message => Mod.Log.Warn(message));
        keys = settings.GetLocalizationKeys();
        // Register English first, so fallback exists even during initial load.
        Register(TranslationCatalog.FallbackLocale);
        RegisterSupportedLocales();
        manager.onSupportedLocalesChanged += RegisterSupportedLocales;
    }

    private void RegisterSupportedLocales()
    {
        foreach (string locale in manager.GetSupportedLocales()) Register(locale);
    }

    private void Register(string locale)
    {
        if (sources.ContainsKey(locale)) return;
        var entries = catalog.GetEntries(locale);
        var mapped = new Dictionary<string, string>();
        foreach (var key in keys) mapped.Add(key.Value, entries[key.Key]);
        var source = new DictionarySource(mapped);
        sources.Add(locale, source);
        manager.AddSource(locale, source);
    }

    public void Dispose()
    {
        manager.onSupportedLocalesChanged -= RegisterSupportedLocales;
        foreach (var source in sources) manager.RemoveSource(source.Key, source.Value);
        sources.Clear();
    }

    private sealed class DictionarySource : IDictionarySource
    {
        private readonly Dictionary<string, string> entries;
        internal DictionarySource(Dictionary<string, string> entries) { this.entries = entries; }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> counts) => entries;
        public void Unload() { }
    }
}
