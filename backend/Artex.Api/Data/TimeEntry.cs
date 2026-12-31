namespace Artex.Api.Data;

public class TimeEntry
{
    public Guid Id { get; set; }
    public required Guid TaskId { get; set; }
    public TaskItem? Task { get; set; }
    public required Guid UserId { get; set; }
    public User? User { get; set; }
    public required decimal Hours { get; set; }
    public required DateOnly WorkDate { get; set; }
    public required DateTime LoggedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
