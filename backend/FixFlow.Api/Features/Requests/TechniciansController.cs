using FixFlow.Api.Features.Auth;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Requests;

/// <summary>Who a Supervisor can assign work to, with each person's open workload (Phase 8).</summary>
[Route("api/technicians")]
[Authorize(Policy = AuthPolicies.TenantSupervisor)]
public class TechniciansController(IRequestService requests) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await requests.ListTechniciansAsync(cancellationToken));
}
