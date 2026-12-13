using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Регистрация, вход и изход (FR-26). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    // { userName, email, password } → 204 и cookie; 400 слаба парола или зает потребител
    [HttpPost("register")] public IActionResult Register([FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // { userName, password } → 204; 401 грешен вход; 429 (до 5 опита/мин)
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public IActionResult Login([FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpPost("logout")] public IActionResult Logout()
        => StatusCode(StatusCodes.Status501NotImplemented);
}
