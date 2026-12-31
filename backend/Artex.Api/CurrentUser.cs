using System.Security.Claims;
using Artex.Api.Data;
using Microsoft.EntityFrameworkCore;

public record UserRef(Guid Id, string Name);

static class CurrentUser
{
    public static Guid Id(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);

    public static bool IsComplete(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub"), out _) && new PlainTextAttribute().IsValid(user.Identity?.Name ?? "");

    // Saves the signed-in user the first time and refreshes the name after that.
    public static async ValueTask<object?> Save(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var db = http.RequestServices.GetRequiredService<ArtexDbContext>();
        var id = http.User.Id();
        var name = http.User.Identity!.Name!;
        if (await db.Users.Where(u => u.ArkosUserId == id).Select(u => u.DisplayName).SingleOrDefaultAsync(http.RequestAborted) != name)
        {
            // One statement, because the first two calls of a new user can come at the same time.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Users" ("ArkosUserId", "DisplayName") VALUES ({id}, {name})
                ON CONFLICT ("ArkosUserId") DO UPDATE SET "DisplayName" = EXCLUDED."DisplayName"
                """, http.RequestAborted);
        }
        return await next(context);
    }
}
