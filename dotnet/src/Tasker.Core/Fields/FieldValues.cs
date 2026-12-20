using System.Globalization;

namespace Tasker.Core.Fields;

/// <summary>
/// Значения полей: проверка по типу и приведение к каноническому тексту, в котором они хранятся (и в файлах, и в БД).
/// Канонический вид один у всех клиентов: «007» и «7» — одно значение, «TRUE» и «true» — одно.
/// </summary>
public static class FieldValues
{
    public const int MaxStringLength = 2000;
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Значения поля из текста клиента: каждое проверено по типу и приведено к каноническому виду.
    /// Одно значение — у поля без «нескольких значений»; повторов нет; пустое значение недопустимо (убрать значения — пустым списком).
    /// </summary>
    /// <param name="enumeration">Перечисление поля — для типа enum.</param>
    /// <param name="person">Ссылка на пользователя из текста → канонический id (проверяет существование и участие в проекте); null — только разбор Guid.</param>
    /// <exception cref="TaskerValidationException">Значение не подходит типу, лишние значения, повтор.</exception>
    public static string[] Normalize(
        string name, FieldType type, bool multiple, FieldEnum? enumeration, IEnumerable<string?>? raw, Func<string, string?>? person = null)
    {
        var result = new List<string>();
        foreach (var value in raw ?? [])
        {
            var canonical = One(name, type, enumeration, value, person);
            if (result.Contains(canonical, StringComparer.Ordinal))
                throw TaskerErrors.FieldValueRepeated(name, value ?? "");
            result.Add(canonical);
        }

        if (result.Count > 1 && !multiple)
            throw TaskerErrors.FieldValueSingle(name, result.Count);
        return result.ToArray();
    }

    /// <summary>Значение, записанное текстом, в каноническом виде своего типа (не enum); null — не разбирается.</summary>
    public static string? TryParse(FieldType type, string text)
    {
        try
        {
            return One("", type, null, text);
        }
        catch (TaskerValidationException)
        {
            return null;
        }
    }

    private static string One(string name, FieldType type, FieldEnum? enumeration, string? raw, Func<string, string?>? person = null)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text))
            throw TaskerErrors.FieldValueEmpty(name);

        switch (type)
        {
            case FieldType.String:
                if (text.Length > MaxStringLength)
                    throw TaskerErrors.FieldValueTooLong(name, MaxStringLength);
                return text;

            case FieldType.Int:
                return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                    ? integer.ToString(CultureInfo.InvariantCulture)
                    : throw Invalid(name, text, type, "an integer");

            case FieldType.Float:
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                    ? number.ToString("R", CultureInfo.InvariantCulture)
                    : throw Invalid(name, text, type, "a number (use '.' as the decimal separator)");

            case FieldType.Bool:
                return text.ToLowerInvariant() switch
                {
                    "true" => "true",
                    "false" => "false",
                    _ => throw Invalid(name, text, type, "true or false")
                };

            case FieldType.Date:
                return DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date.ToString(DateFormat, CultureInfo.InvariantCulture)
                    : throw Invalid(name, text, type, $"a date in the format {DateFormat}");

            case FieldType.Enum:
                return EnumValue(name, enumeration, text).ToString("D");

            case FieldType.Person:
                if (person != null)
                    return person(text) ?? throw Invalid(name, text, type, "a user id or username");
                return Guid.TryParse(text, out var user) ? user.ToString("D") : throw Invalid(name, text, type, "a user id");

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    /// <summary>Значение перечисления по id или по названию (без учёта регистра).</summary>
    private static Guid EnumValue(string name, FieldEnum? enumeration, string text)
    {
        if (enumeration == null)
            throw TaskerErrors.Invalid($"Field '{name}': its enum was not found");

        if (Guid.TryParse(text, out var id) && enumeration.Values.Any(x => x.Id == id))
            return id;

        var byName = enumeration.Values.Where(x => string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase)).ToArray();
        return byName.Length == 1
            ? byName[0].Id
            : throw TaskerErrors.FieldValueNotInEnum(name, text, enumeration.Name, enumeration.Values.Select(x => x.Name).ToArray());
    }

    /// <summary>
    /// Значения для показа: у enum — названия значений (неизвестное значение — как есть), у person — имена пользователей
    /// (если передан словарь; неизвестный — id), у остальных — сами значения.
    /// </summary>
    public static string[] Texts(
        FieldType type, FieldEnum? enumeration, IEnumerable<string> values, IReadOnlyDictionary<Guid, string>? people = null) =>
        type switch
        {
            FieldType.Enum => values
                .Select(x => Guid.TryParse(x, out var id) && enumeration?.Values.FirstOrDefault(v => v.Id == id) is { } found ? found.Name : x)
                .ToArray(),
            FieldType.Person => values
                .Select(x => Guid.TryParse(x, out var id) && people != null && people.TryGetValue(id, out var name) ? name : x)
                .ToArray(),
            _ => values.ToArray()
        };

    private static TaskerValidationException Invalid(string name, string text, FieldType type, string expected) =>
        TaskerErrors.FieldValueInvalid(name, text, type.ToString().ToLowerInvariant(), $"Field '{name}': '{text}' is not {expected}");
}
