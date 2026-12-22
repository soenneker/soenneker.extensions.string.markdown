using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Soenneker.Utils.PooledStringBuilders;

namespace Soenneker.Extensions.String.Markdown;

public static partial class MarkdownStringExtension
{
    private static readonly MarkdownPipeline ImagePipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().UsePreciseSourceLocation().Build();
    private static readonly Regex Tags = new("<!--.*?-->|<(?:img|source)\\b(?:[^>\"']|\"[^\"]*\"|'[^']*')*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Attributes = new("(?:[\\w:-]+)\\s*=\\s*(?:\"(?:[^\"]*)\"|'(?:[^']*)'|(?:[^\\s>]+))", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    [GeneratedRegex("(?:^|,)\\s*(?:[^\\s,]+)(?:\\s+[^,]+)?", RegexOptions.None, 1000)]
    private static partial Regex Candidates();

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
        if (first < 0 || first == content.Length - 1)
            return content;

        List<MarkdownImageReference>? references = ParseImageReferences(content, first, sort: true);
        if (references is null)
            return content;
        if (references.Count == 1)
        {
            MarkdownImageReference reference = references[0];
            string replacement = reference.Url.ResolveMarkdownImageUrl(replacements);
            if (replacement == reference.Url)
                return content;

            if (reference.IsHtml)
                replacement = WebUtility.HtmlEncode(replacement);

            return string.Concat(content.AsSpan(0, reference.Start), replacement, content.AsSpan(reference.Start + reference.Length));
        }

        if (references.Count == 0)
            return content;

        return ReplaceMultiple(content, replacements, references);
    }

    private static string ReplaceMultiple(string content, IReadOnlyDictionary<string, string> replacements, List<MarkdownImageReference> references)
    {
        var result = new PooledStringBuilder(stackalloc char[256]);
        int position = 0;
        try
        {
            foreach (MarkdownImageReference reference in references)
            {
                string replacement = reference.Url.ResolveMarkdownImageUrl(replacements);
                if (replacement == reference.Url)
                    continue;

                result.Append(content.AsSpan(position, reference.Start - position));
                result.Append(reference.IsHtml ? WebUtility.HtmlEncode(replacement) : replacement);
                position = reference.Start + reference.Length;
            }

            if (position == 0)
                return content;

            result.Append(content.AsSpan(position));
            return result.ToString();
        }
        finally
        {
            result.Dispose();
        }
    }

    /// <summary>Finds image URL source spans without rewriting article formatting or code examples.</summary>
    public static List<MarkdownImageReference> GetMarkdownImageReferences(this string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        int first = content.AsSpan().IndexOfAny('!', '<');
        return first < 0 || first == content.Length - 1 ? [] : ParseImageReferences(content, first) ?? [];
    }

    private static List<MarkdownImageReference>? ParseImageReferences(string content, int first, bool sort = false)
    {
        ReadOnlySpan<char> tail = content.AsSpan(first);
        bool hasMarkdown = tail.Contains("![", StringComparison.Ordinal);
        bool hasHtml = tail.Length >= 5 && MayContainImageTag(tail);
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

            RemoveDuplicateSpans(result);
            if (sort)
                result.Sort(static (left, right) => left.Start.CompareTo(right.Start));
            break;
        }

        return result;
    }

    private static void RemoveDuplicateSpans(List<MarkdownImageReference> references)
    {
        HashSet<int>? seen = references.Count > 12 ? new HashSet<int>(references.Count) : null;
        int kept = 0;
        for (int i = 0; i < references.Count; i++)
        {
            MarkdownImageReference reference = references[i];
            if (seen is null)
            {
                int j = 0;
                while (j < kept && references[j].Start != reference.Start) j++;
                if (j < kept) continue;
            }
            else if (!seen.Add(reference.Start))
                continue;
            references[kept++] = reference;
        }

        references.RemoveRange(kept, references.Count - kept);
    }

    private static bool MayContainImageTag(ReadOnlySpan<char> text)
    {
        // Keep non-ASCII initials for the culture-sensitive tag expression.
        while (text.Length >= 5)
        {
            int start = text.IndexOf('<');
            if (start < 0 || start > text.Length - 5)
                return false;

            text = text[(start + 1)..];
            if (!char.IsAscii(text[0]) || text.StartsWith("img", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("source", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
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
            if (html.StartsWith("<img ", StringComparison.Ordinal) && IsSingleImage(html))
            {
                AddAttributes(html, node.Span.Start, result);
                continue;
            }

            int pictureStart = 0;
            bool inPicture = false;
            foreach (ValueMatch tag in Tags.EnumerateMatches(html))
            {
                ReadOnlySpan<char> text = html.Slice(tag.Index, tag.Length);
                if (text.StartsWith("<!--", StringComparison.Ordinal))
                    continue;
                if (text.StartsWith("<source", StringComparison.OrdinalIgnoreCase))
                {
                    // Only inspect text since the preceding source in this HTML node.
                    ReadOnlySpan<char> preceding = html[pictureStart..tag.Index];
                    int open = preceding.LastIndexOf("<picture", StringComparison.OrdinalIgnoreCase);
                    int close = preceding.LastIndexOf("</picture", StringComparison.OrdinalIgnoreCase);
                    if (open >= 0 || close >= 0)
                        inPicture = open > close;
                    pictureStart = tag.Index;
                    if (!inPicture)
                        continue;
                }

                AddAttributes(text, node.Span.Start + tag.Index, result);
            }
        }
    }

    // Match the tag expression's quote boundaries before processing a standalone image.
    private static bool IsSingleImage(ReadOnlySpan<char> html)
    {
        if (html[^1] != '>') return false;
        ReadOnlySpan<char> attributes = html[5..^1];
        while (!attributes.IsEmpty)
        {
            int next = attributes.IndexOfAny('>', '"', '\'');
            if (next < 0) return true;
            char quote = attributes[next];
            if (quote == '>') return false;
            attributes = attributes[(next + 1)..];
            int end = attributes.IndexOf(quote);
            if (end < 0) return false;
            attributes = attributes[(end + 1)..];
        }
        return true;
    }

    private static void AddAttributes(ReadOnlySpan<char> text, int tagStart, List<MarkdownImageReference> result)
    {
        foreach (ValueMatch attribute in Attributes.EnumerateMatches(text))
        {
            ReadOnlySpan<char> pair = text.Slice(attribute.Index, attribute.Length);
            int equals = pair.IndexOf('=');
            ReadOnlySpan<char> name = pair[..equals].TrimEnd();
            ReadOnlySpan<char> value = pair[(equals + 1)..].TrimStart();
            int start = tagStart + attribute.Index + pair.Length - value.Length;
            if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
            {
                start++;
                value = value[1..^1];
            }

            if (name.Equals("srcset", StringComparison.OrdinalIgnoreCase))
            {
                foreach (ValueMatch candidate in Candidates().EnumerateMatches(value))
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
