using System.Collections.Generic;
using System.Linq;


namespace Soenneker.Extensions.String.Markdown.Tests;

public sealed class MarkdownImageReferenceTests
{
    [Test]
    public async System.Threading.Tasks.Task FindsOriginalUrlSpansAndIgnoresCodeAndOrdinaryLinks()
    {
        const string source = "![A](a_(1).png \"title\")\n![B][photo]\n![C][photo]\n\n[photo]: <b.png>\n\n[link](a.png) `![x](code)`\n\n```html\n<img src='code'>\n```";
        var references = source.GetMarkdownImageReferences();
        await Assert.That(references.Select(r => r.Url).ToArray()).IsEquivalentTo(new[] { "a_(1).png", "b.png" });
        foreach (var reference in references)
            await Assert.That(source.Substring(reference.Start, reference.Length)).IsEqualTo(reference.Url);
    }

    [Test]
    public async System.Threading.Tasks.Task ReplacesOnlyImageUrlsAndEncodesHtmlAttributes()
    {
        const string source = "<picture>\n<source srcset='a.png 1x, b.png 2x'>\n<img alt='src=a.png' src='b.png'>\n</picture>\n\n<!-- <img src='a.png'> -->\n\n![x][id]\n\n[id]: <a.png>\n\n[link](a.png)";
        const string expected = "<picture>\n<source srcset='c?x=1&amp;y=2 1x, c?x=1&amp;y=2 2x'>\n<img alt='src=a.png' src='c?x=1&amp;y=2'>\n</picture>\n\n<!-- <img src='a.png'> -->\n\n![x][id]\n\n[id]: <c?x=1&y=2>\n\n[link](a.png)";
        var replacements = new Dictionary<string, string> { ["a.png"] = "b.png", ["b.png"] = "c?x=1&y=2" };
        await Assert.That(source.ReplaceMarkdownImageUrls(replacements)).IsEqualTo(expected);
    }

    [Test]
    public async System.Threading.Tasks.Task StopsAtFirstRepeatedUrl()
    {
        var replacements = new Dictionary<string, string> { ["a"] = "b", ["b"] = "a", ["c"] = "c" };
        await Assert.That("a".ResolveMarkdownImageUrl(replacements)).IsEqualTo("a");
        await Assert.That("c".ResolveMarkdownImageUrl(replacements)).IsEqualTo("c");
    }

    [Test]
    public async System.Threading.Tasks.Task StopsAtFirstRepeatedUrlAfterAnInitialRedirect()
    {
        var replacements = new Dictionary<string, string> { ["a"] = "b", ["b"] = "c", ["c"] = "d", ["d"] = "b" };
        await Assert.That("a".ResolveMarkdownImageUrl(replacements)).IsEqualTo("b");
    }

    [Test]
    public async System.Threading.Tasks.Task Punctuation_and_single_image_syntaxes_keep_original_offsets()
    {
        var map = new Dictionary<string, string> { ["a"] = "b", ["b"] = "c", ["c"] = "d" };
        const string plain = "Hello! No images!";
        await Assert.That(plain.ReplaceMarkdownImageUrls(map)).IsEqualTo(plain);
        await Assert.That(plain.GetMarkdownImageReferences().Count).IsEqualTo(0);
        await Assert.That("Wow! ![item](a)".ReplaceMarkdownImageUrls(map)).IsEqualTo("Wow! ![item](d)");
        await Assert.That("<IMG src='a'>".ReplaceMarkdownImageUrls(map)).IsEqualTo("<IMG src='d'>");

        map["c"] = "b";
        await Assert.That("a".ResolveMarkdownImageUrl(map)).IsEqualTo("b");
        map["c"] = "d";
        map["d"] = "a";
        await Assert.That("a".ResolveMarkdownImageUrl(map)).IsEqualTo("a");
    }

    [Test]
    public async System.Threading.Tasks.Task Picture_sources_follow_the_latest_open_or_close_in_the_block()
    {
        const string content = "<div>\n<picture><source src='a'><source src='b'></picture>" +
                               "<source src='skip'><picture><source srcset='c 1x, d 2x'></picture></div>";
        var urls = content.GetMarkdownImageReferences().Select(r => r.Url).ToArray();
        await Assert.That(urls).IsEquivalentTo(new[] { "a", "b", "c", "d" });
    }

    [Test]
    public async System.Threading.Tasks.Task Mixed_sources_keep_discovery_order_and_replace_in_document_order()
    {
        const string content = "<img src='a'> ![alt](b) ![alt](c)";
        var references = content.GetMarkdownImageReferences();
        await Assert.That(references.Select(r => r.Url).ToArray()).IsEquivalentTo(new[] { "b", "c", "a" });
        var map = new Dictionary<string, string> { ["a"] = "x&y", ["b"] = "z&w" };
        await Assert.That(content.ReplaceMarkdownImageUrls(map)).IsEqualTo("<img src='x&amp;y'> ![alt](z&w) ![alt](c)");
    }

    [Test]
    public async System.Threading.Tasks.Task Standalone_image_handles_quoted_angle_brackets_and_adjacent_images()
    {
        const string image = "<img alt='x>y' src='a'>";
        var map = new Dictionary<string, string> { ["a"] = "b" };
        await Assert.That(image.ReplaceMarkdownImageUrls(map)).IsEqualTo("<img alt='x>y' src='b'>");
        await Assert.That((image + image).GetMarkdownImageReferences().Count).IsEqualTo(2);
    }
}
