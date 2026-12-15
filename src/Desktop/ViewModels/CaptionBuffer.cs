using Margin.Voice;

namespace Margin.Desktop.ViewModels;

// OpenAI sends incremental text, while Azure replaces a provisional utterance
// until it is final. Keep both views so switching modes never restarts capture.
internal sealed class CaptionBuffer
{
    private string committed = "";
    private string provisional = "";
    private string cue = "";
    private bool expired;

    internal string Transcript => (committed + provisional).TrimEnd();
    internal string Subtitle => expired ? "" : cue;

    internal void Update(CaptionUpdate value)
    {
        switch (value.Change)
        {
            case CaptionChange.Partial:
                provisional = value.Text;
                cue = provisional.Trim();
                break;
            case CaptionChange.Final:
                provisional = "";
                committed = Tail(committed + value.Text + "\n");
                cue = value.Text.Trim();
                break;
            case CaptionChange.Append:
                if (expired) Break();
                committed = Tail(committed + value.Text);
                cue = LatestSentence(Tail(cue + value.Text));
                break;
            default: return;
        }
        expired = false;
    }

    internal void Expire() => expired = true;

    internal void Break()
    {
        committed = Transcript;
        if (committed.Length > 0) committed = Tail(committed + "\n");
        provisional = "";
        cue = "";
    }

    internal void Clear()
    {
        committed = provisional = cue = "";
        expired = false;
    }

    private static string LatestSentence(string value)
    {
        // Keep spaces between deltas. A full stop alone must not erase the
        // current caption until the next sentence actually starts.
        int last = value.TrimEnd().Length - 1;
        for (int i = last - 1; i >= 0; i--)
        {
            if (value[i] is not ('.' or '!' or '?' or '؟' or '。' or '！' or '？' or '\n')) continue;
            int next = i + 1;
            while (next <= last && value[next] is '"' or '”' or '’' or ')' or '»') next++;
            if (next > last) continue;
            if (value[i] is '.' or '!' or '?' && !char.IsWhiteSpace(value[next])) continue;
            while (next <= last && char.IsWhiteSpace(value[next])) next++;
            if (next <= last) return value[next..];
        }
        return value.TrimStart();
    }

    private static string Tail(string value)
    {
        if (value.Length <= 800) return value;
        int start = value.Length - 600;
        int space = value.IndexOf(' ', start, Math.Min(60,value.Length-start));
        return value[(space >= 0 ? space + 1 : start + (char.IsLowSurrogate(value[start]) ? 1 : 0))..];
    }
}
