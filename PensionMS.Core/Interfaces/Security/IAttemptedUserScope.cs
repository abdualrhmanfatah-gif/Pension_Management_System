namespace PensionMS.Core.Interfaces;

/// <summary>
/// فاعل تدقيق مؤقت لحساب محاولة دخول فاشلة. لا يمنح هوية مصادق عليها ولا صلاحية.
/// </summary>
public interface IAttemptedUserScope
{
    IDisposable BeginAttemptedUser(int userId);
}
