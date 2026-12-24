namespace Byohar.Application.Interfaces.Payments;

/// <param name="Id">The payment company's id for the page.</param>
public sealed record PaymentPage(string Id, string Url);

public enum PaymentPageState { Open, Paid, Closed }

/// <summary>A payment message the payment company sent, after its signature was checked.</summary>
/// <param name="PaidOn">When the customer paid (UTC). Null when the message doesn't say.</param>
public sealed record ReceivedPayment(string PageId, string PaymentId, long AmountPaise, string Currency, DateTime? PaidOn = null);

/// <summary>Payment pages hosted by the payment company, so card and UPI details never reach our server.</summary>
public interface IPaymentPages
{
    /// <summary>False until the keys are set on the server; nothing can be bought until then.</summary>
    bool IsConfigured { get; }

    /// <summary>Null when the payment company can't be reached or refuses.</summary>
    Task<PaymentPage?> CreateAsync(Guid reference, long amountPaise, string description, string name, string mobile,
        DateTime expiresOn, CancellationToken ct);

    /// <summary>
    /// Null when the payment company can't be reached. Closed when it doesn't know the page, as after changing
    /// from its test keys to the live ones: our account can't be paid through it any more.
    /// </summary>
    Task<PaymentPageState?> StateAsync(string pageId, CancellationToken ct);

    /// <summary>
    /// The money received through a page, asked from the payment company itself with our secret key, so it is as
    /// good as a signed message. Null when nothing was paid or the company can't be reached.
    /// </summary>
    Task<ReceivedPayment?> PaidAsync(string pageId, CancellationToken ct);

    /// <summary>Stops a page from taking money. False when that isn't certain.</summary>
    Task<bool> CloseAsync(string pageId, CancellationToken ct);

    /// <summary>Whether a message really came from the payment company.</summary>
    bool IsGenuine(byte[] body, string? signature);

    /// <summary>The payment in a genuine message; null when the message is about something else.</summary>
    ReceivedPayment? Read(byte[] body);
}
