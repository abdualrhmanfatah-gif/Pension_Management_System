using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Constants;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;

namespace PensionMS.Infrastructure.Services.Security;

/// <summary>
/// يقرأ حساب النظام بالاسم الثابت. لا يفترض معرفًا، ولا يُنشئ حسابًا.
/// </summary>
public sealed class SystemActorAccountResolver(IUnitOfWork unitOfWork) : ISystemActorAccountResolver
{
    public async Task<int> GetSystemUserIdAsync(CancellationToken cancellationToken = default)
    {
        var user = await unitOfWork.Users.Query()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                u => u.Username == SystemActorConstants.Username && !u.IsDeleted,
                cancellationToken);

        if (user is null || !user.IsSystem || user.IsActive || user.IsDeleted)
        {
            throw new InvalidOperationException(
                "حساب النظام 'pensionms.system' غير موجود أو لا يحقق شروط الحساب النظامي.");
        }

        return user.UserID;
    }
}