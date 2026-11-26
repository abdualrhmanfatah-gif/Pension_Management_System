using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Services.Pension.RetirementFile;

namespace PensionMS.Tests.Services;

public class FileReviewServiceTests
{
    [Fact]
    public async Task DraftPreparation_RemainsNewUntilExplicitSubmission()
    {
        var f = new RetirementLifecycleFixture();
        f.File.StatusID = FileStatusConstants.New;
        f.File.ReviewStatus = FileReviewStatus.None;
        Assert.True((await f.Service.RequestReviewAsync(1, 7)).IsSuccess);
        Assert.Equal(FileStatusConstants.New, f.File.StatusID);
        Assert.Empty(f.Holds);
        Assert.True((await f.Service.SubmitReviewAsync(1, 7)).IsSuccess);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
        Assert.Single(f.Holds);
        await f.Service.SubmitReviewAsync(1, 7);
        Assert.Single(f.Holds);
    }

    [Fact]
    public async Task Approval_ActivatesAndEndsOnlyReviewHold()
    {
        var f = new RetirementLifecycleFixture();
        f.AddItem();
        var review = new PensionSuspension { FileID = 1, SuspensionSource = RetirementReviewConstants.SuspensionSource, Status = SuspensionStatusConstants.Active };
        var independent = new PensionSuspension { FileID = 1, SuspensionSource = "إداري", Status = SuspensionStatusConstants.Active };
        f.Holds.AddRange([review, independent]);
        var result = await f.Service.ApproveReviewAsync(1, 7);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
        Assert.Equal(FileReviewStatus.Approved, f.File.ReviewStatus);
        Assert.Equal(SuspensionStatusConstants.Lifted, review.Status);
        Assert.Equal(SuspensionStatusConstants.Active, independent.Status);
        Assert.NotNull(f.File.LastReviewedFileState);
    }

    [Fact]
    public async Task Rejection_KeepsFilePendingAndReviewHoldActive()
    {
        var f = new RetirementLifecycleFixture();
        f.AddItem();
        f.Holds.Add(new PensionSuspension { FileID = 1, SuspensionSource = RetirementReviewConstants.SuspensionSource, Status = SuspensionStatusConstants.Active });
        Assert.True((await f.Service.RejectReviewAsync(1, 7, "تصحيح البيانات")).IsSuccess);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.Rejected, f.File.ReviewStatus);
        Assert.Equal(SuspensionStatusConstants.Active, f.Holds[0].Status);
    }

    [Fact]
    public async Task HistoricalRejection_DoesNotRejectCurrentCycle()
    {
        var f = new RetirementLifecycleFixture();
        var old = f.AddItem(FileReviewItemStatusConstants.Rejected, historical: true);
        f.AddItem();
        Assert.True((await f.Service.ApproveReviewAsync(1, 7)).IsSuccess);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
        Assert.Equal(FileReviewItemStatusConstants.Rejected, old.Status);
    }

    [Fact]
    public async Task EndedFileCorrection_ReactivatesAfterSuccessfulFinalReviewWhenEntitlementIsActive()
    {
        var f = new RetirementLifecycleFixture();
        f.File.PreviousStatusID = FileStatusConstants.EntitlementEnded;
        f.AddItem();
        Assert.True((await f.Service.ApproveReviewAsync(1, 7)).IsSuccess);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
    }

    [Fact]
    public async Task Reinstatement_ReusesSameFileAndRequiresApproval()
    {
        var f = new RetirementLifecycleFixture();
        f.File.StatusID = FileStatusConstants.EntitlementEnded;
        f.File.ReviewStatus = FileReviewStatus.Approved;
        Assert.True((await f.Service.ReinstateEntitlementAsync(1, 7)).IsSuccess);
        Assert.Equal(1, f.File.FileID);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.True((await f.Service.ApproveReviewAsync(1, 8)).IsSuccess);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approval_AllowsTheSameDataEditor(bool perItem)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        item.AuditLog = new AuditLog { UserID = 7, Action = "ReviewDataChange" };
        var result = perItem ? await f.Service.ApproveItemAsync(item.ItemID, 7) : await f.Service.ApproveReviewAsync(1, 7);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileReviewItemStatusConstants.Approved, item.Status);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approval_RequiresARecordedFinancialEntitlement(bool perItem)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        f.Entitlements.Clear();
        var result = perItem ? await f.Service.ApproveItemAsync(item.ItemID, 7) : await f.Service.ApproveReviewAsync(1, 7);
        Assert.False(result.IsSuccess);
        Assert.Equal("لا يمكن اعتماد الملف دون استحقاق مالي مسجل", result.Message);
        Assert.Equal(FileReviewItemStatusConstants.Pending, item.Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Approval_DoesNotRequireACurrentPaymentBook(bool perItem, bool expiredBook)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        if (expiredBook) f.Books[0].ExpiryDate = PensionMS.Core.Time.YemenTime.Today.AddDays(-1);
        else f.Books.Clear();
        var result = perItem ? await f.Service.ApproveItemAsync(item.ItemID, 7) : await f.Service.ApproveReviewAsync(1, 7);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileReviewItemStatusConstants.Approved, item.Status);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
        Assert.Equal(FileReviewStatus.Approved, f.File.ReviewStatus);
    }

    [Fact]
    public async Task PartialApproval_DoesNotActivateBeforeAllItemsResolved()
    {
        var f = new RetirementLifecycleFixture();
        var first = f.AddItem();
        f.AddItem();
        Assert.True((await f.Service.ApproveItemAsync(first.ItemID, 7)).IsSuccess);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Approval_DoesNotRequireAnActiveSalaryRecipient(bool perItem, bool hasInactiveRecipient)
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        var recipients = new List<SalaryRecipient>();
        if (hasInactiveRecipient)
            recipients.Add(new SalaryRecipient { FileID = 1, RecipientID = 3, RetireeID = 2,
                Retiree = f.File.Retiree, IsActive = false });
        Mock.Get(f.Unit.Object.SalaryRecipients).Setup(r => r.Query())
            .Returns(() => new TestAsyncEnumerable<SalaryRecipient>(recipients));

        var result = perItem ? await f.Service.ApproveItemAsync(item.ItemID, 7) : await f.Service.ApproveReviewAsync(1, 7);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(FileReviewItemStatusConstants.Approved, item.Status);
        Assert.Equal(FileStatusConstants.Active, f.File.StatusID);
        Assert.Equal(FileReviewStatus.Approved, f.File.ReviewStatus);
    }

    [Fact]
    public async Task OutOfScopeFile_FailsBeforeLockOrTransaction()
    {
        var f = new RetirementLifecycleFixture();
        f.File.PensionBranchID = 5;
        f.Scope.Setup(s => s.IsHQ()).Returns(false);
        f.Scope.Setup(s => s.GetCurrentBranchId()).Returns(99);

        var result = await f.Service.ApproveReviewAsync(1, 7);

        Assert.False(result.IsSuccess);
        f.Unit.Verify(u => u.LockFileReviewAsync(It.IsAny<int>()), Times.Never);
        f.Unit.Verify(u => u.BeginTransactionAsync(), Times.Never);
    }

    [Fact]
    public async Task OutOfScopeReviewItem_FailsBeforeLockOrTransaction()
    {
        var f = new RetirementLifecycleFixture();
        f.File.PensionBranchID = 5;
        var item = f.AddItem();
        f.Scope.Setup(s => s.IsHQ()).Returns(false);
        f.Scope.Setup(s => s.GetCurrentBranchId()).Returns(99);

        var result = await f.Service.ApproveItemAsync(item.ItemID, 7);

        Assert.False(result.IsSuccess);
        f.Unit.Verify(u => u.LockFileReviewAsync(It.IsAny<int>()), Times.Never);
        f.Unit.Verify(u => u.BeginTransactionAsync(), Times.Never);
    }

    [Fact]
    public async Task AcknowledgeRejection_OutOfScopeEntity_FailsWithoutReview()
    {
        var f = new RetirementLifecycleFixture();
        f.File.PensionBranchID = 5;
        f.Scope.Setup(s => s.IsHQ()).Returns(false);
        f.Scope.Setup(s => s.GetCurrentBranchId()).Returns(99);

        var result = await f.Service.AcknowledgeEntityRejectionAsync("SalaryRecipient", 3, 7);

        Assert.False(result.IsSuccess);
        f.Unit.Verify(u => u.LockFileReviewAsync(It.IsAny<int>()), Times.Never);
        f.Unit.Verify(u => u.BeginTransactionAsync(), Times.Never);
    }

    [Fact]
    public async Task RequestReview_UsesCallerTimestamp_WhenItAdvancesTheCycle()
    {
        var f = new RetirementLifecycleFixture();
        f.File.StatusID = FileStatusConstants.Active;
        f.File.ReviewStatus = FileReviewStatus.Approved;
        f.File.ReviewRequestedAt = DateTime.UtcNow.AddHours(-2);
        f.File.ReviewCompletedAt = DateTime.UtcNow.AddHours(-1);
        var requestedAt = DateTime.UtcNow.AddMinutes(-5);

        Assert.True((await f.Service.RequestReviewAsync(1, 7, requestedAt)).IsSuccess);
        Assert.Equal(requestedAt, f.File.ReviewRequestedAt);
        Assert.Equal(FileStatusConstants.Pending, f.File.StatusID);
        Assert.Equal(FileReviewStatus.PendingReview, f.File.ReviewStatus);
    }

    [Fact]
    public async Task RequestReview_ClampsStaleTimestamp_ToNow()
    {
        var f = new RetirementLifecycleFixture();
        f.File.StatusID = FileStatusConstants.Active;
        f.File.ReviewStatus = FileReviewStatus.Approved;
        f.File.ReviewRequestedAt = DateTime.UtcNow.AddHours(-2);
        f.File.ReviewCompletedAt = DateTime.UtcNow.AddHours(-1);
        var before = DateTime.UtcNow;

        Assert.True((await f.Service.RequestReviewAsync(1, 7, DateTime.UtcNow.AddHours(-3))).IsSuccess);
        Assert.True(f.File.ReviewRequestedAt >= before,
            "حد دورة المراجعة يجب ألا يتراجع أمام نهاية الدورة السابقة");
    }

    [Fact]
    public async Task RequestReview_ClampsFutureTimestamp_ToNow()
    {
        var f = new RetirementLifecycleFixture();
        f.File.StatusID = FileStatusConstants.Active;
        f.File.ReviewStatus = FileReviewStatus.Approved;
        var before = DateTime.UtcNow;

        Assert.True((await f.Service.RequestReviewAsync(1, 7, DateTime.UtcNow.AddMinutes(5))).IsSuccess);
        Assert.True(f.File.ReviewRequestedAt >= before && f.File.ReviewRequestedAt <= DateTime.UtcNow);
    }

    [Fact]
    public void ReviewEntityType_MapsReviewTrackedEntities_ToSeededSystemTableIds()
    {
        // النوعان كانا يُصنّفان 0؛ التجميع حسب EntityType+EntityID كان يدمج سجلات مختلفة تتشارك المعرف.
        Assert.Equal(SystemTableConstants.PaymentBooks, FileReviewService.ReviewEntityType(new PaymentBook()));
        Assert.Equal(SystemTableConstants.GuardianEntitledPersons, FileReviewService.ReviewEntityType(new GuardianEntitledPerson()));
        Assert.NotEqual(0, FileReviewService.ReviewEntityType(new PaymentBook()));
        Assert.NotEqual(FileReviewService.ReviewEntityType(new PaymentBook()),
            FileReviewService.ReviewEntityType(new GuardianEntitledPerson()));
    }

    [Fact]
    public async Task GetReviewDiff_MarksCorruptFieldChangesJson_AsParseError()
    {
        var f = new RetirementLifecycleFixture();
        var item = f.AddItem();
        item.FieldName = "رقم الملف";
        item.FieldChangesJson = "{not-valid-json";

        var result = await f.Service.GetReviewDiffAsync(1);

        Assert.True(result.IsSuccess);
        var dto = Assert.Single(Assert.Single(result.Data!.Sections).FieldChanges);
        Assert.True(dto.FieldChangesParseError);
        Assert.Null(dto.FieldDetails);
    }
}
