-- RetirementFiles no longer stores a rank snapshot. Rank is read from the
-- financial entitlement selected for the current month.
IF OBJECT_ID(N'dbo.RetirementFiles', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.RetirementFiles', N'RankID') IS NOT NULL
BEGIN
    DECLARE @name sysname;
    DECLARE @sql nvarchar(max);

    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @name = fk.name
        FROM sys.foreign_keys AS fk
        INNER JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
        INNER JOIN sys.columns AS c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
        WHERE fk.parent_object_id = OBJECT_ID(N'dbo.RetirementFiles') AND c.name = N'RankID';

        IF @name IS NULL BREAK;
        SET @sql = N'ALTER TABLE dbo.RetirementFiles DROP CONSTRAINT ' + QUOTENAME(@name) + N';';
        EXEC sys.sp_executesql @sql;
        SET @name = NULL;
    END;

    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @name = kc.name
        FROM sys.key_constraints AS kc
        INNER JOIN sys.index_columns AS ic ON ic.object_id = kc.parent_object_id AND ic.index_id = kc.unique_index_id
        INNER JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE kc.parent_object_id = OBJECT_ID(N'dbo.RetirementFiles') AND c.name = N'RankID';

        IF @name IS NULL BREAK;
        SET @sql = N'ALTER TABLE dbo.RetirementFiles DROP CONSTRAINT ' + QUOTENAME(@name) + N';';
        EXEC sys.sp_executesql @sql;
        SET @name = NULL;
    END;

    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @name = i.name
        FROM sys.indexes AS i
        INNER JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        INNER JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID(N'dbo.RetirementFiles')
          AND i.type > 0 AND i.is_primary_key = 0 AND i.is_unique_constraint = 0 AND c.name = N'RankID';

        IF @name IS NULL BREAK;
        SET @sql = N'DROP INDEX ' + QUOTENAME(@name) + N' ON dbo.RetirementFiles;';
        EXEC sys.sp_executesql @sql;
        SET @name = NULL;
    END;

    SELECT @name = dc.name
    FROM sys.default_constraints AS dc
    INNER JOIN sys.columns AS c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.RetirementFiles') AND c.name = N'RankID';

    IF @name IS NOT NULL
    BEGIN
        SET @sql = N'ALTER TABLE dbo.RetirementFiles DROP CONSTRAINT ' + QUOTENAME(@name) + N';';
        EXEC sys.sp_executesql @sql;
    END;

    ALTER TABLE dbo.RetirementFiles DROP COLUMN RankID;
END;
