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
}
