using System;
using System.Collections.Generic;
using System.Linq;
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
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(url) && replacements.TryGetValue(url, out string? replacement) && replacement != url)
            url = replacement;
        return url;
    }

    /// <summary>Replaces only image source spans, preserving unrelated article text.</summary>
    public static string ReplaceMarkdownImageUrls(this string content, IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0) return content;

        foreach (MarkdownImageReference reference in content.GetMarkdownImageReferences().OrderByDescending(reference => reference.Start))
        {
            string replacement = reference.Url.ResolveMarkdownImageUrl(replacements);
            if (replacement == reference.Url) continue;
            content = content.Remove(reference.Start, reference.Length).Insert(reference.Start,
                reference.IsHtml ? WebUtility.HtmlEncode(replacement) : replacement);
        }
        return content;
    }

    /// <summary>Finds image URL source spans without rewriting article formatting or code examples.</summary>
    public static List<MarkdownImageReference> GetMarkdownImageReferences(this string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        MarkdownDocument document = Markdig.Markdown.Parse(content, ImagePipeline);
        var result = new List<MarkdownImageReference>();
        foreach (LinkInline link in document.Descendants<LinkInline>().Where(link => link.IsImage && !string.IsNullOrWhiteSpace(link.Url)))
        {
            SourceSpan span = link.Reference?.UrlSpan ?? link.UrlSpan;
            if (span.Start >= 0 && span.End > span.Start && content[span.Start] == '<' && content[span.End] == '>')
            {
                span.Start++;
                span.End--;
            }
            if (span.Start >= 0 && span.End >= span.Start)
                result.Add(new MarkdownImageReference(span.Start, span.Length, link.Url!, false));
        }
        foreach (MarkdownObject node in document.Descendants().Where(node => node is HtmlBlock or HtmlInline))
        {
            string html = content.Substring(node.Span.Start, node.Span.Length);
            foreach (Match tag in Tags.Matches(html))
            {
                if (tag.Value.StartsWith("<!--", StringComparison.Ordinal))
                    continue;
                if (tag.Value.StartsWith("<source", StringComparison.OrdinalIgnoreCase) &&
                    html.LastIndexOf("<picture", tag.Index, StringComparison.OrdinalIgnoreCase) <=
                    html.LastIndexOf("</picture", tag.Index, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Match attribute in Attributes.Matches(tag.Value))
                {
                    Group value = attribute.Groups["url"];
                    int start = node.Span.Start + tag.Index + value.Index;
                    if (attribute.Groups["name"].Value.Equals("srcset", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (Match candidate in Candidates.Matches(value.Value))
                        {
                            Group url = candidate.Groups["url"];
                            result.Add(new MarkdownImageReference(start + url.Index, url.Length, WebUtility.HtmlDecode(url.Value), true));
                        }
                    }
                    else if (attribute.Groups["name"].Value.Equals("src", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value.Value))
                        result.Add(new MarkdownImageReference(start, value.Length, WebUtility.HtmlDecode(value.Value), true));
                }
            }
        }
        return result.DistinctBy(reference => reference.Start).ToList();
    }
}
