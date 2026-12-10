namespace BuildZync.Domain.Modules.Commercial;

public class DocumentComment
{
    public required string Id { get; set; }

    public required string DocumentRevisionId { get; set; }

    public required string ProjectId { get; set; }

    public required string SenderUserId { get; set; }

    public int? PageNumber { get; set; }

    public required string CommentText { get; set; }

    public required string Visibility { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
