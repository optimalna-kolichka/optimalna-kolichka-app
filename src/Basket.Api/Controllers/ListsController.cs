using System.Security.Claims;
using Basket.Domain.Interfaces;
using Basket.Domain.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Basket.Api.Controllers;

/// <summary>Списъци и споделяне (FR-11 до FR-13, docs/API.md).</summary>
[ApiController]
[Authorize]
[Route("api/lists")]
public class ListsController(IShoppingListService lists) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> GetAll(CancellationToken ct)
        => ExecuteAsync(async userId => Ok(await lists.ListAsync(userId, ct)));

    [HttpPost]
    public Task<IActionResult> Create([FromBody] CreateListRequest request, CancellationToken ct)
        => ExecuteAsync(async userId =>
            Ok(await lists.CreateAsync(userId, request.Name ?? "", ct)));

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id, CancellationToken ct)
        => ExecuteAsync(async userId => Ok(await lists.GetAsync(id, userId, ct)));

    [HttpPut("{id:int}")]
    public Task<IActionResult> Update(int id, [FromBody] UpdateListRequest request, CancellationToken ct)
        => ExecuteAsync(async userId =>
        {
            if (request.Version is null)
                return ApiProblems.Create(400, "INVALID_VERSION", "Изпратете версията на списъка.");
            if (request.Items is null)
                return ApiProblems.Create(400, "INVALID_ITEMS", "Липсват позиции.");

            var updated = await lists.UpdateAsync(id, userId,
                new UpdateListCommand(request.Name ?? "", request.Items),
                request.Version.Value, ct);
            return Ok(updated);
        });

    [HttpDelete("{id:int}")]
    public Task<IActionResult> Delete(int id, CancellationToken ct)
        => ExecuteAsync(async userId =>
        {
            await lists.DeleteAsync(id, userId, ct);
            return NoContent();
        });

    [HttpPost("{id:int}/members")]
    public Task<IActionResult> AddMember(int id, [FromBody] AddListMemberRequest request, CancellationToken ct)
        => ExecuteAsync(async userId =>
        {
            await lists.AddMemberAsync(id, userId, request.UserName ?? "", ct);
            var current = await lists.GetAsync(id, userId, ct);
            return Ok(new { members = current.Members });
        });

    [HttpDelete("{id:int}/members/{userId}")]
    public Task<IActionResult> RemoveMember(int id, string userId, CancellationToken ct)
        => ExecuteAsync(async requesterId =>
        {
            await lists.RemoveMemberAsync(id, requesterId, userId, ct);

            // След напускане потребителят няма право на актуалния списък.
            // Запазваме договорения { members } отговор, без данни за него.
            if (requesterId == userId)
                return Ok(new { members = Array.Empty<ListMemberDto>() });

            var current = await lists.GetAsync(id, requesterId, ct);
            return Ok(new { members = current.Members });
        });

    private async Task<IActionResult> ExecuteAsync(Func<string, Task<IActionResult>> action)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return ApiProblems.Create(401, "AUTH_REQUIRED", "Необходимо е да влезете.");

        try
        {
            return await action(userId);
        }
        catch (ValidationException error)
        {
            return ApiProblems.Create(400, error.ErrorCode, error.Message);
        }
        catch (KeyNotFoundException)
        {
            return ApiProblems.Create(404, "LIST_NOT_FOUND", "Списъкът или посоченият потребител не е намерен.");
        }
        catch (UnauthorizedAccessException)
        {
            return ApiProblems.Create(403, "LIST_FORBIDDEN", "Нямате право за тази операция.");
        }
        catch (ConcurrencyConflictException conflict)
        {
            var problem = new ProblemDetails
            {
                Status = 409,
                Title = "Списъкът е променен междувременно."
            };
            problem.Extensions["errorCode"] = "LIST_CONFLICT";
            problem.Extensions["current"] = conflict.Current;
            return new ObjectResult(problem) { StatusCode = 409 };
        }
    }
}

public sealed record CreateListRequest(string? Name);
public sealed record UpdateListRequest(string? Name, IReadOnlyList<ShoppingListItemDto>? Items, uint? Version);
public sealed record AddListMemberRequest(string? UserName);
