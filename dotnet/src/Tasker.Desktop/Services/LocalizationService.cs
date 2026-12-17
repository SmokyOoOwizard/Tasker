using System.Globalization;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

public sealed class LocalizationService
{
    public LocalizationService(AppLanguage choice, string? systemCulture = null)
    {
        Language = Resolve(choice, systemCulture ?? CultureInfo.CurrentUICulture.Name);
    }

    public Language Language { get; private set; }

    public string LanguageCode => Language == Language.Ru ? "RU" : "EN";

    public void SetChoice(AppLanguage choice, string? systemCulture = null)
    {
        Language = Resolve(choice, systemCulture ?? CultureInfo.CurrentUICulture.Name);
    }

    public string Get(string key)
    {
        var table = Language == Language.Ru ? L10nData.Ru : L10nData.En;
        return table.TryGetValue(key, out var value) ? value : key;
    }

    public static Language Resolve(AppLanguage choice, string systemCulture)
    {
        return choice switch
        {
            AppLanguage.Ru => Language.Ru,
            AppLanguage.En => Language.En,
            _ => systemCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? Language.Ru : Language.En,
        };
    }
}
