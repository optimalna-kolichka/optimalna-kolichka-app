using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Basket.Api.Controllers;

/// <summary>Списъци и споделяне (FR-11 до FR-13). Договорът е в т. 4.2.2 (Таблица 4) и в docs/API.md.</summary>
[ApiController]
[Authorize]
[Route("api/lists")]
public class ListsController : ControllerBase
{
    [HttpGet] public IActionResult GetAll()
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpPost] public IActionResult Create([FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    [HttpGet("{id:int}")] public IActionResult Get(int id)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // PUT { name, items, version } → 400 невалидни позиции; 404 без право; 409 { current }
    [HttpPut("{id:int}")] public IActionResult Update(int id, [FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // 403 DELETE от член
    [HttpDelete("{id:int}")] public IActionResult Delete(int id)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // { userName } → { members }; само собственикът
    [HttpPost("{id:int}/members")] public IActionResult AddMember(int id, [FromBody] object body)
        => StatusCode(StatusCodes.Status501NotImplemented);
    // собственикът или самият член
    [HttpDelete("{id:int}/members/{userId}")] public IActionResult RemoveMember(int id, string userId)
        => StatusCode(StatusCodes.Status501NotImplemented);
}
