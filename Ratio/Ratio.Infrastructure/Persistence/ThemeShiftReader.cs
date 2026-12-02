using Microsoft.Extensions.Logging;
using Npgsql;
using Ratio.Application.Abstractions;

namespace Ratio.Infrastructure.Persistence;

public sealed class ThemeShiftReader(NpgsqlDataSource dataSource, ILogger<ThemeShiftReader> logger) : IThemeShiftReader
{
    public Task<IReadOnlyList<ShiftingTheme>> ListAsync(CancellationToken cancellationToken)
    {
        _ = dataSource;
        _ = logger;
        return Task.FromResult<IReadOnlyList<ShiftingTheme>>([]);
    }
}
