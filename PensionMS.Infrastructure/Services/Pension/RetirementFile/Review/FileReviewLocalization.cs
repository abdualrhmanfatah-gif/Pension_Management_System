using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Payments;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Pension.Files;

namespace PensionMS.Infrastructure.Services.Pension.RetirementFile;

internal static class FileReviewLocalization
{
    internal const string FileNotFound = "الملف غير موجود";
    internal const string FileDoesNotNeedReview = "الملف لا يحتاج مراجعة";
    internal const string FileNotFoundOrOutOfScope = "الملف غير موجود أو خارج نطاق صلاحياتك";
    internal const string ReinstateOnlyEndedFile = "إعادة الاستحقاق متاحة للملف الذي انتهى استحقاقه فقط";
    internal const string NewFileReviewHint = "الملف جديد؛ أرسله للمراجعة بعد استكمال التجهيز";
    internal const string FileWaitingForReview = "الملف بانتظار المراجعة";
    internal const string ReviewFileSection = "مراجعة بيانات الملف";
    internal const string ReinstateAction = "إعادة الاستحقاق";
    internal const string SubmitForReviewAction = "إرسال للمراجعة";
    internal const string ReviewEntireFile = "مراجعة جميع بيانات الملف والوثائق المرتبطة به";
    internal const string FileNumberField = "رقم الملف";
    internal const string RetireeNameField = "اسم المتقاعد";
    internal const string EntitledPersonsField = "المستحقون";
    internal const string SalaryRecipientsField = "مستلمو المعاش";
    internal const string PaymentBooksField = "دفاتر الصرف";
    internal const string ReviewSubmittedAndSuspended = "تم إرسال الملف للمراجعة وإيقاف صرف المعاش";
    internal const string RejectedItemsNeedCorrection = "توجد بنود مرفوضة؛ صحّح البيانات وأعد إرسالها للمراجعة";
    internal const string AllItemsApproved = "تم اعتماد جميع البنود";
    internal const string ReviewRejectionReasonRequired = "يجب إدخال سبب رفض المراجعة";
    internal const string AllItemsRejected = "تم رفض جميع البنود";
    internal const string ItemRejectionReasonRequired = "يجب إدخال سبب رفض البند";
    internal const string ReviewItemNotFound = "بند المراجعة غير موجود";
    internal const string FileNotPendingReview = "الملف لا يحتاج مراجعة حالياً";
    internal const string ReviewItemFromPreviousCycle = "هذا البند من مراجعة سابقة؛ حدّث الصفحة";
    internal const string ReviewItemAlreadyDecided = "تم البت في هذا البند مسبقاً";
    internal const string ChangeApproved = "تم اعتماد التغيير";
    internal const string ChangeRejected = "تم رفض التغيير";
    internal const string ReviewApprovalReason = "اعتماد مراجعة بيانات الملف";
    internal const string ReviewRecordNotFoundOrUnsupported = "السجل غير موجود أو نوعه غير مدعوم";
    internal const string ChangesSubmittedAndSuspended = "تم إرسال البيانات للمراجعة؛ يبقى الصرف موقوفًا حتى الاعتماد";
    internal const string AddedAction = "إضافة";
    internal const string DeletedAction = "حذف";
    internal const string UpdatedAction = "تعديل";
    internal const string PreviousData = "البيانات السابقة";
    internal const string ChangesAwaitingReview = "بانتظار مراجعة البيانات";
    internal const string ReviewItemParseWarning = "تعذّر فك تفاصيل حقول بند المراجعة {ItemId} للملف {FileId}";

    internal static string ReviewSection(object entity) => entity switch
    {
        Retiree => "بيانات المتقاعد", Core.Entities.Pension.Files.RetirementFile => "بيانات الملف", EntitledPerson => "المستحقون",
        Agent => "الوكلاء", Guardian or GuardianEntitledPerson => "الأوصياء", Document => "الوثائق",
        FinancialEntitlement => "الاستحقاقات المالية", SalaryRecipient => "مستلمو المعاش",
        PaymentBook => "دفاتر الصرف", DocumentPledge => "التعهدات", DocumentExemption => "الإعفاءات",
        MissingDocument => "نواقص الوثائق", FileNote => "ملاحظات الملف", _ => "بيانات مرتبطة بالملف"
    };

    internal static string GetArabicFieldName(string fieldName)
    {
        return fieldName switch
        {
            "AgencyScope" => "نطاق الوكالة",
            "FileNumber" => "رقم الملف",
            "StatusID" => "حالة الملفات",
            "Notes" => "ملاحظات",
            "FullName" => "الاسم الكامل",
            "NationalID" => "رقم الهوية",
            "Phone" => "رقم الهاتف",
            "Address" => "العنوان",
            "City" => "المدينة",
            "Governorate" => "المحافظة",
            "BirthDate" => "تاريخ الميلاد",
            "RetirementDate" => "تاريخ التقاعد",
            "ServiceStartDate" => "تاريخ بداية الخدمة",
            "ServiceEndDate" => "تاريخ نهاية الخدمة",
            "Gender" => "الجنس",
            "SocialStatusID" => "الحالة الاجتماعية",
            "HealthStatusID" => "الحالة الصحية",
            "IsAlive" => "على قيد الحياة",
            "DeathDate" => "تاريخ الوفاة",
            "RankID" => "الرتبة",
            "RankName" => "الرتبة",
            "PensionBranchID" => "فرع المعاش",
            "BranchID" => "فرع العمالات",
            "BranchName" => "فرع العمالات",
            "AssignedEmployeeID" => "الموظف المسؤول",
            "BookNumber" => "رقم الدفتر",
            "BookType" => "نوع الدفتر",
            "IssueDate" => "تاريخ الإصدار",
            "ExpiryDate" => "تاريخ الانتهاء",
            "Status" => "الحالة",
            "ChangeReason" => "سبب التغيير",
            "LegacyColor" => "لون الدفتر",
            "RecipientName" => "اسم المستلم",
            "RecipientType" => "نوع المستلم",
            "StartDate" => "تاريخ البداية",
            "EndDate" => "تاريخ النهاية",
            "EffectiveDate" => "تاريخ بدء الاستحقاق",
            "FileID" => "معرف الملف",
            "RetireeID" => "معرف المتقاعد",
            "EntitledID" => "المستحق",
            "GuardianID" => "الوصي",
            "AgentID" => "الوكيل",
            "RecipientID" => "معرف المستلم",
            "PaymentBookID" => "معرف دفتر الصرف",
            "DocumentID" => "معرف الوثيقة",
            "DocumentTypeID" => "نوع الوثيقة",
            "FileName" => "اسم الوثيقة",
            "FilePath" => "الوثيقة",
            "DocumentNumber" => "رقم الوثيقة",
            "OwnerType" => "مالك الوثيقة",
            "SharePercent" => "نسبة الحصة",
            "IsDeleted" => "محذوف",
            "IsActive" => "نشط",
            "Amount" => "المبلغ",
            "Percentage" => "النسبة",
            "Reason" => "السبب",
            "StopCode" => "رمز الإيقاف",
            "RelationshipID" => "صلة القرابة",
            "RelationshipName" => "صلة القرابة",
            "IsEligible" => "مؤهل",
            "IsDeceased" => "متوفي",
            "HasDisabilityException" => "استثناء إعاقة",
            "FileOpenDate" => "تاريخ فتح الملف",
            "MissingDocumentsCount" => "عدد الوثائق الناقصة",
            "MissingDataCount" => "عدد البيانات الناقصة",
            "DocumentsCount" => "عدد الوثائق",
            "EntitledPersonsCount" => "عدد المستحقين",
            "AgentsCount" => "عدد الوكلاء",
            "GuardiansCount" => "عدد الأوصياء",
            "PaymentBooksCount" => "عدد دفاتر الصرف",
            "RecipientsCount" => "عدد المستلمين",
            "MilitaryNumber" => "الرقم العسكري",
            "UnitName" => "الوحدة",
            "CategoryName" => "الفئة",
            "LinkNumber" => "رقم الربط",
            "PersonalPhotoPath" => "الصورة الشخصية",
            "NationalIDDocumentPath" => "وثيقة الهوية",
            "AgencyDocumentPath" => "وثيقة الوكالة",
            "GuardianshipDocumentPath" => "وثيقة الوصاية",
            "AgencyNumber" => "رقم الوكالة",
            "AgencyDate" => "تاريخ الوكالة",
            "AgencyEndDate" => "تاريخ انتهاء الوكالة",
            "GuardianshipDocNumber" => "رقم وثيقة الوصاية",
            "SocialStatusName" => "الحالة الاجتماعية",
            "HealthStatusName" => "الحالة الصحية",
            "CategoryID" => "الفئة",
            "UnitID" => "الوحدة",
            _ => fieldName
        };
    }

    internal static string ResolveValueFromLookups(string fieldName, string? value, Dictionary<string, Dictionary<int, string>> lookups)
    {
        if (string.IsNullOrWhiteSpace(value)) return value ?? "";

        if (fieldName == "AgencyScope") return value switch
        {
            "1" or "Retiree" => "عن المتقاعد",
            "2" or "AllEntitled" => "عن جميع المستحقين",
            "3" or "SpecificEntitled" => "عن مستحق معين",
            _ => value
        };

        if (fieldName == "Gender")
        {
            return value switch
            {
                "1" => "ذكر",
                "2" => "أنثى",
                _ => value
            };
        }

        if (fieldName is "IsAlive" or "IsEligible" or "IsDeceased" or "IsActive")
        {
            return value switch
            {
                "true" or "True" => "نعم",
                "false" or "False" => "لا",
                _ => value
            };
        }

        if (fieldName == "Status")
        {
            return value switch
            {
                "فعّال" or "Active" => "فعّال",
                "مرفوع" or "Lifted" => "مرفوع",
                "منتهي" or "Expired" => "منتهي",
                _ => value
            };
        }

        if (fieldName == "BookType")
        {
            return value switch
            {
                "1" => "كتابي",
                "2" => "إلكتروني",
                _ => value
            };
        }

        if (fieldName == "StopCode")
        {
            return value switch
            {
                "1" => "إيقاف مؤقت",
                "2" => "إيقاف دائم",
                "3" => "رفع الإيقاف",
                _ => value
            };
        }

        if (fieldName is "BirthDate" or "DeathDate" or "RetirementDate" or "ServiceStartDate"
            or "ServiceEndDate" or "FileOpenDate" or "IssueDate" or "ExpiryDate"
            or "AgencyDate" or "AgencyEndDate" or "StartDate" or "EndDate")
        {
            if (DateTime.TryParse(value, out var dt))
            {
                return dt.ToString("yyyy-MM-dd");
            }
        }

        if (lookups.TryGetValue(fieldName, out var dict) && int.TryParse(value, out var id))
        {
            return dict.TryGetValue(id, out var name) ? name : value;
        }

        return value;
    }

    internal static string ReverseArabicFieldName(string name)
    {
        return name switch
        {
            // Arabic → English
            "رقم الملف" => "FileNumber",
            "حالة الملفات" => "StatusID",
            "ملاحظات" => "Notes",
            "الاسم الكامل" => "FullName",
            "رقم الهوية" => "NationalID",
            "رقم الهاتف" => "Phone",
            "العنوان" => "Address",
            "المدينة" => "City",
            "المحافظة" => "Governorate",
            "تاريخ الميلاد" => "BirthDate",
            "تاريخ التقاعد" => "RetirementDate",
            "تاريخ بداية الخدمة" => "ServiceStartDate",
            "تاريخ نهاية الخدمة" => "ServiceEndDate",
            "الجنس" => "Gender",
            "الحالة الاجتماعية" => "SocialStatusID",
            "الحالة الصحية" => "HealthStatusID",
            "على قيد الحياة" => "IsAlive",
            "تاريخ الوفاة" => "DeathDate",
            "الرتبة" => "RankID",
            "فرع المعاش" => "PensionBranchID",
            "فرع العمالات" => "BranchID",
            "الفئة" => "CategoryID",
            "الوحدة" => "UnitID",
            "الرقم العسكري" => "MilitaryNumber",
            "رقم الربط" => "LinkNumber",
            "الصورة الشخصية" => "PersonalPhotoPath",
            "وثيقة الهوية" => "NationalIDDocumentPath",
            "وثيقة الوكالة" => "AgencyDocumentPath",
            "وثيقة الوصاية" => "GuardianshipDocumentPath",
            "رقم الوكالة" => "AgencyNumber",
            "تاريخ الوكالة" => "AgencyDate",
            "تاريخ انتهاء الوكالة" => "AgencyEndDate",
            "رقم وثيقة الوصاية" => "GuardianshipDocNumber",
            "تاريخ فتح الملف" => "FileOpenDate",
            "عدد الوثائق الناقصة" => "MissingDocumentsCount",
            "عدد البيانات الناقصة" => "MissingDataCount",
            "عدد الوثائق" => "DocumentsCount",
            "عدد المستحقين" => "EntitledPersonsCount",
            "عدد الوكلاء" => "AgentsCount",
            "عدد الأوصياء" => "GuardiansCount",
            "عدد دفاتر الصرف" => "PaymentBooksCount",
            "عدد المستلمين" => "RecipientsCount",
            "الموظف المسؤول" => "AssignedEmployeeID",
            "رقم الدفتر" => "BookNumber",
            "نوع الدفتر" => "BookType",
            "تاريخ الإصدار" => "IssueDate",
            "تاريخ الانتهاء" => "ExpiryDate",
            "الحالة" => "Status",
            "سبب التغيير" => "ChangeReason",
            "لون الدفتر" => "LegacyColor",
            "اسم المستلم" => "RecipientName",
            "نوع المستلم" => "RecipientType",
            "تاريخ البداية" => "StartDate",
            "تاريخ النهاية" => "EndDate",
            "نشط" => "IsActive",
            "المبلغ" => "Amount",
            "النسبة" => "Percentage",
            "السبب" => "Reason",
            "رمز الإيقاف" => "StopCode",
            "صلة القرابة" => "RelationshipID",
            "مؤهل" => "IsEligible",
            "متوفي" => "IsDeceased",
            "استثناء إعاقة" => "HasDisabilityException",
            "الاسم" => "FullName",

            // English → English (pass-through for already-English keys)
            "FileNumber" or "StatusID" or "Notes" or "FullName" or "NationalID"
            or "Phone" or "Address" or "City" or "Governorate" or "BirthDate"
            or "RetirementDate" or "ServiceStartDate" or "ServiceEndDate"
            or "Gender" or "SocialStatusID" or "HealthStatusID" or "IsAlive"
            or "DeathDate" or "RankID" or "PensionBranchID" or "BranchID"
            or "CategoryID" or "UnitID" or "MilitaryNumber" or "LinkNumber"
            or "PersonalPhotoPath" or "NationalIDDocumentPath" or "AgencyDocumentPath"
            or "GuardianshipDocumentPath" or "AgencyNumber" or "AgencyDate"
            or "AgencyEndDate" or "GuardianshipDocNumber" or "FileOpenDate"
            or "MissingDocumentsCount" or "MissingDataCount" or "DocumentsCount"
            or "EntitledPersonsCount" or "AgentsCount" or "GuardiansCount"
            or "PaymentBooksCount" or "RecipientsCount" or "AssignedEmployeeID"
            or "BookNumber" or "BookType" or "IssueDate" or "ExpiryDate"
            or "Status" or "ChangeReason" or "LegacyColor" or "RecipientName"
            or "RecipientType" or "StartDate" or "EndDate" or "IsActive"
            or "Amount" or "Percentage" or "Reason" or "StopCode"
            or "RelationshipID" or "IsEligible" or "IsDeceased"
            or "HasDisabilityException"
                => name,

            _ => name
        };
    }
}
