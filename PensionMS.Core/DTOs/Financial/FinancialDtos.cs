namespace PensionMS.Core.DTOs.Financial;

public sealed record SettlementEntitlementResult(FinancialEntitlementDto Entitlement, bool IsReplay);

public enum FinancialEntitlementSelectionState
{
    Active,
    Ended,
    Future,
    None
}

public sealed record FinancialEntitlementSelectionDto(
    FinancialEntitlementSelectionState State,
    FinancialEntitlementDto? Entitlement);

public class FinancialEntitlementDto
{
    /// <summary>رتبة التطبيق المحفوظة؛ تظل مجهولة للصف التاريخي غير المثبت.</summary>
    public int? RankID { get; set; }
    public string? RankName { get; set; }
    public int EntitlementID { get; set; }
    public int RetireeID { get; set; }
    public string? RetireeFullName { get; set; }
    public decimal Amount { get; set; }
    public DateTime EffectiveDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool IsActive { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    public int? FileID { get; set; }
    public string? FileNumber { get; set; }
    public string? MilitaryNumber { get; set; }
    public string? Phone { get; set; }
    public string? AgentName { get; set; }
}
