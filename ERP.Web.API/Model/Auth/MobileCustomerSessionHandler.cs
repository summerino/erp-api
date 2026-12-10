using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ERP.Entity;

namespace ERP.Web.API.Model.Auth;

public class MobileCustomerSessionRequirement : IAuthorizationRequirement
{
    public MobileCustomerSessionRequirement()
    {
    }
}

public class MobileCustomerSessionHandler : AuthorizationHandler<MobileCustomerSessionRequirement>
{
    private readonly TenantContext _tenantCtx;
    private readonly IClaimService _claim;
    private readonly JwtConfig _jwtConfig;

    public MobileCustomerSessionHandler(TenantContext tenantCtx, IClaimService claim, IOptionsMonitor<JwtConfig> optionsMonitor)
    {
        _tenantCtx = tenantCtx;
        _claim = claim;
        _jwtConfig = optionsMonitor.CurrentValue;
    }

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MobileCustomerSessionRequirement requirement)
    {
        var currentUserId = _claim.CatalogUserId;

        if (!string.IsNullOrWhiteSpace(currentUserId))
        {
            // Shared demo accounts skip the one-session check, like the web demo login.
            var shared = _jwtConfig.SharedMobileUsernames;
            if (
                _tenantCtx.Customers
                .Any(x => x.IsActive && x.MobileSignIn &&
                          x.CatalogUserId.ToString() == currentUserId &&
                          (shared.Contains(x.MobileUsername) ||
                           (x.IsMobileLoggedIn &&
                            x.MobileTokenId == _claim.KeyToken &&
                            EF.Functions.DateDiffMinute(x.MobileLastLogin, DateTime.Now) < _jwtConfig.MobileExpiresInMinute))))
            {
                context.Succeed(requirement);
            }
            else
            {
                context.Fail();
            }
        }
        else
        {
            context.Fail();
        }

        return Task.CompletedTask;
    }
}