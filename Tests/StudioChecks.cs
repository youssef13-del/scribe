namespace Scribe;

internal static class StudioChecks
{
    public static void Run(Action<bool,string> check)
    {
        using var recorder = new Recording();
        var buffer = new Audio.Buffer16();
        buffer.Push([10,20],recorder.PauseGeneration);
        recorder.Paused=true;
        buffer.Push([42],recorder.PauseGeneration);
        recorder.Paused=false;
        check(buffer.Available(recorder.PauseGeneration)==0,"pause and resume invalidate queued input");
        buffer.Push([35,55],recorder.PauseGeneration);
        recorder.Stop();
        check(buffer.Available(recorder.PauseGeneration)==2 &&
            buffer.Read(recorder.PauseGeneration)[1]==55,"normal stop preserves last partial frame");
        var mix=new Audio.Mixer();
        var full=Enumerable.Repeat(short.MaxValue,320).ToArray();
        check(mix.Mix(full,full,false).All(x=>x==short.MaxValue),"dual source saturation");
        var quiet=new short[320];
        check(mix.Mix(quiet,quiet,true).All(x=>x==0),"silence stays silent");
        var random=new Random(19);
        var speech=Enumerable.Range(0,320).Select(_=>(short)random.Next(-16000,16000)).ToArray();
        check(mix.Mix(speech,speech,true).SequenceEqual(mix.Mix(quiet,speech,false)),"correlated microphone echo removed");
        check(mix.Mix(speech,quiet,false).Any(x=>x!=0),"microphone without playback");
        var summary=MainWindow.Brief([new Line(2000,3000,"We agreed to release."),new Line(4000,5000,"We will test.")]);
        check(summary.Contains("Possible actions\n00:00:04".Replace("\n",Environment.NewLine)) &&
            summary.Contains("Possible decisions\n00:00:02".Replace("\n",Environment.NewLine)),"timestamped meeting notes");
        var settings=JsonSerializer.Deserialize<Preferences>("{}")!;
        check(!settings.Meetings && !settings.Updates && !settings.Tray && settings.Inbox=="","opt-in background services");
    }
}
