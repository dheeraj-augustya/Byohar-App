using Byohar.Application.Interfaces.Identity;
using Byohar.Application.Requests.Identity;
using Byohar.Shared.Wrapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using System.DirectoryServices.AccountManagement;
using System.Security.Principal;

namespace Byohar.Api.Controllers.Identity
{
    [Route("api/identity/token")]
    [ApiController]
    public class TokenController : ControllerBase
    {
        private readonly ITokenService _identityService;
        //private readonly IHubContext<SignalRHub> _hubContext;
        private readonly ILogger<TokenController> _logger;

        public TokenController(ITokenService identityService, ILogger<TokenController> logger)
        {
            _identityService = identityService;
            _logger = logger;
        }

        /// <summary>
        /// Get Token (Email, Password)
        /// </summary>
        /// <param name="model"></param>
        /// <returns>Status 200 OK</returns>
        [HttpPost]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
        public async Task<ActionResult> Get(TokenRequest model)
        {
            var response = await _identityService.LoginAsync(model);
            return Ok(response);
        }

        /// <summary>
        /// "Continue with Google": checks Google's ID token, then gives our own login. Data.next says
        /// what is still missing: "password" (an older account uses this email) or "wedding" (a new owner).
        /// </summary>
        [HttpPost("google")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
        public async Task<ActionResult> Google(Byohar.Api.Services.Account.GoogleSignInRequest model,
            [FromServices] Byohar.Api.Services.Account.GoogleSignInService google, CancellationToken ct)
        {
            return Ok(await google.SignInAsync(model, ct));
        }

        /// <summary>
        /// Refresh Token
        /// </summary>
        /// <param name="model"></param>
        /// <returns>Status 200 OK</returns>
        [HttpPost("refresh")]
        public async Task<ActionResult> Refresh([FromBody] RefreshTokenRequest model)
        {
            var response = await _identityService.GetRefreshTokenAsync(model);
            return Ok(response);
        }

        [HttpPost("removeRefereshToken")]
        public async Task<ActionResult> RemoveToken(RefreshTokenRequest model)
        {
            var response = await _identityService.RemoveRefereshToken(model);
            return Ok(response);
        }

        /// <summary>
        /// Remove login Device Info
        /// </summary>
        /// <param name="model"></param>
        /// <returns>Status 200 OK</returns>
        [HttpPost("removeLoginDevice")]
        [Microsoft.AspNetCore.Authorization.Authorize]
        public async Task<ActionResult> RemoveLoginDevice([FromBody] RemoveLoginDeviceRequest model)
        {
            // Only your own devices.
            var me = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (model == null || !string.Equals(model.UserId, me, StringComparison.OrdinalIgnoreCase))
                return Forbid();
            var response = await _identityService.RemoveLoginDevice(model);
            return Ok(response);
        }

        /// <summary>
        /// Windows / Active Directory sign-in signs up any domain user automatically, which a
        /// wedding SaaS must not do. Off unless Identity:EnableWindowsLogin is true.
        /// </summary>
        private bool WindowsLoginEnabled =>
            HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Identity:EnableWindowsLogin");

        [HttpPost("GetTokenUsingWindows")]
        public async Task<ActionResult> GetTokenUsingWindows(UserDeviceInfo deviceInfo)
        {
            if (!WindowsLoginEnabled) return NotFound();
            try
            {
                //First check if the Windows Authentication is already completed or Requested
                var result = await HttpContext.AuthenticateAsync("Windows");

                if (result?.Principal is WindowsPrincipal wp)
                {
                    _logger.LogInformation("Windows Authentication initiated");
                    //Get Current logon User Name
                    //var logonUser = WindowsIdentity.GetCurrent();
                    var logonUser = wp.Identity.Name;
                    _logger.LogInformation($"Current Windows User: {logonUser}");
                    _logger.LogInformation($"UserDomainName: {Environment.UserDomainName}");

                    //Get the Domain in which System is running
                    PrincipalContext context = new PrincipalContext(ContextType.Domain, Environment.UserDomainName);

                    if (context != null)
                    {
                        //Get User Details from the Active Directory
                        UserPrincipal user = UserPrincipal.FindByIdentity(context, logonUser);
                        if (user == null)
                        {
                            //if user not found Return UnAuthorized User
                            return Unauthorized();
                        }
                        var loginResult = await _identityService.LoginWithWindows(user, deviceInfo);
                        return Ok(loginResult);
                    }
                    else
                    {
                        return Ok(await Result.FailAsync("Domain Server Not Found!"));
                    }
                }
                else
                {
                    //Challenge Windows Authentication
                    return Challenge("Windows");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, ex.Message);
                return Ok(await Result.FailAsync("Internal Server Error"));
            }
        }
        [HttpPost("GetTokenWithWindowsCredentials")]
        public async Task<ActionResult> GetTokenWithWindowsCredentials(TokenRequest request)
        {
            if (!WindowsLoginEnabled) return NotFound();
            try
            {
                _logger.LogInformation("Windows Token request initiated");
                _logger.LogInformation($"UserDomainName: {Environment.UserDomainName}");
                PrincipalContext context = new PrincipalContext(ContextType.Domain, Environment.UserDomainName);
                if (context != null)
                {
                    //validate user with Active Directory
                    var isValid = context.ValidateCredentials(request.UserName, request.Password);
                    if (isValid)
                    {
                        //Get User Details from the Active Directory
                        UserPrincipal user = UserPrincipal.FindByIdentity(context, request.UserName);
                        if (user == null)
                        {
                            //if user not found Return UnAuthorized User
                            return Unauthorized();
                        }
                        var loginResult = await _identityService.LoginWithWindows(user, request.UserDeviceInfo);
                        return Ok(loginResult);
                    }
                    else
                    {
                        return Unauthorized();
                    }
                }
                else
                {
                    return Ok(await Result.FailAsync("Domain Server Not Found!"));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, ex.Message);
                return Ok(await Result.FailAsync("Internal Server Error"));
            }
        }
    }
}
