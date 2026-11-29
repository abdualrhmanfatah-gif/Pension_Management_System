using System.Threading;
using System.Threading.Tasks;

namespace PensionMS.Core.Interfaces;

/// <summary>
/// يقرأ حساب النظام (إن وُجد) من قاعدة البيانات بالاسم الثابت؛
/// لا يفترض معرفًا ثابتًا ولا يُنشئ حسابًا.
/// </summary>
public interface ISystemActorAccountResolver
{
    Task<int> GetSystemUserIdAsync(CancellationToken cancellationToken = default);
}