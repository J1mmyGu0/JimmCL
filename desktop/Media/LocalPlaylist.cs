using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace JimmCL.Desktop.Media;

/// <summary>JimmCL's local music controls. The list stores references to files the user chose.</summary>
public sealed class LocalPlaylist : IDisposable
{
    private sealed class Settings
    {
        public List<string> Files { get; set; } = [];
        public int Selected { get; set; }
        public int Volume { get; set; } = 40;
        public bool Shuffle { get; set; }
        public int Repeat { get; set; } = 1; // 0 stop at end, 1 repeat list, 2 repeat track
        public bool PauseInGame { get; set; }
    }

    private readonly DesktopContext context;
    private readonly string path;
    private readonly Settings state;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly List<int> order = [];
    private readonly ListBox tracks = new() { MinHeight = 116, MaxHeight = 260 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button play = new();
    private readonly List<Button> actions = [];
    private IAudio? audio;
    private int position;
    private int games;
    private bool paused, resumeAfterGame, disposed;
    private Control? panel;

    public LocalPlaylist(DesktopContext context)
    {
        this.context = context;
        path = Path.Combine(context.Data, "playlist.json");
        try
        {
            state = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(path)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            state = new();
            context.Status(e.Message);
        }
        if (!File.Exists(path) && LocalState.ProgramFolder(context.Data) is { } programFolder)
        {
            try
            {
                var preferences = Maintenance.LegacyGameFolders.ReadSetup(programFolder,context.Data,
                    "UiMusicVolume","UiMusicStop","UiMusicRandom");
                if (int.TryParse(preferences.GetValueOrDefault("UiMusicVolume"),out int volume))
                    state.Volume = Math.Clamp(volume / 10,0,100);
                state.PauseInGame = bool.TryParse(preferences.GetValueOrDefault("UiMusicStop"),out var stop) && stop;
                state.Shuffle = bool.TryParse(preferences.GetValueOrDefault("UiMusicRandom"),out var random) && random;
                state.Files = Discover(LegacyDirectories.Resolve(context.Data,"Musics")).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        state.Files = (state.Files ?? []).Where(IsSupportedPath).Distinct(PathComparer).ToList();
        state.Selected = Math.Clamp(state.Selected, 0, Math.Max(0, state.Files.Count - 1));
        state.Volume = Math.Clamp(state.Volume, 0, 100);
        state.Repeat = Math.Clamp(state.Repeat, 0, 2);
        Reorder();
        timer.Tick += Tick;
    }

    private string T(string cn, string en, string tw) => context.T(cn, en, tw);
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static bool IsSupportedPath(string file) => !string.IsNullOrWhiteSpace(file) &&
        Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\", StringComparison.Ordinal) &&
        !file.StartsWith("//", StringComparison.Ordinal) && !file.Contains('"') && !file.Any(char.IsControl) &&
        Path.GetExtension(file).ToLowerInvariant() is ".mp3" or ".wav" or ".m4a" or ".aac" or ".aiff" or ".flac" or ".ogg" or ".opus" or ".wma";

    private void Save()
    {
        try { LocalState.Write(path, JsonSerializer.SerializeToUtf8Bytes(state)); }
        catch (Exception ex) { context.Status(ex.Message); }
    }

    internal bool HasTracks => state.Files.Count > 0;
    internal bool IsPlaying => audio != null && !paused;
    internal void TogglePlayback() => Run(Toggle);
    internal void NextTrack() => Run(() => Step(1));

    internal static IEnumerable<string> Discover(string folder) =>
        LegacyDirectories.Files(folder).Where(IsSupportedPath).OrderBy(path => path,PathComparer);
    internal string MusicDirectory => Directory.CreateDirectory(LegacyDirectories.Resolve(context.Data,"Musics")).FullName;
    internal async Task RefreshDirectory()
    {
        var directory = MusicDirectory;
        string[] files = await Task.Run(() => Discover(directory).ToArray());
        if (disposed) return;
        var known = new HashSet<string>(state.Files,PathComparer);
        state.Files.AddRange(files.Where(known.Add));
        Reorder();
        RefreshList();
        Save();
    }

    public Control Panel()
    {
        if (panel != null) return panel;
        Button Command(string title, Action handler, bool needsTracks = false)
        {
            var button = new Button { Content = title };
            button.Click += (_, _) => Run(handler);
            if (needsTracks) actions.Add(button);
            return button;
        }
        var add = new Button { Content = T("添加本地音乐", "Choose audio files", "加入本機音樂") };
        add.Click += async (_, _) =>
        {
            try
            {
                if (TopLevel.GetTopLevel(add) is not { } host) return;
                var selected = await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    AllowMultiple = true,
                    FileTypeFilter = [new FilePickerFileType(T("音频文件", "Audio files", "音訊檔案"))
                    { Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.aiff", "*.flac", "*.ogg", "*.opus", "*.wma"] }]
                });
                if (disposed) return;
                foreach (var item in selected)
                {
                    string? file = item.TryGetLocalPath();
                    if (file != null && IsSupportedPath(file) && File.Exists(file) && !state.Files.Contains(file, PathComparer))
                        state.Files.Add(file);
                }
                Reorder();
                RefreshList();
                Save();
            }
            catch (Exception e) { context.Status(e.Message); }
        };
        play.Click += (_, _) => Run(Toggle);
        tracks.DoubleTapped += (_, _) => Run(() =>
        {
            if (tracks.SelectedIndex < 0) return;
            state.Selected = tracks.SelectedIndex;
            Reorder();
            Start();
        });
        var shuffle = new CheckBox { Content = T("随机播放", "Shuffle", "隨機播放"), IsChecked = state.Shuffle };
        shuffle.IsCheckedChanged += (_, _) =>
        {
            state.Shuffle = shuffle.IsChecked == true;
            Reorder();
            Save();
        };
        var repeat = new ComboBox
        {
            ItemsSource = new[] { T("顺序播放", "Play once", "依序播放"), T("列表循环", "Repeat list", "清單循環"),
                T("单曲循环", "Repeat track", "單曲循環") },
            SelectedIndex = state.Repeat
        };
        repeat.SelectionChanged += (_, _) =>
        {
            if (repeat.SelectedIndex < 0) return;
            state.Repeat = repeat.SelectedIndex;
            Save();
        };
        var pause = new CheckBox { Content = T("游戏启动时暂停，退出游戏后继续", "Pause during gameplay and resume on exit", "遊戲啟動時暫停，結束遊戲後繼續"),
            IsChecked = state.PauseInGame };
        pause.IsCheckedChanged += (_, _) =>
        {
            state.PauseInGame = pause.IsChecked == true;
            if (!state.PauseInGame) resumeAfterGame = false;
            Save();
        };
        var volumeLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Text = $"{state.Volume}%" };
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = state.Volume, Width = 210, TickFrequency = 1 };
        volume.ValueChanged += (_, _) =>
        {
            state.Volume = (int)Math.Round(volume.Value);
            volumeLabel.Text = $"{state.Volume}%";
            Run(() => audio?.Volume(state.Volume));
            Save();
        };
        panel = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 12, Margin = new Thickness(25),
                Children =
                {
                    new TextBlock { Text = T("背景音乐", "Background music", "背景音樂"), FontSize = 14, FontWeight = FontWeight.SemiBold },
                    status,
                    new WrapPanel
                    {
                        ItemSpacing = 8, LineSpacing = 8,
                        Children =
                        {
                            Command(T("上一首", "Previous", "上一首"), () => Step(-1), true),
                            play, Command(T("下一首", "Next", "下一首"), () => Step(1), true),
                            Command(T("停止", "Stop", "停止"), Stop, true)
                        }
                    },
                    new WrapPanel { ItemSpacing = 10, LineSpacing = 6, Children =
                    {
                        new TextBlock { Text = T("音量", "Volume", "音量"), VerticalAlignment = VerticalAlignment.Center },
                        volume, volumeLabel, repeat, shuffle
                    }},
                    pause,
                    tracks,
                    new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children =
                    {
                        add, Command(T("从列表移除", "Remove from list", "從清單移除"), Remove, true),
                        Command(T("清空列表", "Clear playlist", "清空清單"), () =>
                        {
                            Stop();
                            state.Files.Clear();
                            state.Selected = 0;
                            Reorder();
                            RefreshList();
                            Save();
                        }, true)
                    }},
                    new TextBlock { Text = T("双击曲目播放。列表只保存文件路径，移除曲目会保留源文件。",
                        "Double-click a track to play. Removing a track keeps the original file.",
                        "按兩下曲目播放。清單只儲存檔案路徑，移除曲目會保留原檔。"), TextWrapping = TextWrapping.Wrap }
                }
            }
        };
        RefreshList();
        return panel;
    }

    private void RefreshList()
    {
        tracks.ItemsSource = state.Files.Select(file => Path.GetFileName(file)).ToArray();
        tracks.SelectedIndex = state.Files.Count == 0 ? -1 : state.Selected;
        play.IsEnabled = state.Files.Count > 0;
        foreach (var button in actions) button.IsEnabled = play.IsEnabled;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        play.Content = audio == null ? T("播放", "Play", "播放") :
            paused ? T("继续", "Resume", "繼續") : T("暂停", "Pause", "暫停");
        if (state.Files.Count == 0)
        {
            status.Text = T("列表为空，请选择本地音频文件。", "Choose local audio files to begin.", "清單為空，請選擇本機音訊檔案。");
            return;
        }
        string mode = audio == null ? T("已停止", "Stopped", "已停止") :
            paused ? T("已暂停", "Paused", "已暫停") : T("正在播放", "Playing", "正在播放");
        status.Text = $"{mode}  ·  {Path.GetFileName(state.Files[state.Selected])}";
    }

    private void Run(Action action)
    {
        if (disposed) return;
        try { action(); }
        catch (Exception e)
        {
            Stop();
            string message = OperatingSystem.IsLinux() && e is (DllNotFoundException or EntryPointNotFoundException)
                ? T("播放本地音乐需要 SDL2 和 SDL2_mixer。", "Local playback requires SDL2 and SDL2_mixer.", "播放本機音樂需要 SDL2 和 SDL2_mixer。")
                : T("无法播放此文件", "Unable to play this file", "無法播放此檔案") + " · " + e.Message;
            status.Text = message;
            context.Status(message);
        }
    }

    private void Remove()
    {
        int index = tracks.SelectedIndex;
        if (index < 0) return;
        if (index == state.Selected) Stop();
        state.Files.RemoveAt(index);
        if (state.Selected > index) state.Selected--;
        state.Selected = Math.Min(state.Selected, Math.Max(0, state.Files.Count - 1));
        Reorder();
        RefreshList();
        Save();
    }

    private void Reorder()
    {
        order.Clear();
        order.AddRange(Enumerable.Range(0, state.Files.Count));
        if (state.Shuffle)
        {
            Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(order));
            if (order.Count > 0)
            {
                int index = order.IndexOf(state.Selected);
                (order[0], order[index]) = (order[index], order[0]);
            }
        }
        position = Math.Max(0, order.IndexOf(state.Selected));
    }

    private void Toggle()
    {
        resumeAfterGame = false;
        if (audio == null)
        {
            if (tracks.SelectedIndex >= 0) state.Selected = tracks.SelectedIndex;
            Reorder();
            Start();
        }
        else Pause(!paused);
    }

    private void Pause(bool value)
    {
        if (audio == null) return;
        audio.Pause(value);
        paused = value;
        RefreshStatus();
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (paused || audio == null) return;
        Run(() =>
        {
            if (!audio.Ended) return;
            if (state.Repeat == 2) Start();
            else if (state.Repeat == 0 && position == order.Count - 1) Stop();
            else Step(1);
        });
    }

    private void Step(int direction)
    {
        if (order.Count == 0) return;
        if (state.Shuffle && direction == 1 && position == order.Count - 1) Reorder();
        position = (position + direction + order.Count) % order.Count;
        state.Selected = order[position];
        Start();
    }

    private void Start()
    {
        Stop();
        if (state.Files.Count == 0) return;
        var file = state.Files[state.Selected];
        if (!IsSupportedPath(file) || !File.Exists(file)) throw new FileNotFoundException(Path.GetFileName(file));
        tracks.SelectedIndex = state.Selected;
        audio = OperatingSystem.IsWindows() ? new WindowsAudio() : OperatingSystem.IsMacOS() ? new MacAudio() :
            OperatingSystem.IsLinux() ? new LinuxAudio() : throw new PlatformNotSupportedException();
        audio.Play(file, state.Volume);
        timer.Start();
        Save();
        RefreshStatus();
    }

    private void Stop()
    {
        timer.Stop();
        paused = resumeAfterGame = false;
        var previous = audio;
        audio = null;
        try { previous?.Dispose(); }
        catch (Exception e) { context.Status(e.Message); }
        RefreshStatus();
    }

    public void OnGameStarted() => OnUi(() =>
    {
        games++;
        if (games != 1 || audio == null || paused || !state.PauseInGame) return;
        Pause(true);
        resumeAfterGame = true;
    });

    public void OnGameExited() => OnUi(() =>
    {
        if (games > 0) games--;
        if (games != 0 || !resumeAfterGame) return;
        resumeAfterGame = false;
        Pause(false);
    });

    private void OnUi(Action callback)
    {
        if (Dispatcher.UIThread.CheckAccess()) Run(callback);
        else Dispatcher.UIThread.Post(() => Run(callback));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Tick -= Tick;
        Stop();
    }

    private interface IAudio : IDisposable
    {
        void Play(string file, int volume);
        bool Ended { get; }
        void Pause(bool value);
        void Volume(int value);
    }

    // Use MCI's per-device mixer. Never change the global Windows output volume.
    private sealed class WindowsAudio : IAudio
    {
        [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint Send(string command, StringBuilder? result, int length, IntPtr callback);
        [DllImport("winmm.dll", EntryPoint = "mciGetErrorStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool Explain(uint error, StringBuilder output, int length);

        private readonly string alias = "jimm" + Guid.NewGuid().ToString("N");
        private bool open;
        private static string Command(string command)
        {
            var message = new StringBuilder(256);
            uint error = Send(command, message, message.Capacity, IntPtr.Zero);
            if (error != 0)
            {
                Explain(error, message, message.Capacity);
                throw new InvalidOperationException(message.ToString());
            }
            return message.ToString();
        }

        public void Play(string file, int volume)
        {
            Command($"open \"{file}\" type mpegvideo alias {alias}");
            open = true;
            Volume(volume);
            Command($"play {alias}");
        }

        public bool Ended => Command($"status {alias} mode").Equals("stopped", StringComparison.OrdinalIgnoreCase);
        public void Volume(int value) => Command($"setaudio {alias} volume to {value * 10}");
        public void Pause(bool value) => Command((value ? "pause " : "resume ") + alias);
        public void Dispose()
        {
            if (open) Command($"close {alias}");
            open = false;
        }
    }

    // AVAudioPlayer is a local-file player available in macOS AVFoundation.
    private sealed class MacAudio : IAudio
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC, EntryPoint = "objc_getClass")] private static extern IntPtr Class(string name);
        [DllImport(ObjC, EntryPoint = "sel_registerName")] private static extern IntPtr Selector(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Get(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Call(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte Bool(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendText(IntPtr receiver, IntPtr selector,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendUrl(IntPtr receiver, IntPtr selector, IntPtr argument);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Init(IntPtr receiver, IntPtr selector, IntPtr url, IntPtr error);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void SetFloat(IntPtr receiver, IntPtr selector, float value);
        private static readonly Lazy<IntPtr> Framework = new(() =>
            NativeLibrary.Load("/System/Library/Frameworks/AVFoundation.framework/AVFoundation"));
        private IntPtr player;

        public void Play(string file, int volume)
        {
            _ = Framework.Value;
            var pool = Get(Class("NSAutoreleasePool"), Selector("new"));
            try
            {
                var name = SendText(Class("NSString"), Selector("stringWithUTF8String:"), file);
                var url = SendUrl(Class("NSURL"), Selector("fileURLWithPath:"), name);
                var instance = Get(Class("AVAudioPlayer"), Selector("alloc"));
                player = Init(instance, Selector("initWithContentsOfURL:error:"), url, IntPtr.Zero);
                if (player == IntPtr.Zero) throw new InvalidDataException(Path.GetFileName(file));
                Volume(volume);
                Pause(false);
            }
            finally { Call(pool, Selector("drain")); }
        }

        public bool Ended => Bool(player, Selector("isPlaying")) == 0;
        public void Pause(bool value)
        {
            if (value) Call(player, Selector("pause"));
            else if (Bool(player, Selector("play")) == 0) throw new InvalidOperationException("AVAudioPlayer");
        }
        public void Volume(int value) => SetFloat(player, Selector("setVolume:"), value / 100f);
        public void Dispose()
        {
            if (player == IntPtr.Zero) return;
            Call(player, Selector("stop"));
            Call(player, Selector("release"));
            player = IntPtr.Zero;
        }
    }

    private sealed class LinuxAudio : IAudio
    {
        private const string SDL = "libSDL2-2.0.so.0";
        private const string Mixer = "libSDL2_mixer-2.0.so.0";
        private const uint AudioSubsystem = 0x10;
        [DllImport(SDL)] private static extern int SDL_InitSubSystem(uint flags);
        [DllImport(SDL)] private static extern void SDL_QuitSubSystem(uint flags);
        [DllImport(SDL)] private static extern IntPtr SDL_GetError();
        [DllImport(Mixer)] private static extern int Mix_OpenAudio(int frequency, ushort format, int channels, int samples);
        [DllImport(Mixer)] private static extern IntPtr Mix_LoadMUS([MarshalAs(UnmanagedType.LPUTF8Str)] string file);
        [DllImport(Mixer)] private static extern int Mix_PlayMusic(IntPtr music, int loops);
        [DllImport(Mixer)] private static extern int Mix_PlayingMusic();
        [DllImport(Mixer)] private static extern int Mix_VolumeMusic(int volume);
        [DllImport(Mixer)] private static extern void Mix_PauseMusic();
        [DllImport(Mixer)] private static extern void Mix_ResumeMusic();
        [DllImport(Mixer)] private static extern int Mix_HaltMusic();
        [DllImport(Mixer)] private static extern void Mix_FreeMusic(IntPtr music);
        [DllImport(Mixer)] private static extern void Mix_CloseAudio();
        private bool initialized, open;
        private IntPtr track;
        private static Exception Error() => new InvalidOperationException(Marshal.PtrToStringUTF8(SDL_GetError()));

        public void Play(string file, int volume)
        {
            if (SDL_InitSubSystem(AudioSubsystem) != 0) throw Error();
            initialized = true;
            if (Mix_OpenAudio(44100, BitConverter.IsLittleEndian ? (ushort)0x8010 : (ushort)0x9010, 2, 2048) != 0) throw Error();
            open = true;
            track = Mix_LoadMUS(file);
            if (track == IntPtr.Zero) throw Error();
            Volume(volume);
            if (Mix_PlayMusic(track, 0) != 0) throw Error();
        }

        public bool Ended => Mix_PlayingMusic() == 0;
        public void Volume(int value) => Mix_VolumeMusic((int)Math.Round(value * 1.28));
        public void Pause(bool value)
        {
            if (value) Mix_PauseMusic();
            else Mix_ResumeMusic();
        }

        public void Dispose()
        {
            if (track != IntPtr.Zero)
            {
                Mix_HaltMusic();
                Mix_FreeMusic(track);
                track = IntPtr.Zero;
            }
            if (open) Mix_CloseAudio();
            if (initialized) SDL_QuitSubSystem(AudioSubsystem);
            open = initialized = false;
        }
    }
}
