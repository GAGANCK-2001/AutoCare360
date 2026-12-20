namespace AutoCare360.Domain.Users;

public sealed class Role
{
    private Role() { }

    internal Role(string code, string name) => (Code, Name) = (code, name);

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
}

public static class RoleCatalog
{
    public const string Administrator = "administrator";
    public const string WorkshopManager = "workshop-manager";
    public const string ServiceAdvisor = "service-advisor";

    public static IReadOnlyList<Role> All { get; } = Array.AsReadOnly(new Role[]
    {
        new(Administrator, "Administrator"), new(WorkshopManager, "Workshop Manager"),
        new(ServiceAdvisor, "Service Advisor"), new("technician", "Technician"),
        new("claims-officer", "Claims Officer"), new("inventory-manager", "Inventory Manager"),
        new("accountant", "Accountant")
    });

    public static void RequireKnown(string roleCode)
    {
        if (!All.Any(role => role.Code == roleCode))
            throw new ArgumentException("Unknown role.");
    }

    private static readonly string[] Permissions =
    [
        "customers.read", "customers.write", "customers.delete", "vehicles.read", "vehicles.write",
        "vehicles.delete", "users.read", "users.manage", "users.assign_role", "users.recover",
        "service-history.read", "vehicle-delivery.read", "vehicle-delivery.prepare", "vehicle-delivery.complete", "vehicle-delivery.cancel", "billing.read", "billing.draft", "billing.issue", "payments.read", "payments.record", "payments.reverse", "workspace.read", "account.self", "service-requests.read", "service-requests.write", "service-requests.schedule", "service-requests.check-in", "service-requests.cancel", "repair-orders.read", "repair-orders.convert", "estimates.read", "estimates.draft", "estimates.submit", "estimates.decide", "estimates.cancel", "claims.read", "claims.create", "claims.write", "claims.submit", "claims.amend", "claims.review", "claims.decide", "claims.close", "inventory.read", "inventory.catalog", "inventory.receive", "inventory.adjust", "inventory.adjust-approve", "inventory.reserve", "inventory.history", "work-execution.read", "work-execution.assign", "work-execution.authorize", "work-execution.progress", "work-execution.record", "work-execution.correct", "work-execution.inspect", "work-execution.close", "work-execution.cancel", "work-execution.issue", "work-execution.return"
    ];

    public static IReadOnlyList<string> PermissionsFor(IReadOnlyCollection<string> roles) =>
        Permissions.Where(permission => roles.Any(role => Grants(role, permission))).ToArray();

    public static IReadOnlyList<string> KnownPermissions { get; } = Array.AsReadOnly(Permissions);

    public static bool Grants(string role, string permission) =>
        permission is "workspace.read" or "account.self"
            ? All.Any(known => known.Code == role)
            : GrantsOperationalPermission(role, permission);

    private static bool GrantsOperationalPermission(string role, string permission) => role switch
    {
        Administrator => permission is "customers.read" or "customers.write" or "customers.delete"
            or "vehicles.read" or "vehicles.write" or "vehicles.delete"
            or "users.read" or "users.manage" or "users.assign_role" or "users.recover"
            or "service-requests.read" or "service-requests.write" or "service-requests.schedule" or "service-requests.check-in" or "service-requests.cancel" or "repair-orders.read" or "repair-orders.convert"
            or "estimates.read" or "estimates.draft" or "estimates.submit" or "estimates.decide" or "estimates.cancel",
        WorkshopManager when permission == "service-history.read" => true,
        WorkshopManager when permission is "vehicle-delivery.read" or "vehicle-delivery.prepare" or "vehicle-delivery.complete" or "vehicle-delivery.cancel" => true,
        WorkshopManager when permission is "billing.read" or "billing.draft" or "billing.issue" => true,
        "accountant" => permission is "billing.read" or "payments.read" or "payments.record" or "payments.reverse",
        WorkshopManager when permission is "work-execution.read" or "work-execution.assign" or "work-execution.authorize" or "work-execution.progress" or "work-execution.record" or "work-execution.correct" or "work-execution.inspect" or "work-execution.close" or "work-execution.cancel" or "work-execution.issue" or "work-execution.return" => true,
        "technician" => permission is "work-execution.read" or "work-execution.progress" or "work-execution.record",
        WorkshopManager when permission is "inventory.read" or "inventory.history" or "inventory.reserve" or "inventory.adjust-approve" => true,
        "inventory-manager" => permission is "inventory.read" or "inventory.history" or "inventory.catalog" or "inventory.receive" or "inventory.reserve" or "inventory.adjust",
        WorkshopManager when permission is "claims.read" or "claims.create" or "claims.write" or "claims.submit" or "claims.amend" or "claims.review" or "claims.decide" or "claims.close" => true,
        WorkshopManager => permission is "customers.read" or "customers.write" or "vehicles.read" or "vehicles.write"
            or "service-requests.read" or "service-requests.write" or "service-requests.schedule" or "service-requests.check-in" or "service-requests.cancel" or "repair-orders.read" or "repair-orders.convert"
            or "estimates.read" or "estimates.draft" or "estimates.submit" or "estimates.decide" or "estimates.cancel",
        "claims-officer" => permission is "claims.read" or "claims.create" or "claims.write" or "claims.submit" or "claims.amend" or "claims.decide",
        ServiceAdvisor => permission is "customers.read" or "customers.write" or "vehicles.read" or "vehicles.write"
            or "service-requests.read" or "service-requests.write" or "service-requests.schedule" or "service-requests.check-in" or "service-requests.cancel" or "repair-orders.read" or "repair-orders.convert"
            or "estimates.read" or "estimates.draft" or "estimates.submit",
        _ => false
    };
}

public sealed class UserRole
{
    private UserRole() { }

    internal UserRole(Guid tenantId, Guid userId, string roleCode) =>
        (TenantId, UserId, RoleCode) = (tenantId, userId, roleCode);

    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string RoleCode { get; private set; } = string.Empty;
}
