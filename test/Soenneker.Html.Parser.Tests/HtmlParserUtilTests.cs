using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Html.Parser.Abstract;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.Html.Parser.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class HtmlParserUtilTests : HostedUnitTest
{
    private readonly IHtmlParserUtil _util;

    public HtmlParserUtilTests(Host host) : base(host)
    {
        _util = Resolve<IHtmlParserUtil>(true);
    }

    [Test]
    public async ValueTask Anchors_keep_first_seen_order_and_case()
    {
        const string html = "<a href='/one'></a><a href='/one'></a><a href=' '></a>";
        List<string> single = await _util.GetAllAnchorsFromHtml(html);
        await Assert.That(single.Count).IsEqualTo(1);
        await Assert.That(single[0]).IsEqualTo("/one");

        List<string> multiple = await _util.GetAllAnchorsFromHtml(html + "<a href='/ONE'></a><a href='/one'></a>");
        await Assert.That(multiple.Count).IsEqualTo(2);
        await Assert.That(multiple[0]).IsEqualTo("/one");
        await Assert.That(multiple[1]).IsEqualTo("/ONE");
    }

    [Test]
    public async ValueTask Regex_extraction_keeps_first_seen_order_and_case()
    {
        const string first = "https://example.com/icon.png";
        const string second = "https://example.com/ICON.png";
        const string third = "http://example.com/icon.webp";
        List<string> urls = _util.GetAllImageUrlsViaRegexFromHtml($"{first} {first} {second} {third} {first} {second}");
        await Assert.That(urls.Count).IsEqualTo(3);
        await Assert.That(urls[0]).IsEqualTo(first);
        await Assert.That(urls[1]).IsEqualTo(second);
        await Assert.That(urls[2]).IsEqualTo(third);
        await Assert.That(_util.GetAllImageUrlsViaRegexFromHtml($"{first} {first}").Count).IsEqualTo(1);
        await Assert.That(_util.GetAllImageUrlsViaRegexFromHtml("no images").Count).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Image_extraction_resolves_relative_urls_and_ignores_non_http_schemes(CancellationToken cancellationToken)
    {
        const string html = """
            <img src="/images/logo.png">
            <img src="/images/logo.png">
            <img src="https://cdn.example.com/photo.webp">
            <img src="data:image/png;base64,abc">
            <img src="javascript:alert(1)">
            """;

        List<string> urls = await _util.GetAllUrlsFromImgTagsFromHtml(html, "https://example.com/products/", cancellationToken: cancellationToken);

        await Assert.That(urls).IsEquivalentTo([
            "https://example.com/images/logo.png",
            "https://cdn.example.com/photo.webp"
        ]);
    }

    [Test]
    public async ValueTask Regex_extraction_keeps_order_across_the_small_set_boundary()
    {
        for (int count = 4; count <= 5; count++)
        {
            var expected = new List<string>();
            for (int i = 0; i < count; i++)
                expected.Add($"https://example.com/{i}.png");

            string input = string.Join(" ", expected);
            List<string> actual = _util.GetAllImageUrlsViaRegexFromHtml($"{input} {input}");
            await Assert.That(actual.Count).IsEqualTo(count);
            for (int i = 0; i < count; i++)
                await Assert.That(actual[i]).IsEqualTo(expected[i]);
        }
    }

    [Test]
    public async ValueTask Extraction_recognizes_legacy_images_and_mixed_case_tags(CancellationToken cancellationToken)
    {
        const string html = "<IMAGE src='/legacy'><ImG src='/new'><A href='/link'>link</A>";
        var urls = await _util.GetAllUrlsFromImgTagsFromHtml(html, "https://example.com/", cancellationToken);
        await Assert.That(urls.Count).IsEqualTo(2);
        await Assert.That(urls[0]).IsEqualTo("https://example.com/legacy");
        await Assert.That(urls[1]).IsEqualTo("https://example.com/new");
        var links = await _util.GetAllAnchorsFromHtml(html, cancellationToken);
        await Assert.That(links[0]).IsEqualTo("/link");
        var missing = await _util.GetAllAnchorsFromHtml("<p>ordinary text</p>", cancellationToken);
        await Assert.That(missing.Count).IsEqualTo(0);
    }
}
