using Serilog;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Properties;
using StatisticsAnalysisTool.ViewModels;
using StatisticsAnalysisTool.Views;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace StatisticsAnalysisTool.Localization;

public class LocalizationController
{
    private const string EnglishCultureName = "en-US";
    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.OrdinalIgnoreCase);
    private static GameLocalizationStore _gameLocalizations = GameLocalizationStore.Empty;
    private static string _gameLocalizationFilePath;
    private static int _gameLocalizationReloadRunning;

    public static bool Init()
    {
        var jsonFilePath = AppDataPaths.LocalizationFile;

        if (!File.Exists(jsonFilePath))
        {
            Log.Error("{message}: Localization file not found.", MethodBase.GetCurrentMethod()?.DeclaringType);
            return false;
        }

        if (!LoadTranslations(jsonFilePath))
        {
            Log.Error("{message}: Localization file corrupted.", MethodBase.GetCurrentMethod()?.DeclaringType);
            return false;
        }

        if (!SettingsController.CurrentSettings.HasCompletedFirstStartGuide)
        {
            return true;
        }

        if (SetLanguageWithDialogWindow())
        {
            return true;
        }

        Log.Error("{message}: Language file not found, tool closed.", MethodBase.GetCurrentMethod()?.DeclaringType);
        return false;
    }

    private static bool LoadTranslations(string filePath)
    {
        Translations.Clear();

        var jsonString = File.ReadAllText(filePath);
        var localizationData = JsonSerializer.Deserialize<Localization>(jsonString);

        if (localizationData == null)
        {
            return false;
        }

        foreach (var translation in localizationData.Translations)
        {
            foreach (var translationValue in translation.Tuv)
            {
                if (!Translations.ContainsKey(translationValue.Lang))
                {
                    Translations[translationValue.Lang] = new Dictionary<string, string>();
                }
                Translations[translationValue.Lang][translation.TuId] = translationValue.Seg;
            }
        }

        return true;
    }

    public static bool SetLanguageWithDialogWindow()
    {
        if (!string.IsNullOrEmpty(SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag))
        {
            return true;
        }

        var dialogWindow = new LanguageSelectionWindow();
        var dialogResult = dialogWindow.ShowDialog();

        if (dialogResult is not true)
        {
            return false;
        }

        var languageSelectionWindowViewModel = (LanguageSelectionWindowViewModel) dialogWindow.DataContext;
        var selectedLanguage = languageSelectionWindowViewModel.SelectedFileInformation;

        Culture.SetCulture(Culture.GetCultureByIetfLanguageTag(selectedLanguage.FileName));
        return true;
    }

    public static string Translation(string key)
    {
        return Translation(key, null, null);
    }

    public static string TranslationForCulture(string key, string culture)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        if (TryGetTranslationText(culture ?? string.Empty, key, out var translationText))
        {
            return translationText;
        }

        return key;
    }

    public static string Translation(string key, List<string> placeholders, List<string> replacements)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        var culture = SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag ?? string.Empty;

        if (TryGetTranslationText(culture, key, out var translationText))
        {
            return ApplyPlaceholders(translationText, placeholders, replacements);
        }

        return key;
    }

    public static string GameTranslation(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return key;
        }

        var culture = SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag ?? string.Empty;
        if (TryGetGameTranslationText(culture, key, out var translationText))
        {
            return translationText;
        }

        if (!string.Equals(culture, EnglishCultureName, StringComparison.OrdinalIgnoreCase)
            && TryGetGameTranslationText(EnglishCultureName, key, out translationText))
        {
            return translationText;
        }

        return key;
    }

    public static IReadOnlyCollection<string> GameTranslations(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return [];
        }

        return Volatile.Read(ref _gameLocalizations).AllTranslations(key);
    }

    private static bool TryGetTranslationText(string culture, string key, out string translationText)
    {
        translationText = string.Empty;
        var defaultLanguage = Settings.Default.DefaultLanguageCultureName;

        if (TryGetConfiguredTranslationText(culture, key, out translationText))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(defaultLanguage)
            && !string.Equals(culture, defaultLanguage, StringComparison.OrdinalIgnoreCase)
            && TryGetConfiguredTranslationText(defaultLanguage, key, out translationText))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetGameTranslationText(string culture, string key, out string translationText)
    {
        return Volatile.Read(ref _gameLocalizations).TryGet(culture, key, out translationText);
    }

    private static bool TryGetConfiguredTranslationText(string culture, string key, out string translationText)
    {
        translationText = string.Empty;

        if (Translations.TryGetValue(culture, out var transForCulture)
            && transForCulture.TryGetValue(key, out var directTranslation)
            && !string.IsNullOrEmpty(directTranslation))
        {
            translationText = directTranslation;
            return true;
        }

        if (TryGetGameTranslationText(culture, key, out translationText))
        {
            return true;
        }

        return false;
    }

    private static string ApplyPlaceholders(string input, List<string> placeholders, List<string> replacements)
    {
        if (string.IsNullOrEmpty(input) || placeholders is null || replacements is null)
        {
            return input;
        }

        var count = Math.Min(placeholders.Count, replacements.Count);
        for (int i = 0; i < count; i++)
        {
            input = input.Replace("{" + placeholders[i] + "}", replacements[i]);
        }

        return input;
    }

    public static List<FileInformation> GetLanguageInformation()
    {
        var result = new List<FileInformation>();
        foreach (var lang in GetTranslationCoverage())
        {
            var culture = CultureInfo.GetCultureInfo(lang.Key);
            result.Add(new FileInformation()
            {
                FileName = culture.IetfLanguageTag,
                EnglishName = culture.EnglishName,
                NativeName = culture.NativeName,
                PercentageTranslations = lang.Value
            });
        }

        return result;
    }

    private static List<string> GetAvailableLanguages()
    {
        return Translations.Keys.ToList();
    }

    private static Dictionary<string, double> GetTranslationCoverage()
    {
        var availableLanguages = GetAvailableLanguages();
        var languageTranslationCounts = new Dictionary<string, int>();

        foreach (var language in availableLanguages)
        {
            languageTranslationCounts[language] = Translations[language].Count;
        }

        int maxTranslations = languageTranslationCounts.Values.Max();

        var languageCoverage = new Dictionary<string, double>();

        foreach (var language in availableLanguages)
        {
            double percentage = (double) languageTranslationCounts[language] / maxTranslations * 100;
            languageCoverage[language] = percentage;
        }

        return languageCoverage;
    }

    #region Load game data localization

    // Only the interface language and English are kept (see GameLocalizationStore).
    private static ISet<string> GameLanguagesToKeep()
    {
        return GameLocalizationStore.LanguagesToKeep(
            SettingsController.CurrentSettings?.CurrentCultureIetfLanguageTag,
            EnglishCultureName,
            Settings.Default.DefaultLanguageCultureName);
    }

    public static Task SetGameLocalizationsAsync(IReadOnlyDictionary<string, Dictionary<string, string>> allTu)
    {
        var languages = GameLanguagesToKeep();
        return Task.Run(() => Interlocked.Exchange(ref _gameLocalizations, GameLocalizationStore.FromUnits(allTu, languages)));
    }

    public static async Task SetGameLocalizationsFromXmlFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            Interlocked.Exchange(ref _gameLocalizations, GameLocalizationStore.Empty);
            return;
        }

        _gameLocalizationFilePath = filePath;
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var store = await GameLocalizationStore.FromXmlAsync(stream, GameLanguagesToKeep()).ConfigureAwait(false);
        Interlocked.Exchange(ref _gameLocalizations, store);
    }

    // After the interface language changes, reads the game texts of the new language from
    // the localization file already on disk. Until then English is shown as before.
    public static void EnsureGameLanguageLoaded(string culture)
    {
        var filePath = _gameLocalizationFilePath;
        if (string.IsNullOrWhiteSpace(culture) || string.IsNullOrEmpty(filePath) ||
            Volatile.Read(ref _gameLocalizations).HasLanguage(culture) ||
            Interlocked.Exchange(ref _gameLocalizationReloadRunning, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await SetGameLocalizationsFromXmlFileAsync(filePath).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Log.Warning(e, "{message}: game localization reload failed", MethodBase.GetCurrentMethod()?.DeclaringType);
            }
            finally
            {
                Interlocked.Exchange(ref _gameLocalizationReloadRunning, 0);
            }
        });
    }

    #endregion
}
