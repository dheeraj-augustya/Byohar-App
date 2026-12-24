using Byohar.Application.Extensions;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Application.Responses.Identity;
using Byohar.Domain.Entities.Identity;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.Tenant;
using Byohar.Persistance.Contexts;
using Byohar.Shared.Wrapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Text;

namespace Byohar.Infrastructure.Services.Identity;

public class OwnerAuthService : IOwnerAuthService
{
    private readonly ApplicationDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<Role> _roleManager;

    public OwnerAuthService(
        ApplicationDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<Role> roleManager)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    public Task<IResult<OwnerRegisterResponse>> RegisterOwnerAsync(OwnerRegisterRequest request) =>
        RegisterAsync(request, user => _userManager.CreateAsync(user, request.Password));

    public async Task<IResult<OwnerRegisterResponse>> RegisterGoogleOwnerAsync(OwnerRegisterRequest request, string googleId)
    {
        try
        {
            return await RegisterAsync(request, async user =>
            {
                var created = await _userManager.CreateAsync(user);
                return created.Succeeded
                    ? await _userManager.AddLoginAsync(user, new UserLoginInfo("Google", googleId, "Google"))
                    : created;
            });
        }
        catch (DbUpdateException)
        {
            // Two taps at once: the other one made the account. Forget this half-made owner,
            // or the next save in this request would try to add it again.
            _dbContext.ChangeTracker.Clear();
            return await Result<OwnerRegisterResponse>.FailAsync("Email already registered.");
        }
    }

    private async Task<IResult<OwnerRegisterResponse>> RegisterAsync(OwnerRegisterRequest request,
        Func<ApplicationUser, Task<IdentityResult>> createUser)
    {
        var existingUser = await _userManager.FindByEmailAsync(request.Email);

        if (existingUser != null)
        {
            return await Result<OwnerRegisterResponse>.FailAsync("Email already registered.");
        }

        // Tenant, role and owner are created together: any failure below (e.g. a weak
        // password) returns before CommitAsync, so disposing the transaction rolls back
        // and no orphan tenant is left behind.
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();

        // Every new wedding starts on the free trial.
        var trial = await _dbContext.Set<Byohar.Domain.Entities.Billing.Plan>()
            .Where(p => p.IsTrial)
            .OrderBy(p => p.SortOrder)
            .FirstOrDefaultAsync();
        var now = DateTime.UtcNow;

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = TextTidy.Line(request.TenantName),
            CreatedOn = now,
            PlanId = trial?.Id,
            PlanEndsOn = trial == null ? null : now.AddDays(trial.DurationDays),
        };

        // The card starts with the default design's symbol. The family can change it.
        CardTopChoice.DefaultOf(await _dbContext.InvitationTemplates.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Kind == DesignKind.Invitation && t.IsDefault)).ApplyTo(tenant);

        await _dbContext.Tenants.AddAsync(tenant);
        await _dbContext.SaveChangesAsync();

        var adminRole = await _roleManager.FindByNameAsync("Admin");

        if (adminRole == null)
        {
            adminRole = new Role
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Name = "Admin",
                NormalizedName = "ADMIN",
                CreatedOn = DateTime.UtcNow
            };

            var roleResult = await _roleManager.CreateAsync(adminRole);

            if (!roleResult.Succeeded)
            {
                return await Result<OwnerRegisterResponse>.FailAsync(
                    roleResult.Errors.Select(x => x.Description).ToList());
            }
        }

        var ownerUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FirstName = TextTidy.Line(request.FirstName),
            LastName = TextTidy.Line(request.LastName),
            Email = request.Email,
            UserName = request.Email,
            NormalizedEmail = request.Email.ToUpper(),
            NormalizedUserName = request.Email.ToUpper(),
            PhoneNumber = request.PhoneNumber,
            EmailConfirmed = true,
            IsActive = true
        };

        var userResult = await createUser(ownerUser);

        if (!userResult.Succeeded)
        {
            return await Result<OwnerRegisterResponse>.FailAsync(
                userResult.Errors.Select(x => x.Description).ToList());
        }

        var assignRoleResult = await _userManager.AddToRoleAsync(ownerUser, "Admin");

        if (!assignRoleResult.Succeeded)
        {
            return await Result<OwnerRegisterResponse>.FailAsync(
                assignRoleResult.Errors.Select(x => x.Description).ToList());
        }

        await transaction.CommitAsync();

        var response = new OwnerRegisterResponse
        {
            TenantId = tenant.Id,
            UserId = ownerUser.Id,
            TenantName = tenant.Name,
            Email = ownerUser.Email,
            Role = "Admin"
        };

        return await Result<OwnerRegisterResponse>.SuccessAsync(
            response,
            "Owner registered successfully.");
    }
}