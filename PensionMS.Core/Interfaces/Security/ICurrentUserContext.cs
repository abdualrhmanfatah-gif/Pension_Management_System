namespace PensionMS.Core.Interfaces;

/// <summary>هوية المستخدم المصادق عليه من Claims فقط؛ لا تمثل فاعل التدقيق ولا تقرر الصلاحيات.</summary>
public interface ICurrentUserContext
{
    int GetCurrentUserId();
}
