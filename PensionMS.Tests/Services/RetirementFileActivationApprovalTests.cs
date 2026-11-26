using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.Entities;
using PensionMS.Core.Time;
using PensionMS.Testing;

namespace PensionMS.Tests.Services;

public class RetirementFileActivationApprovalTests
{
    private const string FinancialError = "لا يمكن اعتماد الملف دون استحقاق مالي مسجل";
    private const string DirectError = "المتقاعد غير مؤهل للاستلام المباشر";
    private const string EntitledError = "يجب استكمال مستلمي حصص المستحقين ومجموع النسب 100٪";
    private const string DocumentError = "يجب تسوية الوثائق الناقصة بوثائق أو إعفاءات أو تعهدات سارية قبل الاعتماد";

    public static IEnumerable<object[]> Rejections()
    {
        foreach (var perItem in new[] { false, true })
        foreach (var scenario in new[] { "financial", "direct-foreign", "direct-deceased", "missing-person", "foreign-person",
            "inactive-person", "deceased-person", "deleted-person", "missing-recipient", "duplicate", "null-share",
            "zero-share", "negative-share", "share-over-100", "total-below", "total-above", "mixed-recipients", "documents" })
            yield return [perItem, scenario];
    }

    [Theory]
    [MemberData(nameof(Rejections))]
    public async Task Approval_PreservesRejectionPrecedenceAndLeavesReviewUnchanged(bool perItem, string scenario)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        var people = new List<EntitledPerson> { new() { EntitledID = 7, FileID = 1, IsActive = true } };
        var recipients = new List<SalaryRecipient> { new() { FileID = 1, EntitledID = 7, IsActive = true, SharePercent = 100 } };
        f.RequiredDocuments.Add(new() { DocumentTypeID = DocumentTypeConstants.NationalId, AgentID = 8 });
        var expected = EntitledError;
        if (scenario == "financial")
        {
            f.Entitlements.Clear();
            recipients[0].RetireeID = 99;
            expected = FinancialError;
        }
        if (scenario.StartsWith("direct-"))
        {
            recipients[0].RetireeID = scenario == "direct-foreign" ? 99 : 2;
            f.File.Retiree.IsAlive = scenario != "direct-deceased";
            people.Clear();
            expected = DirectError;
        }
        if (scenario == "missing-person") people.Clear();
        if (scenario == "foreign-person") people[0].FileID = 2;
        if (scenario == "inactive-person") people[0].IsActive = false;
        if (scenario == "deceased-person") people[0].IsDeceased = true;
        if (scenario == "deleted-person") people[0].IsDeleted = true;
        if (scenario == "missing-recipient") people.Add(new() { EntitledID = 8, FileID = 1, IsActive = true });
        if (scenario == "duplicate")
        {
            recipients[0].SharePercent = 50;
            recipients.Add(new() { FileID = 1, EntitledID = 7, IsActive = true, SharePercent = 50 });
        }
        if (scenario == "null-share") recipients[0].SharePercent = null;
        if (scenario == "zero-share") recipients[0].SharePercent = 0;
        if (scenario == "negative-share") recipients[0].SharePercent = -1;
        if (scenario == "share-over-100") recipients[0].SharePercent = 101;
        if (scenario is "total-below" or "total-above")
        {
            people.Add(new() { EntitledID = 8, FileID = 1, IsActive = true });
            recipients[0].SharePercent = 50;
            recipients.Add(new() { FileID = 1, EntitledID = 8, IsActive = true,
                SharePercent = scenario == "total-below" ? 49 : 51 });
        }
        if (scenario == "mixed-recipients") recipients.Add(new() { FileID = 1, RetireeID = 2, IsActive = true });
        if (scenario == "documents") expected = DocumentError;
        BindRecipients(f, recipients);
        Mock.Get(f.Unit.Object.EntitledPersons).Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<EntitledPerson>(people));

        var result = await Approve(f, item.ItemID, perItem);

        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Message);
        Assert.Equal(FileReviewItemStatusConstants.Pending, item.Status);
        Assert.Null(item.ReviewedAt);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Null(f.File.LastReviewedFileState);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        f.Unit.Verify(u => u.CommitAsync(), Times.Never);
        f.Unit.Verify(u => u.RollbackAsync(), Times.Once);
        if (expected != DocumentError) Mock.Get(f.Unit.Object.Documents).Verify(r => r.Query(), Times.Never);
        if (expected == FinancialError) Mock.Get(f.Unit.Object.SalaryRecipients).Verify(r => r.Query(), Times.Never);
        if (expected is FinancialError or DirectError) Mock.Get(f.Unit.Object.EntitledPersons).Verify(r => r.Query(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approval_SucceedsWithoutBooksOrRecipientsWhenOtherPrerequisitesAreSatisfied(bool perItem)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        f.Books.Clear();
        BindRecipients(f, []);
        f.RequiredDocuments.Add(new() { DocumentTypeID = DocumentTypeConstants.NationalId, AgentID = 8 });
        f.Documents.Add(new() { FileID = 1, DocumentTypeID = DocumentTypeConstants.NationalId, AgentID = 8 });

        var result = await Approve(f, item.ItemID, perItem);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
        Assert.Equal(FileReviewStatus.Approved, f.File.ReviewStatus);
        Assert.Equal(FileReviewItemStatusConstants.Approved, item.Status);
        Assert.NotNull(f.File.LastReviewedFileState);
    }

    [Theory]
    [InlineData(false, "entitled")]
    [InlineData(true, "entitled")]
    [InlineData(false, "both-owner-fields")]
    [InlineData(true, "both-owner-fields")]
    [InlineData(false, "no-entitled-fields")]
    [InlineData(true, "no-entitled-fields")]
    public async Task Approval_PreservesExistingRecipientChecksWithoutAddingRestrictions(bool perItem, string scenario)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        var people = new[] { new EntitledPerson { FileID = 1, EntitledID = 7, IsActive = true } };
        Mock.Get(f.Unit.Object.EntitledPersons).Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<EntitledPerson>(people));
        BindRecipients(f, [new SalaryRecipient { FileID = 1, IsActive = true,
            EntitledID = scenario == "no-entitled-fields" ? null : 7,
            RetireeID = scenario == "both-owner-fields" ? 2 : null,
            SharePercent = scenario == "no-entitled-fields" ? null : 100 }]);
        var result = await Approve(f, item.ItemID, perItem);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
    }

    [Fact]
    public async Task PartialItemApprovalSkipsFinancialRequirement_ButFinalItemRequiresActiveEntitlement()
    {
        var f = new RetirementLifecycleFixture();
        var first = f.AddItem();
        var second = f.AddItem();
        // استحقاق للمرة الأولى يبدأ بعد نهاية الشهر: لا يدفع هذا الشهر ولا يجيز اعتماد البند الأخير.
        f.Entitlements[0].EffectiveDate = new DateOnly(YemenTime.Today.Year, YemenTime.Today.Month, 1)
            .AddMonths(1).ToDateTime(TimeOnly.MinValue);
        f.Books.Clear();
        BindRecipients(f, []);
        Assert.True((await f.Service.ApproveItemAsync(first.ItemID, 7)).IsSuccess);
        Assert.Equal(FileReviewItemStatusConstants.Approved, first.Status);
        Assert.Equal(FileReviewItemStatusConstants.Pending, second.Status);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Null(f.File.LastReviewedFileState);

        var final = await f.Service.ApproveItemAsync(second.ItemID, 7);
        Assert.False(final.IsSuccess);
        Assert.Contains("لم يبدأ", final.Message!);
        Assert.Equal(FileReviewItemStatusConstants.Pending, second.Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EntitlementEnded_DoesNotBypassFinalApprovalChecks(bool perItem, bool endedByDate)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        if (endedByDate)
        {
            // منتهٍ قبل بداية الشهر: لا يدفع هذا الشهر ولا يُفعّل الملف.
            f.Entitlements[0].EndDate = new DateOnly(YemenTime.Today.Year, YemenTime.Today.Month, 1)
                .ToDateTime(TimeOnly.MinValue).AddDays(-1);
        }
        else
        {
            f.File.PreviousStatusID = FileStatusConstants.EntitlementEnded;
        }
        BindRecipients(f, [new SalaryRecipient { FileID = 1, IsActive = true, RetireeID = 99 }]);
        f.RequiredDocuments.Add(new() { DocumentTypeID = DocumentTypeConstants.NationalId, AgentID = 8 });
        var result = await Approve(f, item.ItemID, perItem);
        Assert.False(result.IsSuccess);
        Assert.Contains(endedByDate ? "منتهٍ" : "غير مؤهل", result.Message!);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Equal(FileReviewItemStatusConstants.Pending, item.Status);
    }

    public static IEnumerable<object[]> RecordedEntitlementCases()
    {
        foreach (var perItem in new[] { false, true })
        foreach (var previouslyEnded in new[] { false, true })
        foreach (var period in new[] { "future", "current", "ended" })
            yield return [perItem, previouslyEnded, period];
    }

    [Theory]
    [MemberData(nameof(RecordedEntitlementCases))]
    public async Task FinalApprovalRequiresActiveEntitlement_AndReactivatesPreviouslyEndedFiles(
        bool perItem, bool previouslyEnded, string period)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        if (previouslyEnded) f.File.PreviousStatusID = FileStatusConstants.EntitlementEnded;
        var entitlement = Assert.Single(f.Entitlements);
        // المرجع بالشهر الكامل: مستقبلي = يبدأ بعد نهاية شهر الاعتماد؛ منتهٍ = انتهى قبل بدايته.
        if (period == "future")
            entitlement.EffectiveDate = new DateOnly(YemenTime.Today.Year, YemenTime.Today.Month, 1)
                .AddMonths(1).ToDateTime(TimeOnly.MinValue);
        if (period == "ended")
            entitlement.EndDate = new DateOnly(YemenTime.Today.Year, YemenTime.Today.Month, 1)
                .ToDateTime(TimeOnly.MinValue).AddDays(-1);
        var effectiveDate = entitlement.EffectiveDate;
        var endDate = entitlement.EndDate;
        var amount = entitlement.Amount;
        var reviewHold = new PensionSuspension
        {
            FileID = 1, SuspensionSource = RetirementReviewConstants.SuspensionSource,
            Status = SuspensionStatusConstants.Active
        };
        var independentHold = new PensionSuspension
        {
            FileID = 1, SuspensionSource = "إداري", Status = SuspensionStatusConstants.Active
        };
        f.Holds.AddRange([reviewHold, independentHold]);

        var result = await Approve(f, item.ItemID, perItem);

        var shouldComplete = period == "current";
        Assert.Equal(shouldComplete, result.IsSuccess);
        Assert.Equal(shouldComplete ? FileReviewStatus.Approved : FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Equal(shouldComplete ? FileStatusConstants.Active : FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(shouldComplete ? FileReviewItemStatusConstants.Approved : FileReviewItemStatusConstants.Pending, item.Status);
        Assert.Equal(shouldComplete, f.File.LastReviewedFileState != null);
        Assert.Equal(shouldComplete ? SuspensionStatusConstants.Lifted : SuspensionStatusConstants.Active, reviewHold.Status);
        Assert.Equal(SuspensionStatusConstants.Active, independentHold.Status);
        if (!shouldComplete)
            Assert.Contains(period == "future" ? "لم يبدأ" : "منتهٍ", result.Message!);
        Assert.Same(entitlement, Assert.Single(f.Entitlements));
        Assert.Equal(effectiveDate, entitlement.EffectiveDate);
        Assert.Equal(endDate, entitlement.EndDate);
        Assert.Equal(amount, entitlement.Amount);
        f.Unit.Verify(u => u.LockFileReviewAsync(1), Times.Once);
        f.Unit.Verify(u => u.CommitAsync(), shouldComplete ? Times.Once : Times.Never);
        f.Unit.Verify(u => u.RollbackAsync(), shouldComplete ? Times.Never : Times.Once);
    }

    public static IEnumerable<object[]> MissingEntitlementCases()
    {
        foreach (var perItem in new[] { false, true })
        foreach (var previouslyEnded in new[] { false, true })
        foreach (var scenario in new[] { "missing", "deleted", "foreign", "deleted-and-foreign" })
            yield return [perItem, previouslyEnded, scenario];
    }

    [Theory]
    [MemberData(nameof(MissingEntitlementCases))]
    public async Task Approval_RejectsMissingRecordedEntitlement_IncludingPreviouslyEndedFiles(
        bool perItem, bool previouslyEnded, string scenario)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        if (previouslyEnded) f.File.PreviousStatusID = FileStatusConstants.EntitlementEnded;
        f.Entitlements.Clear();
        if (scenario is "deleted" or "deleted-and-foreign")
            f.Entitlements.Add(new FinancialEntitlement
            {
                EntitlementID = 5, RetireeID = 2, Amount = 1000,
                EffectiveDate = YemenTime.TodayDateTime.AddYears(-1), IsDeleted = true
            });
        if (scenario is "foreign" or "deleted-and-foreign")
            f.Entitlements.Add(new FinancialEntitlement
            {
                EntitlementID = 6, RetireeID = 99, Amount = 1000,
                EffectiveDate = YemenTime.TodayDateTime.AddYears(-1)
            });
        var reviewHold = new PensionSuspension
        {
            FileID = 1, SuspensionSource = RetirementReviewConstants.SuspensionSource,
            Status = SuspensionStatusConstants.Active
        };
        f.Holds.Add(reviewHold);
        // يظل غياب الاستحقاق أول رفض، حتى مع وجود مستلم غير صالح.
        BindRecipients(f, [new SalaryRecipient { FileID = 1, RetireeID = 99, IsActive = true }]);

        var result = await Approve(f, item.ItemID, perItem);

        Assert.False(result.IsSuccess);
        Assert.Equal(FinancialError, result.Message);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Equal(FileReviewItemStatusConstants.Pending, item.Status);
        Assert.Null(item.ReviewedAt);
        Assert.Null(item.ReviewedByUserID);
        Assert.Null(f.File.LastReviewedFileState);
        Assert.Equal(SuspensionStatusConstants.Active, reviewHold.Status);
        f.Unit.Verify(u => u.LockFileReviewAsync(1), Times.Once);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        f.Unit.Verify(u => u.CommitAsync(), Times.Never);
        f.Unit.Verify(u => u.RollbackAsync(), Times.Once);
        Mock.Get(f.Unit.Object.SalaryRecipients).Verify(r => r.Query(), Times.Never);
    }

    private static Task<ApiResponse<bool>> Approve(RetirementLifecycleFixture f, long itemId, bool perItem) =>
        perItem ? f.Service.ApproveItemAsync(itemId, 7) : f.Service.ApproveReviewAsync(1, 7);

    private static void BindRecipients(RetirementLifecycleFixture f, List<SalaryRecipient> recipients) =>
        Mock.Get(f.Unit.Object.SalaryRecipients).Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<SalaryRecipient>(recipients));
}
