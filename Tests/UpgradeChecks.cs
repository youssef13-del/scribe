using System.Windows;
namespace Scribe;
public partial class MainWindow
{
    internal Window ModelPreview()
    {
        var panel=new System.Windows.Controls.StackPanel { Margin=new Thickness(22) };
        var dialog=new Window { Title="Models",Content=panel };
        ThemeDialog(dialog);
        ModelPanel(panel,dialog);
        return dialog;
    }
    internal void CheckRevisions(string folder,Action<bool,string> check)
    {
        var item=new Session { Folder=folder,Lines=[new(0,1000,"A phrase")] };
        Library.Save(item);
        LoadSession(item);
        ChangeLines([new(0,item.Lines[0],item.Lines[0] with { Text="A better phrase" })]);
        LoadSession(new());
        LoadSession(item);
        check(undoEdits.Count==1,"revision reopens with the session");
        StepEdit(false);
        check(item.Lines[0].Text=="A phrase","undo persisted edit");
        LoadSession(item);
        StepEdit(true);
        check(item.Lines[0].Text=="A better phrase","redo persisted edit");
        item.Lines[0]=item.Lines[0] with {Text="Changed outside editor"};
        LoadSession(item);
        check(undoEdits.Count==0,"ignore stale revision journal");
    }
}
internal static class UpgradeChecks
{
    internal static void Run(string dest,Action<bool,string> check)
    {
        var monitor=new SignalWatch();
        monitor.Observe(new short[192000]);
        check(monitor.Message.Contains("silence"),"warn after twelve seconds of silence");
        monitor.Observe([32767,-32768,32767]);
        check(monitor.Message.Contains("clipping"),"clipping warning");
        monitor.Reset();
        check(monitor.Message=="","reset audio health on pause");
        var a=new Session { Folder=Path.Combine(dest,"stems"),Lines=[new(100,200,"Meeting")] };
        var b=new Session { Lines=[new(1500,1900,"Meeting","Sam")] };
        check(MainWindow.MatchesAcross([a,b],"MEETING",default).Count()==2 &&
            MainWindow.MatchesAcross([a,b],"sam",default).Single().Phrase.Start==1500,"find matching phrases and speakers across sessions");
        Directory.CreateDirectory(a.Folder);
        using var rec=new Recording { SplitTracks=true,Options=new(Tracks:true) };
        rec.Run(a,null,false,true,_=>{},(emit,ct)=>{
            rec.Pair=([100,200],[300,400],0);emit([320,480]);
            rec.Paused=true;emit([1,2]);rec.Paused=false;
            rec.Pair=([101,201],[301,401],rec.PauseGeneration);emit([321,481]);
        },(_,_,_,_)=>Task.FromResult(new List<Cue>())).GetAwaiter().GetResult();
        short[] Track(string file)=>MemoryMarshal.Cast<byte,short>(File.ReadAllBytes(Path.Combine(a.Folder,file)).AsSpan(44)).ToArray();
        check(Track("microphone.wav").SequenceEqual(new short[]{100,200,101,201}) &&
            Track("playback.wav").SequenceEqual(new short[]{300,400,301,401}) && Track("audio.wav").Length==4,"separate synchronized tracks exclude pause");
        var centers=new List<float[]>();
        check(SpeakerModel.Cluster(centers,[1,0])==1 && SpeakerModel.Cluster(centers,[0,1])==2 &&
            SpeakerModel.Cluster(centers,[.99f,.01f])==1,"speaker cluster matching");
        if(Environment.GetEnvironmentVariable("SCRIBE_TEST_SPEAKER")=="1")
        {
            string model=Path.Combine(dest,"speaker.onnx"), audio=Path.Combine(dest,"voices.wav");
            Task.Run(()=>SpeakerModel.Install(model,default)).GetAwaiter().GetResult();
            var sine=Enumerable.Range(0,24000).Select(i=>(short)(Math.Sin(.1*i)*6000)).ToArray();
            using(var wav=new WaveSink(audio)){wav.Write(sine);wav.Write(sine);}
            var labels=SpeakerModel.Analyze(model,audio,[new(0,1500,"first"),new(1500,3000,"second"),new(0,1500,"named","Sam")],null,default);
            check(labels.SequenceEqual(new[]{1,1,0}),"download, verify and run native speaker model without Python");
        }
    }
}
