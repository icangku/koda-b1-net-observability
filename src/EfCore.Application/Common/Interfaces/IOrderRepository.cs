using EfCore.Application.Dtos;
using EfCore.Application.DTOs;

namespace EfCore.Application.Common.Interfaces;

public interface IOrderRepository
{
    Task<IReadOnlyList<OrderSummaryResponse>> GetPageAsync(int page, int pageSize, CancellationToken ct);
    Task<OrderDetailResponse?> GetByIdAsync(long id, CancellationToken ct);
    Task<OrderDetailResponse> CreateAsync(CreateOrderRequest request, Guid userId, Guid idempotencyKey, CancellationToken ct);
    Task<OrderDetailResponse?> ConfirmAsync(long id, CancellationToken ct);
}