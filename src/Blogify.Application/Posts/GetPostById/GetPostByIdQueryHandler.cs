using Blogify.Application.Abstractions.Authentication;
using Blogify.Application.Abstractions.Messaging;
using Blogify.Application.Categories.GetAllCategories;
using Blogify.Application.Comments;
using Blogify.Application.Tags.GetAllTags;
using Blogify.Domain.Abstractions;
using Blogify.Domain.Categories;
using Blogify.Domain.Posts;
using Blogify.Domain.Tags;
using Blogify.Application.Abstractions.Pagination;
using Blogify.Domain.Comments;

namespace Blogify.Application.Posts.GetPostById;

internal sealed class GetPostByIdQueryHandler(
    IPostRepository postRepository,
    ICategoryRepository categoryRepository,
    ITagRepository tagRepository,
    ICommentRepository commentRepository,
    IUserContext userContext)
    : IQueryHandler<GetPostByIdQuery, PostResponse>
{
    public async Task<Result<PostResponse>> Handle(GetPostByIdQuery request, CancellationToken cancellationToken)
    {
        // Query 1: Get the main Post aggregate.
        var post = await postRepository.GetByIdAsync(request.Id, cancellationToken);
        if (post is null) return Result.Failure<PostResponse>(PostErrors.NotFound);

        // NotFound rather than Forbidden so the existence of someone else's draft is not revealed.
        if (!PostAccess.CanView(post.Status, post.AuthorId, userContext))
            return Result.Failure<PostResponse>(PostErrors.NotFound);

        // --- BATCH FETCH CATEGORIES ---
        // Query 2: Get all required categories in a single database call.
        var categories = new List<Category>();
        if (post.CategoryIds.Any())
        {
            // This assumes an efficient `GetByIdsAsync` method exists.
            // If not, fetching all and filtering is a fallback.
            categories = (await categoryRepository.GetByIdsAsync(post.CategoryIds.ToArray(), cancellationToken)).ToList();
        }

        // --- BATCH FETCH TAGS ---
        // Query 3: Get all required tags in a single database call.
        var tags = new List<Tag>();
        if (post.TagIds.Any())
        {
            tags = (await tagRepository.GetByIdsAsync(post.TagIds.ToArray(), cancellationToken)).ToList();
        }

        // Oldest comments first, capped: this response is public and cached, so it must not grow with the thread.
        // The rest is available from the paged comments endpoint.
        var comments = await commentRepository.GetByPostIdAsync(
            post.Id, 1, Pagination.MaxPageSize, cancellationToken);

        var response = new PostResponse(
            post.Id,
            post.Title.Value,
            post.Content.Value,
            post.Excerpt.Value,
            post.Slug.Value,
            post.AuthorId,
            post.CreatedAt,
            post.LastModifiedAt,
            post.PublishedAt,
            post.Status,
            comments.Items.Select(c => new CommentResponse(c.Id, c.Content.Value, c.AuthorId, c.PostId, c.CreatedAt))
                .ToList(),
            tags.Select(t => new AllTagResponse(t.Id, t.Name.Value, t.CreatedAt)).ToList(),
            categories.Select(c =>
                    new AllCategoryResponse(c.Id, c.Name.Value, c.Description.Value, c.CreatedAt, c.LastModifiedAt))
                .ToList());

        return Result.Success(response);
    }
}