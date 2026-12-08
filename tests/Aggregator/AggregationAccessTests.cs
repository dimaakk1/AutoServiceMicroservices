using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AggregatorService.DTO;
using AggregatorService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AggregatorService.Tests;

// Uses the real application pipeline, including JWT validation.
public sealed class AggregationAccessTests : IDisposable
{
    private const string Key = "test-only-signing-key-with-enough-length-123456";
    private readonly WebApplicationFactory<Program> factory;

    public AggregationAccessTests()
    {
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("Jwt:Issuer", "test-issuer");
            host.UseSetting("Jwt:Audience", "test-audience");
            host.UseSetting("Jwt:Key", Key);
            host.ConfigureTestServices(services => services.AddScoped<IAggregationService, FakeAggregationService>());
        });
    }

    [Theory]
    [InlineData("orders", null, HttpStatusCode.Unauthorized)]
    [InlineData("orders", "User", HttpStatusCode.Forbidden)]
    [InlineData("orders", "Mechanic", HttpStatusCode.Forbidden)]
    [InlineData("orders", "Admin", HttpStatusCode.OK)]
    [InlineData("orders?page=1&pageSize=25", "User", HttpStatusCode.Forbidden)]
    [InlineData("order/7", null, HttpStatusCode.Unauthorized)]
    [InlineData("order/7", "User", HttpStatusCode.Forbidden)]
    [InlineData("order/7", "Admin", HttpStatusCode.OK)]
    [InlineData("my-orders", null, HttpStatusCode.Unauthorized)]
    [InlineData("my-orders", "User", HttpStatusCode.OK)]
    [InlineData("orderswith-reviews", null, HttpStatusCode.OK)]
    public async Task RestrictsAccess(string path, string? role, HttpStatusCode expected)
    {
        using var response = await GetAsync(path, role);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task PublicReviewsContainNoPersonalOrderData()
    {
        using var response = await GetAsync("orderswith-reviews", null);
        var review = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(["orderId", "username", "items", "review"], review.EnumerateObject().Select(x => x.Name));
        var item = Assert.Single(review.GetProperty("items").EnumerateArray());
        Assert.Equal(["productId", "productName"], item.EnumerateObject().Select(x => x.Name));
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (role is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(role));
        return await client.GetAsync("/api/aggregation/" + path);
    }

    private static string Token(string role) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        "test-issuer", "test-audience",
        [new Claim(ClaimTypes.NameIdentifier, "user-1"), new Claim(ClaimTypes.Role, role)],
        expires: DateTime.UtcNow.AddMinutes(5),
        signingCredentials: new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256)));

    public void Dispose() => factory.Dispose();

    private sealed class FakeAggregationService : IAggregationService
    {
        private static OrderWithReviewDto Order => new() { OrderId = 7, UserId = "user-1", Email = "x@example.test", Status = "Completed", Items = [] };

        public Task<OrderWithReviewDto> GetOrderWithReviewAsync(int orderId) => Task.FromResult(Order);

        public Task<List<OrderWithReviewDto>> GetAllOrdersWithReviewAsync(OrderAggregationFilterRequest filter) =>
            Task.FromResult(new List<OrderWithReviewDto> { Order });

        public Task<List<OrderWithReviewDto>> GetMyOrdersWithReviewAsync(string userId) =>
            Task.FromResult(new List<OrderWithReviewDto> { Order });

        public Task<List<PublicReviewDto>> GetOrdersWithReviewsOnlyAsync() => Task.FromResult(new List<PublicReviewDto>
        {
            new()
            {
                OrderId = 7, Username = "client",
                Items = [new PublicReviewItemDto { ProductId = 1, ProductName = "Діагностика" }],
                Review = new ReviewDto { Id = "r1", OrderId = 7, Rating = 5, Comment = "Добре" }
            }
        });
    }
}
