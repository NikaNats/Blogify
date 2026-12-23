using System.Text.RegularExpressions;
using Blogify.Domain.Abstractions;

namespace Blogify.Domain.Posts;

public sealed class PostSlug : ValueObject
{
    private const int MaxLength = 200;

    private PostSlug(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<PostSlug> Create(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return Result.Failure<PostSlug>(PostErrors.SlugEmpty);

        // A more robust slug generation algorithm
        var slug = GenerateSlug(title);

        if (slug.Length > MaxLength)
            slug = slug[..MaxLength].TrimEnd('-');

        return Result.Success(new PostSlug(slug));
    }

    private static string GenerateSlug(string phrase)
    {
        var str = phrase.ToLowerInvariant();
        // Keep letters, combining marks and digits of every script: an ASCII-only filter turns a Georgian or
        // Cyrillic title into an empty slug.
        str = Regex.Replace(str, @"[^\p{L}\p{M}\p{Nd}\s-]", "");
        // convert multiple spaces into one space
        str = Regex.Replace(str, @"\s+", " ").Trim();
        // cut and trim
        str = str[..(str.Length <= MaxLength ? str.Length : MaxLength)].Trim();
        str = Regex.Replace(str, @"\s", "-"); // hyphens
        // A title made only of symbols still needs a usable slug.
        return str.Trim('-').Length == 0 ? "post" : str;
    }

    protected override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }
}