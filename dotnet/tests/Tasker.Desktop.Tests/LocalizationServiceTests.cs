using System.Reflection;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class LocalizationServiceTests
{
    [Theory]
    [InlineData(AppLanguage.System, "ru-RU", Language.Ru)]
    [InlineData(AppLanguage.System, "en-US", Language.En)]
    [InlineData(AppLanguage.System, "de-DE", Language.En)]
    [InlineData(AppLanguage.Ru, "en-US", Language.Ru)]
    [InlineData(AppLanguage.En, "ru-RU", Language.En)]
    public void Resolves_requested_language(AppLanguage choice, string culture, Language expected)
    {
        Assert.Equal(expected, LocalizationService.Resolve(choice, culture));
    }

    [Theory]
    [InlineData(Language.Ru, "Задачи", "Все задачи", "Нет открытой рабочей области", "RU")]
    [InlineData(Language.En, "Tasks", "All tasks", "No open workspace", "EN")]
    public void Reads_shared_strings(
        Language language,
        string tasks,
        string allTasks,
        string noWorkspace,
        string code)
    {
        var choice = language == Language.Ru ? AppLanguage.Ru : AppLanguage.En;
        var service = new LocalizationService(choice);

        Assert.Equal(tasks, service.Get(L10nKeys.SectionTasks));
        Assert.Equal(allTasks, service.Get(L10nKeys.TaskListTitle));
        Assert.Equal(noWorkspace, service.Get(L10nKeys.OverviewNoWorkspace));
        Assert.Equal(code, service.LanguageCode);
    }

    [Fact]
    public void Every_generated_key_exists_in_both_languages()
    {
        var keys = typeof(L10nKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();
        var ru = new LocalizationService(AppLanguage.Ru);
        var en = new LocalizationService(AppLanguage.En);

        Assert.True(keys.Length >= 1271, $"expected at least 1271 generated keys, got {keys.Length}");
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.All(keys, key =>
        {
            Assert.NotEqual(key, ru.Get(key));
            Assert.NotEqual(key, en.Get(key));
        });
    }
}
