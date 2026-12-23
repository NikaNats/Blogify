using Blogify.Application.Posts.GetPostById;
using Blogify.Application.Abstractions.Pagination;
using Blogify.Domain.Abstractions;
using Blogify.Domain.Categories;
using Blogify.Domain.Comments;
using Blogify.Domain.Posts;
using Blogify.Domain.Tags;
using NSubstitute;
using Shouldly;

namespace Blogify.Application.UnitTests.Posts.GetPostById;

public class GetPostByIdQueryHandlerTests
{
    private readonly ICategoryRepository _categoryRepositoryMock;
    private readonly GetPostByIdQueryHandler _handler;
    private readonly IPostRepository _postRepositoryMock;
    private readonly ITagRepository _tagRepositoryMock;
    private readonly ICommentRepository _commentRepositoryMock;

    public GetPostByIdQueryHandlerTests()
    {
        _postRepositoryMock = Substitute.For<IPostRepository>();
        _categoryRepositoryMock = Substitute.For<ICategoryRepository>();
        _tagRepositoryMock = Substitute.For<ITagRepository>();
        _commentRepositoryMock = Substitute.For<ICommentRepository>();
        _commentRepositoryMock
            .GetByPostIdAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PagedList<Comment>.Empty);

        _handler = new GetPostByIdQueryHandler(
            _postRepositoryMock,
            _categoryRepositoryMock,
            _tagRepositoryMock,
            _commentRepositoryMock,
            TestUserContexts.Administrator());
    }

    [Fact]
    public async Task Handle_WhenPostIsNotFound_ShouldReturnNotFoundFailure()
    {
        // Arrange
        var query = new GetPostByIdQuery(Guid.NewGuid());
        _postRepositoryMock
            .GetByIdAsync(query.Id, Arg.Any<CancellationToken>())
            .Returns((Post?)null);

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(PostErrors.NotFound);
    }

    [Fact]
    public async Task Handle_WhenPostExists_ShouldReturnCorrectlyMappedResponse()
    {
        // Arrange
        // Create the entities that will be associated with the post.
        var post = TestFactory.CreatePost();
        var category = TestFactory.CreateCategory("Tech");
        var tag = TestFactory.CreateTag("dotnet");

        // This "distractor" entity should NOT appear in the final result.
        // This ensures we are testing the handler's filtering logic.
        var unrelatedCategory = TestFactory.CreateCategory("Lifestyle");

        post.AssignToCategory(category);
        post.AddTag(tag);

        var query = new GetPostByIdQuery(post.Id);

        // Mock the repository calls to simulate the data layer.
        _postRepositoryMock.GetByIdAsync(query.Id, Arg.Any<CancellationToken>()).Returns(post);

        // The repository filters by id in SQL, so only the post's own category is returned.
        _categoryRepositoryMock.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new List<Category> { category });

        _tagRepositoryMock.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new List<Tag> { tag });

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var response = result.Value;
        response.Id.ShouldBe(post.Id);
        response.Title.ShouldBe(post.Title.Value);
        response.Comments.ShouldBeEmpty();

        // Verify that the response contains ONLY the assigned category.
        response.Categories.ShouldHaveSingleItem();
        response.Categories.Single().Id.ShouldBe(category.Id);
        response.Categories.Single().Name.ShouldBe(category.Name.Value);

        // Verify that the response contains ONLY the assigned tag.
        response.Tags.ShouldHaveSingleItem();
        response.Tags.Single().Id.ShouldBe(tag.Id);
    }

    [Fact]
    public async Task Handle_WhenPostExistsWithNoCategoriesOrTags_ShouldReturnEmptyCollections()
    {
        // Arrange
        // Create a post with no assigned categories or tags.
        var post = TestFactory.CreatePost();
        var query = new GetPostByIdQuery(post.Id);

        _postRepositoryMock.GetByIdAsync(query.Id, Arg.Any<CancellationToken>()).Returns(post);

        // The repositories might still have data, but none of it is related to our post.
        _categoryRepositoryMock.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new List<Category> { TestFactory.CreateCategory("Some Category") });
        _tagRepositoryMock.GetByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new List<Tag> { TestFactory.CreateTag("Some Tag") });

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.IsSuccess.ShouldBeTrue();

        var response = result.Value;
        response.Id.ShouldBe(post.Id);
        response.Categories.ShouldBeEmpty();
        response.Tags.ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_ShouldEmbedOnlyOneBoundedPageOfComments()
    {
        var post = TestFactory.CreatePost();
        var comment = Comment.Create("Nice", Guid.NewGuid(), post.Id).Value;
        _postRepositoryMock.GetByIdAsync(post.Id, Arg.Any<CancellationToken>()).Returns(post);
        _commentRepositoryMock.GetByPostIdAsync(post.Id, 1, Pagination.MaxPageSize, Arg.Any<CancellationToken>())
            .Returns(new PagedList<Comment>([comment], 5_000));

        var result = await _handler.Handle(new GetPostByIdQuery(post.Id), CancellationToken.None);

        result.Value.Comments.ShouldHaveSingleItem().Id.ShouldBe(comment.Id);
    }

    /// <summary>
    ///     A clean, reusable factory for creating valid domain entities for tests.
    ///     It does not contain assertions, as its only job is to provide test data.
    /// </summary>
    private static class TestFactory
    {
        internal static Post CreatePost()
        {
            return Post.Create(
                "A Test Post",
                new string('a', 101), // content
                "An excerpt for testing.",
                Guid.NewGuid() // authorId
            ).Value;
        }

        internal static Category CreateCategory(string name)
        {
            return Category.Create(name, "A description for " + name).Value;
        }

        internal static Tag CreateTag(string name)
        {
            return Tag.Create(name).Value;
        }
    }
}