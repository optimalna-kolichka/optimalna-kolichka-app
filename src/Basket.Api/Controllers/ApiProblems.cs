using Microsoft.AspNetCore.Mvc;

namespace Basket.Api.Controllers;

/// <summary>Грешка като ProblemDetails (RFC 7807) с поле errorCode; текстът за потребителя е в клиента (т. 4.2.2, NFR-06).</summary>
internal static class ApiProblems
{
    public static ObjectResult Create(int status, string errorCode, string detail)
    {
        var problem = new ProblemDetails { Status = status, Title = "Request failed", Detail = detail };
        problem.Extensions["errorCode"] = errorCode;
        return new ObjectResult(problem) { StatusCode = status };
    }
}
