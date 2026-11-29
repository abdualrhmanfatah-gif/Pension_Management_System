using System.Threading;
using System.Threading.Tasks;
using PensionMS.Core.Constants;

namespace PensionMS.Core.Interfaces;

/// <summary>
/// ينشئ نطاق هوية نظامية موثوقة. لا يُستخدم من طلبات HTTP (مصادق أو مجهول).
/// </summary>
public interface ISystemActorScope
{
    Task<IDisposable> BeginSystemActorAsync(
        SystemActorName name,
        CancellationToken cancellationToken = default);
}