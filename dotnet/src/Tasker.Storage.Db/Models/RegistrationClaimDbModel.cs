namespace Tasker.Storage.Db.Models;

/// <summary>Одноразовая метка в БД: первая регистрация занимает строку, остальные получают конфликт.</summary>
internal class RegistrationClaimDbModel
{
    public required string Name { get; set; }
}
