using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

public record PageQuery([Range(1, 1_000_000)] int Page = 1, [Range(1, 100)] int PageSize = 50);

public record Page<T>(List<T> Items, int Total);

static class Paging
{
    public static async Task<Page<T>> ToPage<T>(this IQueryable<T> query, PageQuery page, CancellationToken cancel) => new(
        await query.Skip((page.Page - 1) * page.PageSize).Take(page.PageSize).ToListAsync(cancel),
        await query.CountAsync(cancel));
}
