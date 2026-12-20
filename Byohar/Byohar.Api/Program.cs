using Byohar.Api.Services.User;
using Byohar.Application.Configurations;
using Byohar.Application.Extensions;
using Byohar.Application.Interfaces.Common;
using Byohar.Application.Interfaces.User;
using Byohar.Domain.Entities.Identity;
using Byohar.Infrastructure.Extensions;
using Byohar.Infrastructure.Services.Common;
using Byohar.Persistance.Contexts;
using Byohar.Persistence.Seeder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Byohar.Api.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

// Layers
builder.Services.AddApplicationLayer();
builder.Services.AddInfrastructureServices();
builder.Services.AddRepositories();

// Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

// Identity
builder.Services.AddIdentity<ApplicationUser, Role>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.Configure<AppConfiguration>(
    builder.Configuration.GetSection("JWTSettings"));
builder.Services.AddJwtAuthentication(
    builder.Configuration.GetSection("JWTSettings").Get<AppConfiguration>()
    ?? throw new InvalidOperationException("JWTSettings are required."));

// Common services
// Cache: Redis when ConnectionStrings:Redis is set, otherwise in-process memory.
builder.Services.AddAppCaching(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<ITenantContext, Byohar.Api.Services.Tenancy.HttpTenantContext>();
builder.Services.AddSingleton<Byohar.Application.Interfaces.Gallery.IPhotoStorage, Byohar.Api.Services.Gallery.DiskPhotoStorage>();
builder.Services.AddHostedService<Byohar.Api.Services.Notifications.MorningReminderService>();
builder.Services.AddScoped<Byohar.Api.Services.Billing.BillingService>();
builder.Services.AddScoped<Byohar.Api.Services.Admin.AdminService>();
builder.Services.AddScoped<Byohar.Api.Services.Admin.AdminAuditService>();
builder.Services.AddScoped<Byohar.Api.Services.Account.AccountDeletionService>();
builder.Services.AddScoped<Byohar.Api.Services.Account.PasswordResetService>();
// SMTP for password reset codes. Fill the EmailSettings section (or EmailSettings__* env vars) on the server.
builder.Services.Configure<Byohar.Application.Models.Email.EmailSettings>(builder.Configuration.GetSection("EmailSettings"));
builder.Services.AddScoped<Byohar.Application.Interfaces.Billing.ISubscriptionGuard>(
    sp => sp.GetRequiredService<Byohar.Api.Services.Billing.BillingService>());

// Guest QR pages need no login, so limit how fast one device can call them.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("public", http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Login, sign-up and password reset: slows down password guessing.
    options.AddPolicy("auth", http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Gallery thumbnails load many at once, so image files get a larger allowance.
    options.AddPolicy("public-files", http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 600,
                Window = TimeSpan.FromMinutes(1),
            }));
});
builder.Services.AddTransient<IDateTimeService, DateTimeService>();
builder.Services.AddScoped<IDatabaseSeeder, DatabaseSeeder>();


// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    c.AddSecurityRequirement(document => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFlutterWeb", policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
                Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                uri.IsLoopback && (uri.Scheme == "http" || uri.Scheme == "https"))
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var services = scope.ServiceProvider;
    const string email = "admin@byohar.test";
    var db = services.GetRequiredService<ApplicationDbContext>();
    var connection = db.Database.GetDbConnection();
    if (connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase)
        && connection.Database == "Byohar"
        && (app.Configuration.GetSection("Platform:AdminEmails").Get<string[]>() ?? [])
            .Contains(email, StringComparer.OrdinalIgnoreCase)
        && app.Configuration["Platform:SeedPassword"] is { Length: > 0 } password
        && await db.Database.CanConnectAsync()
        && !(await db.Database.GetPendingMigrationsAsync()).Any()
        && await services.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email) is null)
    {
        var owners = services.GetRequiredService<Byohar.Application.Interfaces.Identity.IOwnerAuthService>();
        var result = await owners.RegisterOwnerAsync(new()
        {
            TenantName = "Shagun HQ", FirstName = "Super", LastName = "Admin",
            Email = email, Password = password, PhoneNumber = string.Empty
        });
        if (!result.Succeeded)
            throw new InvalidOperationException("Local platform admin seed failed: " + string.Join(", ", result.Messages));
    }

    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseCors("AllowFlutterWeb");
app.UseAuthentication();
app.UseMiddleware<Byohar.Api.Middlewares.TenantIdMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();