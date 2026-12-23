using Blogify.Domain.Posts;
using Shouldly;

namespace Blogify.Domain.UnitTests.Post;

public class PostSlugTests
{
    [Theory]
    [InlineData("Hello, World!", "hello-world")]
    [InlineData("გამარჯობა მსოფლიო", "გამარჯობა-მსოფლიო")]
    [InlineData("Привет мир 2026", "привет-мир-2026")]
    [InlineData("!!!", "post")]
    public void Create_ShouldProduceUsableSlug(string title, string expected)
    {
        PostSlug.Create(title).Value.Value.ShouldBe(expected);
    }
}
