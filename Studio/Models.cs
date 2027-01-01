using System.Windows;
using System.Windows.Controls;
namespace Scribe;
public partial class MainWindow
{
    static void ModelPanel(StackPanel box,Window owner)
    {
        void Label(string text,double size=14)=>box.Children.Add(new TextBlock { Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,10) });
        Label("On this computer",20);
        Label("Speech recognition     "+(Engine.Ready?"Installed":"Missing — reinstall Scribe"));
        Label("Translation                  "+(Translator.Ready?"Installed":"Missing — reinstall Scribe"));
        Label("Speaker labels",18);
        Label("3D-Speaker CAMPPlus · 30 MB. Downloads from k2-fsa on GitHub. Audio stays on this PC. Use Tools → Label speakers on a saved recording.");
        var status=new TextBlock { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8) };
        var install=new Button { Margin=new Thickness(0,6,0,8) };
        var remove=new Button { Content="Remove speaker model" };
        var file=SpeakerModel.FileName;
        void Refresh()
        {
            bool exists=File.Exists(file);
            install.Content=exists?"Reinstall speaker model":"Install speaker model";
            remove.Visibility=ShowIf(exists);
            status.Text=exists?"Installed · available offline":"Optional download";
        }
        box.Children.Add(status);box.Children.Add(install);box.Children.Add(remove);
        ConnectDownload(owner,install,remove,status,file,Refresh);
        remove.Click+=(_,_)=>{
            try {File.Delete(file);Refresh();} catch(Exception e){status.Text=e.Message;}
        };
        Refresh();
        var verify=new Button { Content="Verify installed models",Margin=new Thickness(0,10,0,0) };
        box.Children.Add(verify);
        verify.Click+=async (_,_)=>{
            verify.IsEnabled=install.IsEnabled=remove.IsEnabled=false;
            status.Text="Checking local files…";
            try
            {
                await Task.Run(async ()=>{
                    await Engine.VerifyAsync("auto",default);
                    Translator.VerifyFiles();
                    if(File.Exists(file))SpeakerModel.Verified(file);
                });
                status.Text="All installed model files passed verification.";
            }
            catch(Exception e){status.Text=e.Message;}
            finally {verify.IsEnabled=install.IsEnabled=remove.IsEnabled=true;}
        };
        install.IsEnabledChanged+=(_,_)=>verify.IsEnabled=install.IsEnabled;
    }
    static void ConnectDownload(Window owner,Button install,Button remove,TextBlock status,string file,Action refresh)
    {
        var cts=new CancellationTokenSource();
        var token=cts.Token;
        owner.Closed+=(_,_)=>{cts.Cancel();cts.Dispose();};
        install.Click+=async (_,_)=>{
            install.IsEnabled=remove.IsEnabled=false;
            status.Text="Downloading and checking the model…";
            try {await SpeakerModel.Install(file,token);refresh();}
            catch(OperationCanceledException){status.Text="Download cancelled.";}
            catch(Exception e){status.Text=e.Message;}
            finally {install.IsEnabled=remove.IsEnabled=true;}
        };
    }
    void LabelSpeakers()
    {
        if(!File.Exists(SpeakerModel.FileName))
        {
            var box=new StackPanel { Margin=new Thickness(20) };
            var win=Sheet("Speaker model",box);
            ModelPanel(box,win);win.ShowDialog();
            if(!File.Exists(SpeakerModel.FileName))return;
        }
        var session=current;
        var lines=session.Lines.ToArray();
        var panel=new DockPanel { Margin=new Thickness(18) };
        var dialog=Sheet("Label speakers",panel);
        var note=new TextBlock {Text="Comparing voices locally…",TextWrapping=TextWrapping.Wrap};
        var apply=new Button { Content="Apply labels", IsEnabled=false };
        var names=new StackPanel();
        DockPanel.SetDock(note,Dock.Top);DockPanel.SetDock(apply,Dock.Bottom);
        panel.Children.Add(note);panel.Children.Add(apply);panel.Children.Add(new ScrollViewer {Content=names});
        using var stop=new CancellationTokenSource();
        var token=stop.Token;
        var fields=new Dictionary<int,TextBox>();
        int[] groups=[];
        dialog.Closed+=(_,_)=>{stop.Cancel();if(playing)PauseReplay();};
        dialog.Loaded+=async (_,_)=>{
            try
            {
                var progress=new Progress<int>(i=>note.Text=$"Comparing voices · {i} / {lines.Length}");
                groups=await Task.Run(()=>SpeakerModel.Analyze(SpeakerModel.FileName,session.AudioPath,lines,progress,token),token);
                if(token.IsCancellationRequested)return;
                foreach(var group in groups.Select((id,i)=>(id,i)).Where(x=>x.id!=0).GroupBy(x=>x.id))
                {
                    var sample=lines[group.First().i];
                    var field=new TextBox { Text=$"Speaker {group.Key}",MaxLength=80 };
                    fields[group.Key]=field;
                    names.Children.Add(new TextBlock {Text=$"{group.Count()} phrases · {sample.Time}    {sample.Text}",TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,13,0,5)});
                    var play=new Button { Content="Play sample",Margin=new Thickness(8,0,0,0) };
                    play.Click+=(_,_)=>{if(playing)PauseReplay(); Lines.SelectedItem=sample; ReplayPhrase(play,new RoutedEventArgs());};
                    var row=new DockPanel();
                    DockPanel.SetDock(play,Dock.Right);
                    row.Children.Add(play);
                    row.Children.Add(field);
                    names.Children.Add(row);
                }
                note.Text=fields.Count==0?"No unlabeled speech of at least 0.7 seconds found.":"Estimated voice groups. Check each sample. Use the same name to merge groups or clear a field to skip it.";
                apply.IsEnabled=fields.Count>0;
            }
            catch(OperationCanceledException){}
            catch(Exception e){note.Text=e.Message;}
        };
        apply.Click+=(_,_)=>dialog.DialogResult=true;
        if(dialog.ShowDialog()!=true || current!=session || !lines.SequenceEqual(current.Lines))return;
        var changes=new List<LineDelta>();
        for(int i=0;i<groups.Length;i++)
            if(fields.TryGetValue(groups[i],out var field) && field.Text.Trim() is { Length:>0 } name)
                changes.Add(new(i,lines[i],lines[i] with { Speaker=name }));
        ChangeLines(changes);
    }
}
