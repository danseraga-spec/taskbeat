using System.Collections.ObjectModel;
using System.Windows.Threading;
using global::Windows.Media.Core;
using global::Windows.Media.Streaming.Adaptive;

namespace CoolPlayer;

public sealed class Track
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Url { get; set; } = "";
    public string? Cover { get; set; }
    public string? CoverBig { get; set; }
    public double Duration { get; init; }
    public string Source { get; init; } = "VK";
    public long OwnerId { get; init; }
    public long AudioId { get; init; }
    public string? AccessKey { get; init; }
    public long AlbumId { get; init; }
    public long AlbumOwnerId { get; init; }
    public string? AlbumAccessKey { get; init; }
    public string? AlbumTitle { get; init; }
    public bool HasLyrics { get; init; }

    public string DurationText => Duration <= 0 ? "" : $"{(int)Duration / 60}:{(int)Duration % 60:00}";
    public bool Playable => Url.Length > 0;
}

/// <summary>
/// Воспроизведение. Два движка:
///   • системный MediaPlayer — аппаратные декодеры, минимум CPU (по умолчанию);
///   • AudioGraph — когда включён эквалайзер (10 полос).
/// В каждом по две «деки» для плавного перехода между треками. Карточку в медиа-панели
/// Windows (её видит остров) ведёт только активная дека.
/// </summary>
sealed class Player : IDisposable
{
    readonly MpDeck[] mp;
    readonly GraphDeck[] gd;
    readonly GraphEngine graph = new();
    readonly SmtcBridge smtc;
    readonly Dispatcher ui;
    readonly Random rnd = new();
    readonly DispatcherTimer tick;
    IDeck[] decks;
    List<Track> order = [];
    int index = -1;
    int loadVersion;
    int cur;
    bool fading, preparing, graphFailed;
    DateTime fadeStart;
    double fadeLen;
    double? pending;
    long savedAt;
    readonly Dictionary<string, Track> library = [];
    bool scanned;
    Track? failedFade;
    bool disposed;

    async void IncludeLocalLibrary()
    {
        if (scanned || !Listening.Settings.Endless) return;
        scanned = true;
        try
        {
            var local = await Task.Run(() => LocalLibrary.ScanAsync());
            if (!disposed) foreach (var t in local) library[t.Id] = t;
        }
        catch (Exception e) { Paths.Trace(e.Message); }
    }

    internal void Checkpoint()
    {
        if (disposed) return;
        if (Current != null && pending == null) IncludeLocalLibrary();
        savedAt = Environment.TickCount64;
        Listening.Save(order, index, Position, false);
    }

    void Sample() => Listening.Sample(Current, Position, pending == null && IsPlaying);

    IDeck Deck => decks[cur];
    IDeck Other => decks[1 - cur];
    bool UseGraph => (SettingsStore.Current.EqEnabled || SettingsStore.Current.Normalize) && !Perf.NoAudioEq && !graphFailed;

    public ObservableCollection<Track> Queue { get; } = [];
    public Track? Current { get; private set; }
    public bool IsPlaying => Deck.Playing;
    public double Position => pending ?? Deck.Position;
    public double Duration => Deck.Duration > 0 ? Deck.Duration : Current?.Duration ?? 0;
    public event Action? Changed;
    public event Action<string>? Error;
    public event Action? SleepChanged;

    // ------------------------------------------------------------------ настройки

    public double Volume
    {
        get => SettingsStore.Current.Volume;
        set
        {
            SettingsStore.Current.Volume = Math.Clamp(value, 0, 1);
            if (!fading) Deck.Gain = SettingsStore.Current.Volume;
        }
    }

    public bool Shuffle
    {
        get => SettingsStore.Current.Shuffle;
        set { SettingsStore.Current.Shuffle = value; RebuildOrder(); SettingsStore.Save(); Changed?.Invoke(); QueueChanged?.Invoke(); }
    }

    public bool RepeatOne
    {
        get => SettingsStore.Current.RepeatOne;
        set { SettingsStore.Current.RepeatOne = value; SettingsStore.Save(); Changed?.Invoke(); }
    }

    public int Crossfade
    {
        get => SettingsStore.Current.CrossfadeSec;
        set { SettingsStore.Current.CrossfadeSec = Math.Clamp(value, 0, 12); SettingsStore.Save(); UpdateTick(); }
    }

    // ------------------------------------------------------------------ эквалайзер

    public bool EqActive => ReferenceEquals(decks, gd);

    /// <summary>Эквалайзер включили/выключили: текущий трек продолжается на другом движке с той же позиции.</summary>
    public void EqChanged()
    {
        if (SettingsStore.Current.EqEnabled || SettingsStore.Current.Normalize) graphFailed = false; // даём графу новый шанс
        if (UseGraph == EqActive) { EqGainsChanged(); return; }
        double pos = Position;
        bool was = IsPlaying;
        StopFade();
        Deck.Unload();
        SelectEngine();
        if (Current != null && index >= 0 && pending == null) _ = LoadAsync(pos, was);
    }

    /// <summary>Полосы поменялись — применяем на лету.</summary>
    public void EqGainsChanged()
    {
        foreach (var d in gd) d.ApplyEq();
    }

    void SelectEngine()
    {
        decks = UseGraph ? gd : mp;
        cur = 0;
        bool g = EqActive;
        foreach (var m in mp) m.Smtc = false;
        if (!g) mp[0].Smtc = true;
        smtc.Enabled = g;
    }

    // ------------------------------------------------------------------ таймер сна

    public DateTime? SleepAt { get; private set; }
    public bool SleepAfterTrack { get; private set; }

    public void SetSleep(int minutes)
    {
        SleepAt = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        SleepAfterTrack = false;
        UpdateTick();
        SleepChanged?.Invoke();
    }

    public void SetSleepAfterTrack()
    {
        SleepAt = null;
        SleepAfterTrack = true;
        SleepChanged?.Invoke();
    }

    void SleepNow()
    {
        SleepAt = null;
        SleepAfterTrack = false;
        Deck.Pause();
        Deck.Gain = Volume;
        SleepChanged?.Invoke();
        Error?.Invoke(L.T("Таймер сна: музыка на паузе"));
    }

    // ------------------------------------------------------------------

    public Player(Dispatcher ui)
    {
        this.ui = ui;
        void N() => ui.InvokeAsync(Next);
        void P() => ui.InvokeAsync(Previous);
        mp = [new MpDeck(N, P), new MpDeck(N, P)];
        gd = [new GraphDeck(graph), new GraphDeck(graph)];
        smtc = new SmtcBridge(() => ui.InvokeAsync(Toggle), N, P, s => ui.InvokeAsync(() => Seek(s)));
        foreach (var d in mp) Wire(d);
        foreach (var d in gd) Wire(d);
        graph.Broken += () => ui.InvokeAsync(() =>
        {
            // устройство вывода сменилось — пересоздаём граф и продолжаем с того же места
            double pos = Position;
            bool was = IsPlaying;
            graph.Reset();
            if (EqActive && Current != null && pending == null) _ = LoadAsync(pos, was);
        });
        decks = mp;
        tick = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(200) };
        tick.Tick += (_, _) => OnTick();
        SelectEngine();
        Deck.Gain = Volume;
        if (Listening.Init() is { } state)
        {
            order = [.. state.Order];
            foreach (var t in order) Queue.Add(t);
            index = state.Index;
            Current = order[index];
            pending = state.Position;
        }
        QueueChanged += Checkpoint;
        Perf.Changed += () => ui.InvokeAsync(EqChanged); // игровой режим может выключать эквалайзер
    }

    void Wire(IDeck d)
    {
        d.Ended += s => ui.InvokeAsync(() =>
        {
            if (disposed || s != Deck || pending != null) return;
            Sample();
            if (SleepAfterTrack) { SleepNow(); return; }
            if (RepeatOne) Seek(0); else Next();
        });
        d.Failed += (s, msg) => ui.InvokeAsync(() =>
        {
            if (disposed || s != Deck) return;
            Error?.Invoke(L.T("Не удалось воспроизвести: ") + msg);
            if (pending != null) { loadVersion++; s.Unload(); return; }
            Next();
        });
        d.StateChanged += s => ui.InvokeAsync(() =>
        {
            if (disposed || s != Deck) return;
            Sample();
            if (!IsPlaying) Checkpoint();
            UpdateTick();
            PushSmtc();
            Changed?.Invoke();
        });
    }

    void PushSmtc()
    {
        if (EqActive) smtc.State(IsPlaying, Position, Duration);
    }

    public void Play(IEnumerable<Track> tracks, Track start)
    {
        var playable = tracks.Where(t => t.Playable).ToList();
        if (playable.Count == 0) return;
        foreach (var t in Queue) library[t.Id] = t;
        foreach (var t in playable) library[t.Id] = t;
        Queue.Clear();
        foreach (var t in playable) Queue.Add(t);
        RebuildOrder(start);
        StopFade();
        _ = LoadAsync();
        QueueChanged?.Invoke();
    }

    void RebuildOrder(Track? first = null)
    {
        first ??= Current;
        order = [.. Queue];
        if (Shuffle)
        {
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            if (first != null && order.Remove(first)) order.Insert(0, first);
        }
        index = first == null ? 0 : Math.Max(0, order.IndexOf(first));
    }

    async Task<MediaSource?> CreateSourceAsync(Track t, int ver)
    {
        if (!t.Playable && t.Source == "VK" && t.AudioId != 0)
        {
            var fresh = await AppHost.Vk.ByIdAsync([t]);
            if (ver != loadVersion) return null;
            if (fresh.FirstOrDefault(x => x.Id == t.Id) is { } source)
            {
                t.Url = source.Url;
                t.Cover = source.Cover;
                t.CoverBig = source.CoverBig;
            }
        }
        if (!t.Playable)
        {
            Error?.Invoke(L.En ? "Track unavailable" : "Трек недоступен");
            return null;
        }
        var uri = new Uri(t.Url);
        if (!t.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase)) return MediaSource.CreateFromUri(uri);
        var r = await AdaptiveMediaSource.CreateFromUriAsync(uri);
        if (ver != loadVersion) return null;
        if (r.Status != AdaptiveMediaSourceCreationStatus.Success)
        {
            Error?.Invoke($"Поток трека недоступен ({r.Status})");
            return null;
        }
        return MediaSource.CreateFromAdaptiveMediaSource(r.MediaSource);
    }

    /// <summary>Загрузить трек в деку. Если граф не справился с потоком — откат на MediaPlayer.</summary>
    async Task<IDeck?> LoadIntoAsync(IDeck deck, Track t, int ver)
    {
        if (deck is GraphDeck && !EqActive) deck = Deck;
        var src = await CreateSourceAsync(t, ver);
        if (src == null || ver != loadVersion) return null;
        if (await deck.LoadAsync(src, t)) return deck;
        if (deck is GraphDeck)
        {
            graphFailed = true;
            Error?.Invoke(L.T("Эквалайзер не поддерживает этот поток — играю без него"));
            SelectEngine();
            src = await CreateSourceAsync(t, ver);
            if (src == null || ver != loadVersion) return null;
            return await Deck.LoadAsync(src, t) ? Deck : null;
        }
        return null;
    }

    async Task LoadAsync(double startAt = 0, bool play = true)
    {
        if (index < 0 || index >= order.Count) return;
        int ver = ++loadVersion;
        var t = order[index];
        failedFade = null;
        IncludeLocalLibrary();
        Sample();
        Listening.Sample(null, 0, false);
        if (Deck.Loaded) Deck.Unload();
        pending = startAt;
        Current = t;
        Checkpoint();
        if (EqActive) smtc.Enabled = true;
        Changed?.Invoke();
        try
        {
            if (await LoadIntoAsync(Deck, t, ver) is not { } d || ver != loadVersion) return;
            d.Gain = Volume;
            // MediaPlayer принимает перемотку после открытия источника.
            if (pending > 0 && d is MpDeck m)
            {
                for (int i = 0; i < 200 && m.Duration <= 0; i++)
                {
                    await Task.Delay(50);
                    if (ver != loadVersion) return;
                }
            }
            if (pending is > 0) d.Seek(pending.Value);
            pending = null;
            History.Add(t);
            if (EqActive) smtc.Show(t);
            if (play) d.Play();
            Sample();
            Changed?.Invoke();
            PushSmtc();
        }
        catch (Exception ex)
        {
            if (ver != loadVersion) return;
            Program.Log(ex);
            Error?.Invoke(L.T("Ошибка воспроизведения"));
        }
    }

    // ------------------------------------------------------------------ плавный переход

    void UpdateTick()
    {
        bool need = fading || IsPlaying;
        tick.Interval = TimeSpan.FromMilliseconds(fading || Crossfade > 0 || SleepAt != null ? 200 : 1000);
        if (need != tick.IsEnabled) tick.IsEnabled = need;
    }

    void OnTick()
    {
        Sample();
        if (Environment.TickCount64 - savedAt >= 15000) Checkpoint();
        if (preparing) return;
        if (SleepAt is { } at && DateTime.Now >= at.AddSeconds(-6))
        {
            double left = (at - DateTime.Now).TotalSeconds;
            if (left <= 0) { SleepNow(); UpdateTick(); return; }
            if (!fading) Deck.Gain = Volume * Math.Clamp(left / 6, 0, 1);
        }

        if (fading)
        {
            double k = Math.Clamp((DateTime.Now - fadeStart).TotalSeconds / fadeLen, 0, 1);
            // равная мощность: синус/косинус — без провала громкости посередине
            Deck.Gain = Volume * Math.Sin(k * Math.PI / 2);
            Other.Gain = Volume * Math.Cos(k * Math.PI / 2);
            if (k >= 1) StopFade();
            return;
        }

        int cf = Crossfade;
        if (cf <= 0 || RepeatOne || SleepAfterTrack || !IsPlaying ||
            (order.Count < 2 && !Listening.Settings.Endless)) return;
        double dur = Duration, pos = Position;
        if (dur < cf * 3 || double.IsNaN(dur)) return;
        if (dur - pos <= cf) _ = StartCrossfadeAsync(cf, dur - pos);
    }

    async Task StartCrossfadeAsync(int cf, double remaining)
    {
        if (fading || preparing || failedFade == Current) return;
        int next = NextIndex(index);
        if (next < 0 || next == index) return;
        preparing = true;
        failedFade = Current;
        int ver = ++loadVersion;
        var t = order[next];
        try
        {
            var incoming = Other;
            var loaded = await LoadIntoAsync(incoming, t, ver);
            if (loaded != incoming || ver != loadVersion || incoming != Other || !IsPlaying ||
                next >= order.Count || order[next] != t) { preparing = false; return; }
            Sample();
            incoming.Gain = 0;
            incoming.Play();

            // меняем активную деку: системная карточка и остров сразу показывают новый трек
            if (Deck is MpDeck a) a.Smtc = false;
            cur = 1 - cur;
            if (Deck is MpDeck b) b.Smtc = true;
            if (EqActive) smtc.Show(t);
            index = next;
            Current = t;
            failedFade = null;
            Sample();
            Checkpoint();
            History.Add(t);
            fadeStart = DateTime.Now;
            fadeLen = Math.Max(1, Math.Min(cf, remaining));
            fading = true;
            preparing = false;
            UpdateTick();
            PushSmtc();
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            preparing = false;
        }
    }

    void StopFade()
    {
        if (!fading && !Other.Loaded) return;
        fading = false;
        Other.Unload();
        Deck.Gain = Volume;
        UpdateTick();
    }

    // ------------------------------------------------------------------ управление

    int NextIndex(int from)
    {
        var bad = SettingsStore.Current.Disliked;
        for (int step = 1; step <= order.Count; step++)
        {
            int i = (from + step) % order.Count;
            if (i == 0 && Listening.Settings.Endless &&
                Listening.Similar(order, library.Values) is { } pick)
            {
                var added = History.Snapshot(pick);
                order.Add(added);
                Queue.Add(added);
                QueueChanged?.Invoke();
                return order.Count - 1;
            }
            if (!bad.Contains(order[i].Id)) return i;
        }
        return -1;
    }

    public void Toggle()
    {
        if (Current == null) return;
        if (pending != null) _ = LoadAsync(pending.Value);
        else if (IsPlaying) { Sample(); Deck.Pause(); StopFade(); }
        else if (Deck.Loaded) Deck.Play();
        else _ = LoadAsync();
        PushSmtc();
    }

    public void Next()
    {
        if (order.Count == 0) return;
        StopFade();
        int n = NextIndex(index);
        if (n < 0) return;
        index = n;
        _ = LoadAsync();
    }

    public void Previous()
    {
        if (order.Count == 0) return;
        StopFade();
        if (Position > 3) { Seek(0); return; }
        index = (index - 1 + order.Count) % order.Count;
        _ = LoadAsync();
    }

    public void Seek(double seconds)
    {
        if (!double.IsFinite(seconds)) return;
        if (pending != null)
        {
            pending = Math.Max(0, seconds);
            Checkpoint();
            Changed?.Invoke();
            return;
        }
        Sample();
        Listening.Sample(null, 0, false);
        StopFade();
        Deck.Seek(seconds);
        PushSmtc();
    }

    /// <summary>Поставить трек следующим в очереди.</summary>
    public void PlayNext(Track t)
    {
        if (!t.Playable) return;
        if (Current == null) { Play([t], t); return; }
        if (t == Current) return;
        int old = order.IndexOf(t);
        if (old >= 0 && old < index) index--;
        order.Remove(t);
        order.Insert(Math.Min(index + 1, order.Count), t);
        if (!Queue.Contains(t)) Queue.Add(t);
        QueueChanged?.Invoke();
    }

    // ------------------------------------------------------------------ очередь

    /// <summary>Что сыграет после текущего (с учётом перемешивания), не больше max.</summary>
    public List<Track> Upcoming(int max = 300)
    {
        var r = new List<Track>();
        if (order.Count == 0 || index < 0) return r;
        for (int i = index + 1; i < order.Count && r.Count < max; i++) r.Add(order[i]);
        return r;
    }

    public event Action? QueueChanged;

    public void JumpTo(Track t)
    {
        int i = order.IndexOf(t);
        if (i < 0) return;
        StopFade();
        index = i;
        _ = LoadAsync();
        QueueChanged?.Invoke();
    }

    public void RemoveFromQueue(Track t)
    {
        if (t == Current) return;
        int i = order.IndexOf(t);
        if (i < 0) return;
        order.RemoveAt(i);
        if (i < index) index--;
        Queue.Remove(t);
        QueueChanged?.Invoke();
    }

    /// <summary>Сдвинуть трек в очереди на delta позиций (в пределах «после текущего»).</summary>
    public void MoveInQueue(Track t, int delta)
    {
        int i = order.IndexOf(t);
        if (i <= index) return;
        int j = Math.Clamp(i + delta, index + 1, order.Count - 1);
        if (j == i) return;
        order.RemoveAt(i);
        order.Insert(j, t);
        QueueChanged?.Invoke();
    }

    public void ClearUpcoming()
    {
        if (index < 0) return;
        foreach (var t in order.Skip(index + 1).ToList()) Queue.Remove(t);
        order.RemoveRange(index + 1, order.Count - index - 1);
        QueueChanged?.Invoke();
    }

    /// <summary>«Не нравится»: запомнить и пропустить, если играет.</summary>
    public void Dislike(Track t)
    {
        var bad = SettingsStore.Current.Disliked;
        if (!bad.Contains(t.Id)) bad.Add(t.Id);
        SettingsStore.Save();
        if (Current?.Id == t.Id) Next();
    }

    public void Dispose()
    {
        tick.Stop();
        disposed = true;
        loadVersion++;
        Sample();
        Listening.Save(order, index, Position, true);
        foreach (var d in mp) d.Dispose();
        foreach (var d in gd) d.Dispose();
        graph.Dispose();
    }
}
