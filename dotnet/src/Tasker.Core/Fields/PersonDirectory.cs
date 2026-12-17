using Tasker.Core.Dto;
using Tasker.Core.Projects;
using Tasker.Core.Users;

namespace Tasker.Core.Fields;

/// <summary>
/// Пользователи, которых можно указать в поле типа <see cref="FieldType.Person"/>: в локальной области — все,
/// на сервере — участники проекта. Значение поля хранится как id пользователя в формате <see cref="Guid.ToString(string)"/> (<c>D</c>).
/// </summary>
internal sealed class PersonDirectory
{
    private readonly Dictionary<Guid, User> _byId;
    private readonly Dictionary<string, User> _byUsername;
    private readonly HashSet<Guid>? _members;

    private PersonDirectory(Dictionary<Guid, User> byId, Dictionary<string, User> byUsername, HashSet<Guid>? members)
    {
        _byId = byId;
        _byUsername = byUsername;
        _members = members;
    }

    /// <summary>null — пользователи недоступны (голый сервис без хранилища пользователей): значения проверяются только на Guid.</summary>
    public static async Task<PersonDirectory?> Load(
        IUserStorage? users, IProjectMemberStorage? members, Guid projectId, CancellationToken ct = default)
    {
        if (users == null)
            return null;

        var all = new List<User>();
        for (var offset = 0;;)
        {
            var page = await users.GetRange(null, new Page(offset, Page.MaxLimit), ct);
            all.AddRange(page.Data);
            offset += page.Data.Length;
            if (page.Data.Length == 0 || offset >= page.TotalCount)
                break;
        }

        var byId = all.ToDictionary(x => x.Id);
        var byUsername = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in all)
            byUsername[user.Username] = user;
        var memberIds = members == null ? null : (await members.GetUserIds(projectId, ct)).ToHashSet();
        return new PersonDirectory(byId, byUsername, memberIds);
    }

    /// <summary>Все пользователи (для подсказок и словаря запроса) в стабильном порядке имени.</summary>
    public IReadOnlyList<User> Users => _byId.Values.OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Имя пользователя по каноническому id; null — не найден (например, пользователь удалён).</summary>
    public string? Name(string id) => Guid.TryParse(id, out var user) && _byId.TryGetValue(user, out var found) ? found.Username : null;

    /// <summary>Имя пользователя по id; null — не найден.</summary>
    public string? Name(Guid id) => _byId.TryGetValue(id, out var found) ? found.Username : null;

    /// <summary>Id или имя пользователя → канонический id. Проверяет существование и (на сервере) участие в проекте.</summary>
    /// <exception cref="TaskerValidationException">Пользователя нет или он не участник проекта.</exception>
    public string Resolve(string reference)
    {
        var text = reference.Trim();
        if (!Find(text, out var user) || user == null)
            throw TaskerErrors.PersonNotFound(text);
        if (_members != null && !_members.Contains(user.Id))
            throw TaskerErrors.PersonNotMember(user.Username);
        return user.Id.ToString("D");
    }

    /// <summary>То же, но без исключения: false — пользователя нет или он не участник (например, при преобразовании типа поля).</summary>
    public bool TryResolve(string reference, out string canonical)
    {
        canonical = "";
        if (!Find(reference.Trim(), out var user) || user == null || (_members != null && !_members.Contains(user.Id)))
            return false;
        canonical = user.Id.ToString("D");
        return true;
    }

    private bool Find(string text, out User? user)
    {
        if (Guid.TryParse(text, out var id))
            return _byId.TryGetValue(id, out user);
        return _byUsername.TryGetValue(text, out user);
    }
}
