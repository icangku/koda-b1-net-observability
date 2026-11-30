using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EfCore.Application.Common;
using EfCore.Application.Common.Interfaces;
using EfCore.Application.DTOs;
using EfCore.Domain.Entities;
using EfCore.Infrastructure.Persistence;
using EfCore.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EfCore.Infrastructure.Repositories;

public sealed class EfOrderRepository : IOrderRepository
{
    private readonly AppDbContext _db;
    private readonly ILogger<EfOrderRepository> _logger;

    public EfOrderRepository(AppDbContext db, ILogger<EfOrderRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<OrderDetailResponse?> ConfirmAsync(long id, CancellationToken ct)
    {
        var order = await _db.Orders.FirstOrDefaultAsync(o => o.OrderId == id, ct);
        if (order is null) return null;

        order.Konfirmasi();
        await _db.SaveChangesAsync(ct);
        return await GetByIdAsync(id, ct);
    }

    public async Task<OrderDetailResponse> CreateAsync(CreateOrderRequest request, Guid userId, Guid idempotencyKey, CancellationToken ct)
    {
        var requestHash = ComputeRequestHash(request);
        var existing = await FindRequestAsync(userId, idempotencyKey, ct);

        if (existing is not null)
        {
            return ReplayResponse(existing, requestHash);
        }

        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);

            OrderDetailResponse response;

            try
            {
                var idempotencyRequest = new OrderIdempotencyRequest(userId, idempotencyKey, requestHash);

                _db.OrderIdempotencyRequests.Add(idempotencyRequest);

                await _db.SaveChangesAsync(ct);

                response = await CreateOrderCoreAsync(request, ct);
                idempotencyRequest.Complete(JsonSerializer.Serialize(response));

                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }

            await transaction.CommitAsync(ct);

            _logger.LogInformation("New Order {OrderId} committed successfully", response.OrderId);

            return response;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException
        {
            Number: 2601 or 2627
        })
        {
            _db.ChangeTracker.Clear();
            var savedRequest = await FindRequestAsync(userId, idempotencyKey, ct);

            if (savedRequest is not null)
            {
                return ReplayResponse(savedRequest, requestHash);
            }

            var orderNumber = request.OrderNumber
                .Trim()
                .ToUpperInvariant();
            if (await _db.Orders.AnyAsync(o => o.OrderNumber == orderNumber, ct))
            {
                throw new OrderConflictException("OrderNumber sudah digunakan");
            }

            throw;
        }
    }

    public async Task<OrderDetailResponse?> GetByIdAsync(long id, CancellationToken ct)
    {
        var order = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(o => o.OrderId == id, ct);

        return order is null ? null : MapDetail(order);
    }

    public async Task<IReadOnlyList<OrderSummaryResponse>> GetPageAsync(int page, int pageSize, CancellationToken ct)
    {
        var query = _db.Orders
            .AsNoTracking()
            .OrderByDescending(o => o.OrderDate)
            .ThenByDescending(o => o.OrderId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new OrderSummaryResponse(
                o.OrderId,
                o.OrderNumber,
                o.OrderDate,
                o.Status,
                o.Items.Sum(i => i.Quantity * i.UnitPrice)
        ));

        return await query.ToListAsync(ct);
    }

    private static OrderDetailResponse MapDetail(Order order)
    {
        var items = order.Items
            .OrderBy(i => i.OrderItemId)
            .Select(i => new OrderItemResponse(
                i.ProductCode, i.Product.Name, i.Quantity, i.UnitPrice, i.Quantity * i.UnitPrice
            )).ToArray();

        return new OrderDetailResponse(order.OrderId, order.OrderNumber, order.OrderDate, order.Status, items.Sum(i => i.Subtotal), items);
    }

    private static string ComputeRequestHash(CreateOrderRequest request)
    {
        var normalizedRequest = new
        {
            OrderNumber = request.OrderNumber
                .Trim()
                .ToUpperInvariant(),

            Items = request.Items.Select(i => new
            {
                ProductCode = i.ProductCode
                    .Trim()
                    .ToUpperInvariant(),
                i.Quantity
            }).ToArray()
        };

        var json = JsonSerializer.Serialize(normalizedRequest);
        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = SHA256.HashData(bytes);

        return Convert.ToHexString(hash);
    }

    private Task<OrderIdempotencyRequest?> FindRequestAsync(
        Guid userId,
        Guid key,
        CancellationToken ct)
    {
        return _db.OrderIdempotencyRequests
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.UserId == userId && x.Key == key,
                ct);
    }

    private OrderDetailResponse ReplayResponse(
        OrderIdempotencyRequest savedRequest, string requestHash)
    {
        if (savedRequest.RequestHash != requestHash)
        {
            throw new OrderConflictException("Idempotency Key sudah digunakan untuk payload yg berbeda");
        }

        if (savedRequest.Status != "Completed" || savedRequest.ResponseJson is null)
        {
            throw new OrderConflictException("Request belum selesai diproses");
        }

        var response = JsonSerializer.Deserialize<OrderDetailResponse>(savedRequest.ResponseJson)
            ?? throw new InvalidOperationException("Store Order response tidak valid");

        _logger.LogInformation("Replaying idempotent order response for {OrderId}", response.OrderId);

        return response;
    }

    private async Task<OrderDetailResponse> CreateOrderCoreAsync(
        CreateOrderRequest request,
        CancellationToken ct)
    {
        var orderNumber = request.OrderNumber
            .Trim()
            .ToUpperInvariant();

        if (await _db.Orders.AnyAsync(o => o.OrderNumber == orderNumber, ct))
        {
            throw new OrderConflictException("OrderNumber sudah digunakan.");
        }

        var items = request.Items
            .Select(i => new
            {
                Code = i.ProductCode
                    .Trim()
                    .ToUpperInvariant(),
                i.Quantity
            })
            .ToArray();

        var codes = items
            .Select(i => i.Code)
            .Distinct()
            .ToArray();

        var products = await _db.Products
            .Where(p => codes.Contains(p.Code))
            .ToDictionaryAsync(p => p.Code, ct);

        var order = new Order(orderNumber);

        foreach (var item in items)
        {
            if (!products.TryGetValue(item.Code, out var product))
            {
                throw new ArgumentException($"Product Code {item.Code} tidak ditemukan");
            }

            order.AddItem(product, item.Quantity);
        }

        _db.Orders.Add(order);

        await _db.SaveChangesAsync(ct);

        return (await GetByIdAsync(order.OrderId, ct))!;
    }
}
