/*
===============================================================================
  TelePsy - Script SQL (SQL Server / T-SQL) para eliminar un usuario del sistema
===============================================================================
  Descripción:
    Elimina físicamente un usuario (Paciente, Psicólogo, Administrador o con
    múltiples perfiles) y todas sus dependencias respetando las restricciones
    FK (DeleteBehavior.Restrict y referencias circulares) del esquema real de
    TelePsy (AppDbContext / SQL Server).

  Uso seguro:
    1. Indique @Email (correo o UserName) O @UserId (Id de AspNetUsers).
    2. Ejecute primero con @DryRun = 1 (modo simulación: hace ROLLBACK al final)
       y revise el resumen de registros y archivos asociados (CV / foto).
    3. Cuando esté seguro, cambie @DryRun = 0 y ejecute nuevamente.

  ADVERTENCIA:
    - Esta es una eliminación FÍSICA (irreversible con @DryRun = 0).
    - Si el usuario es un Psicólogo con historial clínico o citas con otros
      pacientes, eliminar sus registros eliminará también dichas citas, pagos,
      reseñas e historias clínicas asociadas a su PsychologistId.
    - Para entornos productivos con retención legal/clínica, evalúe desactivar
      el usuario (IsActive = 0 en AspNetUsers, People, Patients/Psychologists/Admins)
      en lugar de eliminarlo físicamente.
===============================================================================
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

-- ============================================================================
-- 1. PARÁMETROS DE CONFIGURACIÓN
-- ============================================================================
DECLARE @Email                  NVARCHAR(256) = N'silviojsoto@gmail.com'; -- Correo o UserName (dejar NULL si usa @UserId)
DECLARE @UserId                 NVARCHAR(450) = NULL;                   -- Id exacto de AspNetUsers (tiene prioridad sobre @Email)
DECLARE @DryRun                 BIT           = 1;                      -- 1 = Simulación (ROLLBACK) | 0 = Ejecutar eliminación (COMMIT)
DECLARE @DeleteAuditLogs        BIT           = 0;                      -- 0 = Conservar AuditLogs | 1 = Eliminar AuditLogs del usuario
DECLARE @DeleteWompiWebhookLogs BIT           = 0;                      -- 0 = Conservar WompiWebhookLogs | 1 = Eliminar logs de sus PaymentAttempts

-- ============================================================================
-- 2. RESOLUCIÓN Y VALIDACIÓN DEL USUARIO
-- ============================================================================
DECLARE @MatchedUsers TABLE (
    Id       NVARCHAR(450) PRIMARY KEY,
    UserName NVARCHAR(256) NULL,
    Email    NVARCHAR(256) NULL,
    IsActive BIT           NOT NULL
);

IF @UserId IS NOT NULL AND LTRIM(RTRIM(@UserId)) <> N''
BEGIN
    INSERT INTO @MatchedUsers (Id, UserName, Email, IsActive)
    SELECT Id, UserName, Email, IsActive
    FROM dbo.AspNetUsers
    WHERE Id = LTRIM(RTRIM(@UserId));
END
ELSE IF @Email IS NOT NULL AND LTRIM(RTRIM(@Email)) <> N''
BEGIN
    DECLARE @NormalizedInput NVARCHAR(256) = UPPER(LTRIM(RTRIM(@Email)));

    INSERT INTO @MatchedUsers (Id, UserName, Email, IsActive)
    SELECT Id, UserName, Email, IsActive
    FROM dbo.AspNetUsers
    WHERE NormalizedEmail    = @NormalizedInput
       OR NormalizedUserName = @NormalizedInput
       OR Email              = LTRIM(RTRIM(@Email))
       OR UserName           = LTRIM(RTRIM(@Email));
END
ELSE
BEGIN
    THROW 50000, N'Debe especificar @UserId o @Email antes de ejecutar el script.', 1;
END

DECLARE @MatchCount INT = (SELECT COUNT(*) FROM @MatchedUsers);

IF @MatchCount = 0
BEGIN
    THROW 50001, N'Usuario no encontrado en dbo.AspNetUsers.', 1;
END

IF @MatchCount > 1
BEGIN
    SELECT Id, UserName, Email, IsActive FROM @MatchedUsers;
    THROW 50002, N'Se encontraron múltiples usuarios. Especifique el @UserId exacto.', 1;
END

SELECT @UserId = Id FROM @MatchedUsers;

-- Tabla de resumen (variable de tabla: sobrevive a ROLLBACK en modo @DryRun = 1)
DECLARE @Summary TABLE (
    Paso           INT IDENTITY(1,1) PRIMARY KEY,
    Tabla          NVARCHAR(128) NOT NULL,
    Accion         NVARCHAR(32)  NOT NULL,
    FilasAfectadas INT           NOT NULL
);

-- Archivos externos (Azure Blob / wwwroot) del psicólogo para limpieza manual posterior
DECLARE @ExternalFiles TABLE (
    PsychologistId     INT           NOT NULL,
    CvPath             NVARCHAR(MAX) NULL,
    ProfilePicturePath NVARCHAR(MAX) NULL
);

-- Limpieza preventiva de tablas temporales para re-ejecuciones en la misma sesión
DROP TABLE IF EXISTS #PersonIds;
DROP TABLE IF EXISTS #PatientIds;
DROP TABLE IF EXISTS #PsychologistIds;
DROP TABLE IF EXISTS #AdminIds;
DROP TABLE IF EXISTS #SessionPackageIds;
DROP TABLE IF EXISTS #AppointmentIds;
DROP TABLE IF EXISTS #InvoiceIds;
DROP TABLE IF EXISTS #PaymentIds;
DROP TABLE IF EXISTS #ServiceAttentionRecordIds;
DROP TABLE IF EXISTS #PaymentAttemptRefs;

CREATE TABLE #PersonIds                (Id INT PRIMARY KEY);
CREATE TABLE #PatientIds               (Id INT PRIMARY KEY);
CREATE TABLE #PsychologistIds          (Id INT PRIMARY KEY);
CREATE TABLE #AdminIds                 (Id INT PRIMARY KEY);
CREATE TABLE #SessionPackageIds        (Id INT PRIMARY KEY);
CREATE TABLE #AppointmentIds           (Id INT PRIMARY KEY);
CREATE TABLE #InvoiceIds               (Id INT PRIMARY KEY);
CREATE TABLE #PaymentIds               (Id INT PRIMARY KEY);
CREATE TABLE #ServiceAttentionRecordIds (Id INT PRIMARY KEY);
CREATE TABLE #PaymentAttemptRefs (
    ProviderReference    NVARCHAR(255) NULL,
    GatewayTransactionId NVARCHAR(255) NULL
);

DECLARE @Rows INT = 0;

BEGIN TRY
    BEGIN TRANSACTION;

    -- ========================================================================
    -- 3. IDENTIFICACIÓN DE TODOS LOS REGISTROS RELACIONADOS
    -- ========================================================================
    INSERT INTO #PersonIds (Id)
    SELECT Id FROM dbo.People WHERE UserId = @UserId;

    INSERT INTO #PatientIds (Id)
    SELECT Id FROM dbo.Patients WHERE PersonId IN (SELECT Id FROM #PersonIds);

    INSERT INTO #PsychologistIds (Id)
    SELECT Id FROM dbo.Psychologists WHERE PersonId IN (SELECT Id FROM #PersonIds);

    INSERT INTO #AdminIds (Id)
    SELECT Id FROM dbo.Admins WHERE PersonId IN (SELECT Id FROM #PersonIds);

    INSERT INTO @ExternalFiles (PsychologistId, CvPath, ProfilePicturePath)
    SELECT Id, CvPath, ProfilePicturePath
    FROM dbo.Psychologists
    WHERE Id IN (SELECT Id FROM #PsychologistIds)
      AND (CvPath IS NOT NULL OR ProfilePicturePath IS NOT NULL);

    INSERT INTO #SessionPackageIds (Id)
    SELECT Id
    FROM dbo.SessionPackages
    WHERE PatientId      IN (SELECT Id FROM #PatientIds)
       OR PsychologistId IN (SELECT Id FROM #PsychologistIds);

    INSERT INTO #AppointmentIds (Id)
    SELECT Id
    FROM dbo.Appointments
    WHERE PatientId        IN (SELECT Id FROM #PatientIds)
       OR PsychologistId   IN (SELECT Id FROM #PsychologistIds)
       OR SessionPackageId IN (SELECT Id FROM #SessionPackageIds);

    INSERT INTO #InvoiceIds (Id)
    SELECT Id
    FROM dbo.Invoices
    WHERE PatientId      IN (SELECT Id FROM #PatientIds)
       OR PsychologistId IN (SELECT Id FROM #PsychologistIds);

    INSERT INTO #PaymentIds (Id)
    SELECT Id
    FROM dbo.Payments
    WHERE AppointmentId    IN (SELECT Id FROM #AppointmentIds)
       OR PatientInvoiceId IN (SELECT Id FROM #InvoiceIds);

    -- Cubrir cualquier SessionPackage que apunte a un Payment afectado
    INSERT INTO #SessionPackageIds (Id)
    SELECT sp.Id
    FROM dbo.SessionPackages sp
    WHERE sp.PaymentId IN (SELECT Id FROM #PaymentIds)
      AND NOT EXISTS (SELECT 1 FROM #SessionPackageIds x WHERE x.Id = sp.Id);

    -- Cubrir cualquier Appointment vinculado a SessionPackages recién agregados
    INSERT INTO #AppointmentIds (Id)
    SELECT a.Id
    FROM dbo.Appointments a
    WHERE a.SessionPackageId IN (SELECT Id FROM #SessionPackageIds)
      AND NOT EXISTS (SELECT 1 FROM #AppointmentIds x WHERE x.Id = a.Id);

    -- Cubrir cualquier Payment vinculado a Appointments recién agregados
    INSERT INTO #PaymentIds (Id)
    SELECT p.Id
    FROM dbo.Payments p
    WHERE p.AppointmentId IN (SELECT Id FROM #AppointmentIds)
      AND NOT EXISTS (SELECT 1 FROM #PaymentIds x WHERE x.Id = p.Id);

    INSERT INTO #ServiceAttentionRecordIds (Id)
    SELECT Id
    FROM dbo.ServiceAttentionRecords
    WHERE PatientId      IN (SELECT Id FROM #PatientIds)
       OR PsychologistId IN (SELECT Id FROM #PsychologistIds);

    INSERT INTO #PaymentAttemptRefs (ProviderReference, GatewayTransactionId)
    SELECT ProviderReference, GatewayTransactionId
    FROM dbo.PaymentAttempts
    WHERE PaymentId IN (SELECT Id FROM #PaymentIds);

    -- ========================================================================
    -- 4. ROMPER REFERENCIAS CIRCULARES Y DESVINCULAR FKs OPCIONALES DE TERCEROS
    -- ========================================================================

    -- Si el usuario era Admin y procesó liquidaciones de otros psicólogos,
    -- se conserva la factura y el ProcessedByName, solo se limpia la FK.
    UPDATE dbo.Invoices
    SET ProcessedByUserId = NULL
    WHERE ProcessedByUserId = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Invoices (ProcessedByUserId=NULL)', N'UPDATE', @Rows);

    -- Si una cita eliminada figura en una factura de OTRO usuario, se preserva
    -- el detalle de factura desvinculando AppointmentId (nullable).
    UPDATE dbo.InvoiceDetails
    SET AppointmentId = NULL
    WHERE AppointmentId IN (SELECT Id FROM #AppointmentIds)
      AND InvoiceId NOT IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'InvoiceDetails (AppointmentId=NULL)', N'UPDATE', @Rows);

    -- Limpiar columna PaymentId en facturas de terceros si apuntara a un pago a eliminar
    UPDATE dbo.Invoices
    SET PaymentId = NULL
    WHERE PaymentId IN (SELECT Id FROM #PaymentIds)
      AND Id NOT IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Invoices (PaymentId=NULL)', N'UPDATE', @Rows);

    -- Romper ciclo Appointments <-> SessionPackages <-> Payments <-> Invoices
    UPDATE dbo.Appointments
    SET SessionPackageId = NULL
    WHERE Id IN (SELECT Id FROM #AppointmentIds)
       OR SessionPackageId IN (SELECT Id FROM #SessionPackageIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Appointments (SessionPackageId=NULL)', N'UPDATE', @Rows);

    UPDATE dbo.Appointments
    SET PsychologistInvoiceId = NULL
    WHERE Id IN (SELECT Id FROM #AppointmentIds)
       OR PsychologistInvoiceId IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Appointments (PsychologistInvoiceId=NULL)', N'UPDATE', @Rows);

    UPDATE dbo.SessionPackages
    SET PaymentId = NULL
    WHERE Id IN (SELECT Id FROM #SessionPackageIds)
       OR PaymentId IN (SELECT Id FROM #PaymentIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'SessionPackages (PaymentId=NULL)', N'UPDATE', @Rows);

    UPDATE dbo.Payments
    SET PatientInvoiceId = NULL
    WHERE Id IN (SELECT Id FROM #PaymentIds)
       OR PatientInvoiceId IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Payments (PatientInvoiceId=NULL)', N'UPDATE', @Rows);

    UPDATE dbo.ServiceAttentionRecords
    SET InitialAppointmentId = NULL
    WHERE InitialAppointmentId IN (SELECT Id FROM #AppointmentIds)
      AND Id NOT IN (SELECT Id FROM #ServiceAttentionRecordIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'ServiceAttentionRecords (InitialAppointmentId=NULL)', N'UPDATE', @Rows);

    -- ========================================================================
    -- 5. ELIMINACIÓN EN ORDEN JERÁRQUICO (HIJOS -> PADRES)
    -- ========================================================================

    -- 5.1 Reseñas y expediente clínico (Niveles 3 -> 2 -> 1)
    DELETE FROM dbo.Reviews
    WHERE PatientId      IN (SELECT Id FROM #PatientIds)
       OR PsychologistId IN (SELECT Id FROM #PsychologistIds)
       OR AppointmentId  IN (SELECT Id FROM #AppointmentIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Reviews', N'DELETE', @Rows);

    DELETE FROM dbo.PsychologyNotes
    WHERE PatientId                IN (SELECT Id FROM #PatientIds)
       OR PsychologistId           IN (SELECT Id FROM #PsychologistIds)
       OR AppointmentId            IN (SELECT Id FROM #AppointmentIds)
       OR ServiceAttentionRecordId IN (SELECT Id FROM #ServiceAttentionRecordIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'PsychologyNotes', N'DELETE', @Rows);

    DELETE FROM dbo.ServiceAttentionRecords
    WHERE Id IN (SELECT Id FROM #ServiceAttentionRecordIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'ServiceAttentionRecords', N'DELETE', @Rows);

    DELETE FROM dbo.ClinicalRecords
    WHERE PatientId      IN (SELECT Id FROM #PatientIds)
       OR PsychologistId IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'ClinicalRecords', N'DELETE', @Rows);

    -- Tabla heredada presente en TelePsyDB.sqlproj (si existe en la BD destino)
    IF OBJECT_ID(N'dbo.PatientClinicalHistories', N'U') IS NOT NULL
    BEGIN
        DECLARE @LegacyRows INT = 0;
        DECLARE @LegacySql NVARCHAR(MAX) = N'
            UPDATE dbo.PatientClinicalHistories
            SET LastUpdatedByPsychologistId = NULL
            WHERE LastUpdatedByPsychologistId IN (SELECT Id FROM #PsychologistIds)
              AND PatientId NOT IN (SELECT Id FROM #PatientIds);

            DELETE FROM dbo.PatientClinicalHistories
            WHERE PatientId IN (SELECT Id FROM #PatientIds);
            SET @OutRows = @@ROWCOUNT;
        ';
        EXEC sp_executesql @LegacySql, N'@OutRows INT OUTPUT', @OutRows = @LegacyRows OUTPUT;
        INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'PatientClinicalHistories (legacy)', N'DELETE', @LegacyRows);
    END

    -- 5.2 Pagos, intentos de pasarela, citas, paquetes y facturas
    IF @DeleteWompiWebhookLogs = 1
    BEGIN
        DELETE w
        FROM dbo.WompiWebhookLogs w
        WHERE EXISTS (
            SELECT 1
            FROM #PaymentAttemptRefs r
            WHERE (r.ProviderReference    IS NOT NULL AND w.Reference     = r.ProviderReference)
               OR (r.GatewayTransactionId IS NOT NULL AND w.TransactionId = r.GatewayTransactionId)
        );
        SET @Rows = @@ROWCOUNT;
        INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'WompiWebhookLogs', N'DELETE', @Rows);
    END

    DELETE FROM dbo.PaymentAttempts
    WHERE PaymentId IN (SELECT Id FROM #PaymentIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'PaymentAttempts', N'DELETE', @Rows);

    DELETE FROM dbo.InvoiceDetails
    WHERE InvoiceId IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'InvoiceDetails', N'DELETE', @Rows);

    DELETE FROM dbo.Payments
    WHERE Id IN (SELECT Id FROM #PaymentIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Payments', N'DELETE', @Rows);

    DELETE FROM dbo.Appointments
    WHERE Id IN (SELECT Id FROM #AppointmentIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Appointments', N'DELETE', @Rows);

    DELETE FROM dbo.SessionPackages
    WHERE Id IN (SELECT Id FROM #SessionPackageIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'SessionPackages', N'DELETE', @Rows);

    DELETE FROM dbo.Invoices
    WHERE Id IN (SELECT Id FROM #InvoiceIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Invoices', N'DELETE', @Rows);

    -- 5.3 Agenda, terapias y especialidades del psicólogo
    DELETE FROM dbo.WorkSchedules
    WHERE PsychologistId IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'WorkSchedules', N'DELETE', @Rows);

    DELETE FROM dbo.BlockedSlots
    WHERE PsychologistId IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'BlockedSlots', N'DELETE', @Rows);

    DELETE FROM dbo.PsychologistTherapies
    WHERE PsychologistId IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'PsychologistTherapies', N'DELETE', @Rows);

    DELETE FROM dbo.PsychologistSpecialties
    WHERE PsychologistId IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'PsychologistSpecialties', N'DELETE', @Rows);

    -- 5.4 Perfiles por rol y persona
    DELETE FROM dbo.Patients
    WHERE Id IN (SELECT Id FROM #PatientIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Patients', N'DELETE', @Rows);

    DELETE FROM dbo.Psychologists
    WHERE Id IN (SELECT Id FROM #PsychologistIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Psychologists', N'DELETE', @Rows);

    DELETE FROM dbo.Admins
    WHERE Id IN (SELECT Id FROM #AdminIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'Admins', N'DELETE', @Rows);

    DELETE FROM dbo.People
    WHERE Id IN (SELECT Id FROM #PersonIds);
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'People', N'DELETE', @Rows);

    -- 5.5 Auditoría (opcional)
    IF @DeleteAuditLogs = 1
    BEGIN
        DELETE FROM dbo.AuditLogs
        WHERE UserId = @UserId;
        SET @Rows = @@ROWCOUNT;
        INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AuditLogs', N'DELETE', @Rows);
    END

    -- 5.6 Tablas de ASP.NET Core Identity
    DELETE FROM dbo.AspNetUserTokens WHERE UserId = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AspNetUserTokens', N'DELETE', @Rows);

    DELETE FROM dbo.AspNetUserLogins WHERE UserId = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AspNetUserLogins', N'DELETE', @Rows);

    DELETE FROM dbo.AspNetUserClaims WHERE UserId = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AspNetUserClaims', N'DELETE', @Rows);

    DELETE FROM dbo.AspNetUserRoles WHERE UserId = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AspNetUserRoles', N'DELETE', @Rows);

    DELETE FROM dbo.AspNetUsers WHERE Id = @UserId;
    SET @Rows = @@ROWCOUNT;
    INSERT INTO @Summary (Tabla, Accion, FilasAfectadas) VALUES (N'AspNetUsers', N'DELETE', @Rows);

    -- ========================================================================
    -- 6. CONFIRMACIÓN O ROLLBACK (MODO SIMULACIÓN)
    -- ========================================================================
    IF @DryRun = 1
    BEGIN
        ROLLBACK TRANSACTION;
        PRINT N'[DRY RUN] Simulación completada. Se ejecutó ROLLBACK; no se modificaron datos.';
    END
    ELSE
    BEGIN
        COMMIT TRANSACTION;
        PRINT N'[COMMIT] Usuario eliminado correctamente del sistema.';
    END
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;

-- ============================================================================
-- 7. RESULTADOS DE AUDITORÍA DE LA EJECUCIÓN
-- ============================================================================
SELECT
    CASE WHEN @DryRun = 1 THEN N'SIMULACION (ROLLBACK)' ELSE N'ELIMINADO (COMMIT)' END AS ModoEjecucion,
    Id       AS UserId,
    UserName,
    Email
FROM @MatchedUsers;

SELECT Paso, Tabla, Accion, FilasAfectadas
FROM @Summary
WHERE FilasAfectadas > 0
ORDER BY Paso;

IF EXISTS (SELECT 1 FROM @ExternalFiles)
BEGIN
    SELECT
        PsychologistId,
        CvPath             AS ArchivoCvParaLimpiar,
        ProfilePicturePath AS ArchivoFotoParaLimpiar
    FROM @ExternalFiles;
END

-- Limpieza de tablas temporales
DROP TABLE IF EXISTS #PersonIds;
DROP TABLE IF EXISTS #PatientIds;
DROP TABLE IF EXISTS #PsychologistIds;
DROP TABLE IF EXISTS #AdminIds;
DROP TABLE IF EXISTS #SessionPackageIds;
DROP TABLE IF EXISTS #AppointmentIds;
DROP TABLE IF EXISTS #InvoiceIds;
DROP TABLE IF EXISTS #PaymentIds;
DROP TABLE IF EXISTS #ServiceAttentionRecordIds;
DROP TABLE IF EXISTS #PaymentAttemptRefs;
