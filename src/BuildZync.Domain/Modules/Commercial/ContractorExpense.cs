namespace BuildZync.Domain.Modules.Commercial;

public class ContractorExpense
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public string? MilestoneId { get; set; }

    public required string OrgId { get; set; }

    public DateOnly ExpenseDate { get; set; }

    public required string Category { get; set; }

    public required string Description { get; set; }

    public long AmountMinorUnits { get; set; }

    public required string PaymentMode { get; set; }

    public required string PaidTo { get; set; }

    public string? ReceiptUrl { get; set; }

    public required string LoggedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
