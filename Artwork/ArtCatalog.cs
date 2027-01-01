using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;

namespace Scribe;

internal static class ArtCatalog
{
    internal sealed record Artwork(string Id,string Title,string Description);
    internal static readonly Artwork[] Items =
    [
        new("angel","Seraph","Winged angel • floating silhouette"),
        new("moth","Lunar moth","Symmetrical wings • nocturnal"),
        new("raven","Raven","Outstretched feathers • gothic"),
        new("eclipse","Eclipse","Solar corona • orbiting dust"),
        new("kitsune","Kitsune mask","Japanese spirit mask - porcelain and tassels"),
        new("rose","Midnight rose","Layered petals • moving leaves"),
        new("koi","Twin koi","Circling fish • rippling fins"),
        new("jelly","Sea phantom","Jellyfish • drifting tendrils"),
        new("hourglass","Hourglass","Falling sand • celestial orbit"),
        new("eye","Oracle","Watchful eye • radiant iris"),
        new("serpent","Serpent","Coiled snake • astral ring")
    ];
    internal static string Normalize(string? id) => id == "cathedral" ? "kitsune" : Items.Any(x=>x.Id==id) ? id! : "angel";
}

public partial class MainWindow
{
    internal Window ArtworkGallery()
    {
        string original=ArtCatalog.Normalize(viewPrefs.Artwork);
        var dialog=new Window { Title="ASCII artwork gallery", Width=Math.Min(858,SystemParameters.WorkArea.Width),
            Height=Math.Min(690,SystemParameters.WorkArea.Height), MinWidth=Math.Min(630,SystemParameters.WorkArea.Width), MinHeight=420,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, ShowInTaskbar=false,
            FontFamily=FontFamily, FontSize=14 };
        if(IsLoaded) dialog.Owner=this;
        ThemeDialog(dialog);
        var panel=new DockPanel { Margin=new Thickness(20), Background=(Brush)Resources["Paper"] };
        dialog.Content=panel;
        var bottom=new DockPanel { LastChildFill=true, Margin=new Thickness(0,14,0,0) };
        DockPanel.SetDock(bottom,Dock.Bottom);
        panel.Children.Add(bottom);
        var actions=new StackPanel { Orientation=Orientation.Horizontal };
        DockPanel.SetDock(actions,Dock.Right);
        bottom.Children.Add(actions);
        var cancel=new Button { Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,8,0) };
        var save=new Button { Content="Use artwork",IsDefault=true,Background=(Brush)Resources["Accent"],Foreground=Brushes.White };
        actions.Children.Add(cancel);actions.Children.Add(save);
        var label=new TextBlock { VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,10,0) };
        bottom.Children.Add(label);
        var list=new ListBox { Background=Brushes.Transparent, BorderThickness=new Thickness(0), SelectionMode=SelectionMode.Single };
        AutomationProperties.SetName(list,"ASCII artwork");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Auto);
        var columns=new FrameworkElementFactory(typeof(UniformGrid));
        columns.SetValue(UniformGrid.ColumnsProperty,SystemParameters.WorkArea.Width<630 ? 2 : 3);
        list.ItemsPanel=new ItemsPanelTemplate(columns);
        var itemStyle=new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5)));
        var tileFrame=new FrameworkElementFactory(typeof(Border));
        tileFrame.Name="SelectionFrame";
        tileFrame.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
        tileFrame.SetValue(Border.BorderThicknessProperty,new Thickness(2));
        tileFrame.SetValue(Border.BorderBrushProperty,Brushes.Transparent);
        tileFrame.SetValue(Border.PaddingProperty,new Thickness(4));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
        tileFrame.AppendChild(presenter);
        var template=new ControlTemplate(typeof(ListBoxItem)){VisualTree=tileFrame};
        var chosen=new Trigger { Property=ListBoxItem.IsSelectedProperty, Value=true };
        chosen.Setters.Add(new Setter(Border.BorderBrushProperty,(Brush)Resources["Accent"],"SelectionFrame"));
        chosen.Setters.Add(new Setter(Border.BackgroundProperty,(Brush)Resources["Selection"],"SelectionFrame"));
        template.Triggers.Add(chosen);
        var focus=new Trigger { Property=ListBoxItem.IsKeyboardFocusedProperty,Value=true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty,(Brush)Resources["Link"],"SelectionFrame"));
        template.Triggers.Add(focus);
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty,template));
        list.ItemContainerStyle=itemStyle;
        var thumbs=new List<AngelArt>();
        var tiles=new List<ListBoxItem>();
        foreach(var design in ArtCatalog.Items)
        {
            var tile=new StackPanel { MinWidth=90 };
            var art=new AngelArt { Artwork=design.Id, Motion=new AngelMotion(Enabled:false) };
            art.Resources["AngelInk"]=Resources["AngelInk"];
            thumbs.Add(art);
            tile.Children.Add(new Border { Height=132, Background=(Brush)Resources["Stage"], CornerRadius=new CornerRadius(5),Child=art });
            tile.Children.Add(new TextBlock { Text=design.Title, FontWeight=FontWeights.SemiBold, Margin=new Thickness(1,6,1,3), Foreground=(Brush)Resources["Ink"] });
            var item=new ListBoxItem { Content=tile, Tag=design.Id, ToolTip=design.Description };
            AutomationProperties.SetName(item,design.Title);
            list.Items.Add(item);tiles.Add(item);
        }
        panel.Children.Add(list);
        bool committed=false;
        void Apply(string id)
        {
            viewPrefs.Artwork=id;
            Resources["SelectedArtwork"]=id;
        }
        list.SelectionChanged+=(_,_) =>
        {
            if(list.SelectedIndex<0)return;
            int selected=list.SelectedIndex;
            for(int i=0;i<thumbs.Count;i++)
                thumbs[i].Motion=i==selected ? viewPrefs.Motion ?? new AngelMotion() : new AngelMotion(Enabled:false);
            var design=ArtCatalog.Items[selected];
            label.Text=design.Title+" — "+design.Description;
            Apply(design.Id);
        };
        list.SelectedIndex=Array.FindIndex(ArtCatalog.Items,x=>x.Id==original);
        dialog.Loaded+=(_,_)=>{list.ScrollIntoView(list.SelectedItem);list.Focus();};
        // The chosen tile is the only thumbnail allowed to animate.
        save.Click+=(_,_)=>{committed=true;SaveViewPrefs();dialog.DialogResult=true;};
        dialog.Closed+=(_,_)=>{if(!committed)Apply(original);};
        return dialog;
    }
}
