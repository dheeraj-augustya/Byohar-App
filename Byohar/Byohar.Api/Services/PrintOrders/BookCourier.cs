using Byohar.Application.Extensions;
using Byohar.Domain.Entities.PrintOrders;
using Byohar.Shared.Wrapper;

namespace Byohar.Api.Services.PrintOrders;

/// <param name="Url">The courier's own tracking page; https only, because the owner's phone opens it.</param>
public record Shipment(string? Courier, string? TrackingNumber, string? Url);

/// <summary>Hands a packed book to a courier. A courier company's own service (Shiprocket) can take this place later.</summary>
public interface IBookCourier
{
    /// <summary>The shipment to save on the order, or why there is none.</summary>
    Task<Result<Shipment>> SendAsync(PrintOrder order, Shipment? typed, CancellationToken ct);
}

/// <summary>The admin gives the parcel to the courier and types what is on the receipt.</summary>
public class ManualCourier : IBookCourier
{
    public Task<Result<Shipment>> SendAsync(PrintOrder order, Shipment? typed, CancellationToken ct)
    {
        var tidy = new Shipment(TextTidy.LineOrNull(typed?.Courier), TextTidy.LineOrNull(typed?.TrackingNumber), TextTidy.LineOrNull(typed?.Url));
        var problems = new List<string>();
        if (tidy.Courier is not { Length: <= 60 }) problems.Add("Enter the courier's name (60 letters max).");
        if (tidy.TrackingNumber is not { Length: <= 100 }) problems.Add("Enter the tracking number (100 letters max).");
        if (tidy.Url != null && (tidy.Url.Length > 500 || !Uri.TryCreate(tidy.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps))
            problems.Add("The tracking link must start with https://");
        return Task.FromResult(problems.Count > 0 ? Result<Shipment>.Fail(problems) : Result<Shipment>.Success(tidy));
    }
}
