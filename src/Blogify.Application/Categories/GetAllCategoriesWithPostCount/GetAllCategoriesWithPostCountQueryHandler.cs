using Blogify.Application.Abstractions.Data;
using Blogify.Application.Abstractions.Messaging;
using Blogify.Domain.Abstractions;
using Dapper;

namespace Blogify.Application.Categories.GetAllCategoriesWithPostCount;

internal sealed class GetAllCategoriesWithPostCountQueryHandler(ISqlConnectionFactory sqlConnectionFactory)
    : IQueryHandler<GetAllCategoriesWithPostCountQuery, List<CategoryWithPostCountResponse>>
{
    public async Task<Result<List<CategoryWithPostCountResponse>>> Handle(
        GetAllCategoriesWithPostCountQuery request,
        CancellationToken cancellationToken)
    {
        // This handler now completely bypasses the repositories and domain entities for reading.
        // It executes a raw, optimized SQL query for maximum performance.
        using var connection = sqlConnectionFactory.CreateConnection();

        // Public endpoint: only published posts are counted. One pass over posts instead of one scan per category.
        const string sql = """
                           SELECT
                               c.id AS Id,
                               c.name AS Name,
                               c.description AS Description,
                               COALESCE(counts.post_count, 0)::int AS PostCount
                           FROM categories c
                           LEFT JOIN (
                               SELECT category_id, COUNT(*) AS post_count
                               FROM posts p
                               CROSS JOIN LATERAL unnest(p.category_ids) AS category_id
                               WHERE p.status = 'Published'
                               GROUP BY category_id
                           ) counts ON counts.category_id = c.id
                           ORDER BY c.name
                           """;

        var categories = await connection.QueryAsync<CategoryWithPostCountResponse>(sql);

        return Result.Success(categories.ToList());
    }
}