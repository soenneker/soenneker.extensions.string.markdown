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
    private static readonly Regex Attributes = new("(?<name>[\\w:-]+)\\s*=\\s*(?:\"(?<url>[^\"]*)\"|'(?<url>[^']*)'|(?<url>[^\\s>]+))", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Candidates = new("(?:^|,)\\s*(?<url>[^\\s,]+)(?:\\s+[^,]+)?", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>Resolves image URL replacement chains, guarding self mappings and cycles.</summary>
    public static string ResolveMarkdownImageUrl(this string url, IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(replacements);
        if (!replacements.TryGetValue(url, out string? next) || next == url)
            return url;

        if (!replacements.TryGetValue(next, out string? replacement) || replacement == next)
            return next;

        var visited = new HashSet<string>(StringComparer.Ordinal) { url, next };
        url = replacement;
        while (visited.Add(url) && replacements.TryGetValue(url, out replacement) && replacement != url)
            url = replacement;

        return url;
    }

    /// <summary>Replaces only image source spans, preserving unrelated article text.</summary>
    public static string ReplaceMarkdownImageUrls(this string content, IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0 || content.AsSpan().IndexOfAny('!', '<') < 0)
            return content;

        List<MarkdownImageReference> references = ParseImageReferences(content);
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
        return content.AsSpan().IndexOfAny('!', '<') < 0 ? [] : ParseImageReferences(content);
    }

    private static List<MarkdownImageReference> ParseImageReferences(string content)
    {
        MarkdownDocument document = Markdig.Markdown.Parse(content, ImagePipeline);
        var result = new List<MarkdownImageReference>();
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
        foreach (MarkdownObject node in document.Descendants())
        {
            if (node is not (HtmlBlock or HtmlInline))
                continue;

            string html = content.Substring(node.Span.Start, node.Span.Length);
            foreach (Match tag in Tags.Matches(html))
            {
                if (tag.ValueSpan.StartsWith("<!--", StringComparison.Ordinal))
                    continue;
                if (tag.ValueSpan.StartsWith("<source", StringComparison.OrdinalIgnoreCase) &&
                    html.LastIndexOf("<picture", tag.Index, StringComparison.OrdinalIgnoreCase) <=
                    html.LastIndexOf("</picture", tag.Index, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Match attribute in Attributes.Matches(tag.Value))
                {
                    Group value = attribute.Groups["url"];
                    int start = node.Span.Start + tag.Index + value.Index;
                    if (attribute.Groups["name"].ValueSpan.Equals("srcset", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (Match candidate in Candidates.Matches(value.Value))
                        {
                            Group url = candidate.Groups["url"];
                            result.Add(new MarkdownImageReference(start + url.Index, url.Length, WebUtility.HtmlDecode(url.Value), true));
                        }
                    }
                    else if (attribute.Groups["name"].ValueSpan.Equals("src", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value.Value))
                        result.Add(new MarkdownImageReference(start, value.Length, WebUtility.HtmlDecode(value.Value), true));
                }
            }
        }
        if (result.Count > 1)
        {
            var seen = new HashSet<int>(result.Count);
            result.RemoveAll(reference => !seen.Add(reference.Start));
        }

        return result;
    }
}
