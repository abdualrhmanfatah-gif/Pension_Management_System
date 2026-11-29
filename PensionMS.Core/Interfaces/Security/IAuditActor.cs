using PensionMS.Core.Constants;

namespace PensionMS.Core.Interfaces;

/// <summary>
/// يحدد فاعل التدقيق للكيانات الوظيفية. لا يتحقق من المصادقة ولا يمنح صلاحيات.
/// </summary>
public interface IAuditActor
{
    int GetActorId();

    /// <summary>
    /// يوفر معلومات فاعل التدقيق (المعرف، النوع، الاسم، وحالة النطاق).
    /// التوفر (Default implementation) يبقى للتوافق (Compatibility) حتى تُطبَّق
    /// التزامات المرحلة 3؛ لا يمنح هوية مصادق عليها.
    /// </summary>
    AuditActorInfo GetActorInfo() =>
        new(GetActorId(), AuditActorType.User, null, AuditScopeState.None);
}