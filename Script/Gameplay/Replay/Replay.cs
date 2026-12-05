using System;
using System.IO;
using System.Collections.Generic;
using Godot;
using System.Linq;

/// <summary>
/// This is for Leaderboards, ReplayInfo class and ReplayLegend are two different things!
/// This is used from the data in the replay to show the stats from the leaderboards.
/// </summary>
public class ReplayInfo
{
    public string Username { get; set; } = "Unknown";
    public int BeatmapID { get; set; } = 0;
    public int BeatmapSetID { get; set; } = 0;
    public int Score { get; set; } = 0;
    public int Max { get; set; } = 0;
    public int Great { get; set; } = 0;
    public int Meh { get; set; } = 0;
    public int Bad { get; set; } = 0;
    public float Accuracy { get; set; } = 100.00f;
    public int MaxCombo { get; set; } = 0;
    public float Avgms { get; set; } = 0;
    public string Mods { get; set; } = "";
    public double Points { get; set; } = 0;
    /// <summary>
    /// DT/HT Multiplier
    /// </summary>
    public float Multiplier { get; set; }
    public string Filepath { get; set; }
    /// <summary>Game mode it was played in ("#Mode"; replays from before it are Mania).</summary>
    public int Mode { get; set; }
}
/// <summary>
/// This is for Gameplay, ReplayInfo class and ReplayLegend are two different things!
/// This is the core part to simulate the player's input.
/// </summary>
public class ReplayLegend
{
    /// <summary>Mania: the frame time (ms) the press was judged on.</summary>
    public int Time;
    /// <summary>Mania: the column. Taiko / Tap!: a <see cref="Replay"/> input code (key down, key up, judge tick, release all).</summary>
    public int NoteTap;
    /// <summary>Taiko / Tap!: the exact song time (ms) of the input, as the play used it.</summary>
    public float T;
    /// <summary>Tap!: cursor position (osu! units) at the input.</summary>
    public float X, Y;
    public bool HasPos;
}
public static class Replay
{
    public static string FilePath { get; set; }
    /// <summary>Online leaderboard score being viewed; its replay is downloaded on "Watch Replay".</summary>
    public static LeaderboardEntry OnlineEntry { get; set; }
    /// <summary>The last saved replay file (what gets uploaded with the score).</summary>
    public static byte[] FileBytes { get; set; }
    public static List<ReplayLegend> ReplayCache = new List<ReplayLegend>();
    public static List<ReplayInfo> Replays { get; set; } = new List<ReplayInfo>();

    /// <summary>
    /// initialize Replay subsystem. 
    /// </summary>
    public static void Init()
    {
        GD.Print("[Qlute] Init replay subsystem...");
        if (!Directory.Exists(SettingsOperator.replaydir)) return;
        foreach (string replay in Directory.GetFiles(SettingsOperator.replaydir))
        {
            Parse(replay);
        }
    }
    /// <summary>
    /// Finds the replay with the specified ID example: Replay.Search(192834)
    /// </summary>
    public static List<LeaderboardEntry> Search(int ID)
    {
        List<LeaderboardEntry> List = new List<LeaderboardEntry>();
        int mode = SettingsOperator.GetSelectedGameMode(); // only scores of the mode picked in song select
        var selectedBeatmaps = Replays.Where(b => b.BeatmapID == ID && b.Mode == mode).ToList();
		selectedBeatmaps = selectedBeatmaps.OrderByDescending(entry => entry.Score).ToList();
        foreach (ReplayInfo Entry in selectedBeatmaps)
        {
            DateTime lastWrite = System.IO.File.GetLastWriteTime(Entry.Filepath).ToLocalTime();
            long Time = new DateTimeOffset(lastWrite).ToUnixTimeSeconds();
            List.Add(new LeaderboardEntry
            {
                username = Entry.Username,
                score = Entry.Score,
                combo = Entry.MaxCombo,
                Accuracy = Entry.Accuracy,
                MAX = Entry.Max,
                GOOD = Entry.Great,
                MEH = Entry.Meh,
                BAD = Entry.Bad,
                mods = Entry.Mods,
                points = Entry.Points,
                speed_multi = Entry.Multiplier,
                time = Time,
                FilePath = Entry.Filepath
            });
        }
        return List;
    }
    /// <summary>
    /// Parses to Replay Storage.
    /// </summary>
    public static void Parse(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                GD.Print($"[Qlute] Found '{file}' Processing it....");
                ReplayInfo Replayman = new ReplayInfo {Filepath = file};
                // Only the "#" header is needed here, so stop at the first input line instead of reading the whole file
                using var reader = new StreamReader(file);
                string data;
                while ((data = reader.ReadLine()) != null)
                {
                    data = data.TrimEnd('\r');
                    if (data == ReplayCodec.DataLine) data = ""; // compressed replay: the inputs start here
                    if (data.StartsWith("#"))
                    {
                        if (data.StartsWith("#Username: "))
                        {
                            Replayman.Username = data.Replace("#Username: ", "");
                        }
                        else if (data.StartsWith("#BeatmapID: "))
                        {
                            Replayman.BeatmapID = Int32.Parse(data.Replace("#BeatmapID: ", ""));
                        }
                        else if (data.StartsWith("#BeatmapSetID: "))
                        {
                            Replayman.BeatmapSetID = Int32.Parse(data.Replace("#BeatmapSetID: ", ""));
                        }
                        else if (data.StartsWith("#Score: "))
                        {
                            Replayman.Score = Int32.Parse(data.Replace("#Score: ", ""));
                        }
                        else if (data.StartsWith("#Max: "))
                        {
                            Replayman.Max = Int32.Parse(data.Replace("#Max: ", ""));
                        }
                        else if (data.StartsWith("#Great: "))
                        {
                            Replayman.Great = Int32.Parse(data.Replace("#Great: ", ""));
                        }
                        else if (data.StartsWith("#Meh: "))
                        {
                            Replayman.Meh = Int32.Parse(data.Replace("#Meh: ", ""));
                        }
                        else if (data.StartsWith("#Bad: "))
                        {
                            Replayman.Bad = Int32.Parse(data.Replace("#Bad: ", ""));
                        }
                        else if (data.StartsWith("#Accuracy: "))
                        {
                            Replayman.Accuracy = Num.Float(data.Replace("#Accuracy: ", ""), commaFallback: true);
                        }
                        else if (data.StartsWith("#Max Combo: "))
                        {
                            Replayman.MaxCombo = Int32.Parse(data.Replace("#Max Combo: ", ""));
                        }
                        else if (data.StartsWith("#Average ms: "))
                        {
                            Replayman.Avgms = Num.Float(data.Replace("#Average ms: ", ""), commaFallback: true);
                        }
                        else if (data.StartsWith("#Mods: "))
                        {
                            Replayman.Mods = data.Replace("#Mods: ", "");
                        }
                        else if (data.StartsWith("#Points: "))
                        {
                            Replayman.Points = Num.Double(data.Replace("#Points: ", ""), commaFallback: true);
                        }
                        else if (data.StartsWith("#Mode: "))
                        {
                            Replayman.Mode = int.TryParse(data["#Mode: ".Length..].Trim(), out var mode) ? mode : 0;
                        }
                        else if (data.StartsWith("#Multiplier: "))
                        {
                            Replayman.Multiplier = Num.Float(data.Replace("#Multiplier: ", ""), 1, commaFallback: true); // replays from comma-decimal PCs say "1,5"
                        }
                    }
                    else
                    {
                        GD.Print("[Qlute] Finished parsing... NEXT! >:3");
                        Replays.Add(Replayman);
                        break;
                    }
                }
            }
            else
            {
                GD.PrintErr($"[Qlute] File '{file}' not found, are you sure you didn't miss placed it?? :<");
            }
        }
        catch (Exception err)
        {
            GD.PrintErr("[Qlute] ", err);
        }
    }
    /// <summary>The "#Key: value" header of a replay file, compressed or not.</summary>
    public static Dictionary<string, string> ReadHeader(string file)
    {
        var header = new Dictionary<string, string>();
        byte[] bytes = File.ReadAllBytes(file);
        ReplayCodec.FindData(bytes, out int headerEnd);
        foreach (string raw in System.Text.Encoding.UTF8.GetString(bytes, 0, headerEnd).TrimStart('\uFEFF').Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            int colon = line.IndexOf(": ");
            if (line.StartsWith('#') && colon > 1) header.TryAdd(line[1..colon], line[(colon + 2)..]);
        }
        return header;
    }
    /// <summary>Drops characters that can't be in a file name (beatmap titles can have / : ? etc.).</summary>
    public static string CleanName(object s) => string.Concat((s?.ToString() ?? "").Split(Path.GetInvalidFileNameChars()));

    /// <summary>
    /// Resets the replay cache and set the file path for the replay file.
    /// </summary>
    /// <summary>Seed of the replay being watched ("#Seed"), so Random puts the notes where they were. Null = not watching one.</summary>
    public static int? WatchSeed { get; private set; }
    /// <summary>The watched replay is from before Random shuffled columns (no "#Random: columns" line).</summary>
    public static bool WatchLegacyRandom { get; private set; }
    /// <summary>Header line new replays carry: Random shuffles whole columns (Gameplay.ShuffledColumns).</summary>
    public const string RandomColumnsLine = "#Random: columns";
    /// <summary>The watched replay is from before the v2 mania judging (no "#Judge: 2" line): spam rule, late misses at 206 ms.</summary>
    public static bool WatchLegacyJudge { get; private set; }
    /// <summary>Header line new replays carry: judged with the v2 mania rules (Gameplay.ProcessInputFrame).</summary>
    public const string JudgeLine = "#Judge: 2";
    /// <summary>Who played the replay being watched ("#Username"), or null if it doesn't say.</summary>
    public static string WatchUsername { get; private set; }
    /// <summary>Score the replay being watched was saved with ("#Score"), to find its own leaderboard entry.</summary>
    public static long? WatchScore { get; private set; }
    /// <summary>
    /// The leaderboard score whose results / replay are open (player + time; the list gets reloaded, so not the object).
    /// Set by song select's leaderboard cards, cleared when its results are left. Online scores are re-scored by the
    /// server, so their score can differ from the replay's "#Score": this is how the replay's own entry is found.
    /// </summary>
    public static (string username, long time)? OpenedEntry { get; set; }
    /// <summary>Game mode of the replay being watched ("#Mode"), or null if it doesn't say (then it's a Mania replay).</summary>
    public static int? WatchMode { get; private set; }

    // Taiko / Tap! input codes ("time,code[,x,y]" lines, time = exact song ms).
    /// <summary>Key k went up: code ReleaseBase + k (key down is k itself).</summary>
    public const int ReleaseBase = 100;
    /// <summary>The per-frame judging ran at this time (and changed something, or Tap!'s cursor moved).</summary>
    public const int Tick = -1;
    /// <summary>Every key was let go at once (the pause menu closed while keys were down).</summary>
    public const int ReleaseAll = -2;
    /// <summary>Tap!: where the cursor was on a frame that judged nothing (for drawing it; saved rounded, judging never reads it).</summary>
    public const int CursorSample = -3;
    /// <summary>The replay being watched has judge ticks: play it back exactly (otherwise it's presses only, like Auto's).</summary>
    public static bool HasTicks => ReplayCache.Any(e => e.NoteTap == Tick);

    /// <summary>Watching a replay that has a seed (its Random columns must match the recording).</summary>
    public static bool Watching(out int seed)
    {
        seed = WatchSeed ?? 0;
        return SettingsOperator.SpectatorMode && WatchSeed != null;
    }

    public static void ResetReplay(bool quiet = false)
    {
        ReplayCache.Clear();
        WatchSeed = null;
        WatchMode = null;
        WatchLegacyRandom = false;
        WatchLegacyJudge = false;
        WatchUsername = null;
        WatchScore = null;
        GD.Print("[Qlute] Resetting Replay cache...");
        FilePath = $"{SettingsOperator.replaydir}/[{CleanName(ApiOperator.Username)}] [{CleanName(SettingsOperator.SessionConfig.BeatmapMapper)}] {CleanName(SettingsOperator.SessionConfig.BeatmapArtist)} - {CleanName(SettingsOperator.SessionConfig.BeatmapTitle)} [{CleanName(SettingsOperator.SessionConfig.BeatmapDifficultyName)}]-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.qrf";
        if (!quiet) GD.Print($"[Qlute] Set file path to {FilePath}");
        SettingsOperator.SpectatorMode = false;
    }
    /// <summary>
    /// Add a timestamp for the replay
    /// </summary>
    public static void AddReplay(int Time, int NoteTap)
    {
        ReplayCache.Add(new ReplayLegend
        {
            Time = Time,
            NoteTap = NoteTap
        });
    }
    /// <summary>A Taiko / Tap! input at its exact song time (see the codes above).</summary>
    public static void AddInput(float time, int code)
    {
        ReplayCache.Add(new ReplayLegend { Time = (int)Math.Floor(time), NoteTap = code, T = time });
    }
    /// <summary>A Tap! input with the cursor position it used.</summary>
    public static void AddInput(float time, int code, Vector2 pos)
    {
        ReplayCache.Add(new ReplayLegend { Time = (int)Math.Floor(time), NoteTap = code, T = time, X = pos.X, Y = pos.Y, HasPos = true });
    }
    /// <summary>
    /// Saves the replay file to it's desired path.
    /// </summary>
    public static void SaveReplay()
    {
        if (!SettingsOperator.SpectatorMode)
        {
            try
            {
                GD.Print("[Qlute] Saving Replay...");
                var sb = new System.Text.StringBuilder(512 + ReplayCache.Count * 12);
                sb.Append($"#Qlute Version: {ProjectSettings.GetSetting("application/config/version")}-{ProjectSettings.GetSetting("application/config/branch")}\n");
                sb.Append($"#Username: {ApiOperator.Username}\n");
                sb.Append($"#BeatmapID: {SettingsOperator.SessionConfig.BeatmapID}\n");
                sb.Append($"#BeatmapSetID: {SettingsOperator.SessionConfig.BeatmapSetID}\n");
                sb.Append($"#Score: {Gameplay.score}\n");
                sb.Append($"#Max: {SettingsOperator.Gameplaycfg.Max}\n");
                sb.Append($"#Great: {SettingsOperator.Gameplaycfg.Great}\n");
                sb.Append($"#Meh: {SettingsOperator.Gameplaycfg.Meh}\n");
                sb.Append($"#Bad: {SettingsOperator.Gameplaycfg.Bad}\n");
                sb.Append($"#Accuracy: {Num.Str(SettingsOperator.Gameplaycfg.Accuracy)}\n");
                sb.Append($"#Max Combo: {SettingsOperator.Gameplaycfg.MaxCombo}\n");
                sb.Append($"#Average ms: {Num.Str(SettingsOperator.Gameplaycfg.ms)}\n");
                sb.Append($"#Mods: {ModsOperator.GetModAlias()}\n");
                sb.Append($"#Points: {Num.Str(SettingsOperator.Gameplaycfg.pp)}\n");
                sb.Append($"#Seed: {Gameplay.seed}\n");
                if (ModsOperator.Mods["random"]) sb.Append(RandomColumnsLine).Append('\n');
                sb.Append(JudgeLine).Append('\n');
                sb.Append($"#Multiplier: {Num.Str(AudioPlayer.Instance.PitchScale)}\n");
                int mode = SettingsOperator.SessionConfig.GameMode;
                sb.Append($"#Mode: {mode}\n");
                bool precise = mode is 1 or 3; // Taiko / Tap!: exact times (float bits) so the replay judges the same
                // Header stays text; the inputs are packed + deflated (ReplayCodec), about 6x smaller than the old text lines.
                FileBytes = ReplayCodec.Encode(sb.ToString(), ReplayCache, precise);

                using var file = Godot.FileAccess.Open(FilePath, Godot.FileAccess.ModeFlags.Write);
                file.StoreBuffer(FileBytes);
                file.Close();
                GD.Print($"[Qlute] Replay: {ReplayCache.Count} inputs, {FileBytes.Length / 1024f:0.0} KB");
                Parse(FilePath);
                if (SettingsOperator.LeaderboardType == 0)
                    ApiOperator.ReloadLeaderboard(SettingsOperator.SessionConfig.BeatmapID);
                GD.Print("[Qlute] Completed Successfully!");
            }
            catch (Exception err)
            {
                GD.PrintErr(err);
                GD.Print("[Qlute] Replay failed to save.");
            }
        }
    }
    /// <summary>
    /// Load the replay file from it's desired path.
    /// </summary>
    public static void ReloadReplay(string File)
    {
        ResetReplay(quiet: true);
        GD.Print("[Qlute] Loading Replay...");
        byte[] bytes;
        using (var file = Godot.FileAccess.Open(File, Godot.FileAccess.ModeFlags.Read))
            bytes = file?.GetBuffer((long)file.GetLength()) ?? Array.Empty<byte>();
        // Compressed replays have a "#Data" line after the header; without it it's an old text replay, read line by line.
        int data = ReplayCodec.FindData(bytes, out int headerEnd);
        string text = System.Text.Encoding.UTF8.GetString(bytes, 0, data < 0 ? bytes.Length : headerEnd).TrimStart('\uFEFF');
        string[] cache = text.TrimEnd('\n').Split("\n");
        bool columns = false, judge2 = false;
        foreach (string entry in cache)
        {
            try
            {
                if (entry.StartsWith("#Seed: ") && int.TryParse(entry["#Seed: ".Length..].Trim(), out var seed)) WatchSeed = seed;
                else if (entry.StartsWith("#Username: ")) WatchUsername = entry["#Username: ".Length..].Trim();
                else if (entry.StartsWith("#Score: ") && long.TryParse(entry["#Score: ".Length..].Trim(), out var savedScore)) WatchScore = savedScore;
                else if (entry.StartsWith("#Mode: ") && int.TryParse(entry["#Mode: ".Length..].Trim(), out var mode)) WatchMode = mode;
                else if (entry.TrimEnd('\r') == RandomColumnsLine) columns = true;
                else if (entry.TrimEnd('\r') == JudgeLine) judge2 = true;
                else if (!entry.StartsWith('#'))
                {
                    var note = entry.Split(',');
                    int noteTap = int.Parse(note[1].Trim());
                    if (WatchMode is 1 or 3)
                    {
                        float t = float.Parse(note[0].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                        if (note.Length >= 4)
                            AddInput(t, noteTap, new Vector2(float.Parse(note[2].Trim(), System.Globalization.CultureInfo.InvariantCulture),
                                float.Parse(note[3].Trim(), System.Globalization.CultureInfo.InvariantCulture)));
                        else AddInput(t, noteTap);
                    }
                    else
                    {
                        int time = int.Parse(note[0].Trim());
                        AddReplay(time, noteTap);
                    }
                }
            }
            catch (Exception x)
            {
                GD.Print(x);
            }
        }
        if (data >= 0)
        {
            try
            {
                ReplayCache.AddRange(ReplayCodec.Decode(bytes, data, out _));
            }
            catch (Exception x)
            {
                GD.PrintErr($"[Qlute] Replay inputs are damaged and can't be played: {x.Message}");
            }
        }
        WatchLegacyRandom = !columns;
        WatchLegacyJudge = !judge2;
        // Watch it in the mode it was played in (older replays don't say: those are Mania).
        SettingsOperator.SessionConfig.GameMode = WatchMode ?? 0;
        GD.Print("[Qlute] Completed Successfully!");
        SettingsOperator.SpectatorMode = true;
	}
}