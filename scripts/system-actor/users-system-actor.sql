-- Standalone SQL script. It is NOT executed by this change.
-- Purpose: create the independent non-human system account used as audit actor.
-- The application must never create this account at runtime.

-- Verification notes for the target database before applying:
-- 1. dbo.Users.UserID is an IDENTITY primary key.
-- 2. dbo.Users.Username has a UNIQUE constraint/index.
-- 3. dbo.Users.FullName is NOT NULL.
-- 4. dbo.Users.PasswordHash is NOT NULL.
-- 5. dbo.Users.RoleID is nullable.
-- 6. dbo.Users.BranchID is nullable.
-- 7. dbo.Users.CreatedByUserID is nullable and references dbo.Users(UserID).
-- 8. dbo.Users.IsDeleted is NOT NULL (global soft-delete filter).
-- This script intentionally does not assign RoleID, BranchID, or CreatedByUserID.

IF COL_LENGTH('dbo.Users', 'IsSystem') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD IsSystem bit NOT NULL
            CONSTRAINT DF_Users_IsSystem DEFAULT (0);
END
GO

IF EXISTS (
    SELECT 1
    FROM dbo.Users
    WHERE Username = N'pensionms.system'
      AND (IsSystem = 0 OR IsActive = 1 OR IsDeleted = 1)
)
BEGIN
    THROW 50000, N'اسم المستخدم pensionms.system موجود بالفعل ولا يحقق شروط الحساب النظامي.', 1;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM dbo.Users
    WHERE Username = N'pensionms.system'
)
BEGIN
    INSERT INTO dbo.Users
    (
        FullName,
        Username,
        Email,
        PasswordHash,
        IsActive,
        IsSystem,
        IsLocked,
        LockedUntil,
        FailedLoginAttempts,
        MustChangePassword,
        RefreshToken,
        RefreshTokenExpiryTime,
        CreatedAt,
        IsDeleted,
        RoleID,
        BranchID,
        CreatedByUserID
    )
    VALUES
    (
        N'نظام إدارة المعاشات',
        N'pensionms.system',
        N'pensionms.system@local.invalid',
        N'$SYSTEM$NO_LOGIN_PASSWORD$',
        0,
        1,
        1,
        '9999-12-31T23:59:59',
        0,
        0,
        NULL,
        NULL,
        SYSUTCDATETIME(),
        0,
        NULL,
        NULL,
        NULL
    );
END
GO