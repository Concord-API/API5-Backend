namespace Ratio.Application.Abstractions;

public interface IThemeShiftReader
{
    Task<IReadOnlyList<ShiftingTheme>> ListAsync(CancellationToken cancellationToken);
}
