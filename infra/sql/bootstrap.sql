-- Creates the database users and their rights. Safe to run again at any time.
-- Run it before the migrations (users) and after them (table grants).
SET XACT_ABORT ON;
DECLARE @u TABLE (name sysname, sid varbinary(16));
INSERT @u VALUES
  (N'id-ledger-api',     CONVERT(varbinary(16), CONVERT(uniqueidentifier, '$(API_CLIENT_ID)'))),
  (N'id-ledger-func',    CONVERT(varbinary(16), CONVERT(uniqueidentifier, '$(FUNC_CLIENT_ID)'))),
  (N'id-ledger-migrate', CONVERT(varbinary(16), CONVERT(uniqueidentifier, '$(MIGRATE_CLIENT_ID)')));

DECLARE @sql nvarchar(max) = N'';
-- An identity that was recreated has a new client ID: drop the old user first.
SELECT @sql += N'DROP USER ' + QUOTENAME(u.name) + N';'
FROM @u u JOIN sys.database_principals p ON p.name = u.name WHERE p.sid <> u.sid;
EXEC (@sql);

SET @sql = N'';
SELECT @sql += N'CREATE USER ' + QUOTENAME(name) + N' WITH SID = '
             + CONVERT(nvarchar(64), sid, 1) + N', TYPE = E;'
FROM @u WHERE DATABASE_PRINCIPAL_ID(name) IS NULL;
EXEC (@sql);

ALTER ROLE db_ddladmin   ADD MEMBER [id-ledger-migrate];
ALTER ROLE db_datareader ADD MEMBER [id-ledger-migrate];
ALTER ROLE db_datawriter ADD MEMBER [id-ledger-migrate];

IF OBJECT_ID(N'dbo.DailyScores') IS NOT NULL
BEGIN
  GRANT SELECT, INSERT, UPDATE ON dbo.Users         TO [id-ledger-api];
  GRANT SELECT, INSERT         ON dbo.Games         TO [id-ledger-api];
  GRANT SELECT                 ON dbo.DailyPuzzles  TO [id-ledger-api];
  GRANT SELECT, INSERT, UPDATE ON dbo.DailyAttempts TO [id-ledger-api];
  GRANT SELECT                 ON dbo.DailyScores   TO [id-ledger-api];

  GRANT SELECT, INSERT ON dbo.DailyPuzzles  TO [id-ledger-func];
  GRANT SELECT, INSERT ON dbo.DailyScores   TO [id-ledger-func];
  GRANT SELECT, INSERT ON dbo.Games         TO [id-ledger-func];
  GRANT SELECT, UPDATE ON dbo.DailyAttempts TO [id-ledger-func];
END
ELSE PRINT 'Tables do not exist yet: run the migrations, then run this job again.';
