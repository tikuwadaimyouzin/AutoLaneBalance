using System.Reflection;
using System.Text;
using AutoLaneBalance.Localization;

void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
var assembly=Assembly.GetExecutingAssembly();
var catalog=TranslationCatalog.FromAssembly(assembly, warning => throw new Exception(warning));
var expectedLocales=new[]{"en-US","de-DE","es-ES","fr-FR","it-IT","ja-JP","ko-KR","pl-PL","pt-BR","ru-RU","zh-HANS","zh-HANT"};
var resources=assembly.GetManifestResourceNames().Where(n=>n.StartsWith(TranslationCatalog.ResourcePrefix)).ToArray();
Check(resources.Length==expectedLocales.Length,"all twelve native game languages embedded, without satellite assemblies");
var keys=new[]{"settings.title","settings.tab","settings.group","enabled.label","enabled.description",
    "detailedLogging.label","detailedLogging.description","scanExisting.label","scanExisting.description","restoreVanilla.label","restoreVanilla.description"};
Check(catalog.English.Keys.ToHashSet().SetEquals(keys),"English contains exactly the current settings keys");
foreach(string locale in expectedLocales)
{
    string resource=TranslationCatalog.ResourcePrefix+locale+".json";
    Check(resources.Contains(resource),"resource name matches actual game locale: "+locale);
    // Load each translation as the authoritative resource too, ensuring a
    // missing localized key cannot be hidden by the normal English fallback.
    var raw=new TranslationCatalog(Array.Empty<string>(),_=>assembly.GetManifestResourceStream(resource));
    Check(raw.English.Keys.ToHashSet().SetEquals(keys),"complete language key set: "+locale);
    var entries=catalog.GetEntries(locale);
    Check(entries.Count==keys.Length && entries.Values.All(v=>!string.IsNullOrWhiteSpace(v)),"no empty translated labels: "+locale);
    if(locale!="en-US") Check(entries["settings.tab"]!=catalog.English["settings.tab"],"translated settings tab: "+locale);
}
foreach(string locale in new string[]{null,"","xx-YY","de-AT","tr-TR"})
    Check(catalog.GetEntries(locale).SequenceEqual(catalog.English),"unsupported locale falls back to English: "+locale);
Check(catalog.GetEntries("zh-hans")["settings.tab"]==catalog.GetEntries("zh-HANS")["settings.tab"],"locale ID matching is case-insensitive");
Check(catalog.GetEntries("ja-JP")["settings.tab"]=="設定","UTF-8 Japanese text survives resource deserialization");

const string english="{\"one\":\"English one\",\"two\":\"English two\",\"three\":\"English three\"}";
Stream Bytes(string value) => new MemoryStream(Encoding.UTF8.GetBytes(value));
var partial=new TranslationCatalog(new[]{"en-US","ja-JP"},id=>Bytes(id=="en-US"?english:
    "{\"one\":\"日本語\",\"two\":\"  \",\"three\":null,\"typo\":\"ignored\"}"));
Check(partial.GetEntries("ja-JP")["one"]=="日本語","available translation takes precedence");
Check(partial.GetEntries("ja-JP")["two"]=="English two" && partial.GetEntries("ja-JP")["three"]=="English three",
    "blank/null entries use English");
Check(!partial.GetEntries("ja-JP").ContainsKey("typo"),"unknown translation keys cannot leak into settings");
var missingKey=new TranslationCatalog(new[]{"ja-JP"},id=>Bytes(id=="en-US"?english:"{\"one\":\"日本語\"}"));
Check(missingKey.GetEntries("ja-JP")["two"]=="English two","missing key uses English");
foreach(string bad in new[]{"{broken","null"})
{
    var warnings=new List<string>();
    var invalid=new TranslationCatalog(new[]{"ja-JP"},id=>Bytes(id=="en-US"?english:bad),warnings.Add);
    Check(invalid.GetEntries("ja-JP").SequenceEqual(invalid.English) && warnings.Count==1,"malformed locale uses English with one diagnostic");
}
var missingWarnings=new List<string>();
var missing=new TranslationCatalog(new[]{"ja-JP"},id=>id=="en-US"?Bytes(english):null,missingWarnings.Add);
Check(missing.GetEntries("ja-JP").SequenceEqual(missing.English) && missingWarnings.Count==1,"missing language resource uses English");
int opens=0;
var once=new TranslationCatalog(new[]{"en-US","ja-JP"},id=>{opens++;return Bytes(id=="en-US"?english:"{\"one\":\"日本語\"}");});
for(int i=0;i<100;i++) { once.GetEntries("ja-JP"); once.GetEntries("unknown"); }
Check(opens==2,"changing/looking up language performs no additional I/O");
Console.WriteLine("PASS localization: 12 complete embedded languages / 11 settings keys; unsupported, missing, blank, null and malformed English fallbacks; UTF-8 and case handling; no repeated I/O.");
