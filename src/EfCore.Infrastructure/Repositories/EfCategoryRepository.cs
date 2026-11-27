using EfCore.Application.Common.Interfaces;
using EfCore.Application.Dtos;
using EfCore.Domain.Entities;
using EfCore.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EfCore.Infrastructure.Repositories;

public sealed class EfCategoryRepository : ICategoryRepository
{
    private readonly AppDbContext _db;

    public EfCategoryRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<bool> ExistsByNameAsync(string name, CancellationToken ct)
    {
        return _db.Categories
            .AsNoTracking()
            .AnyAsync(category => category.Name == name, ct);
    }

    public void Add(Category category)
    {
        ArgumentNullException.ThrowIfNull(category);
        _db.Categories.Add(category);
    }

    public async Task<IReadOnlyList<Product>> GetProductsForAssignmentAsync(
        IReadOnlyList<string> productCode,
        CancellationToken ct)
    {
        return await _db.Products
            .Where(product => productCode.Contains(product.Code))
            .ToListAsync(ct);
    }

    public async Task<ProductCategoryStateResponse?> GetProductAssignmentAsync(
        string productCode, CancellationToken ct)
    {
        var state = await _db.Products.AsNoTracking()
            .Where(p => p.Code == productCode)
            .Select(p => new
            {
                p.Code,
                p.CategoryId,
                CategoryName = p.Category == null ? null : p.Category.Name,
                p.RowVersion
            })
            .SingleOrDefaultAsync(ct);

        return state is null ? null : new ProductCategoryStateResponse(
            state.Code, state.CategoryId, state.CategoryName,
            Convert.ToBase64String(state.RowVersion));
    }

    public async Task<CategoryAssignStatus> AssignProductCompareAndSwapAsync(
        string productCode, int newCategoryId, int? expectedCategoryId,
        CancellationToken ct)
    {
        var newCategory = await _db.Categories.AsNoTracking()
            .Where(c => c.Id == newCategoryId)
            .Select(c => new { c.Name })
            .SingleOrDefaultAsync(ct);
        if (newCategory is null) return CategoryAssignStatus.CategoryNotFound;

        int updated;
        try
        {
            updated = await _db.Products
                .Where(p => p.Code == productCode && p.CategoryId == expectedCategoryId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.CategoryId, newCategoryId)
                    .SetProperty(p => p.Category.Name, newCategory.Name), ct);
        }
        catch (SqlException ex) when (ex.Number == 547)
        {
            return CategoryAssignStatus.Conflict;
        }

        if (updated == 1) return CategoryAssignStatus.Updated;

        bool exists = await _db.Products.AsNoTracking()
            .AnyAsync(p => p.Code == productCode, ct);
        return exists ? CategoryAssignStatus.Conflict : CategoryAssignStatus.ProductNotFound;
    }

    public async Task<CategoryProductsResponse?> GetProductsAsync(int categoryId, int page, int pageSize, CancellationToken ct)
    {
        var category = await _db.Categories.AsNoTracking()
            .Where(c => c.Id == categoryId)
            .Select(c => new { c.Id, c.Name })
            .SingleOrDefaultAsync(ct);

        if (category is null) return null;

        var query = _db.Products.AsNoTracking()
            .Where(p => p.CategoryId == categoryId);
        long totalCount = await query.LongCountAsync(ct);
        var items = await query.OrderBy(p => p.Code)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new CategoryProductResponse(
                p.Code, p.Name, p.Price, p.Stock, p.Category!.Name))
            .ToArrayAsync(ct);

        return new CategoryProductsResponse(category.Id, category.Name,
            page, pageSize, totalCount, items);
    }
}
