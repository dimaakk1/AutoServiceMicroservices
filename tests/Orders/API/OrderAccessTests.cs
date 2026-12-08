using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using AutoserviceOrders.API.Controllers;
using AutoserviceOrders.BLL.DTO;
using AutoserviceOrders.BLL.Services.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VehicleGrpc;
using Xunit;

namespace AutoserviceOrders.Tests.API;

public sealed class OrderAccessTests : IAsyncLifetime
{
    private readonly Mock<IOrderService> orders = new();
    private readonly Mock<IOrderItemService> items = new();
    private readonly OrderDto order = new()
    {
        OrderId = 7, UserId = "owner", MechanicId = "mechanic", Status = "Pending",
        OrderDate = new DateTime(2026, 10, 1, 10, 0, 0)
    };
    private WebApplication app = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        orders.Setup(service => service.GetOrderByIdAsync(7)).ReturnsAsync(order);
        orders.Setup(service => service.GetOrderByIdAsync(8)).ReturnsAsync((OrderDto)null!);
        orders.Setup(service => service.UpdateOrderAsync(It.IsAny<OrderDto>())).ReturnsAsync(true);
        orders.Setup(service => service.DeleteOrderAsync(7)).ReturnsAsync(true);
        orders.Setup(service => service.ConfirmOrderAsync(7)).ReturnsAsync(true);
        orders.Setup(service => service.GetOrdersByDateAsync(It.IsAny<DateTime>())).ReturnsAsync([order]);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(OrderController).Assembly);
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(orders.Object);
        builder.Services.AddSingleton(items.Object);
        builder.Services.AddSingleton(new Mock<IOrderDetailsService>().Object);
        builder.Services.AddSingleton(new Mock<VehicleRegistry.VehicleRegistryClient>().Object);
        app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        http = app.GetTestClient();
    }

    [Theory]
    [InlineData("Order/7", "owner", HttpStatusCode.OK)]
    [InlineData("Order/7", "mechanic", HttpStatusCode.OK)]
    [InlineData("Order/7", "admin", HttpStatusCode.OK)]
    [InlineData("Order/7", "other", HttpStatusCode.NotFound)]
    [InlineData("Order/7", "mechanic2", HttpStatusCode.NotFound)]
    [InlineData("Order/7", null, HttpStatusCode.Unauthorized)]
    [InlineData("OrderItem/order/7", "owner", HttpStatusCode.OK)]
    [InlineData("OrderItem/order/7", "mechanic", HttpStatusCode.OK)]
    [InlineData("OrderItem/order/7", "other", HttpStatusCode.NotFound)]
    [InlineData("OrderItem/order/8", "admin", HttpStatusCode.NotFound)]
    [InlineData("OrderItem", "owner", HttpStatusCode.Forbidden)]
    [InlineData("OrderDetails", "owner", HttpStatusCode.Forbidden)]
    [InlineData("Order/by-date?date=2026-10-01", "owner", HttpStatusCode.Forbidden)]
    [InlineData("Order/by-date?date=2026-10-01", "admin", HttpStatusCode.OK)]
    public async Task ReadsRequireAccess(string path, string? user, HttpStatusCode expected)
    {
        using var response = await SendAsync(HttpMethod.Get, path, user);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("DELETE", "Order/7", "owner", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "Order/7", "admin", HttpStatusCode.NoContent)]
    [InlineData("POST", "Order/7/confirm", "owner", HttpStatusCode.Forbidden)]
    [InlineData("POST", "Order/7/confirm", "admin", HttpStatusCode.OK)]
    [InlineData("DELETE", "OrderItem/1", "owner", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "OrderItem/1", "admin", HttpStatusCode.OK)]
    public async Task ChangesRequireAdmin(string method, string path, string user, HttpStatusCode expected)
    {
        using var response = await SendAsync(new HttpMethod(method), path, user);
        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            orders.VerifyNoOtherCalls();
            items.VerifyNoOtherCalls();
        }
    }

    [Theory]
    [InlineData("owner", HttpStatusCode.OK)]
    [InlineData("admin", HttpStatusCode.OK)]
    [InlineData("mechanic", HttpStatusCode.NotFound)]
    [InlineData("other", HttpStatusCode.NotFound)]
    public async Task ItemsAreAddedOnlyByOwnerOrAdmin(string user, HttpStatusCode expected)
    {
        var item = new OrderItemDto { OrderId = 7, ProductId = 1, Quantity = 1 };
        using var response = await SendAsync(HttpMethod.Post, "OrderItem", user, item);
        Assert.Equal(expected, response.StatusCode);
        items.Verify(service => service.AddOrderItemAsync(It.IsAny<OrderItemDto>()),
            expected == HttpStatusCode.OK ? Times.Once() : Times.Never());
    }

    [Theory]
    [InlineData("owner", "Pending", HttpStatusCode.OK)]
    [InlineData("owner", "Confirmed", HttpStatusCode.OK)]
    [InlineData("owner", "InProgress", HttpStatusCode.Conflict)]
    [InlineData("owner", "Completed", HttpStatusCode.Conflict)]
    [InlineData("other", "Pending", HttpStatusCode.NotFound)]
    public async Task OwnerCancelsOnlyBeforeWorkStarts(string user, string status, HttpStatusCode expected)
    {
        order.Status = status;
        using var response = await SendAsync(HttpMethod.Put, "Order/7/cancel", user);
        Assert.Equal(expected, response.StatusCode);
        orders.Verify(service => service.UpdateOrderAsync(It.Is<OrderDto>(dto =>
                dto.OrderId == 7 && dto.Status == "Cancelled" && dto.OrderDate == order.OrderDate)),
            expected == HttpStatusCode.OK ? Times.Once() : Times.Never());
        Assert.Equal(status, order.Status);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? user, object? body = null)
    {
        using var request = new HttpRequestMessage(method, "/api/Orders/" + path);
        if (user is not null)
            request.Headers.Add("X-Test-User", user);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await http.SendAsync(request);
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.DisposeAsync();
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var user = Request.Headers["X-Test-User"].ToString();
            if (user.Length == 0)
                return Task.FromResult(AuthenticateResult.NoResult());

            var role = user == "admin" ? "Admin" : user.StartsWith("mechanic") ? "Mechanic" : "User";
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user), new Claim(ClaimTypes.Role, role) };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
