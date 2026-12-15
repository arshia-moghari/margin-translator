using System.Text;
using Margin.Contracts;

namespace Margin.Translation;

internal sealed record Sentence(string Text, IReadOnlyList<WordBox> Words, string Tokens);
internal sealed record ContextKey(string Text, string Tokens, string Before, string After);
internal sealed record TranslationTask(string Id, Sentence Sentence, ContextKey Context, string? PreviousTranslation = null);
internal sealed record Translated(string Text, IReadOnlyList<PhraseLink> Links);

internal static class Sentences
{
    // Keep word ordinals tied to OCR boxes even in scripts that do not separate words with spaces.
    public static List<Sentence> Read(ScreenFrame frame)
    {
        var sentences = new List<Sentence>();
        var words = new List<WordBox>();
        var text = new StringBuilder();
        PixelRect? lastLine = null;
        bool missingStart = false;
        bool deferTail = false;
        foreach (var line in frame.Lines)
        {
            var usable = line.Words.Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToArray();
            if (usable.Length == 0) { Finish(); lastLine = null; missingStart = false; continue; }
            var first = usable[0].Bounds;
            int top = usable.Min(w => w.Bounds.Y), bottom = usable.Max(w => w.Bounds.Bottom);
            int height = bottom - top;
            bool adjacent = !line.StartsParagraph && lastLine is { } last && top >= last.Y &&
                top - last.Bottom <= Math.Max(5, Math.Max(height, last.Height) * 0.85) &&
                Math.Abs(first.X - last.X) <= Math.Max(20, last.Height * 2);
            int width = usable.Max(w => w.Bounds.Right) - first.X;
            // A wrapped line can start with a capitalized name. Comparable type
            // size and a long preceding line distinguish prose from a short heading.
            bool continuesProse = words.Count >= 5 && lastLine is { } previous &&
                previous.Width >= width && Math.Min(previous.Height, height) >= Math.Max(previous.Height, height) * 0.75;
            int pitch = adjacent && lastLine is { } prior ? top - prior.Y : 0;
            lastLine = new(first.X, top, width, height);
            if (frame.CaptureBounds is { } crop && (top <= crop.Y || bottom >= crop.Bottom))
            {
                // A horizontal cut can turn every glyph on the line into a plausible wrong word.
                if (adjacent) Discard(); else Finish();
                missingStart = true;
                continue;
            }
            // OCR sometimes keeps the closing quote but loses the period inside
            // it. Do not merge the next capitalized line into the quotation.
            char initial = usable[0].Text.TrimStart()[0];
            bool afterQuote = text.Length > 0 && text[^1] is '”' or '"' or '»' or '’' && char.IsUpper(initial);
            bool wraps = adjacent && !afterQuote && (continuesProse || char.IsLower(initial) ||
                (text.Length > 0 && text[^1] == ','));
            if (!wraps) { Finish(); missingStart = false; }
            int position = 0;
            int? previousRight = null;
            bool sawSentenceEnd = false;
            foreach (var box in usable)
            {
                string token = box.Text.Trim();
                if (previousRight is int right && box.Bounds.X - right > Math.Max(100, 6 * height)) Finish();
                previousRight = box.Bounds.Right;
                int start = line.Text.IndexOf(token, position, StringComparison.Ordinal);
                bool ends = EndsSentence(token);
                bool space = start != position || position == 0;
                if (start >= 0) position = start + token.Length;
                if (frame.CaptureBounds is { } bounds &&
                    (box.Bounds.X <= bounds.X + 1 || box.Bounds.Right >= bounds.Right - 1))
                {
                    Discard();
                    missingStart = true;
                    continue;
                }
                if (missingStart)
                {
                    if (ends) { missingStart = false; sawSentenceEnd = true; }
                    continue;
                }
                if (words.Count != 0 && space) text.Append(' ');
                text.Append(token);
                words.Add(box with { Text = token });
                if (ends) sawSentenceEnd = true;
                if (ends || words.Count >= 128) Finish();
            }
            // A full baseline of glyphs can fit while the next line is already
            // outside the crop. Wait for the rest of the sentence, not just for
            // the bottom half of the last word. Keep isolated labels/headings.
            deferTail = words.Count > 0 && frame.CaptureBounds is { } edge &&
                edge.Bottom - bottom < Math.Max(pitch, height * 3 / 2) &&
                (wraps || sawSentenceEnd || (width >= edge.Width * 0.75 &&
                    (words.Count >= 6 || (adjacent && text.Length >= 12))));
        }
        if (!deferTail) Finish();
        return sentences;

        void Finish()
        {
            if (words.Count == 0) return;
            var snapshot = Array.AsReadOnly(words.ToArray());
            sentences.Add(new Sentence(text.ToString(), snapshot, string.Join('\u001f', snapshot.Select(w => w.Text))));
            Discard();
        }
        void Discard() { words.Clear(); text.Clear(); }
    }

    internal static bool EndsSentence(string word)
    {
        var end = word.TrimEnd('"', '\'', '”', '»', ')', ']', '’');
        return end.Length > 0 && ".!?。！？؟…".Contains(end[^1]);
    }

    public static ContextKey Context(IReadOnlyList<Sentence> scene, int index)
    {
        string before = index == 0 ? "" : scene[index - 1].Text;
        string after = index + 1 == scene.Count ? "" : scene[index + 1].Text;
        if (before.Length > 240) before = before[^(char.IsLowSurrogate(before[^240]) ? 239 : 240)..];
        if (after.Length > 240) after = after[..(char.IsHighSurrogate(after[239]) ? 239 : 240)];
        return new(scene[index].Text, scene[index].Tokens, before, after);
    }
}
