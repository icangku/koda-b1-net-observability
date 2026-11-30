using EfCore.Application.Common;
using EfCore.Application.DTOs;

namespace EfCore.Application.Services;

public interface IOrderService
{
    Task<IReadOnlyList<OrderSummaryResponse>> GetPageAsync(int page, int size, CancellationToken ct);
    Task<OrderDetailResponse?> GetByIdAsync(long id, CancellationToken ct);
    Task<OrderDetailResponse> CreateAsync(CreateOrderRequest request, Guid userId, Guid idempotencyKey, CancellationToken ct);
    Task<Result<OrderDetailResponse>> ConfirmAsync(long id, CancellationToken ct);
}
