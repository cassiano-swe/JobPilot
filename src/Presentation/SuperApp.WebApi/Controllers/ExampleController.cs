using SuperApp.Application.UseCases.Examples;
using SuperApp.WebApi.Models.Requests;
using SuperApp.WebApi.Models.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;

namespace SuperApp.WebApi.Controllers;

// Temporary architectural demonstration.
[ApiController]
[Route("api/examples")]
[DevelopmentOnly]
[AllowAnonymous]
public sealed class ExampleController(CalculatePercentageHandler handler) : ControllerBase
{
    /// <summary>Calculates a percentage amount as a temporary architectural example.</summary>
    [HttpPost("calculate-percentage")]
    [ProducesResponseType<CalculatePercentageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public ActionResult<CalculatePercentageResponse> Calculate(CalculatePercentageRequest request)
    {
        var result = handler.Handle(new(request.Value, request.Percentage));
        return Ok(new CalculatePercentageResponse(result.Amount));
    }
}

internal sealed class DevelopmentOnlyAttribute : Attribute, IActionConstraint
{
    public int Order => 0;
    public bool Accept(ActionConstraintContext context) => context.RouteContext.HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
}
