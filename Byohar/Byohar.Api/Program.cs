using Microsoft.AspNetCore.DataProtection;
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
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Keep existing request contracts while adopting nullable annotations.
builder.Services.AddControllers(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true)
    // Controllers count as services, so in Development the API won't start if one needs a service nobody registered.
    .AddControllersAsServices();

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
builder.Services.AddSingleton<Byohar.Application.Interfaces.Invitations.IShareImageStorage, Byohar.Api.Services.Invitations.DiskShareImageStorage>();
builder.Services.AddSingleton<Byohar.Application.Features.Invitations.Themes.IDesignFiles, Byohar.Api.Services.Invitations.DiskDesignFiles>();
builder.Services.AddSingleton<Byohar.Application.Interfaces.Gallery.IPhotoStorage, Byohar.Api.Services.Gallery.DiskPhotoStorage>();
builder.Services.AddHostedService<Byohar.Api.Services.Notifications.MorningReminderService>();

// Invitations: public links, and automatic WhatsApp (off until the "WhatsApp" settings are filled in).
builder.Services.AddScoped<Byohar.Application.Interfaces.Messaging.IInvitationLinks, Byohar.Api.Services.Messaging.InvitationLinks>();
builder.Services.AddSingleton<Byohar.Application.Interfaces.Printing.IPrintPdfRenderer, Byohar.Infrastructure.Services.Printing.ChromePrintPdfRenderer>();
builder.Services.Configure<Byohar.Api.Services.Messaging.WhatsAppOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.AddHttpClient<Byohar.Application.Interfaces.Messaging.IWhatsAppSender, Byohar.Api.Services.Messaging.WhatsAppCloudSender>();
builder.Services.AddHostedService<Byohar.Api.Services.Notifications.WhatsAppDeliveryService>();
builder.Services.AddScoped<Byohar.Api.Services.Billing.BillingService>();

// Printed cards: prices, orders and payment (off until the "Razorpay" keys are filled in).
builder.Services.Configure<Byohar.Api.Services.Payments.RazorpayOptions>(builder.Configuration.GetSection("Razorpay"));
builder.Services.AddHttpClient<Byohar.Application.Interfaces.Payments.IPaymentPages, Byohar.Api.Services.Payments.RazorpayPages>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.PrintOrderService>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.PrintPaymentService>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.PrintAdminService>();
builder.Services.AddHostedService<Byohar.Api.Services.PrintOrders.PaymentCheckJob>();
builder.Services.AddSingleton<Byohar.Api.Services.PrintOrders.BookPreviews>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.BookOrderService>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.BookAdminService>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.BookTrackingService>();
builder.Services.AddScoped<Byohar.Api.Services.PrintOrders.OrderProblemService>();
builder.Services.AddSingleton<Byohar.Api.Services.PrintOrders.IBookCourier, Byohar.Api.Services.PrintOrders.ManualCourier>();
builder.Services.AddScoped<Byohar.Api.Services.Symbols.SymbolService>();

// Help Desk: how customers reach us, and the Google Maps and Firebase keys the admin saved there.
builder.Services.AddScoped<Byohar.Api.Services.HelpDesk.HelpDeskService>();
builder.Services.AddHttpClient<Byohar.Api.Services.HelpDesk.FirebaseCheck>(c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<Byohar.Api.Services.Addresses.AddressSearchHealth>();
builder.Services.AddHttpClient<Byohar.Api.Services.Addresses.AddressSearch>(c => c.Timeout = TimeSpan.FromSeconds(8));

// Admin feature switches (per wedding, or for everyone).
builder.Services.AddScoped<Byohar.Api.Services.Features.WeddingFeatureService>();
builder.Services.AddScoped<Byohar.Application.Interfaces.Billing.IWeddingFeatures>(
    sp => sp.GetRequiredService<Byohar.Api.Services.Features.WeddingFeatureService>());

// Guest list upload, and backups (Excel download, Google Drive: off until "Google" settings are filled in).
builder.Services.AddScoped<Byohar.Api.Services.Guests.GuestImportService>();
builder.Services.AddScoped<Byohar.Api.Services.Backup.WeddingBackupWorkbook>();
builder.Services.AddScoped<Byohar.Api.Services.ShagunBook.ShagunBookService>();
builder.Services.AddScoped<Byohar.Api.Services.ShagunBook.BookNames>();
builder.Services.AddHttpClient<Byohar.Api.Services.Backup.GoogleDriveClient>(c => c.Timeout = TimeSpan.FromMinutes(2));
builder.Services.AddScoped<Byohar.Api.Services.Backup.DriveBackupService>();
builder.Services.AddHostedService<Byohar.Api.Services.Backup.DriveBackupJob>();
// Encrypts saved Google permissions. On a server, set DataProtection:KeysPath to a folder that
// survives redeploys, or owners will have to connect Google Drive again.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Shagun");
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

builder.Services.AddScoped<Byohar.Api.Services.Admin.AdminService>();
builder.Services.AddScoped<Byohar.Api.Services.Admin.AdminAuditService>();
builder.Services.AddScoped<Byohar.Api.Services.Account.AccountDeletionService>();
builder.Services.AddScoped<Byohar.Api.Services.Account.PasswordResetService>();
// "Continue with Google" in the app: off until Google:ClientId is filled in. No client secret needed.
builder.Services.AddSingleton<Byohar.Api.Services.Account.IGoogleIdentity>(sp => new Byohar.Api.Services.Account.GoogleIdentity(
    sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<ILogger<Byohar.Api.Services.Account.GoogleIdentity>>()));
builder.Services.AddScoped<Byohar.Api.Services.Account.GoogleSignInService>();
builder.Services.AddScoped<Byohar.Api.Services.Gallery.PhotoReportService>();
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
    // Google charges us for address searches, so one owner can't make endless ones.
    options.AddPolicy("address", http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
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

var allowedOrigins = PublicHosting.AllowedOrigins(builder.Configuration);
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFlutterWeb", policy =>
    {
        policy
            .SetIsOriginAllowed(origin => PublicHosting.IsAllowed(origin, allowedOrigins))
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

// Creates or updates the database tables at startup. An error is logged and the API still starts.
try
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.Migrate();
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Updating the database at startup failed.");
}

// Creates the first super admin from SuperAdmin:Email and SuperAdmin:Password, the same way a normal sign-up
// does. Nothing happens when either is empty or the user already exists. The password is never logged.
try
{
    if (app.Configuration["SuperAdmin:Email"]?.Trim() is { Length: > 0 } superAdminEmail
        && app.Configuration["SuperAdmin:Password"] is { Length: > 0 } superAdminPassword)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (await users.FindByEmailAsync(superAdminEmail) is null)
        {
            var owners = scope.ServiceProvider.GetRequiredService<Byohar.Application.Interfaces.Identity.IOwnerAuthService>();
            var created = await owners.RegisterOwnerAsync(new()
            {
                TenantName = "Shagun HQ", FirstName = "Super", LastName = "Admin",
                Email = superAdminEmail, Password = superAdminPassword, PhoneNumber = string.Empty
            });
            if (created.Succeeded)
                app.Logger.LogInformation("SuperAdmin created");
            else
                app.Logger.LogError("The super admin could not be created: {Reasons}", string.Join(" ", created.Messages));
        }
        else
            app.Logger.LogInformation("SuperAdmin already exists");
    }
    else
        app.Logger.LogWarning("SuperAdmin config missing");
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Creating the super admin at startup failed.");
}

// First, so everything after it sees the real caller's address and https.
app.UseForwardedHeaders(PublicHosting.ForwardedHeaders(app.Configuration));
app.UseMiddleware<Byohar.Api.Middlewares.ErrorHandlerMiddleware>();
app.Use((context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    return next(context);
});

// Containers start with an empty database, so they turn this on. With several API instances, run
// "dotnet ef database update" once before the release instead.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
}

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

await Byohar.Api.Services.Invitations.StarterWords.LoadAsync(app.Services, app.Logger);
await Byohar.Api.Services.Symbols.StarterSymbolSeeder.SeedAsync(app.Services, app.Logger);
await Byohar.Api.Services.Invitations.StarterDesignSeeder.SeedAsync(app.Services, app.Logger);

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseCors("AllowFlutterWeb");
app.UseAuthentication();
app.UseMiddleware<Byohar.Api.Middlewares.TenantIdMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHealth();

app.Run();