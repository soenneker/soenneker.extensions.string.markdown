using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Soenneker.Extensions.String.Markdown;

public static partial class MarkdownStringExtension
{
    private static readonly MarkdownPipeline ImagePipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().UsePreciseSourceLocation().Build();
    private static readonly Regex Tags = new("<!--.*?-->|<(?:img|source)\\b(?:[^>\"']|\"[^\"]*\"|'[^']*')*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Attributes = new("(?:[\\w:-]+)\\s*=\\s*(?:\"(?:[^\"]*)\"|'(?:[^']*)'|(?:[^\\s>]+))", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Candidates = new("(?:^|,)\\s*(?:[^\\s,]+)(?:\\s+[^,]+)?", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>Resolves image URL replacement chains, guarding self mappings and cycles.</summary>
    public static string ResolveMarkdownImageUrl(this string url, IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(replacements);
        if (!replacements.TryGetValue(url, out string? next) || next == url)
            return url;

        if (!replacements.TryGetValue(next, out string? replacement) || replacement == next)
            return next;

        if (replacement == url || !replacements.TryGetValue(replacement, out string? following) || following == replacement)
            return replacement;

        if (following == url || following == next || !replacements.TryGetValue(following, out string? fourth) || fourth == following)
            return following;

        var visited = new HashSet<string>(4, StringComparer.Ordinal) { url, next, replacement, following };
        url = fourth;
        while (visited.Add(url) && replacements.TryGetValue(url, out replacement) && replacement != url)
            url = replacement;

        return url;
    }

    /// <summary>Replaces only image source spans, preserving unrelated article text.</summary>
    public static string ReplaceMarkdownImageUrls(this string content, IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
            return content;

        int first = content.AsSpan().IndexOfAny('!', '<');
        if (first < 0)
            return content;

        List<MarkdownImageReference>? references = ParseImageReferences(content, first);
        if (references is null)
            return content;
        if (references.Count > 1)
            references.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        int count = 0;
        int length = content.Length;
        for (int i = 0; i < references.Count; i++)
        {
            MarkdownImageReference reference = references[i];
            string replacement = reference.Url.ResolveMarkdownImageUrl(replacements);
            if (replacement == reference.Url)
                continue;

            if (reference.IsHtml)
                replacement = WebUtility.HtmlEncode(replacement);

            if (references.Count == 1)
                return string.Concat(content.AsSpan(0, reference.Start), replacement, content.AsSpan(reference.Start + reference.Length));

            length = checked(length - reference.Length + replacement.Length);
            references[count++] = reference with { Url = replacement };
        }

        if (count == 0)
            return content;

        return string.Create(length, (content, references, count), static (destination, state) =>
        {
            int position = 0;
            for (int i = 0; i < state.count; i++)
            {
                MarkdownImageReference reference = state.references[i];
                ReadOnlySpan<char> prefix = state.content.AsSpan(position, reference.Start - position);
                prefix.CopyTo(destination);
                reference.Url.AsSpan().CopyTo(destination[prefix.Length..]);
                destination = destination[(prefix.Length + reference.Url.Length)..];
                position = reference.Start + reference.Length;
            }

            state.content.AsSpan(position).CopyTo(destination);
        });
    }

    /// <summary>Finds image URL source spans without rewriting article formatting or code examples.</summary>
    public static List<MarkdownImageReference> GetMarkdownImageReferences(this string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        int first = content.AsSpan().IndexOfAny('!', '<');
        return first < 0 ? [] : ParseImageReferences(content, first) ?? [];
    }

    private static List<MarkdownImageReference>? ParseImageReferences(string content, int first)
    {
        ReadOnlySpan<char> tail = content.AsSpan(first);
        bool hasMarkdown = tail.Contains("![", StringComparison.Ordinal);
        bool hasHtml = tail.Contains('<');
        if (!hasMarkdown && !hasHtml)
            return null;

        MarkdownDocument document = Markdig.Markdown.Parse(content, ImagePipeline);
        var result = new List<MarkdownImageReference>();
        if (hasMarkdown)
            AddMarkdownImages(document, content, result);
        if (hasHtml)
            AddHtmlImages(document, content, result);

        for (int i = 1; i < result.Count; i++)
        {
            if (result[i].Start > result[i - 1].Start)
                continue;

            var seen = new HashSet<int>(result.Count);
            result.RemoveAll(reference => !seen.Add(reference.Start));
            break;
        }

        return result;
    }

    private static void AddMarkdownImages(MarkdownDocument document, string content, List<MarkdownImageReference> result)
    {
        foreach (LinkInline link in document.Descendants<LinkInline>())
        {
            if (!link.IsImage || string.IsNullOrWhiteSpace(link.Url))
                continue;

            SourceSpan span = link.Reference?.UrlSpan ?? link.UrlSpan;
            if (span.Start >= 0 && span.End > span.Start && content[span.Start] == '<' && content[span.End] == '>')
            {
                span.Start++;
                span.End--;
            }
            if (span.Start >= 0 && span.End >= span.Start)
                result.Add(new MarkdownImageReference(span.Start, span.Length, link.Url!, false));
        }
    }

    private static void AddHtmlImages(MarkdownDocument document, string content, List<MarkdownImageReference> result)
    {
        foreach (MarkdownObject node in document.Descendants())
        {
            if (node is not (HtmlBlock or HtmlInline))
                continue;

            ReadOnlySpan<char> html = content.AsSpan(node.Span.Start, node.Span.Length);
            foreach (ValueMatch tag in Tags.EnumerateMatches(html))
            {
                ReadOnlySpan<char> text = html.Slice(tag.Index, tag.Length);
                if (text.StartsWith("<!--", StringComparison.Ordinal))
                    continue;
                if (text.StartsWith("<source", StringComparison.OrdinalIgnoreCase) &&
                    html[..tag.Index].LastIndexOf("<picture", StringComparison.OrdinalIgnoreCase) <=
                    html[..tag.Index].LastIndexOf("</picture", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (ValueMatch attribute in Attributes.EnumerateMatches(text))
                {
                    ReadOnlySpan<char> pair = text.Slice(attribute.Index, attribute.Length);
                    int equals = pair.IndexOf('=');
                    ReadOnlySpan<char> name = pair[..equals].TrimEnd();
                    ReadOnlySpan<char> value = pair[(equals + 1)..].TrimStart();
                    int start = node.Span.Start + tag.Index + attribute.Index + pair.Length - value.Length;
                    if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
                    {
                        start++;
                        value = value[1..^1];
                    }

                    if (name.Equals("srcset", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (ValueMatch candidate in Candidates.EnumerateMatches(value))
                        {
                            ReadOnlySpan<char> part = value.Slice(candidate.Index, candidate.Length);
                            ReadOnlySpan<char> url = part.TrimStart(',').TrimStart();
                            int offset = candidate.Index + part.Length - url.Length;
                            int length = 0;
                            while (length < url.Length && !char.IsWhiteSpace(url[length]))
                                length++;
                            result.Add(new MarkdownImageReference(start + offset, length, WebUtility.HtmlDecode(url[..length].ToString()), true));
                        }
                    }
                    else if (name.Equals("src", StringComparison.OrdinalIgnoreCase) && !value.IsWhiteSpace())
                        result.Add(new MarkdownImageReference(start, value.Length, WebUtility.HtmlDecode(value.ToString()), true));
                }
            }
        }

        // In-order, non-repeated source spans need no deduplication.
    }
}
