using AutoCare360.Application.Users;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Estimates;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.Claims;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Delivery;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Application.ServiceHistory;
using Microsoft.AspNetCore.Authentication;

namespace AutoCare360.Api.Security;

// Unregistered. The cache binds selection to a server-held cookie session; it
// is not a credential and must never authorize a later operation by itself.
internal sealed class PlatformGarageSelectionCoordinator(IPlatformGarageSelectionStore store, TimeProvider clock)
{
    private const int Capacity = 100;
    private readonly object sync = new();
    private readonly Dictionary<Guid, Slot> slots = [];
    private sealed record Entry(PlatformIdentityKey Identity, PlatformGarageSelection Selection);
    private sealed class Slot
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal int References;
        internal Entry? Entry;
    }

    internal async Task<bool> SelectAsync(HttpContext http, Guid garageId, CancellationToken ct)
    {
        var bound = await AuthenticateAsync(http, ct);
        if (bound is null) return false;
        var slot = Acquire(bound.Id, create: true);
        if (slot is null) return false;
        var locked = false;
        try
        {
            await slot.Gate.WaitAsync(ct);
            locked = true;
            // A failed switch must not silently retain the previously selected garage.
            slot.Entry = null;
            if (garageId == Guid.Empty) return false;
            var selected = await store.SelectAsync(bound.Id, bound.Identity, garageId, Guid.NewGuid(), ct);
            if (selected is null || selected.GarageId != garageId || selected.ActorId == Guid.Empty || selected.SessionExpiresAt <= clock.GetUtcNow()) return false;
            slot.Entry = new(bound.Identity, selected);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
        finally { Release(bound.Id, slot, locked); }
    }

    // For displaying the selection only. Operations must independently recheck
    // session, assignment and garage within their own protected transaction.
    internal async Task<Guid?> SelectedGarageAsync(HttpContext http, CancellationToken ct)
    {
        var bound = await AuthenticateAsync(http, ct);
        if (bound is null) return null;
        var slot = Acquire(bound.Id, create: false);
        if (slot is null) return null;
        var locked = false;
        try
        {
            await slot.Gate.WaitAsync(ct);
            locked = true;
            var entry = slot.Entry;
            if (entry is null || entry.Identity != bound.Identity) return null;
            if (entry.Selection.SessionExpiresAt <= clock.GetUtcNow()) { slot.Entry = null; return null; }
            if (!await store.IsCurrentAsync(bound.Id, bound.Identity, entry.Selection, ct))
            { slot.Entry = null; return null; }
            return entry.Selection.GarageId;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { if (locked) slot.Entry = null; return null; }
        finally { Release(bound.Id, slot, locked); }
    }

    // Test-only composition boundary: selection cannot change while the callback
    // runs. The callback MUST lock and revalidate the session, assignment,
    // garage and actor in the same transaction as the operation and its audit.
    // Neither this lease nor its supplied values are authorization by themselves.
    internal async Task<bool> WithSelectedGarageAsync(HttpContext http,
        Func<DatabaseBoundPlatformTicketStore.BoundSession, PlatformGarageSelection, CancellationToken, Task<bool>> operation,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var bound = await AuthenticateAsync(http, ct);
        if (bound is null) return false;
        var slot = Acquire(bound.Id, create: false);
        if (slot is null) return false;
        var locked = false;
        try
        {
            await slot.Gate.WaitAsync(ct);
            locked = true;
            var entry = slot.Entry;
            if (entry is null || entry.Identity != bound.Identity) return false;
            if (entry.Selection.SessionExpiresAt <= clock.GetUtcNow()) { slot.Entry = null; return false; }
            // The header is an intent/scope check, never an authorization credential.
            // Compare it while the selection gate is held so a concurrent switch
            // cannot change the garage before the transactional boundary begins.
            if (http.Request.Path.StartsWithSegments("/api/v1/platform/workspace") &&
                (http.Request.Headers["X-Platform-Garage"].Count != 1 ||
                 !Guid.TryParseExact(http.Request.Headers["X-Platform-Garage"][0], "D", out var expected) ||
                 expected == Guid.Empty || expected != entry.Selection.GarageId)) return false;
            return await operation(bound, entry.Selection, ct);
        }
        catch (Exception ex) when (ex is ServiceRequestValidationException or ServiceRequestConflictException or ServiceRequestNotFoundException or ServiceRequestStateException or
            EstimateValidationException or EstimateConflictException or EstimateNotFoundException or EstimatePolicyUnavailableException or
            ClaimValidationException or ClaimConflictException or ClaimNotFoundException or
            WorkValidationException or WorkConflictException or WorkNotFoundException or
            StockValidationException or StockConflictException or StockNotFoundException or
            BillingValidationException or BillingConflictException or BillingNotFoundException or
            DeliveryValidationException or DeliveryConflictException or DeliveryNotFoundException or CustomerListQueryException or VehicleListQueryException or
            CustomerNotFoundException or CustomerEmailConflictException or CustomerDeletionConflictException or
            VehicleNotFoundException or VehicleRegistrationConflictException or CustomerValidationException or VehicleValidationException or
            HistoryPagingException or HistoryNotFoundException or HistoryConflictException or HistoryUnavailableException) { throw; }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
        finally { Release(bound.Id, slot, locked); }
    }

    private static async Task<DatabaseBoundPlatformTicketStore.BoundSession?> AuthenticateAsync(HttpContext http, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var result = await http.AuthenticateAsync(PlatformAuthentication.CookieScheme);
            if (!result.Succeeded || result.Ticket?.AuthenticationScheme != PlatformAuthentication.CookieScheme ||
                result.Principal is null || http.Items[DatabaseBoundPlatformTicketStore.Current] is not DatabaseBoundPlatformTicketStore.BoundSession bound ||
                bound.Id == Guid.Empty || PlatformDirectoryAssignmentAuthorization.FromPlatformSession(result.Principal, PlatformAuthentication.KeycloakIssuer) != bound.Identity)
                return null;
            ct.ThrowIfCancellationRequested();
            return bound;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    // The dictionary lock protects only bookkeeping, never authentication, SQL,
    // or user callbacks. References include waiters, so a slot cannot be removed
    // and replaced while an operation or garage switch is in flight.
    private Slot? Acquire(Guid id, bool create)
    {
        lock (sync)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in slots.Where(x => x.Value.References == 0 &&
                         (x.Value.Entry is null || x.Value.Entry.Selection.SessionExpiresAt <= now)).Select(x => x.Key).ToArray())
                slots.Remove(expired);
            if (!slots.TryGetValue(id, out var slot))
            {
                if (!create || slots.Count >= Capacity) return null;
                slots.Add(id, slot = new Slot());
            }
            slot.References++;
            return slot;
        }
    }

    private void Release(Guid id, Slot slot, bool locked)
    {
        if (locked) slot.Gate.Release();
        lock (sync)
        {
            slot.References--;
            if (slot.References == 0 && (slot.Entry is null || slot.Entry.Selection.SessionExpiresAt <= clock.GetUtcNow()))
                slots.Remove(id);
        }
    }
}
