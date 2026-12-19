-- Execute in an approved, guarded SQL session after loading operator-approved mappings.
-- The caller creates #ApprovedCustomerOwnership(CustomerId uniqueidentifier PRIMARY KEY, TenantId uniqueidentifier NOT NULL)
-- and #ApprovedVehicleOwnership(VehicleId uniqueidentifier PRIMARY KEY, TenantId uniqueidentifier NOT NULL).
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

IF OBJECT_ID('tempdb..#ApprovedCustomerOwnership') IS NULL OR OBJECT_ID('tempdb..#ApprovedVehicleOwnership') IS NULL
    THROW 51010, 'Explicit ownership mappings are required.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    IF EXISTS (
        SELECT 1 FROM #ApprovedCustomerOwnership m
        LEFT JOIN dbo.Customers c ON c.Id = m.CustomerId
        LEFT JOIN dbo.Tenants t ON t.Id = m.TenantId AND t.IsActive = 1
        WHERE c.Id IS NULL OR t.Id IS NULL OR (c.TenantId IS NOT NULL AND c.TenantId <> m.TenantId)
    ) OR EXISTS (
        SELECT 1 FROM #ApprovedVehicleOwnership m
        LEFT JOIN dbo.Vehicles v ON v.Id = m.VehicleId
        LEFT JOIN dbo.Tenants t ON t.Id = m.TenantId AND t.IsActive = 1
        LEFT JOIN dbo.Customers c ON c.Id = v.CustomerId
        LEFT JOIN #ApprovedCustomerOwnership cm ON cm.CustomerId = c.Id
        WHERE v.Id IS NULL OR t.Id IS NULL OR (v.TenantId IS NOT NULL AND v.TenantId <> m.TenantId)
            OR COALESCE(c.TenantId, cm.TenantId) IS NULL OR COALESCE(c.TenantId, cm.TenantId) <> m.TenantId
    )
        THROW 51011, 'Ownership mapping refers to an unknown record, inconsistent relationship, or invalid tenant.', 1;

    IF EXISTS (
        SELECT 1 FROM dbo.Customers c
        LEFT JOIN #ApprovedCustomerOwnership m ON m.CustomerId = c.Id
        WHERE COALESCE(c.TenantId, m.TenantId) IS NOT NULL
        GROUP BY COALESCE(c.TenantId, m.TenantId), c.NormalizedEmail HAVING COUNT(*) > 1
    ) OR EXISTS (
        SELECT 1 FROM dbo.Vehicles v
        LEFT JOIN #ApprovedVehicleOwnership m ON m.VehicleId = v.Id
        WHERE COALESCE(v.TenantId, m.TenantId) IS NOT NULL
        GROUP BY COALESCE(v.TenantId, m.TenantId), v.NormalizedRegistration HAVING COUNT(*) > 1
    )
        THROW 51012, 'Approved ownership conflicts with normalized uniqueness.', 1;

    UPDATE c SET TenantId = m.TenantId
    FROM dbo.Customers c JOIN #ApprovedCustomerOwnership m ON m.CustomerId = c.Id
    WHERE c.TenantId IS NULL;
    UPDATE v SET TenantId = m.TenantId
    FROM dbo.Vehicles v JOIN #ApprovedVehicleOwnership m ON m.VehicleId = v.Id
    WHERE v.TenantId IS NULL;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
