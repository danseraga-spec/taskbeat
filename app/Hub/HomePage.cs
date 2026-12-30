using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CoolPlayer.Shelf;

namespace CoolPlayer;

internal sealed class HomePage:UserControl
{
    readonly StackPanel root=new(){Margin=new(24,0,24,24)};
    public HomePage()
    {
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Loaded+=(_,_)=>{History.Changed+=Refresh;Refresh();};
        Unloaded+=(_,_)=>History.Changed-=Refresh;
    }

    static void Go(string key)=>AppHost.Hub?.Navigate(key);
    void Refresh()
    {
        root.Children.Clear();
        var tracks=History.Items.Select(x=>x.Track).DistinctBy(x=>(x.Source,x.Id)).Take(12).ToList();
        bool winter=Themes.Winter;
        var banner=new Border{CornerRadius=new(15),Height=216,ClipToBounds=true};
        banner.Background=new LinearGradientBrush(
            winter?Color.FromRgb(8,40,44):Color.FromRgb(48,29,25),
            winter?Color.FromRgb(29,91,90):Color.FromRgb(168,76,29),-25);
        var hero=new Grid();
        banner.Child=hero;root.Children.Add(banner);
        var art=new Sleeve();
        hero.Children.Add(art);
        var stack=new StackPanel{Margin=new(29,0,0,0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
        stack.Children.Add(new TextBlock{Text=winter?"TASKBEAT    /    WINTER":"TASKBEAT    /    MIX",Foreground=Brushes.Wheat,FontSize=11,FontWeight=FontWeights.Bold});
        stack.Children.Add(new TextBlock{Text=winter?T("Зимний микс","Winter mix"):T("Твоя волна","Your mix"),Foreground=Brushes.White,
            FontSize=36,FontWeight=FontWeights.Bold,Margin=new(0,5,0,0)});
        stack.Children.Add(new TextBlock{Text=tracks.Count>0?T("Из недавних прослушиваний","From your recent plays"):T("Собери свою музыкальную коллекцию","Build your music collection"),
            Foreground=Brushes.White,Opacity=.8,FontSize=14,Margin=new(0,2,0,19)});
        var play=Shelf.Action(tracks.Count>0?T("▶   Перемешать","▶   Shuffle"):T("Открыть музыку","Browse music"),()=>{
            if(tracks.Count==0)Go(AppHost.Vk.LoggedIn?"vk:my":"local");
            else {var shuffled=tracks.OrderBy(_=>Random.Shared.Next()).ToList();_=Shelf.Play(shuffled,shuffled[0]);}
        },"PillAccent");
        play.Padding=new(22,11,22,11);play.HorizontalAlignment=HorizontalAlignment.Left;
        stack.Children.Add(play);hero.Children.Add(stack);

        var tiles=new UniformGrid{Columns=3,Margin=new(-4,14,-4,0)};
        root.Children.Add(tiles);
        void Tile(string key,string glyph,string label,string color)
        {
            var panel=new DockPanel();
            var icon=new TextBlock{Text=glyph,FontSize=19,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            icon.SetResourceReference(FontFamilyProperty,"Icons");
            var c=(Color)ColorConverter.ConvertFromString(color);
            panel.Children.Add(new Border{Width=42,Height=42,Margin=new(0,0,12,0),CornerRadius=new(8),Child=icon,
                Background=new LinearGradientBrush(c,Color.FromRgb((byte)(c.R*.44),(byte)(c.G*.44),(byte)(c.B*.44)),50)});
            panel.Children.Add(Text(label,14,"Fg",true));
            var b=Shelf.Action(panel,()=>Go(key),"ShelfButton");b.Margin=new(4);b.SetResourceReference(BackgroundProperty,"Panel2");tiles.Children.Add(b);
        }
        Tile("vk:my","\uEB51",L.T("Моя музыка"),"#418BED");
        Tile("collections","\uE8B7",L.T("Мои подборки"),"#A877EF");
        Tile("local","\uE7F8",L.T("На компьютере"),"#3CAB90");
        Tile("vk:recs","\uE734",L.T("Рекомендации"),"#D5664B");
        Tile("vk:queue","\uE8FD",L.T("Очередь"),"#CC9634");
        Tile("stats","\uE9D2",L.T("Статистика"),"#468DAD");
        var heading=new DockPanel{Margin=new(2,20,0,10)};
        var history=Shelf.Action(tracks.Count>0?L.T("История"):L.T("Звук"),()=>Go(tracks.Count>0?"vk:history":"audio"));
        DockPanel.SetDock(history,Dock.Right);heading.Children.Add(history);
        heading.Children.Add(Text(tracks.Count>0?T("Недавно слушали","Recently played"):T("Музыкальные сервисы","Music services"),21,"Fg",true));
        root.Children.Add(heading);
        if(tracks.Count==0)
        {
            var services=new UniformGrid{Columns=4};
            foreach(var (key,title,shade) in new[]{("web:youtube","YouTube","#972533"),("web:soundcloud","SoundCloud","#AA4B1D"),("web:yandex",L.T("Яндекс Музыка"),"#745292"),("remote","Spotify","#176346")})
            {
                var label=Text(title,15,"Fg",true);label.Foreground=Brushes.White;label.HorizontalAlignment=HorizontalAlignment.Center;
                var b=Shelf.Action(label,()=>Go(key),"ShelfButton");
                b.Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString(shade));b.Margin=new(3);b.Height=84;services.Children.Add(b);
            }
            root.Children.Add(services);
        }
        else foreach(var t in tracks)root.Children.Add(Row(t,tracks));
    }
}
