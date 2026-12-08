namespace AggregatorService.DTO
{
    // Shown to anonymous visitors: no user ID, e-mail, vehicle or order details.
    public sealed class PublicReviewDto
    {
        public int OrderId { get; set; }
        public string Username { get; set; } = string.Empty;
        public List<PublicReviewItemDto> Items { get; set; } = [];
        public ReviewDto Review { get; set; } = null!;
    }

    public sealed class PublicReviewItemDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
    }
}
