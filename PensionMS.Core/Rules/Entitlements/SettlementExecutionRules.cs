using PensionMS.Core.Helpers;
using PensionMS.Core.Time;

namespace PensionMS.Core.Rules.Entitlements;

public static class SettlementExecutionRules
{
    public static bool MilitaryNumbersMatch(string? source, string? target)
    {
        var number = StringHelpers.NormalizeDigits(source);
        return !string.IsNullOrWhiteSpace(number) &&
            string.Equals(number, StringHelpers.NormalizeDigits(target), StringComparison.Ordinal);
    }

    public static DateOnly EffectiveFrom(DateTime executedAtUtc)
    {
        var day = YemenTime.LocalDate(new DateTimeOffset(DateTime.SpecifyKind(executedAtUtc, DateTimeKind.Utc)));
        return new DateOnly(day.Year, day.Month, 1).AddMonths(1);
    }
}
