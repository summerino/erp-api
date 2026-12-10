-- Empties the tenant database (ERPTenant) for the daily demo reset. Run it against that database only, never the catalog.
-- On its next start the API re-runs migrations and JSON seeds, and DemoSeed recreates the demo user.
-- The demo mobile logins live in the catalog (kept); DemoSeed relinks them on the start after seed-demo.mjs.
SET NOCOUNT ON;
IF DB_NAME() <> N'ERPTenant' THROW 50000, 'reset-demo.sql must run against ERPTenant', 1;

DECLARE @sql nvarchar(max) = N'';

SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
             + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';' + CHAR(10)
FROM sys.foreign_keys fk
JOIN sys.tables t ON t.object_id = fk.parent_object_id;

-- Views and procedures first, then functions (views may use them), then tables and sequences.
SELECT @sql += N'DROP ' + CASE o.type WHEN 'V' THEN N'VIEW' WHEN 'P' THEN N'PROCEDURE' WHEN 'U' THEN N'TABLE'
                                      WHEN 'SO' THEN N'SEQUENCE' ELSE N'FUNCTION' END
             + N' ' + QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name) + N';' + CHAR(10)
FROM sys.objects o
WHERE o.is_ms_shipped = 0 AND o.type IN ('V', 'P', 'FN', 'IF', 'TF', 'U', 'SO')
ORDER BY CASE o.type WHEN 'V' THEN 1 WHEN 'P' THEN 2 WHEN 'U' THEN 4 WHEN 'SO' THEN 5 ELSE 3 END;

SELECT @sql += N'DROP TYPE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' + CHAR(10)
FROM sys.types
WHERE is_user_defined = 1;

EXEC sys.sp_executesql @sql;
PRINT 'ERPTenant emptied.';
