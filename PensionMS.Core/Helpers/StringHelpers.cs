namespace PensionMS.Core.Helpers;

public static class StringHelpers
{
    private const string ArabicDigits = "٠١٢٣٤٥٦٧٨٩";
    /// <summary>
    /// Converts Arabic numerals to Latin (English) numerals.
    /// </summary>
    public static string? NormalizeDigits(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        for (var i = 0; i < ArabicDigits.Length; i++) value = value.Replace(ArabicDigits[i], (char)('0' + i));
        return value.Trim();
    }

    public static System.Linq.Expressions.Expression<Func<Entities.Pension.Beneficiaries.Retiree, bool>> RetireeMilitaryNumberMayMatch(string value)
    {
        var row = System.Linq.Expressions.Expression.Parameter(typeof(Entities.Pension.Beneficiaries.Retiree), "r");
        var field = System.Linq.Expressions.Expression.Property(row, nameof(Entities.Pension.Beneficiaries.Retiree.MilitaryNumber));
        System.Linq.Expressions.Expression normalized = field;
        var replace = typeof(string).GetMethod(nameof(string.Replace), new[] { typeof(string), typeof(string) })!;
        for (var i = 0; i < ArabicDigits.Length; i++)
            normalized = System.Linq.Expressions.Expression.Call(normalized, replace,
                System.Linq.Expressions.Expression.Constant(ArabicDigits[i].ToString()),
                System.Linq.Expressions.Expression.Constant(((char)('0' + i)).ToString()));
        // SQL TRIM does not cover every whitespace recognized by .NET Trim.
        // Select candidates on the server; the owner checks exact normalized identity afterwards.
        var body = System.Linq.Expressions.Expression.AndAlso(
            System.Linq.Expressions.Expression.NotEqual(field, System.Linq.Expressions.Expression.Constant(null, typeof(string))),
            System.Linq.Expressions.Expression.Call(normalized, nameof(string.Contains), Type.EmptyTypes,
                System.Linq.Expressions.Expression.Constant(NormalizeDigits(value))));
        return System.Linq.Expressions.Expression.Lambda<Func<Entities.Pension.Beneficiaries.Retiree, bool>>(body, row);
    }
}
