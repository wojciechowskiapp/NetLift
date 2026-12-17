using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Students;

public sealed class StudentsController(ISender sender) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] StudentsGetListQuery query,
        CancellationToken ct)
    {
        var page = await sender.Send(query, ct);
        return View(page);
    }
}
