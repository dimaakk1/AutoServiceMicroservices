using System.Security.Claims;
using AutoserviceOrders.BLL.DTO;

namespace AutoserviceOrders.API.Controllers;

internal static class OrderAccess
{
    public static bool IsVisibleTo(this OrderDto order, ClaimsPrincipal user) =>
        order.IsEditableBy(user) || (user.IsInRole("Mechanic") && IsCurrentUser(user, order.MechanicId));

    public static bool IsEditableBy(this OrderDto order, ClaimsPrincipal user) =>
        user.IsInRole("Admin") || IsCurrentUser(user, order.UserId);

    private static bool IsCurrentUser(ClaimsPrincipal user, string? expectedId) =>
        !string.IsNullOrWhiteSpace(expectedId)
        && string.Equals(user.FindFirstValue(ClaimTypes.NameIdentifier), expectedId, StringComparison.Ordinal);
}
