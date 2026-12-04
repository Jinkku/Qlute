using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

public class DanceCounter {
        public int time {get;set;}
        public bool flash {get;set;}
}

public partial class SettingsOperator : Node
{
    public string[] args { get; set; }
    public static int Rank = 0;
    public static int RankScore = 0;
    public static int OldScore = 0;
    public static int ranked_points = 0;
    public static int OldRank = 0;
    public static int Oldpp = 0;
    public static int OldLevel { get; set; } = 0;
    public static int Level { get; set; } = 0;
    public static int OldCombo { get; set; } = 0;
    public static string ProfilePictureURL { get; set; } = null;
    public static string CardBorderURL { get; set; } = null;
    public static int OCombo { get; set; } = 0;
    public static float OldAccuracy { get; set; } = 0;
    public static float OAccuracy { get; set; } = 0f;
    public static bool JustPlayedScore {get; set;}
    
    public static string homedir = OS.GetUserDataDir().Replace("\\", "/");
    public static string tempdir => homedir + "/temp";
    public static string beatmapsdir => homedir + "/beatmaps";
    public static string exportdir => homedir + "/exports";
    public static readonly float ppbase = 0.035f;
    public static readonly float ppv2base = 0.045f;
    public static string downloadsdir => homedir + "/downloads";
    public static string replaydir => homedir + "/replays";
    public static string screenshotdir => homedir + "/screenshots";
    public static string skinsdir => homedir + "/skins";
    public static string settingsfile => homedir + "/settings.cfg";
    public static string Qlutedb => homedir + "/qlute.db";
    public static float levelweight = 0.0084f;
    public static bool loopaudio = false;
    public static bool jukebox = false;
    public static string GameChecksum { get; set; }
    public int scrollspeed { get; set; }
    public static bool SpectatorMode { get; set; } = false;
    public static float AllMiliSecondsFromBeatmap { get; set; }
    public static float MiliSecondsFromBeatmap { get; set; }
    public static int MiliSecondsFromBeatmapTimes { get; set; }
    public static List<BeatmapLegend> Beatmaps = new List<BeatmapLegend>();
    public static float AudioOffset { get; set; } = 0;
    /// <summary>
    /// 1 = Online,
    /// 0 = Local
    /// 2 = Don't Reload
    /// </summary>
    public static int LeaderboardType = 1;
    public static bool NoConnectionToGameServer { get; set; }
    public static bool inGameplay { get; set; }
    private int UnfocusedFPS = 15;
    private bool Unfocused { get; set; }

    // Launch with `-- --uncapped` to force unlimited FPS regardless of saved settings/focus (benchmarking).
    public static readonly bool Bench = OS.GetCmdlineUserArgs().Contains("--bench");
    public static readonly bool ForceUncapped = Bench || OS.GetCmdlineUserArgs().Contains("--uncapped");
    public void RefreshFPS()
    {
        if (ForceUncapped)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            return;
        }
        if (Unfocused) return;
        var fps = int.TryParse(GetSetting("fpsmode").ToString(), out int fpsm) ? (int)fpsm : 1;
        if (fps == 0)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled);
            Engine.MaxFps = 0; // vsync is the limiter; clear any previous cap
        }
        else if (fps == 1)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = (int)DisplayServer.ScreenGetRefreshRate() * 2;
        }
        else if (fps == 2)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = (int)DisplayServer.ScreenGetRefreshRate() * 4;
        }
        else if (fps == 3)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = (int)DisplayServer.ScreenGetRefreshRate() * 8;
        }
        else if (fps == 4)
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0; // Unlimited FPS
        }
    }
    public static Dictionary<string, object> Configuration { get; set; } = new Dictionary<string, object>
    {
        { "scaled", false },
        { "windowmode", 0 },
        { "master", 80 },
        { "audiodevice", "Default" }, // Settings > Audio: sound output (AudioPlayer.SetOutputDevice)
        { "sample", 80 },
        { "backgrounddim", 70 },
        { "audiooffset", 0 },
        { "skin", null },
        { "username", null },
        { "password", null },
        { "stayloggedin", true },
        { "api", "https://qlute.jinkku.moe/" },
        { "client-id", null },
        { "client-secret", null },
        { "scrollspeed", (int)20 }, // osu!mania scale 1..40 (ScrollSpeed.cs)
        { "fpsmode", 1 },
        { "showfps", false },
        { "showunicode", false },
        { "hidehud", false },
        { "hidedevintro", false },
        { "discord-rpc", false },  // off until the player turns it on (first-launch privacy prompt)
        { "gamepath", "" },
        { "leaderboardtype", 1 },
        { "dflashing", 0 },
        { "ddarkening", 0 },
        { "dfadeout", 0 },
        { "updatebranch", "stable" },
        { "Key0", "D" },
        { "Key1", "F" },
        { "Key2", "J" },
        { "Key3", "K" },
        { "TapKey0", "Z" },
        { "TapKey1", "X" },
        { "gamemode", 0 },
        { "lanchat", false },     // show up in the LAN chat (off = invisible on the network); asked on first launch
        { "lannickname", "" },    // name used on LAN when not logged in
        { "onlinechat", true },   // connect to the server's chat while logged in
        { "crashreports", false }, // send crash reports to Sentry; off until the player agrees
        { "privacyprompted", false }, // the first-launch privacy prompt was answered
        { "storyboard", true },    // play beatmap storyboards (and .ogv videos)
        { "beatmapshader", true }, // apply the shader a beatmap ships (made in the Create editor)
        { "notifseen", "" },        // "username:id" of the last website notification shown in game (ServerNotifications)
        { "lastbeatmap", "" },      // .osu path of the last selected map, selected again on the next launch
        { "songfilter", "" },       // song select sort + filters (SongFilter, JSON)
        { "pauseonfocusloss", true }, // pause a solo play when the window loses focus (FocusPause)
        { "missflash", true },     // the screen flashes red on a miss (Gameplay.MissFlash)
    };
    public Dictionary<string, object> Configurationbk { get; set; }

    private float QuitSpeed = 0.5f;
    public void Quit()
    {
        toppaneltoggle(false);
        var tween = CreateTween();
        tween.SetParallel(true);
        tween.SetTrans(Tween.TransitionType.Cubic);
        tween.SetEase(Tween.EaseType.Out);
        var tmp = GetTree().CurrentScene.GetNode<Control>(".");
        tmp.PivotOffset = tmp.Size / 2;
        tween.TweenProperty(GetTree().CurrentScene, "modulate:a", 0f, QuitSpeed);
        tween.TweenProperty(GetTree().CurrentScene, "scale", tmp.Scale / 1.5f, QuitSpeed);
        tween.TweenProperty(GetTree().CurrentScene, "rotation", 0.25f, QuitSpeed);
        if (float.IsFinite(AudioPlayer.Instance.VolumeDb))
            tween.TweenProperty(AudioPlayer.Instance, "volume_db", -40f, QuitSpeed);
        tween.TweenCallback(Callable.From(() => GetTree().Quit())).SetDelay(QuitSpeed + 0.5f);
    }

    public static List<string> Images = new List<string>();
    public static void ParseBackgroundDefault()
    {
        string folderPath = "res://DefaultWallpaper/";
        Images.Clear();

        using var dir = DirAccess.Open(folderPath);
        if (dir != null)
        {
            dir.ListDirBegin();
            string fileName;

            while ((fileName = dir.GetNext()) != "")
            {
                if (!dir.CurrentIsDir())
                {
                    // Exported builds list "x.png.import"/".remap" instead of the source file
                    fileName = fileName.Replace(".import", "").Replace(".remap", "");
                    if (Images.Contains(folderPath + fileName)) continue;
                    // Filter common image formats
                    if (fileName.EndsWith(".png") || fileName.EndsWith(".jpg") || fileName.EndsWith(".jpeg") || fileName.EndsWith(".webp"))
                    {
                        Images.Add(folderPath + fileName);
                    }
                }
            }

            dir.ListDirEnd();
        }

        if (Images.Count == 0)
        {
            GD.PrintErr("No images found.");
            return;
        }
    }
    public static Texture2D GetNullImage()
    {
        // Scan the folder once; the list doesn't change at runtime
        if (Images.Count == 0)
            ParseBackgroundDefault();
        // Step 2: Pick random image
        var rng = new Random();
        GD.Print("Picking random default image.");
        if (Images.Count == 0)
        {
            GD.PrintErr("No default wallpapers found in res://DefaultWallpaper/");
            return null;
        }
        string randomImagePath = Images[rng.Next(Images.Count)];

        GD.Print("Loading: " + randomImagePath);

        // Step 3: Load it
        return GD.Load<Texture2D>(randomImagePath);
    }

    public static Texture2D LoadImage(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            Notify.Post("Image could not be loaded, because it doesn't exist!");
            return GetNullImage();
        }

        try
        {
            using var image = Image.LoadFromFile(path);
            if (image == null)
            {
                GD.Print("Image return null");
                return GetNullImage();
            }
            else
            {
                GD.Print("Image found displaying it now");
                return ImageTexture.CreateFromImage(image);
            }
        }
        catch (Exception)
        {
            Notify.Post("Failed to load image!", Type: NotificationIcons.NotificationType.Warning);
            return GetNullImage();
        }
    }
    public static int RndSongID() {
        int id = new Random().Next(0, Beatmaps.Count);
        return id;
    }
    public static bool CreateSelectingBeatmap { get; set; }
    public static bool MultiSelectingBeatmap { get; set; }
    public static bool Start_reloadLeaderboard { get; set; } = false;
    public static List<int> MarathonMapPaths { get; set; } = new List<int>();
    public static bool Marathon { get; set; } = false; // Marathon mode flag
    public static int MarathonID { get; set; } = -1; // ID of the current marathon song
    public static int PerfectJudge { get; set; } = 120; // Judge Perfect
    public static readonly int PerfectJudgeMin = PerfectJudge;
    public static int GreatJudge { get; set; } = -1; // Judge Great
    public static int MehJudge { get; set; } = -1; // Judge Meh

    public static void ReloadInfo()
    {
        if (Beatmaps.Count > 0 && SessionConfig.SongID != -1)
        {
            var beatmap = Beatmaps[SessionConfig.SongID];
            bool unicode = Check.CheckBoolValue(GetSetting("showunicode")?.ToString() ?? "false");
            SessionConfig.BeatmapTitle = unicode && !string.IsNullOrWhiteSpace(beatmap.TitleUnicode) ? beatmap.TitleUnicode : beatmap.Title;
            SessionConfig.BeatmapArtist = unicode && !string.IsNullOrWhiteSpace(beatmap.ArtistUnicode) ? beatmap.ArtistUnicode : beatmap.Artist;
        }
    }
    [Signal]
    public delegate void BackgroundChangedEventHandler();

    /// <summary>
    /// For weird things in home menu.
    /// </summary>
    private long SongPauser { get; set; } = 0;

    private int _bgLoadGen;

    // Decode the background off the main thread (like MusicCard), then swap it in on the main thread
    private async void LoadBackgroundAsync(string path, int gen)
    {
        Image data = null;
        try { data = await Task.Run(() => Image.LoadFromFile(path)); }
        catch (Exception e) { GD.PrintErr($"[Qlute] Couldn't load background {path}: {e.Message}"); }
        CallDeferred(MethodName.ApplyLoadedBackground, data, gen);
    }

    private void ApplyLoadedBackground(Image data, int gen)
    {
        if (gen != _bgLoadGen) { data?.Dispose(); return; } // the player already picked another song
        if (data == null || data.IsEmpty())
        {
            data?.Dispose();
            Notify.Post("Failed to load image!", Type: NotificationIcons.NotificationType.Warning);
            SessionConfig.Background = GetNullImage();
            SessionConfig.BackgroundChecksum = null;
        }
        else
        {
            SessionConfig.Background = ImageTexture.CreateFromImage(data);
            data.Dispose();
        }
        EmitSignal(SignalName.BackgroundChanged);
    }

    public void SelectSongID(int id, float seek = -1, bool ishome = false)
    {
        if (ishome && DateTimeOffset.UtcNow.ToUnixTimeSeconds() > SongPauser)
        {
            SongPauser = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
        else if (ishome) return;
        if (Beatmaps.ElementAt(id) != null && SessionConfig.SongID != id)
        {
            ApiOperator.LeaderboardStatus = 0; // Reset leaderboard status
            ApiOperator.LeaderboardList.Clear(); // Clear the leaderboard list
            if (!Marathon) MarathonMapPaths.Clear(); // Clear marathon map paths if not in marathon mode
            Start_reloadLeaderboard = true;
            var beatmap = Beatmaps[id];
            SessionConfig.BeatmapURL = beatmap.Rawurl;
            // "Show original language" on: the unicode title/artist where the map has them, else the romanised ones.
            // (It used to show unicode whenever a map had it, ignoring the setting, and kept the previous map's
            // title when only one of the two existed.)
            bool unicode = Check.CheckBoolValue(GetSetting("showunicode")?.ToString() ?? "false");
            SessionConfig.BeatmapTitle = unicode && !string.IsNullOrWhiteSpace(beatmap.TitleUnicode) ? beatmap.TitleUnicode : beatmap.Title;
            SessionConfig.BeatmapArtist = unicode && !string.IsNullOrWhiteSpace(beatmap.ArtistUnicode) ? beatmap.ArtistUnicode : beatmap.Artist;
            SessionConfig.BeatmapDifficultyName = beatmap.Version;
            SessionConfig.bpm = (int)beatmap.Bpm;
            Gameplaycfg.TimeTotalGame = beatmap.Timetotal * 0.001f;
            SessionConfig.BeatmapMapper = beatmap.Mapper;
            Gameplaycfg.BeatmapAccuracy = (int)beatmap.Accuracy;
            Gameplaycfg.NoteCount = (int)beatmap.NoteCount;
            //Gameplaycfg.SampleSet = beatmap.SampleSet;
            Gameplaycfg.SampleSet = SampleSet.Type[1];
            SessionConfig.LevelRating = beatmap.Levelrating;
            SessionConfig.BeatmapID =  beatmap.BeatmapID;
            SessionConfig.BeatmapSetID = beatmap.BeatmapSetID;
            //SessionConfig.GameMode = beatmap.GameModeID; 
            SessionConfig.GameMode = GetSelectedGameMode(); // Mode picked in song select (0 Mania, 1 Taiko, 3 Tap!)
            SessionConfig.SongID = id;
            if (!Marathon && !SpectatorMode && !string.IsNullOrEmpty(beatmap.Rawurl)) SetSetting("lastbeatmap", beatmap.Rawurl); // reopened on next launch
            string bgpath = beatmap.Path.PathJoin(beatmap.Background ?? "");
            // Identify the background by path + last write time instead of hashing the file
            string bgKey = null;
            if (!string.IsNullOrEmpty(beatmap.Background) && System.IO.File.Exists(bgpath))
                bgKey = bgpath + "|" + System.IO.File.GetLastWriteTimeUtc(bgpath).Ticks;

            int bgGen = ++_bgLoadGen; // a newer selection makes older loads stale
            if (bgKey == null)
            {
                SessionConfig.Background = SettingsOperator.GetNullImage();
                SessionConfig.BackgroundChecksum = null;
                EmitSignal(SignalName.BackgroundChanged);
            }
            else if (SessionConfig.BackgroundChecksum != bgKey)
            {
                SessionConfig.BackgroundChecksum = bgKey;
                LoadBackgroundAsync(bgpath, bgGen);
            }
            else
            {
                EmitSignal(SignalName.BackgroundChanged);
            }
            if (seek == -1)
            {
                seek = beatmap.PreviewTime;
            }
            Gameplaycfg.maxpp = beatmap.PpFor(SessionConfig.GameMode);

            string audioPath = beatmap.Path + "" + beatmap.Audio;
            AudioPlayer.LoadMusic(audioPath, seek);
            
            ApiOperator.CheckBeatmapRankStatus();
        }
        else if (SessionConfig.SongID != id) { GD.PrintErr("Can't select a song that don't exist :/"); }
        else if (SessionConfig.SongID == id)
        {
            GD.PrintErr("The song is already picked :^");
        }
    }

    public static int GetSelectedGameMode() =>
        int.TryParse(GetSetting("gamemode")?.ToString(), out int gm) ? gm : 0;

    public static string ReturnGameModeTscn(int mode)
    {
        switch (mode)
        {
            case 1 : return "res://Panels/GameModes/Taiko.tscn";
            case 3 : return "res://Panels/GameModes/Tap.tscn";
        }

        return "res://Panels/GameModes/Mania.tscn";
    }
    
    public static float TimeCap = 120;

    /// <summary>Level 1..100 from the map's NoMod SS pp (Lv 1 &lt;= 5.5pp, Lv 100 &gt;= 1650pp), the same scale in every mode.</summary>
    public static float GetLevelRating(float pp) => Game.PerformanceCalculator.LevelFromPp(pp);
    /// <summary>
    /// Level of the selected map with the selected mods and speed (still 1..100), from <see cref="GetMaxPpWithMods"/>.
    /// </summary>
    public static int GetLevelWithMods() => Game.PerformanceCalculator.LevelFromPp(GetMaxPpWithMods());

    private static (int song, int mode, string alias, double rate) _maxPpKey = (-1, -1, null, 0);
    private static double _maxPpValue;
    private static (string path, int mode) _chartKey;
    private static Game.HitObjectPerformance.Chart _chart;
    /// <summary>
    /// Exact pp of an SS on the selected map in the selected mode, with the selected mods and speed
    /// (stars recomputed at the rate, pp mod factors). Mania is the same number the server computes.
    /// Cached per map/mode/mods/speed.
    /// </summary>
    public static double GetMaxPpWithMods()
    {
        if (SessionConfig.SongID < 0 || SessionConfig.SongID >= Beatmaps.Count) return 0;
        string alias = ModsOperator.AliasOf(ModsOperator.Mods);
        double rate = Game.PerformanceCalculator.GetRate(alias, AudioPlayer.Instance.PitchScale);
        int mode = GetSelectedGameMode();
        var key = (SessionConfig.SongID, mode, alias, rate);
        if (key == _maxPpKey) return _maxPpValue;
        _maxPpValue = MaxPpWithMods(Beatmaps[SessionConfig.SongID], mode, alias, rate, cacheChart: true);
        _maxPpKey = key;
        return _maxPpValue;
    }

    /// <summary>
    /// SS pp of <paramref name="beatmap"/> in <paramref name="mode"/> with mods <paramref name="alias"/> at <paramref name="rate"/>.
    /// Safe off the main thread with <paramref name="cacheChart"/> false (the Taiko / Tap! chart is then parsed and dropped).
    /// </summary>
    public static double MaxPpWithMods(BeatmapLegend beatmap, int mode, string alias, double rate, bool cacheChart)
    {
        if (mode is 1 or 3)
        {
            var chart = cacheChart ? ChartFor(beatmap, mode) : ParseChart(beatmap, mode);
            return chart != null
                ? Game.HitObjectPerformance.MaxPerformance(chart, rate, alias)
                : beatmap.PpFor(mode) * Game.PerformanceCalculator.PpMultiplier(alias);
        }
        var notes = beatmap.RatedNotes;
        return notes.Count > 0
            ? Game.PerformanceCalculator.MaxPerformance(Game.PerformanceCalculator.StarRating(notes, rate), notes.Count, alias)
            : beatmap.pp * Game.PerformanceCalculator.PpMultiplier(alias);
    }

    private static Game.HitObjectPerformance.Chart ParseChart(BeatmapLegend beatmap, int mode)
    {
        if (string.IsNullOrEmpty(beatmap.Rawurl)) return null;
        try { return Game.HitObjectPerformance.FromLines(System.IO.File.ReadAllText(beatmap.Rawurl).Split('\n'), mode); }
        catch (Exception e) { GD.PrintErr($"[Qlute] Couldn't rate {beatmap.Rawurl}: {e.Message}"); return null; }
    }

    /// <summary>The map as Taiko / Tap! plays it, for its pp at other speeds (the last one is kept).</summary>
    private static Game.HitObjectPerformance.Chart ChartFor(BeatmapLegend beatmap, int mode)
    {
        if (string.IsNullOrEmpty(beatmap.Rawurl)) return null;
        if (_chartKey == (beatmap.Rawurl, mode)) return _chart;
        _chart = ParseChart(beatmap, mode);
        _chartKey = (beatmap.Rawurl, mode);
        return _chart;
    }
    public static double Get_ppvalue(int max, int great, int meh, int bad, float multiplier = 1, int combo = 0, double TimeTotal = 0)
    {
        //bad = Math.Max(1,bad);
        var ppvalue = 0.0;
        ppvalue = max * ppbase;
        ppvalue -= ppbase / 2 * great;
        ppvalue -= ppbase / 3 * meh;
        ppvalue -= ppbase * bad;
        ppvalue += combo * ppbase;
        ppvalue *= multiplier;
        //ppvalue /= 1 + (int)(TimeTotal / TimeCap); FutureRelease
        return Math.Max(0, ppvalue);
    }

    public static int ConvertModeIDFromOsu(int Mode)
    {
        switch (Mode)
        {
            case 0 : return 3;
            case 1 : return 1;
            case 3 : return 0;
        }

        return -1;
    }
    
    private static float HitObjectPp(string[] lines, int mode)
    {
        try { return (float)Game.HitObjectPerformance.MaxPerformance(Game.HitObjectPerformance.FromLines(lines, mode), 1.0, ""); }
        catch (Exception e) { GD.PrintErr($"[Qlute] Couldn't rate a map for mode {mode}: {e.Message}"); return 0; }
    }

    public static float MaxPPCap = 4000f; // don't make this static and PLEASE FIX THIS AFTERWARDS
    public static string Parse_Beatmapfile(string filename, int SetID = 0)
    {
        var legend = ParseBeatmapLegend(filename);
        legend.ID = Beatmaps.Count;
        legend.SetID = SetID;
        Beatmaps.Add(legend);
        RankStatusStore.Attach(legend); // imported/created map: saved rank status, or look it up
        return $"{legend.Artist} - {legend.Title} from {legend.Mapper}";
    }

    /// <summary>
    /// Parses one .osu file into a BeatmapLegend without touching any shared state, so it is safe to
    /// call from worker threads. The ppv2 values must stay identical to the server (ppv2calc.py).
    /// </summary>
    /// <param name="details">false = skip the per-note lists (ppv2sets, Dance); they load lazily on first use.</param>
    public static BeatmapLegend ParseBeatmapLegend(string filename, bool details = true)
    {
        var ppv2sets = details ? new List<float>() : null;
        var dance = details ? new List<DanceCounter>() : null;
        var legend = new BeatmapLegend { ppv2sets = ppv2sets, Dance = dance };
        string text = System.IO.File.ReadAllText(filename);
        bool inHitObjects = false;
        bool inTimingPoints = false;
        int hitCount = 0;
        float lastNoteTime = 0;
        int ppv2multi = 1;
        int ppv2time = -1;
        // pp v3: the map as the server rates it (real columns, duplicates removed).
        var ratedNotes = new List<(int time, int col)>();
        var ratedSeen = new HashSet<(int, int)>();
        bool ratedEnded = false; // the server (and gameplay) stop reading notes at the first blank line
        bool sawMode = false;

        void AddNote(int noteTime, ReadOnlySpan<char> xField)
        {
            if (!ratedEnded && int.TryParse(xField.Trim(), out var x))
            {
                int col = Math.Clamp((int)Math.Floor(x * 4 / 512.0), 0, 3);
                if (ratedSeen.Add((noteTime, col))) ratedNotes.Add((noteTime, col));
            }
            if (noteTime < ppv2time + (60000 / legend.Bpm))
            {
                ppv2multi++;
            }
            else
            {
                ppv2time = noteTime;
                ppv2multi = 1;
            }
            var ppv2value = SettingsOperator.ppv2base * ppv2multi;
            ppv2sets?.Add(ppv2value); // legacy ppv2 per-note values (no longer used for pp)
            lastNoteTime = noteTime;
            hitCount++;
        }

        // Lines are split on '\n' and trimmed (same as the server's parser).
        for (int pos = 0; pos <= text.Length;)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0) nl = text.Length;
            var span = text.AsSpan(pos, nl - pos).Trim();
            pos = nl + 1;
            if (span.IsEmpty) { if (inHitObjects) ratedEnded = true; continue; }

            // Fast path for hit objects (most of the file): only the 3rd field (time) is needed.
            if (inHitObjects && span[0] != '[' && !span.StartsWith("0,0,\"", StringComparison.Ordinal))
            {
                int a = span.IndexOfAny(',', ':');
                if (a < 0) continue;
                int b = span[(a + 1)..].IndexOfAny(',', ':');
                if (b < 0) continue; // fewer than 3 fields
                var rest = span[(a + b + 2)..];
                int c = rest.IndexOfAny(',', ':');
                if (int.TryParse(c < 0 ? rest : rest[..c], out var fastTime)) AddNote(fastTime, span[..a]);
                continue;
            }

            var line = span.ToString();

            // Handle section switches
            if (line == "[TimingPoints]") { inTimingPoints = true; continue; }
            if (line == "[HitObjects]") { inTimingPoints = false; inHitObjects = true; continue; }
            if (line.StartsWith('[')) { inTimingPoints = false; inHitObjects = false; continue; }

            // --- key: value pairs ---
            if (!inTimingPoints && !inHitObjects && line.Contains(":"))
            {
                var parts = line.Split(":", 2);
                var key = parts[0].Trim();
                var value = parts[1].Trim();

                switch (key)
                {
                    case "Title": legend.Title = value; break;
                    case "TitleUnicode": legend.TitleUnicode = value; break;
                    case "Artist": legend.Artist = value; break;
                    case "ArtistUnicode": legend.ArtistUnicode = value; break;
                    case "SampleSet": legend.SampleSet = value; break;
                    case "Creator": legend.Mapper = value; break;
                    case "Version": legend.Version = value; break;
                    case "CircleSize": legend.KeyCount = (int)Num.Float(value, 4); break;
                    case "OverallDifficulty": legend.Accuracy = Num.Float(value, 0); break;
                    case "AudioFilename": legend.Audio = value; break;
                    case "BeatmapID": legend.BeatmapID = int.TryParse(value, out var bid) ? bid : -1; break;
                    case "BeatmapSetID": legend.BeatmapSetID = int.TryParse(value, out var bset) ? bset : -1; break;
                    case "PreviewTime": legend.PreviewTime = Num.Float(value, 0) * 0.001f; break;
                    case "Mode": legend.GameModeID = ConvertModeIDFromOsu(int.TryParse(value, out var bgid) ? bgid : -1); sawMode = true; break;
                }
            }

            // --- background ---
            if (line.StartsWith("0,0,\"", StringComparison.Ordinal) && line.Contains('"'))
            {
                var parts = line.Split("\"");
                if (parts.Length > 1) legend.Background = parts[1].Trim();
            }

            // --- timing points ---
            if (inTimingPoints)
            {
                var parts = line.Split(",");
                if (parts.Length < 2) continue;

                if (Num.TryDouble(parts[1], out var mpb) && mpb > 0 && legend.Bpm == 0) // first BPM
                    legend.Bpm = 60000f / (float)mpb;

                if (int.TryParse(parts[0], out var time) && int.TryParse(parts.Last(), out var flash))
                    dance?.Add(new DanceCounter { time = time, flash = flash == 1 });
            }

            // --- hitobjects ---
            if (inHitObjects)
            {
                var parts = line.Split(new[] { ',', ':' });
                if (parts.Length < 3) continue;

                if (int.TryParse(parts[2], out var noteTime)) AddNote(noteTime, parts[0]);
            }
        }
        if (!SampleSet.Type.Contains(legend.SampleSet))
        {
            legend.SampleSet = SampleSet.Type.First();
        }

        legend.Timetotal = lastNoteTime;
        // NoMod pp of an SS (pp v3, same as the server's beatmaps.pp).
        legend.pp = (float)Game.PerformanceCalculator.MaxPerformance(
            Game.PerformanceCalculator.StarRating(ratedNotes, 1.0), ratedNotes.Count, "");
        // Taiko and Tap! rate the map as they play it (their own objects and skills).
        if (!sawMode) legend.GameModeID = 3; // no "Mode:" line = an osu! (Tap!) map
        var lines = text.Split('\n');
        legend.PpTaiko = legend.PlayableIn(1) ? HitObjectPp(lines, 1) : 0; // only modes the map converts to
        legend.PpTap = legend.PlayableIn(3) ? HitObjectPp(lines, 3) : 0;
        if (details) legend.RatedNotes = ratedNotes;
        legend.Path = filename.Replace(filename.Split("/").Last(), "");
        legend.Rawurl = filename;
        legend.NoteCount = hitCount;
        return legend;
    }

    /// <summary>
    /// Parse Epoch time to string ex. "Dec 12th, 2025"
    /// </summary>
    /// <param name="time"></param>
    /// <returns></returns>
    public static string ParseTimeEpoch(long time)
    {
        double lastUpdatedSeconds = time;
        DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime date = epoch.AddSeconds(lastUpdatedSeconds);
        string formatted = $"{Extras.GetDayWithSuffix(date.Day)} {date:MMM yyyy}";
        return formatted;
    }
    /// <param name="judge">0 Perfect, 1 Great, 2 Meh (colours the hit error meter's tick), -1 = unknown.</param>
    public static void Addms(float ms, int judge = -1)
    {
        AllMiliSecondsFromBeatmap += ms;
        MiliSecondsFromBeatmapTimes++;
        // Drained by the UnstableRate HUD; cap it so modes/HUDs without that node don't grow it forever.
        if (UnstableRate.Rate.Count >= 256) UnstableRate.Rate.RemoveAt(0);
        UnstableRate.Rate.Add((ms, judge));
    }
    public static float Getms() {
        return AllMiliSecondsFromBeatmap / MiliSecondsFromBeatmapTimes;
    }
    public static void Resetms() {
        AllMiliSecondsFromBeatmap = 0;
        MiliSecondsFromBeatmapTimes = 0;
    }

    private static readonly (float pos, Color col)[] Stops = new[]
    {
        (0.00f, new Color("#5ec4ff")), // 0   Easy
        (0.10f, new Color("#4abf3f")), // 10  Normal
        (0.20f, new Color("#f7cf4a")), // 20  Hard
        (0.35f, new Color("#db7740")), // 35  Insane
        (0.50f, new Color("#E32929")), // 50  Expert
        (0.70f, new Color("#FF5151")), // 70  Expert+
        (1.00f, new Color("#000000"))  // 100 black
    };

    public static Color ReturnLevelColour(int level)
    {
        // Snap if you want hard cap
        if (level > 100)
            return new Color("#000000");

        float t = Mathf.Clamp(level / 100.0f, 0f, 1f);

        // Find which segment we're in
        for (int i = 0; i < Stops.Length - 1; i++)
        {
            if (t >= Stops[i].pos && t <= Stops[i + 1].pos)
            {
                float segmentT = (t - Stops[i].pos) / (Stops[i + 1].pos - Stops[i].pos);
                return Stops[i].col.Lerp(Stops[i + 1].col, segmentT);
            }
        }

        return Stops[^1].col; // fallback
    }
    public static void ResetScore()
    {
        Gameplaycfg.Score = 0;
        Gameplaycfg.pp = 0;
        Gameplaycfg.Max = 0;
        Gameplaycfg.Great = 0;
        Gameplaycfg.Meh = 0;
        Gameplaycfg.Bad = 0;
        Gameplaycfg.Accuracy = 100;
        Gameplaycfg.Time = 0;
        Gameplaycfg.Combo = 0;
        Gameplaycfg.MaxCombo = 0;
        Gameplaycfg.Avgms = 0;
        Gameplaycfg.ms = 0;
    }

    public static class Gameplaycfg
    {
        public static int Score { get; set; }
        public static double pp { get; set; }
        public static double maxpp { get; set; }
        public static double Time { get; set; }
        public static double TimeTotal { get; set; }
        public static double TimeTotalGame { get; set; }
        public static float Accuracy { get; set; }
        public static string SampleSet { get; set; }
        public static int Combo { get; set; }
        public static int MaxCombo { get; set; }
        public static int NoteCount { get; set; }
        public static int Max { get; set; }
        public static int Great { get; set; }
        public static int Meh { get; set; }
        public static int Bad { get; set; }
        public static float ms { get; set; }
        public static int Avgms { get; set; }
        public static float BeatmapAccuracy { get; set; } = 1;
        public static int Rank { get; set; }
        public static double EpochTime { get; set; }
        public static string Username { get; set; } = "Guest";
    }

    public static class SessionConfig
    {
        /// <summary>
        /// Get the ID of the song in the beatmap list.
        /// </summary>
        public static int SongID { get; set; } = -1;
        /// <summary>
        /// The highlighted ID of the song in the beatmap list.
        /// </summary>
        public static int SongIDHighlighted { get; set; } = -1;
        /// <summary>
        /// The current Level Rating for the selected beatmap.
        /// </summary>
        public static double LevelRating { get; set; } = -1;
        /// <summary>
        /// Get the Selected Beatmap ID for the server to recognise.
        /// </summary>
        public static int BeatmapID { get; set; } = -1;
        /// <summary>
        /// The current Beatmap Set ID for the server to recognise.
        /// </summary>
        public static int BeatmapSetID { get; set; } = -1;
        /// <summary>
        /// The current BPM of the selected beatmap.
        /// </summary>
        public static int bpm { get; set; } = 180;
        /// <summary>
        /// The cached background of the beatmap.
        /// </summary>
        public static Texture2D Background { get; set; }
        /// <summary>
        /// Get the checksum of the background so that u don't need to load the beatmap background again.
        /// </summary>
        public static string BackgroundChecksum { get; set; }
        /// <summary>
        /// Toggling the visiblility of the top panel
        /// </summary>
        public static bool TopPanelSlideip { get; set; } = false;
        /// <summary>
        /// Toggling the visiblility of the top panel
        /// guessing this is the same too :/
        /// </summary>
        public static bool TopPanelHide { get; set; } = false;
        /// <summary>
        /// Reloading the current beatmap.
        /// </summary>
        public static bool Reloadmap { get; set; } = false;
        /// <summary>
        /// Reload the DB when there is a new beatmap waiting to import.
        /// </summary>
        public static bool ReloadDB { get; set; } = false;
        /// <summary>
        /// Local pp
        /// </summary>
        public static double Localpp { get; set; } = 0;
        /// <summary>
        /// Status of being logged in.
        /// </summary>
        public static bool Loggedin { get; set; } = false;
        /// <summary>
        /// Status of logging in.
        /// </summary>
        public static bool Loggingin { get; set; } = false;
        /// <summary>
        /// Profile visibility status.
        /// </summary>
        public static bool ShowAccountProfile { get; set; } = false;
        /// <summary>
        /// Settings visibility status.
        /// </summary>
        public static bool SettingsPanelVisible { get; set; } = false;
        /// <summary>
        /// Chat box visibility status.
        /// </summary>
        public static bool ChatBoxVisible { get; set; } = false;
        /// <summary>
        /// Notification visibility status.
        /// </summary>
        public static bool NotificationPanelVisible { get; set; } = false;
        /// <summary>
        /// Player colour hue.
        /// </summary>
        public static Color PlayerColour { get; set; }
        /// <summary>
        /// Total beatmaps inside the DB
        /// </summary>
        public static int TotalBeatmaps { get; set; } = 0;
        /// <summary>
        /// Beatmap URL for reference
        /// </summary>
        public static string BeatmapURL { get; set; }
        /// <summary>
        /// Curent beatmap title
        /// </summary>
        public static string BeatmapTitle { get; set; }
        /// <summary>
        /// Current beatmap artist
        /// </summary>
        public static string BeatmapArtist { get; set; }
        /// <summary>
        /// Current beatmap mapper
        /// </summary>
        public static string BeatmapMapper { get; set; }
        /// <summary>
        /// Current Difficulty name of the beatmap.
        /// </summary>
        public static string BeatmapDifficultyName { get; set; }
        /// <summary>
        /// Background dim percentile
        /// </summary>
        public static int Backgrounddim { get; set; }
        /// <summary>
        /// Ticks if it detects using a custom API.
        /// </summary>
        public static bool CustomAPI { get; set; }
        /// <summary>
        /// Multiplier for pp & level rating
        /// </summary>
        public static float Multiplier { get; set; } = 1.0f;
        /// <summary>
        /// Frames per second
        /// </summary>
        public static int FPS { get; set; } = 0;
        /// <summary>
        /// Miliseconds
        /// </summary>
        public static float ms { get; set; } = 0.0f;
        /// <summary>
        /// Client ID
        /// </summary>
        public static string ClientID { get; set; }
        /// <summary>
        /// Client Secret
        /// </summary>
        public static string ClientSecret { get; set; }
        /// <summary>
        /// Beatmap Accuracy for stricter inputs.
        /// </summary>
        public static int BeatmapAccuracy { get; set; } = 1;
        /// <summary>
        /// Let Qlute know what game mode to use to play.
        /// </summary>
        public static int GameMode { get; set; } = 0;



    }

    private Tween TopPanelAnimation { get; set; }
    public void toppaneltoggle(bool value, bool noani = false)
    {
        ColorRect TopPanel = GetTree().Root.GetNode<ColorRect>("TopPanelOnTop/InfoBar");
        TopPanelAnimation?.Kill();
        TopPanelAnimation = CreateTween();
        SessionConfig.TopPanelHide = !value;
        if (value && noani)
            TopPanel.Position = new Vector2(TopPanel.Position.X, 0);
        else if (!value && noani)
            TopPanel.Position = new Vector2(TopPanel.Position.X, -TopPanel.Size.Y);
        else if (!value && !noani)
            TopPanelAnimation.TweenProperty(TopPanel, "position", new Vector2(TopPanel.Position.X, -TopPanel.Size.Y), 0.3).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        else if (!noani)
            TopPanelAnimation.TweenProperty(TopPanel, "position", new Vector2(TopPanel.Position.X, 0), 0.3).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        TopPanelAnimation.Play();
    }
    public static float TopPanelPosition { get; set; } = 0.0f;
    private string _lastAudioOffsetRaw;
    private ColorRect _infoBar;
    private double oldtime = 0.0f;
    public static Vector2 MouseMovement { get; set; }
    public override void _Process(double _delta)
    {
        if (_settingsDirty && Time.GetTicksMsec() >= _settingsSaveDueMsec) SaveSettings();
        MouseMovement = GetViewport().GetMousePosition(); 
        var aud = GetSetting("audiooffset")?.ToString();
        if (aud != _lastAudioOffsetRaw) // AudioOffset Subsystem (only re-parse when the setting changes)
        {
            _lastAudioOffsetRaw = aud;
            AudioOffset = Num.Float(aud, 0, commaFallback: true);
        }

        if (!IsInstanceValid(_infoBar)) _infoBar = GetTree().Root.GetNodeOrNull<ColorRect>("TopPanelOnTop/InfoBar");
        if (_infoBar != null) TopPanelPosition = _infoBar.Position.Y + 63;
        if (Input.IsActionJustPressed("Hide Panel"))
        {
            toppaneltoggle(SessionConfig.TopPanelHide);
        }
    }

    private void CheckOldSiteUrl()
    {
        GD.Print("Checking if your using the old api...");
        if (GetSetting("api").ToString().Contains("qlute.pxki.us.to"))
        {
            Notify.Post("We changed the game servers so that you will not have interuptions <3");
            SetSetting("api", Configurationbk["api"]);
        }
    }

    public override void _Ready()
    {
        args = OS.GetCmdlineArgs();
        // Make sure every user folder exists before anything below reads from it (first launch)
        foreach (var dir in new[] { homedir, tempdir, beatmapsdir, exportdir, downloadsdir, replaydir, screenshotdir, skinsdir })
        {
            try { System.IO.Directory.CreateDirectory(dir); }
            catch (Exception ex) { GD.PrintErr($"[Qlute] Couldn't create {dir}: {ex.Message}"); }
        }
        if (Bench) GetTree().Root.CallDeferred(Node.MethodName.AddChild, new Benchmark());
        if (ReplaySelfTest.Enabled) GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ReplaySelfTest());
        if (VisualsSelfTest.Enabled) GetTree().Root.CallDeferred(Node.MethodName.AddChild, new VisualsSelfTest());
        if (ModeSelfTest.Enabled) GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ModeSelfTest());
        Configurationbk = new Dictionary<string, object>(Configuration);
        ParseBackgroundDefault();
        GD.Print("Please wait...");
        GD.Print("Checking if config file is saved...");
        if (System.IO.File.Exists(settingsfile))
        {
            GD.Print("Config file found... Loading it up :)");
            using var saveFile = FileAccess.Open(settingsfile, FileAccess.ModeFlags.Read);
            var json = saveFile.GetAsText();
            Configuration = JsonSerializer.Deserialize<Dictionary<string, object>>(json);
            foreach (string s in Configurationbk.Keys)
            {
                if (!Configuration.ContainsKey(s))
                {
                    Configuration[s] = Configurationbk[s];
                }
            }
            saveFile.Close();
        }
        else
        {
            GD.Print("Creating config...");
            SaveSettings();
        }

        // Check if temp folder is not empty, then delete its contents
        if (System.IO.Directory.Exists(tempdir))
        {
            var files = System.IO.Directory.GetFiles(tempdir);
            var dirs = System.IO.Directory.GetDirectories(tempdir);
            if (files.Length > 0 || dirs.Length > 0)
            {
                foreach (var file in files)
                {
                    try { System.IO.File.Delete(file); } catch { }
                }
                foreach (var dir in dirs)
                {
                    try { System.IO.Directory.Delete(dir, true); } catch { }
                }
            }
        }

        SessionConfig.Backgrounddim = int.TryParse(GetSetting("backgrounddim").ToString(), out int bkd) ? bkd : 70;
        var resolutionIndex = int.TryParse(GetSetting("windowmode")?.ToString(), out int mode) ? mode : 0;
        changeres(resolutionIndex);
        RefreshFPS();
        Replay.Init();
        LeaderboardType = int.TryParse(GetSetting("leaderboardtype").ToString(), out int lbtm) ? (int)lbtm : 1;
        string exePath = OS.GetExecutablePath();
        string folderPath = System.IO.Path.GetDirectoryName(exePath);
        if (!args.Contains("--update"))
        {
            SetSetting("gamepath", folderPath);
        }
        if (LeaderboardType < 0 || LeaderboardType > 2) LeaderboardType = 1;
        CheckOldSiteUrl();
        ChecksumUtil.StartGameChecksum();
        CrashReports.Start();
        PrivacyPrompt.ShowIfNeeded(GetTree());
    }

    public override void _ExitTree() => FlushSettings();

    public override void _Notification(int what)
    {
        switch (what)
        {
            case (int)NotificationWMCloseRequest:
                FlushSettings();
                break;

            case (int)NotificationApplicationFocusIn:
                GD.Print($"Detected focused going back to normal fps :D");
                Unfocused = false;
                RefreshFPS();
                break;

            case (int)NotificationApplicationFocusOut:
                GD.Print($"Detected not focused going to {UnfocusedFPS} FPS");
                Unfocused = true;
                FocusPause.Lost();
                if (!SettingsOperator.inGameplay && !ForceUncapped)
                    Engine.MaxFps = UnfocusedFPS;
                break;
        }
    }
    public void changeres(int index)
    {
        GD.Print(string.Format("Resolution changed to {0}", index));
        if (index == 0)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.ExclusiveFullscreen);
        }
        else if (index == 1)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        }
        else if (index == 2)
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        }
        SetSetting("windowmode", index);
    }
    // Set a setting
    // Writes are debounced: sliders call this every tick, so we only touch the disk once things settle.
    public static void SetSetting(string key, object value)
    {
        if (Configuration.ContainsKey(key))
            Configuration[key] = value;
        SettingsVersion++;
        _settingsDirty = true;
        _settingsSaveDueMsec = Time.GetTicksMsec() + SettingsSaveDelayMsec;
    }

    /// <summary>Bumped on every SetSetting so per-frame code can cache values and re-read only on change.</summary>
    public static int SettingsVersion { get; private set; }
    private const ulong SettingsSaveDelayMsec = 500;
    private static bool _settingsDirty;
    private static ulong _settingsSaveDueMsec;

    /// <summary>Writes settings.cfg now if there are unsaved changes.</summary>
    public static void FlushSettings()
    {
        if (_settingsDirty) SaveSettings();
    }

    // Save settings to file (temp file + rename so a crash mid-write can't leave a broken config)
    public static void SaveSettings()
    {
        _settingsDirty = false;
        string tmp = settingsfile + ".tmp";
        try
        {
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(Configuration));
            System.IO.File.Move(tmp, settingsfile, overwrite: true);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Qlute] Couldn't save settings: {e.Message}");
        }
    }

    private Variant ConvertJsonElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return element.GetString();

            case JsonValueKind.Number:
                if (element.TryGetInt64(out long l))
                    return l;
                return element.GetDouble();

            case JsonValueKind.True:
            case JsonValueKind.False:
                return element.GetBoolean();

            case JsonValueKind.Object:
                var dict = new Godot.Collections.Dictionary();
                foreach (var prop in element.EnumerateObject())
                    dict[prop.Name] = ConvertJsonElement(prop.Value);
                return dict;

            case JsonValueKind.Array:
                var array = new Godot.Collections.Array();
                foreach (var item in element.EnumerateArray())
                    array.Add(ConvertJsonElement(item));
                return array;

            case JsonValueKind.Null:
            default:
                return default;
        }
    }
    
    // Get a setting
    public static object GetSetting(string key)
    {
        return Configuration.ContainsKey(key) ? Configuration[key] : null;
    }
}
