using Margin.Contracts;

namespace Margin.Desktop.ViewModels;

// Each slot has a stable display ID, even when OCR assigns a fresh ID on a revisit.
internal sealed class OverlayHistory
{
    private readonly List<DisplaySegment> entries = [];
    private readonly List<(string Source, string Translation)> keys = [];
    private Dictionary<string, int> active = [];
    private Viewport? latest;

    internal IReadOnlyList<DisplaySegment> Merge(Viewport page, ref HoverMark? hover)
    {
        if (!ReferenceEquals(page, latest))
        {
            var next = new Dictionary<string, int>();
            foreach (var row in page.Segments)
                if (active.TryGetValue(row.Id, out int slot)) next[row.Id] = slot;
            var reserved = next.Values.ToHashSet();
            var previous = Enumerable.Range(0, entries.Count).Where(i => !reserved.Contains(i))
                .ToLookup(i => keys[i]);
            foreach (var row in page.Segments)
            {
                var key = (string.Join(" ", row.Words.Select(w => w.Text)), row.Translation);
                if (!next.TryGetValue(row.Id, out int slot))
                {
                    if (string.IsNullOrWhiteSpace(row.Translation)) continue;
                    slot = previous[key].FirstOrDefault(i => !reserved.Contains(i), -1);
                    if (slot < 0)
                    {
                        slot = entries.Count;
                        entries.Add(row);
                        keys.Add(key);
                    }
                    reserved.Add(slot);
                    next.Add(row.Id, slot);
                }
                keys[slot] = key;
                entries[slot] = row with { Id = entries[slot].Id, Words = [] };
            }
            active = next;
            latest = page;
        }
        if (hover is not null && active.TryGetValue(hover.SegmentId, out int match))
            hover = hover with { SegmentId = entries[match].Id };
        return entries;
    }
}
