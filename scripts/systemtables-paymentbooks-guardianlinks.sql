-- تسجيل جدولي PaymentBooks وGuardianEntitledPersons في SystemTables (47/48)
-- لتصنيف بنود المراجعة FileReviewItem.EntityType ضمن مساحة معرفات SystemTables.
-- الحالة: 19 محجوز لـ SettlementsBatches، و46 آخر صف في بذرة SystemTableConfiguration.
-- التنفيذ يتطلب تصريحاً صريحاً؛ لا يشغله الأتمتة. السكربت آمن للتكرار (IF NOT EXISTS).
-- ملاحظة: بنود المراجعة التاريخية التي أُنشئت قبل هذا الإصلاح تبقى EntityType = 0 ولا تُرحَّل.

IF EXISTS (SELECT * FROM sys.tables WHERE name = 'SystemTables')
BEGIN
    SET IDENTITY_INSERT SystemTables ON;

    IF NOT EXISTS (SELECT 1 FROM SystemTables WHERE TableID = 47)
    INSERT INTO SystemTables (TableID, TableNameAr, TableNameEn, CreatedAt)
    VALUES (47, N'دفاتر الصرف', 'PaymentBooks', GETUTCDATE());

    IF NOT EXISTS (SELECT 1 FROM SystemTables WHERE TableID = 48)
    INSERT INTO SystemTables (TableID, TableNameAr, TableNameEn, CreatedAt)
    VALUES (48, N'روابط الأوصياء بالمستحقين', 'GuardianEntitledPersons', GETUTCDATE());

    SET IDENTITY_INSERT SystemTables OFF;
END
