-- تصحيح RankLevel وفق التسلسل المعتمد في A03.
-- لا يغيّر المعرفات أو الأسماء أو الرواتب أو تواريخ السجلات.
SET XACT_ABORT ON;

DECLARE @RankOrder TABLE (
    RankID       INT PRIMARY KEY,
    NewRankLevel INT NOT NULL
);

INSERT INTO @RankOrder (RankID, NewRankLevel)
VALUES
    (11, 1),
    (12, 2),
    (13, 3),
    (14, 4),
    (15, 5),
    (16, 6),
    (17, 7),
    (1,  8),
    (2,  9),
    (3, 10),
    (4, 11),
    (5, 12),
    (6, 13),
    (7, 14),
    (8, 15),
    (9, 16),
    (10, 17);

BEGIN TRY
    BEGIN TRANSACTION;

    IF (
        SELECT COUNT(*)
        FROM [dbo].[Ranks] AS r WITH (UPDLOCK, HOLDLOCK)
        INNER JOIN @RankOrder AS expected
            ON expected.RankID = r.RankID
    ) <> 17
    BEGIN
        THROW 50001, N'توجد رتبة معتمدة مفقودة؛ لم يُطبق التصحيح.', 1;
    END;

    UPDATE r
    SET r.RankLevel = expected.NewRankLevel
    FROM [dbo].[Ranks] AS r
    INNER JOIN @RankOrder AS expected
        ON expected.RankID = r.RankID
    WHERE r.RankLevel <> expected.NewRankLevel
       OR r.RankLevel IS NULL;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;

SELECT r.RankID, r.RankName, r.RankLevel, r.BaseSalary
FROM [dbo].[Ranks] AS r
INNER JOIN @RankOrder AS expected
    ON expected.RankID = r.RankID
ORDER BY r.RankLevel;
