namespace PensionMS.Core.Interfaces;

/// <summary>
/// هوية مستخدم مؤقتة بعد التحقق الناجح من بيانات الاعتماد، داخل طلب واحد.
/// </summary>
public interface IVerifiedUserScope
{
    IDisposable BeginVerifiedUser(int userId);
}
