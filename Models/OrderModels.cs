using System.ComponentModel.DataAnnotations;

namespace DataServiceApi.Models;

public class OrderItemRequest
{
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, 1000)]         public int Quantity { get; set; }
}

public class CreateOrderRequest
{
    [Range(1, int.MaxValue)] public int CustomerId { get; set; }
    [Required, MinLength(1)] public List<OrderItemRequest> Items { get; set; } = new();
}

public record OrderResult(int OrderId, decimal TotalAmount);
