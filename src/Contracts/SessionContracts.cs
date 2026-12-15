namespace Margin.Contracts;

// All rectangles are in physical virtual-desktop pixels, including negative monitor origins.
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;
    public bool Intersects(PixelRect other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
}

public sealed record LanguageOption(string Tag, string Name)
{
    public override string ToString() => Name;
}

public sealed record SessionOptions(LanguageOption Source, LanguageOption Target, PixelRect Input, PixelRect Output)
{
    public TranslationModel Model { get; init; } = TranslationModel.Hydrogen;
    public string AzureRegion { get; init; } = "";
}
public sealed record WordBox(string Text, PixelRect Bounds);
public sealed record SourceLine(string Text, IReadOnlyList<WordBox> Words)
{
    public bool StartsParagraph { get; init; }
}
public sealed record ScreenFrame(IReadOnlyList<SourceLine> Lines)
{
    public PixelRect? CaptureBounds { get; init; }
    public bool IsLeadingBand { get; init; }
    public bool IsSettled { get; init; }
}
public sealed record PhraseLink(int FirstWord, int WordCount, int TargetStart, int TargetLength);
public sealed record DisplaySegment(string Id, IReadOnlyList<WordBox> Words, string Translation, IReadOnlyList<PhraseLink> Links);
public sealed record Viewport(IReadOnlyList<DisplaySegment> Segments)
{
    public string Status { get; init; } = "";
}
public sealed record HoverMark(string SegmentId, int TargetStart, int TargetLength, bool WholeSentence);
public interface IScreenReader
{
    IReadOnlyList<LanguageOption> GetSourceLanguages();
    IAsyncEnumerable<ScreenFrame> ReadAsync(PixelRect input, string sourceTag, CancellationToken cancellationToken);
}
public interface ILiveTranslation : IDisposable
{
    // Events may occur on a worker thread. Changed snapshots are immutable.
    event Action<Viewport>? Changed;
    event Action<string>? Error;
    void Submit(ScreenFrame frame);
}
