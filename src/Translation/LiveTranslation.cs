using System.Text.Json;
using Margin.Contracts;

namespace Margin.Translation;

public sealed class LiveTranslation : ILiveTranslation
{
    sealed class Row(string id, Sentence sentence, ContextKey context)
    {
        public readonly string Id = id;
        public Sentence Sentence = sentence;
        public ContextKey Context = context;
        public ContextKey RequestKey = context;
        public bool Confirmed;
        public string? Failure;
        public bool RetriedMissingResult;
        public int BusyResponses;
        public Translated? Result;
        public Translated? Preview;
    }

    sealed class Batch(TranslationTask[] tasks)
    {
        public readonly TranslationTask[] Tasks = tasks;
        public readonly Dictionary<string, Translated> Received = [];
        public readonly CancellationTokenSource Cancellation = new(TimeSpan.FromSeconds(100));
    }

    readonly object gate = new();
    readonly TranslationTextClient provider;
    readonly TranslationTextClient wordProvider;
    readonly bool contextualLookup;
    public string ModelName => provider.ModelName;
    readonly Dictionary<ContextKey, Translated> cache = [];
    readonly Queue<ContextKey> cacheOrder = [];
    List<Row> visible = [];
    Batch? active;
    long nextId;
    string? nextLocalSentence;
    int batchLimit = 16;
    bool disposed;
    string? stopReason;
    readonly TimeProvider clock;
    DateTimeOffset retryAt;
    string? retryNotice;
    public event Action<Viewport>? Changed;
    public event Action<string>? Error;

    public LiveTranslation(HttpClient http, string key, string sourceTag, string targetTag)
        : this(http, key, sourceTag, targetTag, TimeProvider.System) { }

    public LiveTranslation(HttpClient http, string key, string sourceTag, string targetTag, TimeProvider clock, TranslationModel? model = null, string azureRegion = "")
    {
        ArgumentNullException.ThrowIfNull(http);
        if (model?.Provider != ApiProvider.Ollama) ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTag);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTag);
        this.clock = clock;
        provider = new(http, key, sourceTag, targetTag, model, azureRegion);
        wordProvider = new(http, key, sourceTag, targetTag, model, azureRegion, wordLookup: true);
        contextualLookup = model?.Provider != ApiProvider.Azure;
        if (model?.Provider is ApiProvider.Azure or ApiProvider.DeepL) batchLimit = 2;
        if (provider.UsesResponses) batchLimit = model == TranslationModel.Terra ? 12 : 6;
    }

    public async Task<(string Meaning, int Offset)?> LookupWordAsync(DisplaySegment row, int index, CancellationToken token)
    {
        if ((uint)index >= (uint)row.Words.Count) return null;
        var word = row.Words[index];
        if (!word.Text.Any(char.IsLetterOrDigit)) return null;
        string source = string.Join(" ", row.Words.Select((w,i) => i == index ? $"⟦{w.Text}⟧" : w.Text));
        var task = new TranslationTask("word", new(word.Text, [word], word.Text),
            new(word.Text, word.Text, source, row.Translation));
        var result = await wordProvider.Translate([task], (_,_) => {}, token).ConfigureAwait(false);
        if (!result.TryGetValue("word", out var value)) return null;
        string meaning = value.Text.Trim();
        if (meaning.Length is 0 or > 240) return null;
        var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(row.Translation).Append(row.Translation.Length).ToHashSet();
        int offset = contextualLookup ? TranslationTextClient.TargetOffset(row.Translation, meaning, boundaries) : -1;
        return (meaning, offset);
    }

    public void Submit(ScreenFrame frame) => Submit(frame, CancellationToken.None);

    public void Submit(ScreenFrame frame, CancellationToken captureToken)
    {
        var sentences = Sentences.Read(frame);
        if (frame.IsLeadingBand)
        {
            int lastComplete = sentences.FindLastIndex(s => Sentences.EndsSentence(s.Text));
            if (lastComplete < 0) return;
            sentences.RemoveRange(lastComplete + 1, sentences.Count - lastComplete - 1);
        }
        lock (gate)
        {
            if (disposed || captureToken.IsCancellationRequested) return;
            if (frame.CaptureBounds is { } crop && sentences.Count > 1)
            {
                if (IsClippedRepeat(sentences[0], sentences[1].Text, crop, leading: true)) sentences.RemoveAt(0);
                if (sentences.Count > 1 && IsClippedRepeat(sentences[^1], sentences[^2].Text, crop, leading: false)) sentences.RemoveAt(sentences.Count - 1);
            }
            var old = visible;
            var next = new List<Row>(sentences.Count);
            var used = new HashSet<Row>();
            bool dirty = old.Count != sentences.Count;
            string? firstNewThought = null;
            for (int i = 0; i < sentences.Count; i++)
            {
                var sentence = sentences[i];
                var context = Sentences.Context(sentences, i);
                var row = Match(old, used, sentence, context, i);
                if (row is null)
                {
                    row = new($"s{++nextId}", sentence, context) { Confirmed = provider.IsLocal || frame.IsSettled };
                    if (cache.TryGetValue(context, out var saved)) row.Result = saved;
                    else if (provider.IsLocal && !sentence.Text.Any(char.IsLetter)) row.Result = new(sentence.Text, []);
                    else if (provider.IsLocal && Sentences.EndsSentence(sentence.Text)) firstNewThought ??= row.Id;
                    dirty = true;
                }
                else
                {
                    used.Add(row);
                    dirty |= i >= old.Count || old[i] != row || !row.Sentence.Words.SequenceEqual(sentence.Words);
                    row.Confirmed = true;
                    if (row.Result is null && (active is null || !active.Tasks.Any(t => t.Context == row.RequestKey)))
                        row.RequestKey = context;
                    row.Sentence = sentence;
                    row.Context = context;
                    if (row.Result is { } retained) Remember(context, retained);
                }
                next.Add(row);
            }
            visible = next;
            if (firstNewThought is not null && !used.Any(r => r.Result is null))
                nextLocalSentence = firstNewThought;
            if (active is { } running && ShouldReplaceBatch(running, next)) CancelBatch(running);
            if (dirty) Publish();
            StartWork();
        }
    }

    public void CancelPending()
    {
        lock (gate)
        {
            if (active is { } running) CancelBatch(running);
        }
    }

    // Keep completed segments so resuming only requests unfinished or new text.
    private void CancelBatch(Batch running)
    {
        foreach (var task in running.Tasks)
        {
            running.Received.TryGetValue(task.Id, out var received);
            if (received is not null) Remember(task.Context, received);
            foreach (var row in visible.Where(r => r.RequestKey == task.Context))
            {
                row.Preview = null;
                if (received is not null) row.Result = received;
            }
        }
        active = null;
        running.Cancellation.Cancel();
    }

    static bool ShouldReplaceBatch(Batch batch, List<Row> next)
    {
        var remaining = batch.Tasks.Where(t => !batch.Received.ContainsKey(t.Id)).ToArray();
        if (remaining.Length == 0) return false;
        int relevant = remaining.Count(t => next.Any(r => r.RequestKey == t.Context));
        if (relevant == 0) return true;
        // A shared heading or footer should not hold the next page behind a
        // long request for text that has already left the source selection.
        return relevant * 2 < remaining.Length && next.Any(r => r.Result is null &&
            !batch.Tasks.Any(t => t.Context == r.RequestKey));
    }

    private bool IsClippedRepeat(Sentence fragment, string neighbour, PixelRect crop, bool leading)
    {
        var word = leading ? fragment.Words[0] : fragment.Words[^1];
        int gap = leading ? word.Bounds.Y - crop.Y : crop.Bottom - word.Bounds.Bottom;
        if (gap > Math.Max(6, word.Bounds.Height * 2)) return false;
        string suffix = " " + fragment.Text, prefix = fragment.Text + " ";
        bool PartOf(ContextKey known) => leading
            ? known.Text.EndsWith(suffix, StringComparison.Ordinal) && Related(known.After, neighbour)
            : known.Text.StartsWith(prefix, StringComparison.Ordinal) && Related(known.Before, neighbour);
        return visible.Any(r => PartOf(r.Context)) || cache.Keys.Any(PartOf);
    }

    static Row? Match(List<Row> previous, HashSet<Row> used, Sentence sentence, ContextKey context, int index)
    {
        Row? best = null;
        int bestEvidence = -1;
        int bestDistance = int.MaxValue;
        bool ambiguous = false;
        for (int i = 0; i < previous.Count; i++)
        {
            var row = previous[i];
            if (used.Contains(row) || row.Context.Text != sentence.Text || row.Context.Tokens != sentence.Tokens) continue;
            var old = row.Context;
            bool sameBefore = old.Before.Length > 0 && old.Before == context.Before;
            bool sameAfter = old.After.Length > 0 && old.After == context.After;
            bool conflictBefore = old.Before.Length > 0 && context.Before.Length > 0 && !sameBefore;
            bool conflictAfter = old.After.Length > 0 && context.After.Length > 0 && !sameAfter;
            if (!sameBefore && !sameAfter && (conflictAfter || conflictBefore) &&
                !Related(old.Before, context.Before) && !Related(old.After, context.After)) continue;
            int evidence = (sameBefore ? 1 : 0) + (sameAfter ? 1 : 0) + (old == context ? 1 : 0);
            int distance = Math.Abs(index - i);
            if (evidence > bestEvidence)
            {
                best = row;
                bestEvidence = evidence;
                bestDistance = distance;
                ambiguous = false;
            }
            else if (evidence == bestEvidence)
            {
                // A lone repeated heading can have several readings. Geometry after a scroll
                // cannot disambiguate candidates with different original translation contexts.
                ambiguous |= best!.RequestKey != row.RequestKey;
                if (distance < bestDistance) { best = row; bestDistance = distance; }
            }
        }
        return ambiguous ? null : best;
    }

    // An adjacent OCR sentence can acquire a tail, lose a word or change a number.
    // Approximation only identifies surrounding context. Requested text and tokens always match exactly.
    static bool Related(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0) return false;
        if (left == right) return true;
        if (left.StartsWith(right + " ", StringComparison.Ordinal) || right.StartsWith(left + " ", StringComparison.Ordinal)) return true;
        var a = left.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = right.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Math.Max(a.Length, b.Length) >= 2 && a.Intersect(b, StringComparer.Ordinal).Count() * 2 >= Math.Max(a.Length, b.Length);
    }

    void StartWork()
    {
        if (disposed || stopReason is not null || active is not null || clock.GetUtcNow() < retryAt) return;
        var tasks = BuildBatch(visible.Where(r => r.Confirmed && r.Failure is null && r.Result is null)
            .DistinctBy(r => r.RequestKey));
        if (tasks.Length == 0) return;
        var batch = new Batch(tasks);
        active = batch;
        if (retryNotice is not null) { retryNotice = null; Publish(); }
        _ = Task.Run(() => Complete(batch));
    }

    TranslationTask[] BuildBatch(IEnumerable<Row> pending)
    {
        if (provider.IsLocal)
        {
            // Re-evaluate the viewport after each local sentence, including after a scroll.
            var first = pending.FirstOrDefault(r => r.Id == nextLocalSentence);
            first ??= pending.FirstOrDefault();
            if (first is null) return [];
            // Snapshot only the immediate neighbour in this viewport. Completion order and
            // overlay history can both differ from reading order after a scroll.
            int index = visible.IndexOf(first);
            string? previous = index > 0 && first.RequestKey.Before.Length > 0 &&
                visible[index - 1].Sentence.Text != first.Sentence.Text
                ? visible[index - 1].Result?.Text : null;
            return [new(first.Id, first.Sentence, first.RequestKey, previous)];
        }
        var tasks = new List<TranslationTask>();
        int characters = 0;
        foreach (var row in pending)
        {
            characters += row.Sentence.Text.Length;
            if (tasks.Count > 0 && characters > 3200) break;
            tasks.Add(new(row.Id, row.Sentence, row.RequestKey));
            if (tasks.Count == batchLimit) break;
        }
        // Some networks deliver SSE in bursts. Give the first readable sentence its own
        // small request, including any leading headings and its original page context.
        if (!provider.UsesResponses && tasks.Count > 4 && visible.All(r => r.Result is null))
        {
            int count = 0;
            foreach (var task in tasks)
            {
                count++;
                if (Sentences.EndsSentence(task.Sentence.Text) || count == 3) break;
            }
            return tasks.GetRange(0, count).ToArray();
        }
        return tasks.ToArray();
    }

    async Task Complete(Batch batch)
    {
        Dictionary<string, Translated>? results = null;
        string? error = null;
        bool stopSession = false;
        bool timedOut = false;
        TimeSpan? busyDelay = null;
        bool interrupted = false;
        try { results = await provider.Translate(batch.Tasks, (id, value) => OnSegment(batch, id, value, true),
            batch.Cancellation.Token, (id, value) => OnSegment(batch, id, value, false)).ConfigureAwait(false); }
        catch (OperationCanceledException) { timedOut = true; error = $"{provider.ProviderName} timed out. Check your connection and restart to retry."; }
        catch (ProviderError ex) { error = ex.Message; stopSession = ex.StopSession; busyDelay = ex.BusyDelay; }
        catch (JsonException) { error = $"{provider.ProviderName} returned an unreadable translation. Restart to retry."; }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            interrupted = true;
            error = $"Connection to {provider.ProviderName} was interrupted. Restart to retry.";
        }
        catch (Exception) { error = $"Could not reach {provider.ProviderName}. Check your connection and API settings, then restart."; }
        lock (gate)
        {
            batch.Cancellation.Dispose();
            if (disposed || active != batch) return;
            active = null;
            bool retrySmaller = timedOut && batchLimit > 4 && batch.Tasks.Length > 4;
            if (retrySmaller) batchLimit = 4;
            if ((interrupted || timedOut) && batch.Received.Count > 0) results = batch.Received;
            if (stopSession) stopReason = error;
            int busyResponses = 0;
            foreach (var task in batch.Tasks)
            {
                Translated? value = null;
                results?.TryGetValue(task.Id, out value);
                if (value is not null && provider.SendsLocalSourceContext(task) &&
                    !task.Sentence.Text.StartsWith(task.Context.Before, StringComparison.Ordinal))
                {
                    // A local model can echo its reference sentence before the requested one.
                    var previous = visible.FirstOrDefault(r => r.Sentence.Text == task.Context.Before)?.Result?.Text;
                    if (!string.IsNullOrEmpty(previous) && value.Text.Length > previous.Length &&
                        value.Text.StartsWith(previous, StringComparison.Ordinal) && char.IsWhiteSpace(value.Text[previous.Length]))
                        value = new(value.Text[previous.Length..].TrimStart(), []);
                }
                if (value is not null) Remember(task.Context, value);
                foreach (var row in visible.Where(r => r.RequestKey == task.Context))
                {
                    row.Result = value;
                    row.Preview = null;
                    if (retrySmaller && value is null) continue;
                    if (busyDelay.HasValue)
                    {
                        busyResponses = Math.Max(busyResponses, ++row.BusyResponses);
                        if (row.BusyResponses >= 4) row.Failure = $"{error} Restart the session to try this text again.";
                        continue;
                    }
                    if (value is not null) Remember(row.Context, value);
                    if (value is null && results is not null && !row.RetriedMissingResult)
                    {
                        row.RetriedMissingResult = true;
                        continue;
                    }
                    if (value is null) row.Failure = error ??= $"{provider.ProviderName} omitted or duplicated a requested segment. Restart to retry.";
                }
            }
            if (busyDelay is { } delay)
            {
                if (busyResponses >= 2 && batch.Tasks.Length > 4)
                    batchLimit = Math.Min(batchLimit, 4);
                var backoff = TimeSpan.FromSeconds(busyResponses switch { <= 1 => 5, 2 => 15, _ => 45 });
                if (delay < backoff) delay = backoff;
                retryAt = clock.GetUtcNow() + delay;
                retryNotice = $"{provider.ProviderName} is busy. Next attempt at {retryAt.ToLocalTime():T}.";
            }
            Publish();
            if (error is not null && !retrySmaller) Error?.Invoke(error);
            StartWork();
        }
    }

    void OnSegment(Batch batch, string id, Translated? value, bool complete)
    {
        lock (gate)
        {
            if (disposed || active != batch) return;
            if (complete)
            {
                if (value is null) batch.Received.Remove(id); else batch.Received[id] = value;
            }
            var task = batch.Tasks.First(t => t.Id == id);
            foreach (var row in visible.Where(r => r.RequestKey == task.Context)) row.Preview = value;
            Publish();
        }
    }

    void Remember(ContextKey context, Translated result)
    {
        if (cache.TryAdd(context, result)) cacheOrder.Enqueue(context);
        if (cacheOrder.Count > 512) cache.Remove(cacheOrder.Dequeue());
    }

    void Publish()
    {
        // Empty translations reserve the position of pending content without retaining old-page text.
        var segments = visible.Select(r => new DisplaySegment(r.Id, r.Sentence.Words,
            (r.Result ?? r.Preview)?.Text ?? "", (r.Result ?? r.Preview)?.Links ?? [])).ToArray();
        int ready = visible.Count(r => r.Result is not null);
        bool pending = visible.Any(r => r.Result is null && r.Failure is null);
        string status = stopReason ?? (pending ? retryNotice ?? $"Translating… {ready} of {visible.Count} ready"
            : visible.FirstOrDefault(r => r.Failure is not null)?.Failure ??
              (visible.Count == 0 ? "Waiting for readable text" : ""));
        if (ready > 0 && ready < visible.Count && (stopReason is not null || !pending))
            status = $"{ready} of {visible.Count} ready · {status}";
        Changed?.Invoke(new(Array.AsReadOnly(segments)) { Status = status });
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            active?.Cancellation.Cancel();
            active = null;
            cache.Clear();
            cacheOrder.Clear();
            visible.Clear();
            Changed = null;
            Error = null;
        }
    }
}
