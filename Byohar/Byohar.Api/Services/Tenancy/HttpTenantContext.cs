using Byohar.Application.Interfaces.User;

namespace Byohar.Api.Services.Tenancy;

/// <summary>Stores the tenant in HttpContext.Items, where the repositories and DbContext read it.</summary>
public class HttpTenantContext : ITenantContext
{
    private readonly IHttpContextAccessor _accessor;

    public HttpTenantContext(IHttpContextAccessor accessor) => _accessor = accessor;

    public Guid? TenantId =>
        _accessor.HttpContext?.Items.TryGetValue("TenantId", out var value) == true
        && Guid.TryParse(value?.ToString(), out var id) ? id : null;

    public void Use(Guid tenantId)
    {
        if (_accessor.HttpContext != null)
            _accessor.HttpContext.Items["TenantId"] = tenantId;
    }
}
