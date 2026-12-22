using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Soenneker.AngleSharp.Parser.Abstract;
using Soenneker.Extensions.String;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.Html.Client.Abstract;
using Soenneker.Html.Parser.Abstract;
using Soenneker.Html.Parser.Utils;

namespace Soenneker.Html.Parser;

/// <inheritdoc cref="IHtmlParserUtil" />
public sealed class HtmlParserUtil : IHtmlParserUtil
{
    private readonly IHtmlClient _htmlClient;
    private readonly IAngleSharpParser _angleSharpParser;

    public HtmlParserUtil(IHtmlClient htmlClient, IAngleSharpParser angleSharpParser)
    {
        _htmlClient = htmlClient;
        _angleSharpParser = angleSharpParser;
    }

    public async ValueTask<List<string>> GetAllAnchors(string uri, CancellationToken cancellationToken = default)
    {
        IDocument document = await DownloadAndParse(uri, cancellationToken)
            .NoSync();

        return GetAllAnchorsFromDocument(document);
    }

    public async ValueTask<List<string>> GetAllAnchorsFromHtml(string content, CancellationToken cancellationToken = default)
    {
        if (content.IsNullOrEmpty())
            return [];

        IDocument document = await Parse(content, cancellationToken)
            .NoSync();

        return GetAllAnchorsFromDocument(document);
    }

    public async ValueTask<List<string>> GetAllImageUrlsViaRegex(string uri, CancellationToken cancellationToken = default)
    {
        string content = await DownloadHtml(uri, cancellationToken)
            .NoSync();

        return GetAllImageUrlsViaRegexFromHtml(content);
    }

    public List<string> GetAllImageUrlsViaRegexFromHtml(string content)
    {
        if (content.IsNullOrEmpty())
            return [];

        Regex regex = UrlExtractor.ImageUrlRegex();
        var matches = regex.EnumerateMatches(content);
        if (!matches.MoveNext())
            return [];

        ValueMatch first = matches.Current;
        // Compare slices directly until a fifth distinct URL warrants a hash table.
        Span<(int Start, int Length)> small = stackalloc (int, int)[4];
        small[0] = (first.Index, first.Length);
        int count = 1;
        while (matches.MoveNext())
        {
            ValueMatch match = matches.Current;
            ReadOnlySpan<char> url = content.AsSpan(match.Index, match.Length);
            int i = 0;
            while (i < count && !url.SequenceEqual(content.AsSpan(small[i].Start, small[i].Length)))
                i++;

            if (i < count)
                continue;

            if (count < small.Length)
            {
                small[count++] = (match.Index, match.Length);
                continue;
            }

            var unique = new HashSet<string>(7, StringComparer.Ordinal);
            var lookup = unique.GetAlternateLookup<ReadOnlySpan<char>>();
            foreach ((int start, int length) in small)
                lookup.Add(content.AsSpan(start, length));
            lookup.Add(url);
            while (matches.MoveNext())
            {
                match = matches.Current;
                lookup.Add(content.AsSpan(match.Index, match.Length));
            }

            return [.. unique];
        }

        var result = new List<string>(count);
        for (int i = 0; i < count; i++)
            result.Add(content.Substring(small[i].Start, small[i].Length));
        return result;
    }

    public async ValueTask<List<string>> GetAllUrlsFromImgTags(string uri, CancellationToken cancellationToken = default)
    {
        IDocument document = await DownloadAndParse(uri, cancellationToken)
            .NoSync();

        return GetAllUrlsFromImgTagsFromDocument(document, uri);
    }

    public async ValueTask<List<string>> GetAllUrlsFromImgTagsFromHtml(string content, string baseUriString, CancellationToken cancellationToken = default)
    {
        if (content.IsNullOrEmpty())
            return [];

        IDocument document = await Parse(content, cancellationToken)
            .NoSync();

        return GetAllUrlsFromImgTagsFromDocument(document, baseUriString);
    }

    public async ValueTask<(List<string> Anchors, List<string> ImageUrls)> GetAnchorsAndImageUrls(string uri, CancellationToken cancellationToken = default)
    {
        IDocument document = await DownloadAndParse(uri, cancellationToken)
            .NoSync();

        return (GetAllAnchorsFromDocument(document), GetAllUrlsFromImgTagsFromDocument(document, uri));
    }

    private static List<string> GetAllAnchorsFromDocument(IDocument document)
    {
        string? first = null;
        HashSet<string>? unique = null;

        foreach (IElement anchor in document.QuerySelectorAll("a[href]"))
        {
            string? href = anchor.GetAttribute("href");

            if (!href.IsNullOrWhiteSpace())
                AddUnique(ref first, ref unique, href);
        }

        return unique is not null ? [.. unique] : first is null ? [] : [first];
    }

    private static List<string> GetAllUrlsFromImgTagsFromDocument(IDocument document, string baseUriString)
    {
        if (baseUriString.IsNullOrWhiteSpace())
            return [];

        if (!Uri.TryCreate(baseUriString, UriKind.Absolute, out Uri? baseUri))
            return [];

        string? first = null;
        HashSet<string>? unique = null;

        string? previousSource = null;
        foreach (IElement image in document.QuerySelectorAll("img[src]"))
        {
            string? src = image.GetAttribute("src");

            if (src.IsNullOrEmpty() || src == previousSource)
                continue;

            previousSource = src;
            if (Uri.TryCreate(baseUri, src, out Uri? resolvedUri) && IsHttpUri(resolvedUri))
                AddUnique(ref first, ref unique, resolvedUri.ToString());
        }

        return unique is not null ? [.. unique] : first is null ? [] : [first];
    }

    private static void AddUnique(ref string? first, ref HashSet<string>? unique, string value)
    {
        if (unique is not null)
            unique.Add(value);
        else if (first is null)
            first = value;
        else if (first != value)
            unique = new HashSet<string>(StringComparer.Ordinal) { first, value };
    }

    private static bool IsHttpUri(Uri uri) => uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    public async ValueTask<IDocument> DownloadAndParse(string uri, CancellationToken cancellationToken = default)
    {
        string html = await DownloadHtml(uri, cancellationToken)
            .NoSync();

        return await Parse(html, cancellationToken)
            .NoSync();
    }

    public async ValueTask<IDocument> Parse(string html, CancellationToken cancellationToken = default)
    {
        HtmlParser parser = await _angleSharpParser.Get(cancellationToken)
                                                   .NoSync();

        return await parser.ParseDocumentAsync(html, cancellationToken);
    }

    public async ValueTask<string> DownloadHtml(string uri, CancellationToken cancellationToken = default)
    {
        HttpClient client = await _htmlClient.Get(cancellationToken)
                                             .NoSync();

        return await client.GetStringAsync(uri, cancellationToken)
                           .NoSync();
    }
}
