namespace Artex.Api.Data;

public class Project
{
    public Guid Id { get; set; }
    public required string Name { get; set; }

    // Which optional task fields the project uses. Off only hides a field; the data stays.
    public bool EstimateOn { get; set; }
    public bool DeadlineOn { get; set; }
    public bool PriorityOn { get; set; }
    public bool TimeSpentOn { get; set; }
    public bool DifficultyOn { get; set; }

    public required Guid CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public required DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
