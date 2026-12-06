namespace Soenneker.Extensions.String.Markdown;

/// <summary>An image URL and its location in the original Markdown source.</summary>
/// <param name="Start">Zero-based UTF-16 offset of the URL.</param>
/// <param name="Length">Length of the original URL text in UTF-16 code units.</param>
/// <param name="Url">The parsed URL, with HTML entities decoded for HTML attributes.</param>
/// <param name="IsHtml">Whether the URL occurs in an HTML attribute.</param>
public sealed record MarkdownImageReference(int Start, int Length, string Url, bool IsHtml);
