using System.Text;

namespace AirPdf.Core.Printing;

/// <summary>
/// The pages a print job covers, as 1-based document page numbers in ascending order.
/// </summary>
/// <remarks>
/// Parsing lives here rather than in a dialog because two callers need exactly the same
/// rules: the page-range box and the tests that drive a job without a dialog. Duplicates
/// collapse and order is always document order, so "1-3,3" prints page 3 once instead of
/// twice. Out-of-range pages are an error rather than silently dropped: a print job that
/// quietly loses pages is worse than one that refuses to start.
/// </remarks>
public sealed class PrintPageRange
{
    private static readonly char[] Separators = [',', ';', ' ', '\t', '\r', '\n'];

    private readonly int[] _pages;

    private PrintPageRange(int[] pages) => _pages = pages;

    /// <summary>1-based page numbers, ascending, without duplicates.</summary>
    public IReadOnlyList<int> Pages => _pages;

    public int Count => _pages.Length;

    /// <summary>Every page of a document.</summary>
    public static PrintPageRange All(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
        return new PrintPageRange(Enumerable.Range(1, pageCount).ToArray());
    }

    /// <summary>A single page, for the common "print this page" path.</summary>
    public static PrintPageRange Single(int pageNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        return new PrintPageRange([pageNumber]);
    }

    /// <summary>
    /// Parses "1-3,7,9-" style input. An empty or blank string means every page, which is what
    /// the dialog shows when the reader has not narrowed the range.
    /// </summary>
    /// <exception cref="FormatException">The text is not a valid range for this document.</exception>
    public static PrintPageRange Parse(string? text, int pageCount)
    {
        if (!TryParse(text, pageCount, out var range, out var error))
        {
            throw new FormatException(error);
        }

        return range!;
    }

    public static bool TryParse(
        string? text,
        int pageCount,
        out PrintPageRange? range,
        out string? error)
    {
        range = null;
        error = null;

        if (pageCount <= 0)
        {
            error = "The document has no pages to print.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            range = All(pageCount);
            return true;
        }

        var pages = new SortedSet<int>();

        foreach (var raw in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            // Word processors and CJK input methods hand out en and em dashes for ranges.
            var token = raw.Trim().Replace('\u2013', '-').Replace('\u2014', '-');
            if (token.Length == 0)
            {
                continue;
            }

            var dash = token.IndexOf('-');
            if (dash < 0)
            {
                if (!TryParsePage(token, pageCount, out var page, out error))
                {
                    return false;
                }

                pages.Add(page);
                continue;
            }

            var fromText = token[..dash].Trim();
            var toText = token[(dash + 1)..].Trim();

            var from = 1;
            var to = pageCount;

            if (fromText.Length > 0 && !TryParsePage(fromText, pageCount, out from, out error))
            {
                return false;
            }

            if (toText.Length > 0 && !TryParsePage(toText, pageCount, out to, out error))
            {
                return false;
            }

            if (from > to)
            {
                error = $"Page range \"{token}\" runs backwards.";
                return false;
            }

            for (var page = from; page <= to; page++)
            {
                pages.Add(page);
            }
        }

        if (pages.Count == 0)
        {
            error = "No page numbers were given.";
            return false;
        }

        range = new PrintPageRange([.. pages]);
        return true;
    }

    /// <summary>Renders the range back to the compact form the dialog shows ("1-3,7").</summary>
    public override string ToString()
    {
        if (_pages.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        var start = _pages[0];
        var end = start;

        for (var index = 1; index < _pages.Length; index++)
        {
            var page = _pages[index];
            if (page == end + 1)
            {
                end = page;
                continue;
            }

            AppendRun(builder, start, end);
            start = end = page;
        }

        AppendRun(builder, start, end);
        return builder.ToString();
    }

    private static void AppendRun(StringBuilder builder, int start, int end)
    {
        if (builder.Length > 0)
        {
            builder.Append(',');
        }

        builder.Append(start);

        if (end != start)
        {
            builder.Append('-').Append(end);
        }
    }

    private static bool TryParsePage(string text, int pageCount, out int page, out string? error)
    {
        if (!int.TryParse(text, out page))
        {
            error = $"\"{text}\" is not a page number.";
            return false;
        }

        if (page < 1 || page > pageCount)
        {
            error = $"Page {page} is outside this document (1-{pageCount}).";
            return false;
        }

        error = null;
        return true;
    }
}
