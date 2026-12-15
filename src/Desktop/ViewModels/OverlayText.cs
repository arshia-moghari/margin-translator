using System.Globalization;
using Margin.Contracts;

namespace Margin.Desktop.ViewModels;

public static class OverlayText
{
    public static bool IsRightToLeft(string tag)
    {
        try { return CultureInfo.GetCultureInfo(tag).TextInfo.IsRightToLeft; }
        catch (CultureNotFoundException) { return false; }
    }

    public static HoverMark? Normalize(string id, string text, HoverMark? mark)
    {
        if (mark is null || mark.SegmentId != id || text.Length == 0) return null;
        if (mark.WholeSentence || mark.TargetStart < 0 || mark.TargetLength <= 0 ||
            mark.TargetStart > text.Length - mark.TargetLength)
            return new(id, 0, text.Length, true);
        int end = mark.TargetStart + mark.TargetLength;
        if (char.IsLowSurrogate(text[mark.TargetStart]) || (end < text.Length && char.IsLowSurrogate(text[end])))
            return new(id, 0, text.Length, true);
        return mark;
    }
}
