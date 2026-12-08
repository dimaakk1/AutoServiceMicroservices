using AggregatorService.DTO;

namespace AggregatorService.Services
{
    public interface IAggregationService
    {
        Task<OrderWithReviewDto> GetOrderWithReviewAsync(int orderId);
        Task<List<OrderWithReviewDto>> GetAllOrdersWithReviewAsync(OrderAggregationFilterRequest filter);
        Task<List<PublicReviewDto>> GetOrdersWithReviewsOnlyAsync();
        Task<List<OrderWithReviewDto>> GetMyOrdersWithReviewAsync(string userId);
    }

}
