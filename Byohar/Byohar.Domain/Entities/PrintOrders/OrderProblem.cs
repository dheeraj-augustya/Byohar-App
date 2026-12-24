namespace Byohar.Domain.Entities.PrintOrders;

/// <summary>Something wrong with a delivered book, as the owner wrote it.</summary>
public class OrderProblem
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }

    /// <summary>Made by the app for each report, so a double tap doesn't send it twice.</summary>
    public Guid RequestId { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>File names in the wedding's photo folder, with commas between.</summary>
    public string Photos { get; set; } = string.Empty;

    public DateTime CreatedOn { get; set; }
    public DateTime? SolvedOn { get; set; }
    public string? SolvedBy { get; set; }
}
