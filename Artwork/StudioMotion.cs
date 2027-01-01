using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace Scribe;

public partial class MainWindow
{
    internal Window AnimationEditor()
    {
        var original = viewPrefs.Motion ?? new AngelMotion();
        var value = original;
        var dialog = new Window { Title="Artwork animation", Width=420, SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false, FontFamily=FontFamily, FontSize=14 };
        if (IsLoaded) dialog.Owner=this;
        ThemeDialog(dialog);
        var panel = new StackPanel { Margin=new Thickness(20) };
        dialog.Content = new ScrollViewer { Background=dialog.Background, Content=panel,
            MaxHeight=Math.Max(260,SystemParameters.WorkArea.Height-80), VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        var art = new AngelArt { Motion=value };
        art.Resources["AngelInk"]=Resources["AngelInk"];
        panel.Children.Add(new Border { Height=158, Background=(Brush)Resources["Stage"], CornerRadius=new CornerRadius(7), Child=art });
        bool saved=false, syncing=false;
        var sync = new List<Action>();
        void Apply(AngelMotion next)
        {
            value=next;
            art.Motion=next;
            viewPrefs.Motion=next;
            Resources["AngelMotion"]=next;
            ArcadePlayback();
        }
        void Toggle(string label, Func<AngelMotion,bool> read, Func<AngelMotion,bool,AngelMotion> change)
        {
            var box = new CheckBox { Content=label, IsChecked=read(value), Margin=new Thickness(0,7,0,0),
                Foreground=(Brush)Resources["Ink"] };
            AutomationProperties.SetName(box,label);
            box.Click += (_,_) => { if (!syncing) Apply(change(value,box.IsChecked==true)); };
            sync.Add(()=>box.IsChecked=read(value));
            panel.Children.Add(box);
        }
        Toggle("Enable animation",m=>m.Enabled,(m,b)=>m with { Enabled=b });
        string primary = ArtCatalog.Normalize(viewPrefs.Artwork) switch { "eye"=>"Blinking", "koi"=>"Circling swim", "jelly"=>"Bell contractions", "rose"=>"Rose sway", "kitsune"=>"Mask sway", "serpent"=>"Serpent sway", "hourglass"=>"Primary motion", "eclipse"=>"Primary motion", "angel" or "raven" or "moth"=>"Wing flapping", _=>"Primary motion" };
        Toggle(primary,m=>m.Wings,(m,b)=>m with { Wings=b });
        Toggle("Floating and breathing",m=>m.Floating,(m,b)=>m with { Floating=b });
        Toggle(ArtCatalog.Normalize(viewPrefs.Artwork)=="hourglass" ? "Falling sand" : "Flowing details",m=>m.Hair,(m,b)=>m with { Hair=b });
        Toggle("Halo and orbit pulse",m=>m.Halo,(m,b)=>m with { Halo=b });
        Toggle("Drifting particles",m=>m.Particles,(m,b)=>m with { Particles=b });
        Toggle("Audio-reactive artwork",m=>m.Audio,(m,b)=>m with { Audio=b });
        Toggle("ASCII shimmer",m=>m.Shimmer,(m,b)=>m with { Shimmer=b });
        void Slide(string label,double min,double max,Func<AngelMotion,double> read,Func<AngelMotion,double,AngelMotion> change)
        {
            var header=new DockPanel { Margin=new Thickness(0,12,0,0) };
            var number=new TextBlock { HorizontalAlignment=HorizontalAlignment.Right, Foreground=(Brush)Resources["Muted"] };
            DockPanel.SetDock(number,Dock.Right);
            header.Children.Add(number);
            header.Children.Add(new TextBlock { Text=label });
            panel.Children.Add(header);
            var slider=new Slider { Minimum=min, Maximum=max, Value=read(value), TickFrequency=.05, IsSnapToTickEnabled=true, IsMoveToPointEnabled=true };
            AutomationProperties.SetName(slider,label);
            void RefreshNumber() => number.Text=label=="Speed" ? $"{slider.Value:0.00}x" : $"{slider.Value:P0}";
            slider.ValueChanged+=(_,_)=>{ RefreshNumber(); if (!syncing) Apply(change(value,slider.Value)); };
            sync.Add(()=>{slider.Value=read(value);RefreshNumber();});
            RefreshNumber();
            panel.Children.Add(slider);
        }
        Slide("Speed",.25,2,m=>m.Rate,(m,v)=>m with { Speed=v });
        Slide("Intensity",0,1,m=>m.Strength,(m,v)=>m with { Intensity=v });
        var hint=new TextBlock { Text="Artwork responds to the recorded audio level. Motion pauses when the window is minimized and respects Windows animation preferences.",
            TextWrapping=TextWrapping.Wrap, Foreground=(Brush)Resources["Muted"], Margin=new Thickness(0,10,0,10) };
        panel.Children.Add(hint);
        var actions=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
        var reset=new Button { Content="Reset" };
        reset.Click+=(_,_)=>{Apply(new(Fps:viewPrefs.Fps));syncing=true;foreach(var update in sync)update();syncing=false;};
        var cancel=new Button { Content="Cancel", IsCancel=true, Margin=new Thickness(8,0,8,0) };
        var save=new Button { Content="Save", IsDefault=true, Background=(Brush)Resources["Accent"], Foreground=Brushes.White };
        save.Click+=(_,_)=>{saved=true;SaveViewPrefs();dialog.DialogResult=true;};
        actions.Children.Add(reset);actions.Children.Add(cancel);actions.Children.Add(save);panel.Children.Add(actions);
        dialog.Closed+=(_,_)=>{if(!saved) Apply(original);};
        return dialog;
    }
}
