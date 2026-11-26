-- Removes the retired generic snapshot store.
-- Approved file state remains in RetirementFiles.LastReviewedFileState.
-- Run only as part of a reviewed schema deployment; this drops FileSnapshots history.
IF OBJECT_ID(N'dbo.FileSnapshots', N'U') IS NOT NULL
    DROP TABLE dbo.FileSnapshots;
