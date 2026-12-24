using System.Security.Cryptography;
using System.Text;
using Byohar.Application.Interfaces.Printing;
using Microsoft.Extensions.Caching.Memory;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>
/// Books drawn for a customer who is about to buy, kept in memory for a short time. The key is the wedding and a
/// fingerprint of the whole book, so one wedding can never see another's, and any change makes a new book.
/// </summary>
public sealed class BookPreviews : IDisposable
{
    private const long MaxBytes = 300L * 1024 * 1024;
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(30);

    private readonly MemoryCache _drawn = new(new MemoryCacheOptions { SizeLimit = MaxBytes });

    public static string VersionOf(string html) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(html)));

    public BookDrawing? Find(Guid tenantId, string? version) => _drawn.Get<BookDrawing>((tenantId, version ?? ""));

    public void Keep(Guid tenantId, string version, BookDrawing book) => _drawn.Set((tenantId, version), book, new MemoryCacheEntryOptions
    {
        SlidingExpiration = Life, // Lined pages share one picture.
        Size = book.Inside.LongLength + book.Cover.LongLength + book.Pages.Distinct().Sum(p => p.LongLength),
    });

    public void Dispose() => _drawn.Dispose();
}
