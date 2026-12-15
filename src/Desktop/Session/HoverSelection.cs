using Margin.Contracts;

namespace Margin.Desktop.Session;

public static class HoverSelection
{
    public static HoverMark? Find(Viewport viewport, int x, int y) => Mark(WordAt(viewport, x, y));

    internal static (DisplaySegment Segment, int Index)? WordAt(Viewport viewport, int x, int y)
    {
        (DisplaySegment, int)? between = null;
        foreach (var segment in viewport.Segments)
        {
            for (int i = 0; i < segment.Words.Count; i++)
            {
                var box = segment.Words[i].Bounds;
                if (box.Contains(x, y)) return (segment, i);
                if (i == 0 || between is not null) continue;
                var previous = segment.Words[i - 1].Bounds;
                if (y < Math.Max(previous.Y, box.Y) || y >= Math.Min(previous.Bottom, box.Bottom)) continue;
                // OCR boxes end at the ink. Bridge only a normal inter-word space
                // between adjacent words on the same line, in either reading direction.
                bool forward = previous.X <= box.X;
                var left = forward ? previous : box;
                var right = forward ? box : previous;
                if (x >= left.Right && x < right.X && right.X - left.Right <= Math.Min(left.Height, right.Height))
                {
                    bool nearerLeft = x - left.Right < right.X - x;
                    between = (segment, nearerLeft == forward ? i - 1 : i);
                }
            }
        }
        return between;
    }

    internal static HoverMark? ForMode((DisplaySegment Segment, int Index)? hit, bool wordMode)
    {
        if (hit is not { } word || string.IsNullOrWhiteSpace(word.Segment.Translation)) return null;
        if (wordMode && Mark(hit) is { WholeSentence: false } narrow &&
            word.Segment.Links.Any(l => l.FirstWord == word.Index && l.WordCount == 1 &&
                l.TargetStart == narrow.TargetStart && l.TargetLength == narrow.TargetLength))
            return narrow;
        return new(word.Segment.Id, 0, word.Segment.Translation.Length, true);
    }

    internal static HoverMark? Mark((DisplaySegment Segment, int Index)? hit)
    {
        if (hit is not { } word || string.IsNullOrWhiteSpace(word.Segment.Translation)) return null;
        var (segment, i) = word;
        // Prefer the narrowest unambiguous mapping that contains this source word.
        var matches = segment.Links.Where(link =>
            link.FirstWord >= 0 && link.WordCount > 0 &&
            link.FirstWord <= i && i - link.FirstWord < link.WordCount &&
            link.WordCount <= segment.Words.Count - link.FirstWord &&
            link.TargetStart >= 0 && link.TargetLength > 0 &&
            link.TargetLength <= segment.Translation.Length - link.TargetStart)
            .OrderBy(link => link.WordCount).ToArray();
        if (matches.Length > 0)
        {
            var first = matches[0];
            if (matches.Where(m => m.WordCount == first.WordCount).All(m =>
                m.TargetStart == first.TargetStart && m.TargetLength == first.TargetLength))
                return new(segment.Id, first.TargetStart, first.TargetLength, false);
        }
        return new(segment.Id, 0, segment.Translation.Length, true);
    }
}
