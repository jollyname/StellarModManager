using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace StellarModManager.Models;

internal sealed partial record LocalizedMarkdown(string Default, Dictionary<string, string> Translations)
{
    private const string Divider = "--- lang:";

    [GeneratedRegex(@"\A[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*\z", RegexOptions.NonBacktracking)]
    private static partial Regex LanguageTag();

    internal static LocalizedMarkdown? Parse(string? source)
    {
        if (source is null || !source.Contains(Divider, StringComparison.Ordinal))
            return null;

        var translations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? defaultBody = null;
        string? language = null;
        var bodyStart = 0;
        var fence = '\0';
        var fenceLength = 0;

        for (var lineStart = 0; lineStart < source.Length;)
        {
            var lineEnd = source.AsSpan(lineStart).IndexOfAny('\r', '\n');
            lineEnd = lineEnd < 0 ? source.Length : lineStart + lineEnd;
            var nextLine = Math.Min(lineEnd + 1, source.Length);
            if (nextLine < source.Length && source[lineEnd] == '\r' && source[nextLine] == '\n')
                nextLine++;

            var line = source.AsSpan(lineStart, lineEnd - lineStart);
            if (fence == '\0' && line.StartsWith(Divider, StringComparison.Ordinal))
            {
                var tag = line[Divider.Length..].TrimEnd(" \t");
                if (!LanguageTag().IsMatch(tag))
                    return null;

                var body = source.AsSpan(bodyStart, lineStart - bodyStart).Trim("\r\n");
                if (body.IsWhiteSpace())
                    return null;

                if (language is null)
                    defaultBody = body.ToString();
                else if (!translations.TryAdd(language, body.ToString()))
                    return null;

                language = tag.ToString().ToLowerInvariant();
                bodyStart = nextLine;
            }
            else
            {
                ReadFence(line, ref fence, ref fenceLength);
            }

            lineStart = nextLine;
        }

        if (language is null)
            return null;

        var lastBody = source.AsSpan(bodyStart).Trim("\r\n");
        if (lastBody.IsWhiteSpace() || !translations.TryAdd(language, lastBody.ToString()))
            return null;

        return new LocalizedMarkdown(defaultBody!, translations);
    }

    private static void ReadFence(ReadOnlySpan<char> line, ref char fence, ref int fenceLength)
    {
        var trimmed = line.TrimStart(' ');
        if (line.Length - trimmed.Length > 3 || trimmed.IsEmpty || trimmed[0] is not ('`' or '~'))
            return;

        var marker = trimmed[0];
        var remainder = trimmed.TrimStart(marker);
        var length = trimmed.Length - remainder.Length;
        if (fence == '\0' && length >= 3 && (marker == '~' || !remainder.Contains('`')))
        {
            fence = marker;
            fenceLength = length;
        }
        else if (fence == marker && length >= fenceLength && remainder.Trim(" \t").IsEmpty)
        {
            fence = '\0';
            fenceLength = 0;
        }
    }

    internal string Select(string language)
    {
        var tag = language.ToLowerInvariant();
        while (tag.Length > 0)
        {
            if (Translations.TryGetValue(tag, out var body))
                return body;

            var separator = tag.LastIndexOf('-');
            if (separator == -1)
                break;
            tag = tag[..separator];
        }

        return Default;
    }
}
