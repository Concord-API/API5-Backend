using Microsoft.AspNetCore.Mvc;
using Ratio.Application.Abstractions;
using Ratio.Application.DataSources;
using Ratio.Application.Unavailable;

namespace Ratio.Api.Controllers;

[ApiController]
[Route("api/themes/shifts")]
public class ThemeShiftsController(
    IThemeShiftReader themeShiftReader,
    IProvenanceReader provenanceReader) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var themes = await themeShiftReader.ListAsync(cancellationToken);
        var provenance = ProvenanceCatalog.Describe(await provenanceReader.GetGlobalAsync(cancellationToken));
        IReadOnlyList<UnavailableBlock> unavailable = themes.Count == 0 ? [UnavailableBlocks.ThemeShifts()] : [];

        return Ok(new { total = themes.Count, themes, provenance, unavailable });
    }
}
