using Microsoft.EntityFrameworkCore;
using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.Tests.Services;

public class SystemActorAccountResolverTests
{
    private static Mock<IUnitOfWork> CreateUnitOfWork(User? user)
    {
        var repo = new Mock<IRepository<User>>();
        repo.Setup(r => r.Query()).Returns(new TestAsyncEnumerable<User>(
            user is null ? Array.Empty<User>() : new[] { user }));

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.SetupGet(u => u.Users).Returns(repo.Object);
        return unitOfWork;
    }

    private static User SystemUser(bool isActive = false, bool isDeleted = false) => new()
    {
        UserID = 42,
        Username = SystemActorConstants.Username,
        FullName = SystemActorConstants.DisplayName,
        PasswordHash = "$SYSTEM$NO_LOGIN_PASSWORD$",
        IsActive = isActive,
        IsSystem = true,
        IsDeleted = isDeleted
    };

    [Fact]
    public async Task GetSystemUserIdAsync_ValidSystemUser_ReturnsDatabaseId()
    {
        var unitOfWork = CreateUnitOfWork(SystemUser());
        var resolver = new SystemActorAccountResolver(unitOfWork.Object);

        var id = await resolver.GetSystemUserIdAsync();

        Assert.Equal(42, id);
    }

    [Fact]
    public async Task GetSystemUserIdAsync_MissingUser_Throws()
    {
        var unitOfWork = CreateUnitOfWork(null);
        var resolver = new SystemActorAccountResolver(unitOfWork.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.GetSystemUserIdAsync());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GetSystemUserIdAsync_InvalidSystemUser_Throws(bool isActive, bool isDeleted)
    {
        var user = SystemUser(isActive, isDeleted);
        if (!isActive && !isDeleted)
            user.IsSystem = false;

        var unitOfWork = CreateUnitOfWork(user);
        var resolver = new SystemActorAccountResolver(unitOfWork.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.GetSystemUserIdAsync());
    }
}