using Margin.Contracts;

namespace Margin.Capture;

internal static class PageLayout
{
    internal static ScreenFrame Frame(List<SourceLine> detected, PixelRect area)
    {
        var lines = detected.Where(l => l.Words.Count > 0).ToList();
        if (lines.Count >= 4) RemoveFolios(lines, area);
        var ordered = new List<SourceLine>(lines.Count);
        for (int i = 0; i < lines.Count;)
        {
            int split = Gutter(lines[i]);
            if (split < 0) { ordered.Add(lines[i++]); continue; }

            var parts = new List<(SourceLine Left, SourceLine Right)>();
            int columnX = lines[i].Words[split].Bounds.X;
            int previousY = lines[i].Words[0].Bounds.Y;
            for (int j = i; j < lines.Count; j++)
            {
                var line = lines[j];
                int gap = Gutter(line);
                if (gap < 0) break;
                var first = line.Words[0].Bounds;
                var right = line.Words[gap].Bounds;
                int tolerance = Math.Max(8, right.Height);
                if (Math.Abs(right.X - columnX) > tolerance || first.Y < previousY ||
                    first.Y - previousY > Math.Max(tolerance, first.Height) * 3) break;
                previousY = first.Y;
                parts.Add((Slice(line, 0, gap), Slice(line, gap, line.Words.Count - gap)));
            }
            // A single large space may be a label or an indented sentence. A
            // repeated, aligned gutter separates columns of text on the page.
            if (parts.Count < 2) { ordered.Add(lines[i++]); continue; }
            // Short entries with ample space before the gutter are typical
            // of vocabulary lists. Preserve each entry as its own translation.
            int columnWidth = columnX - parts[0].Left.Words[0].Bounds.X;
            bool list = parts.Count(p => p.Left.Words.Count <= 4 && p.Right.Words.Count <= 4 &&
                columnX - p.Left.Words[^1].Bounds.Right > columnWidth / 4) * 2 > parts.Count;
            ordered.AddRange(parts.Select((p, index) => p.Left with { StartsParagraph = list || index == 0 }));
            ordered.AddRange(parts.Select((p, index) => p.Right with { StartsParagraph = list || index == 0 }));
            i += parts.Count;
        }
        return new(ordered.ToArray()) { CaptureBounds = area };
    }

    private static int Gutter(SourceLine line)
    {
        int split = -1, widest = 0;
        for (int i = 1; i < line.Words.Count; i++)
        {
            var left = line.Words[i - 1].Bounds;
            var right = line.Words[i].Bounds;
            int gap = right.X - left.Right;
            if (gap <= widest || gap < Math.Max(14, 2 * right.Height)) continue;
            widest = gap;
            split = i;
        }
        return split;
    }

    private static SourceLine Slice(SourceLine line, int start, int count)
    {
        var words = line.Words.Skip(start).Take(count).ToArray();
        // Keep the recognizer's spacing for languages without inter-word spaces.
        int offset = 0, from = 0;
        for (int i = 0; i < start + count; i++)
        {
            string token = line.Words[i].Text;
            int found = line.Text.IndexOf(token, offset, StringComparison.Ordinal);
            if (found < 0) return new(string.Join(" ", words.Select(w => w.Text)), words);
            if (i == start) from = found;
            offset = found + token.Length;
        }
        return new(line.Text[from..offset], words);
    }

    private static void RemoveFolios(List<SourceLine> lines, PixelRect area)
    {
        // Scanned pages can have a substantial empty scanner bed below the book.
        // Locate the bottom text geometrically and require blank space above it.
        static bool PageNumber(string s) => s.Length is >= 1 and <= 4 && s.All(char.IsDigit);
        var geometry = lines.Select(line => (line, top: line.Words.Min(w => w.Bounds.Y),
            bottom: line.Words.Max(w => w.Bounds.Bottom))).ToArray();
        var heights = lines.SelectMany(l => l.Words).Select(w => w.Bounds.Height).Order().ToArray();
        foreach (var (line, top, bottom) in geometry)
        {
            if (!PageNumber(line.Words[0].Text) && !PageNumber(line.Words[^1].Text)) continue;
            if (line.Text.Any(char.IsLower) || line.Words.Count > 12) continue;
            int height = bottom - top;
            if (height > Math.Max(16, area.Height / 50)) continue;
            var footer = line.Words.Select(w => w.Bounds.Height).Order().ToArray();
            if (line.Words.Count > 1 && footer[footer.Length / 2] > heights[heights.Length / 2] * 0.9) continue;
            var other = geometry.Where(g => !ReferenceEquals(line,g.line)).ToArray();
            if (other.Any(g => g.top < bottom && g.bottom > top)) continue;
            int above = other.Where(g => g.bottom <= top).Select(g => g.bottom).DefaultIfEmpty(int.MinValue).Max();
            int below = other.Where(g => g.top >= bottom).Select(g => g.top).DefaultIfEmpty(int.MaxValue).Min();
            if (above != int.MinValue && top - above < Math.Max(20,2*height)) continue;
            // A scroll can put the running footer between pages, or at the very
            // top. Require the large inter-page gap and small print in that case.
            if (below != int.MaxValue)
            {
                if (line.Words.Count < 2 || footer[footer.Length / 2] >= heights[heights.Length / 2] ||
                    below-bottom < Math.Max(40,4*height)) continue;
            }
            else if (top < area.Y + area.Height * 0.7 || above == int.MinValue) continue;
            lines.Remove(line);
        }
    }
}
