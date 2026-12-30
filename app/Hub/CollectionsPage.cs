using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolPlayer;

internal static class Shelf
{
    internal static string T(string ru,string en)=>L.En?en:ru;
    internal static TextBlock Text(string text,double size=14,string brush="Fg",bool bold=false)
    {
        var b=new TextBlock {Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        b.SetResourceReference(TextBlock.ForegroundProperty,brush);
        return b;
    }
    internal static Button Action(object content,Action click,string style="Pill")
    {
        var b=new Button{Content=content};
        b.SetResourceReference(FrameworkElement.StyleProperty,style);
        b.Click+=(_,_)=>click();
        return b;
    }
    internal static Border Art(Track t,double side)
    {
        var box=new Border{Width=side,Height=side,CornerRadius=new(8),Child=Text("♪",20,"Gold")};
        ((TextBlock)box.Child).HorizontalAlignment=HorizontalAlignment.Center;
        box.SetResourceReference(Border.BackgroundProperty,"Hover");
        if(Uri.TryCreate(t.Cover??t.CoverBig,UriKind.Absolute,out var uri) && (uri.IsFile||uri.Scheme=="https"))
        {
            try {
                var img=new BitmapImage();
                img.BeginInit();img.DecodePixelWidth=(int)(side*1.6);img.UriSource=uri;img.EndInit();
                box.Background=new ImageBrush(img){Stretch=Stretch.UniformToFill};box.Child=null;
            } catch {}
        }
        return box;
    }
    internal static async Task Play(IReadOnlyList<Track> list, Track selected)
    {
        try {
            var vk=list.Where(x=>x.Source=="VK" && !x.Playable).DistinctBy(x=>x.Id).ToList();
            Dictionary<string,Track> fresh=[];
            if(vk.Count>0 && AppHost.Vk.LoggedIn)
            {
                try { foreach(var t in await AppHost.Vk.ByIdAsync(vk)) fresh[t.Id]=t; }
                catch when(selected.Source=="Local") { }
            }
            var queue=list.Select(t=>fresh.GetValueOrDefault(t.Id)??t).Where(t=>t.Playable).ToList();
            var start=queue.FirstOrDefault(t=>t.Id==selected.Id && t.Source==selected.Source);
            if(start==null){AppHost.Toast(L.T("Этот трек недоступен для прослушивания"));return;}
            AppHost.Player.Play(queue,start);
        } catch(Exception e){AppHost.Toast(e.Message);}
    }
    internal static DockPanel Row(Track t,IReadOnlyList<Track> list,Action? remove=null)
    {
        var row=new DockPanel{Margin=new(0,3,6,3)};
        var more=Action("\uE712",()=>{},"Icon");
        more.Click+=(_,_)=>{
            var menu=TrackMenu.Build(t);
            if(remove!=null)menu.Items.Insert(0,TrackMenu.Item("E711",T("Убрать из подборки","Remove from collection"),()=>{remove();return Task.CompletedTask;}));
            menu.PlacementTarget=more;menu.IsOpen=true;
        };
        DockPanel.SetDock(more,Dock.Right);row.Children.Add(more);
        var track=new DockPanel();
        var art=Art(t,42);art.Margin=new(0,0,14,0);track.Children.Add(art);
        var time=Text(t.DurationText,13,"Fg2");DockPanel.SetDock(time,Dock.Right);track.Children.Add(time);
        var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(Text(t.Title,14,"Fg",true));title.Children.Add(Text(t.Artist,13,"Fg2"));
        track.Children.Add(title);
        var play=Action(track,()=>_=Play(list,t),"ShelfButton");row.Children.Add(play);
        return row;
    }
}

internal sealed class CollectionsPage:UserControl
{
    static readonly string FileName=Path.Combine(Paths.DataDir,"collections.json");
    static Dictionary<string,List<Track>>? store;
    static Dictionary<string,List<Track>> Items=>store??=File.Exists(FileName)?
        JsonSerializer.Deserialize<Dictionary<string,List<Track>>>(File.ReadAllBytes(FileName))??[]:[];
    static event Action? Changed;
    readonly StackPanel root=new(){Margin=new(26,6,24,16)};
    string? selected;
    public CollectionsPage()
    {
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Loaded+=(_,_)=>{Changed+=Refresh;Refresh();};
        Unloaded+=(_,_)=>Changed-=Refresh;
    }
    static void Save()
    {
        try {Paths.WriteAtomic(FileName,JsonSerializer.SerializeToUtf8Bytes(Items));Changed?.Invoke();}
        catch(Exception e){store=null;AppHost.Toast(e.Message);}
    }
    public static void Add(Track? track)
    {
        try {
            var dialog=new Window{Owner=AppHost.Hub,Title=Shelf.T("Подборка Taskbeat","Taskbeat collection"),Width=420,Height=225,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false};
            dialog.SetResourceReference(BackgroundProperty,"Panel");
            var panel=new StackPanel{Margin=new(22)};
            panel.Children.Add(Shelf.Text(Shelf.T("Название подборки","Collection name"),18,"Fg",true));
            var field=new ComboBox{IsEditable=true,MaxDropDownHeight=200,Margin=new(0,12,0,16),ItemsSource=Items.Keys.ToList()};
            panel.Children.Add(field);
            var ok=Shelf.Action(track==null?Shelf.T("Создать","Create"):Shelf.T("Добавить","Add"),()=>{
                var name=field.Text.Trim();
                if(name.Length is 0 or > 90){field.Focus();return;}
                if(!Items.TryGetValue(name,out var list)) Items[name]=list=[];
                if(track!=null && !list.Any(t=>t.Source==track.Source && t.Id==track.Id))
                {
                    list.Add(History.Snapshot(track));
                }
                dialog.Close();Save();
            },"PillAccent");
            ok.IsDefault=true;panel.Children.Add(ok);dialog.Content=panel;dialog.ShowDialog();
        }catch(Exception e){AppHost.Toast(e.Message);}
    }
    void Refresh()
    {
        root.Children.Clear();
        try {
            var bar=new WrapPanel{Margin=new(0,0,0,18)};
            root.Children.Add(bar);
            bar.Children.Add(Shelf.Action(Shelf.T("+ Создать","+ New"),()=>Add(null),"PillAccent"));
            selected=selected!=null && Items.ContainsKey(selected)?selected:Items.Keys.FirstOrDefault();
            foreach(var name in Items.Keys)
            {
                var b=Shelf.Action(name,()=>{selected=name;Refresh();});
                b.Margin=new(6,0,0,6);b.MaxWidth=280;if(selected==name)b.SetResourceReference(ForegroundProperty,"Gold");
                bar.Children.Add(b);
            }
            if(selected==null){root.Children.Add(Shelf.Text(Shelf.T("Добавляйте треки через меню «…» в библиотеке.","Use … in the library to add tracks."),15,"Fg2"));return;}
            var key=selected;var list=Items[key];
            var head=new DockPanel{Margin=new(0,0,0,16)};
            var delete=Shelf.Action("\uE74D",()=>{
                if(MessageBox.Show(Shelf.T("Удалить подборку","Delete collection")+" «"+key+"»?","Taskbeat",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                {Items.Remove(key);Save();}
            },"Icon");
            DockPanel.SetDock(delete,Dock.Right);head.Children.Add(delete);
            if(list.Count>0){
                var play=Shelf.Action(Shelf.T("Слушать","Play"),()=>_=Shelf.Play(list,list[0]),"PillAccent");
                DockPanel.SetDock(play,Dock.Right);head.Children.Add(play);
            }
            head.Children.Add(Shelf.Text(key+"   ·   "+list.Count,22,"Fg",true));root.Children.Add(head);
            if(list.Count==0)root.Children.Add(Shelf.Text(Shelf.T("В меню трека выберите «В подборку Taskbeat».","Choose Add to a Taskbeat collection in the track menu."),14,"Fg2"));
            foreach(var t in list)root.Children.Add(Shelf.Row(t,list,()=>{list.Remove(t);Save();}));
        }catch(Exception e){AppHost.Toast(e.Message);}
    }
}
