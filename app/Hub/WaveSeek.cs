using System.Windows;
using System.Windows.Media;

namespace CoolPlayer;

public sealed class WaveSeek : FrameworkElement
{
    CancellationTokenSource? work;
    string? path;
    float[]? peaks;
    double progress;

    public WaveSeek()
    {
        Height = 22;
        IsHitTestVisible = false;
        IsVisibleChanged += (_,_) => { if(IsVisible) Refresh(); else Reset(); };
        Unloaded += (_,_) => Reset();
    }

    void Reset()
    {
        work?.Cancel();
        work?.Dispose();
        work = null;
        path = null;
        peaks = null;
        InvalidateVisual();
    }

    internal async void Refresh()
    {
        if(!IsVisible || Perf.Game) { if(path != null) Reset(); return; }
        var t = StageWindow.Current;
        var file = t == null ? null : LocalLibrary.PathOf(t);
        if (file != path) Reset();
        if (file == null) return;
        var player = AppHost.Player;
        double duration = player.Duration > 0 ? player.Duration : t!.Duration;
        if (!(duration > 0)) return;
        double fraction = Math.Clamp(player.Position / duration,0,1);
        if (fraction != progress)
        {
            progress = fraction;
            if (peaks != null) InvalidateVisual();
        }
        if (path != null) return;
        path = file;
        work = new();
        var token = work.Token;
        try
        {
            var result = await Task.Run(() => WaveDecoder.Decode(file,duration,token),token);
            if (token.IsCancellationRequested || result == null) return;
            float max = result.Max();
            if (max <= 0) return;
            for (int i = 0; i < result.Length; i++) result[i] = MathF.Sqrt(result[i]/max);
            peaks = result;
            InvalidateVisual();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (peaks == null || ActualWidth < 3) return;
        int bars = Math.Min(peaks.Length,(int)(ActualWidth/3));
        double step = ActualWidth/bars;
        dc.PushOpacity(.48);
        for (int i = 0; i < bars; i++)
        {
            if (i == (int)(progress*bars)) { dc.Pop(); dc.PushOpacity(.22); }
            double peak = 0;
            for (int j = i*peaks.Length/bars; j < (i+1)*peaks.Length/bars; j++)
                peak = Math.Max(peak,peaks[j]);
            double height = ActualHeight*peak;
            dc.DrawRoundedRectangle(Themes.IsLight?Brushes.Black:Brushes.White,null,new(i*step,(ActualHeight-height)/2,step-1,height),1,1);
        }
        dc.Pop();
    }
}
