using System.Net;
using System.Net.Http.Json;
using Blogify.Application.Abstractions.Cryptography;
using Blogify.Application.Categories.GetAllCategoriesWithPostCount;
using Blogify.Application.Exceptions;
using Blogify.Domain.Posts;
using Blogify.Domain.Users.Events;
using Blogify.FunctionalTests.Users;
using Blogify.Infrastructure;
using Dapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Blogify.FunctionalTests.Infrastructure;

public class PersistenceTests(FunctionalTestWebAppFactory factory) : BaseFunctionalTest(factory)
{
    private static readonly string Content = new('a', 150);
    private readonly FunctionalTestWebAppFactory _factory = factory;

    private BlogifyTestSeeder Seeder => new(SqlConnectionFactory);

    [Fact]
    public async Task Concurrent_edits_of_one_post_do_not_overwrite_each_other()
    {
        var ct = TestContext.Current.CancellationToken;
        var postId = await Seeder.SeedPostAsync();
        using var first = _factory.Services.CreateScope();
        using var second = _factory.Services.CreateScope();
        var firstDb = first.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var secondDb = second.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var firstPost = await firstDb.Set<Post>().SingleAsync(p => p.Id == postId, ct);
        var secondPost = await secondDb.Set<Post>().SingleAsync(p => p.Id == postId, ct);

        firstPost.Update("First title", Content, "Excerpt").IsSuccess.ShouldBeTrue();
        await firstDb.SaveChangesAsync(ct);
        secondPost.Update("Second title", Content, "Excerpt").IsSuccess.ShouldBeTrue();

        await Should.ThrowAsync<ConcurrencyException>(() => secondDb.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task Changing_only_the_title_updates_LastModifiedAt()
    {
        var ct = TestContext.Current.CancellationToken;
        var postId = await Seeder.SeedPostAsync();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var post = await db.Set<Post>().SingleAsync(p => p.Id == postId, ct);

        post.Update("Another title", post.Content.Value, post.Excerpt.Value);
        await db.SaveChangesAsync(ct);

        using var connection = SqlConnectionFactory.CreateConnection();
        (await connection.QuerySingleAsync<DateTime?>("SELECT last_modified_at FROM posts WHERE id = @postId",
            new { postId })).ShouldNotBeNull();
    }

    [Fact]
    public async Task Redelivered_registration_adopts_the_existing_Keycloak_identity()
    {
        var ct = TestContext.Current.CancellationToken;
        var request = UserData.RegularUserRequest;
        var (_, userId) = await GetRegularUserAccessToken();
        using var connection = SqlConnectionFactory.CreateConnection();
        var identityId = await connection.QuerySingleAsync<string>(
            "SELECT identity_id FROM users WHERE id = @userId", new { userId });
        // The state left behind when the process dies between creating the identity and saving the user.
        await connection.ExecuteAsync("UPDATE users SET status = 0, identity_id = NULL WHERE id = @userId",
            new { userId });

        using var scope = _factory.Services.CreateScope();
        var password = scope.ServiceProvider.GetRequiredService<ISecretProtector>().Protect(request.Password);
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(
            new UserPendingRegistrationDomainEvent(userId, request.Email, request.FirstName, request.LastName, password),
            ct);

        var user = await connection.QuerySingleAsync<(int Status, string? IdentityId)>(
            "SELECT status, identity_id FROM users WHERE id = @userId", new { userId });
        user.ShouldBe((1, identityId));
    }

    [Fact]
    public async Task Public_category_counts_exclude_unpublished_posts()
    {
        var ct = TestContext.Current.CancellationToken;
        var postId = await Seeder.SeedPostAsync(status: "Draft");
        using var connection = SqlConnectionFactory.CreateConnection();
        var categoryId = await connection.QuerySingleAsync<Guid>(
            "SELECT category_ids[1] FROM posts WHERE id = @postId", new { postId });

        async Task<int> CountAsync() =>
            (await HttpClient.GetFromJsonAsync<List<CategoryWithPostCountResponse>>(
                "api/v1/categories/with-post-count", ct))!.Single(c => c.Id == categoryId).PostCount;

        (await CountAsync()).ShouldBe(0);
        await connection.ExecuteAsync("UPDATE posts SET status = 'Published' WHERE id = @postId", new { postId });
        (await CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Page_number_that_would_overflow_the_offset_is_a_bad_request()
    {
        var response = await HttpClient.GetAsync($"api/v1/posts?page={int.MaxValue}&pageSize=100",
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
