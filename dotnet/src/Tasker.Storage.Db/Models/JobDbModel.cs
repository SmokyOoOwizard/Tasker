namespace Tasker.Storage.Db.Models;

internal class JobDbModel
{
    public long Id { get; set; }
    public required string Type { get; set; }
    public required string Payload { get; set; }

    // UTC, см. TaskDbModel.
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? LockedUntil { get; set; }
    public Guid? LockToken { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? FaultedAt { get; set; }
}
