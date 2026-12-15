using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Margin.Contracts;
using Margin.Translation;

namespace Verification;

internal static class SemanticChecks
{
    record Query(string Id,string Text);
    record Pending(Query[] Queries,CancellationToken Token,TaskCompletionSource<HttpResponseMessage> Completion)
    {
        public void Answer()
        {
            var answer=new { segments=Queries.Reverse().Select(q=>new {id=q.Id,translation="Translated "+q.Text,links=Array.Empty<object>()}) };
            var body=JsonSerializer.Serialize(new {candidates=new[]{new {finishReason="STOP",content=new {parts=new[]{
                new {text=JsonSerializer.Serialize(answer)} }}}}});
            Completion.SetResult(new(HttpStatusCode.OK) {Content=new StringContent(body,Encoding.UTF8,"application/json")});
        }
    }
    sealed class Handler : HttpMessageHandler
    {
        public readonly Channel<Pending> Seen=Channel.CreateUnbounded<Pending>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            using var body=JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            using var input=JsonDocument.Parse(body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!);
            var queries=input.RootElement.GetProperty("segments").EnumerateArray().Select(s=>new Query(s.GetProperty("id").GetString()!,s.GetProperty("text").GetString()!)).ToArray();
            var call=new Pending(queries,token,new(TaskCreationOptions.RunContinuationsAsynchronously));
            await Seen.Writer.WriteAsync(call,token);
            return await call.Completion.Task;
        }
        public Task<Pending> Next()=>Seen.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(4));
    }
    public static async Task Run()
    {
        using var wire=new Handler(); using var http=new HttpClient(wire); using var live=new LiveTranslation(http,"fixture","sv","en");
        var changes=Channel.CreateUnbounded<Viewport>();
        live.Changed+=v=>changes.Writer.TryWrite(v);
        void Submit(string text,int count=2)
        {
            var words=text.Split(' ').Select((w,i)=>new WordBox(w,new(i*70,15,68,22))).ToArray();
            for(int i=0;i<count;i++) live.Submit(new([new(text,words)]));
        }
        Submit("Boka 12 platser."); var old=await wire.Next();
        Submit("Boka inte 21 platser.",1);
        Program.Check(!wire.Seen.Reader.TryRead(out _),"one OCR observation sent a request");
        Submit("Boka inte 21 platser.",1); var current=await wire.Next();
        Program.Check(old.Token.IsCancellationRequested && current.Queries.Single().Text=="Boka inte 21 platser.","digit and negation edit or cancellation missed");
        current.Answer();
        using var stop=new CancellationTokenSource(4000);
        while(true)
        {
            var frame=await changes.Reader.ReadAsync(stop.Token);
            if(frame.Segments.SingleOrDefault()?.Translation=="Translated Boka inte 21 platser.") break;
        }
        old.Answer(); await Task.Delay(150);
        Program.Check(!changes.Reader.TryRead(out _),"logged old display after late reply");
        Submit("Tiden räcker."); var last=await wire.Next();
        while(changes.Reader.TryRead(out _)) { }
        live.Dispose(); last.Answer(); await Task.Delay(150);
        Program.Check(last.Token.IsCancellationRequested && !changes.Reader.TryRead(out _),"display after dispose");
        Console.WriteLine("PASS one-observation jitter, exact changed number/negation, late in-flight response discarded, disposal cancels and cannot redisplay.");
    }
}
