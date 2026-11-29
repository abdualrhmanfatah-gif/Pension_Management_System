using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Constants;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Time;
using PensionMS.Core.Rules.RetirementFiles;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Infrastructure.Services.Pension.Entitlements;

namespace PensionMS.Infrastructure.Services.Pension.RetirementFile;

internal static class RetirementFileActivationValidator
{
    internal static async Task<int> ApprovedStatusAsync(IUnitOfWork uow, PensionMS.Core.Entities.Pension.Files.RetirementFile file, DateOnly onDate)
    {
        var rows = uow.FinancialEntitlements.Query().AsNoTracking()
            .Where(e => e.RetireeID == file.RetireeID);
        var selected = await FinancialEntitlementQueries.SelectForMonth(rows, onDate).FirstOrDefaultAsync();
        var dates = await rows.Where(e => !e.IsDeleted).Select(e => e.EffectiveDate).ToListAsync();
        var monthEnd = FinancialEntitlementQueries.MonthOf(onDate).Through.ToDateTime(TimeOnly.MinValue);
        var state = PensionEntitlementRules.EvaluateSelectionState(selected,
            dates.Any(e => e.Date > monthEnd), dates.Count > 0);
        return state switch
        {
            FinancialEntitlementSelectionState.Active => FileStatusConstants.Active,
            FinancialEntitlementSelectionState.Ended => FileStatusConstants.EntitlementEnded,
            _ => throw new InvalidOperationException($"Cannot approve file with entitlement state {state}.")
        };
    }

    internal static async Task<string?> ValidateAsync(IUnitOfWork uow, IMissingDocumentService missingDocuments,
        int fileId, DateOnly onDate, bool requireActiveEntitlement)
    {
        var file = await uow.RetirementFiles.Query().Include(f => f.Retiree)
            .FirstOrDefaultAsync(f => f.FileID == fileId && !f.IsDeleted);
        if (file == null) return "الملف غير موجود";
        // اكتمال مراجعة الملف المنتهي لا يعيد تفعيله؛ شرط وجود الاستحقاق يطبق عليه أيضًا.
        if (requireActiveEntitlement)
        {
            var rows = uow.FinancialEntitlements.Query().AsNoTracking()
                .Where(e => e.RetireeID == file.RetireeID);
            var selected = await FinancialEntitlementQueries.SelectForMonth(rows, onDate).FirstOrDefaultAsync();
            var dates = await rows.Where(e => !e.IsDeleted).Select(e => e.EffectiveDate).ToListAsync();
            var monthEnd = FinancialEntitlementQueries.MonthOf(onDate).Through.ToDateTime(TimeOnly.MinValue);
            var state = PensionEntitlementRules.EvaluateSelectionState(selected,
                dates.Any(e => e.Date > monthEnd), dates.Count > 0);
            var financialDecision = RetirementFileActivationRules.EvaluateFinancialPrerequisite(state);
            if (!financialDecision.IsAllowed) return RejectionMessage(financialDecision);
        }
        var now = SystemTime.UtcNow;
        var today = onDate;
        var recipients = await uow.SalaryRecipients.Query().Where(r => r.FileID == fileId && !r.IsDeleted && r.IsActive).ToListAsync();
        var recipientFacts = recipients.Select(r => new RetirementFileActivationRules.RecipientFacts(
            r.RetireeID, r.EntitledID, r.SharePercent)).ToArray();
        var recipientDecision = RetirementFileActivationRules.EvaluateRecipients(file.RetireeID, file.Retiree.IsAlive, recipientFacts);
        if (recipientDecision.Reason != RetirementFileActivationRules.RejectionReason.None) return RejectionMessage(recipientDecision);
        if (recipientDecision.RequiresEntitledPersonFacts)
        {
            var entitledIds = await uow.EntitledPersons.Query().Where(e => e.FileID == fileId &&
                !e.IsDeleted && e.IsActive && !e.IsDeceased).Select(e => e.EntitledID).ToListAsync();
            recipientDecision = RetirementFileActivationRules.EvaluateRecipients(file.RetireeID, file.Retiree.IsAlive, recipientFacts, entitledIds);
            if (!recipientDecision.IsAllowed) return RejectionMessage(recipientDecision);
        }
        var automatic = await missingDocuments.GetRequiredPairsAsync(fileId);
        var manual = await uow.MissingDocuments.Query().AsNoTracking()
            .Where(m => m.FileID == fileId && !m.IsDeleted).ToListAsync();
        var documents = await uow.Documents.Query().AsNoTracking()
            .Where(d => d.FileID == fileId && !d.IsDeleted).ToListAsync();
        var pledges = await uow.DocumentPledges.Query().Where(p => p.FileID == fileId && !p.IsDeleted &&
            p.Deadline > now && p.Status != PledgeStatusConstants.Expired && p.Status != PledgeStatusConstants.Fulfilled)
            .Select(p => p.PledgeID).ToListAsync();
        var exemptions = await uow.DocumentExemptions.Query().AsNoTracking()
            .Where(e => e.FileID == fileId && !e.IsDeleted).Select(e => e.ExemptionID).ToListAsync();
        var documentDecision = RetirementFileActivationRules.EvaluateDocuments(
            new RetirementFileActivationRules.DocumentFacts(automatic, manual, documents, pledges.ToHashSet(), exemptions.ToHashSet()), today);
        return RejectionMessage(documentDecision);
    }

    private static string? RejectionMessage(RetirementFileActivationRules.Decision decision) => decision.Reason switch
    {
        RetirementFileActivationRules.RejectionReason.None => null,
        RetirementFileActivationRules.RejectionReason.MissingFinancialEntitlement => "لا يمكن اعتماد الملف دون استحقاق مالي مسجل",
        RetirementFileActivationRules.RejectionReason.IneligibleDirectRetireeRecipient => "المتقاعد غير مؤهل للاستلام المباشر",
        RetirementFileActivationRules.RejectionReason.InvalidEntitledRecipients => "يجب استكمال مستلمي حصص المستحقين ومجموع النسب 100٪",
        RetirementFileActivationRules.RejectionReason.UnsatisfiedDocuments => "يجب تسوية الوثائق الناقصة بوثائق أو إعفاءات أو تعهدات سارية قبل الاعتماد",
        RetirementFileActivationRules.RejectionReason.EndedFinancialEntitlement => "لا يمكن اعتماد الملف: الاستحقاق المالي منتهٍ",
        RetirementFileActivationRules.RejectionReason.FutureFinancialEntitlement => "لا يمكن اعتماد الملف: الاستحقاق المالي لم يبدأ سريانه",
        _ => throw new ArgumentOutOfRangeException(nameof(decision))
    };
}
