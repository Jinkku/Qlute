using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
public partial class Skinning : Node
{
    public override void _Ready()
    {
        GetWindow().FilesDropped += ImportSkin;
        Skin.List.Add(new SkinningLegend
        {
            Name = "Slia (Qlute's Default skin 2025)"
        });

        if (System.IO.Directory.Exists(SettingsOperator.skinsdir))
        {
            GD.Print("Checking for skins...");
            var dirs = System.IO.Directory.GetDirectories(SettingsOperator.skinsdir);
            foreach (var skin in dirs)
            {
                GD.Print($"Queued {skin}");
                Skin.LoadSkin(skin);
            }
        }
        SkinningLegend foundEntry = Skin.List.FirstOrDefault(s => s.SkinPath == SettingsOperator.GetSetting("skin")?.ToString());
        GD.Print(SettingsOperator.GetSetting("skin")?.ToString());
        if (foundEntry != null)
        {
            Skin.SkinIndex = foundEntry.ID;
            Skin.Element = foundEntry;
            SettingsOperator.SetSetting("skin", foundEntry.SkinPath);
            GD.Print($"[Qlute] Found skin: {foundEntry.Name}");
        } else if (SettingsOperator.GetSetting("skin") == null)
        {
            Skin.SkinIndex = 0;
            Skin.Element = Skin.List[Skin.SkinIndex];
            SettingsOperator.SetSetting("skin", null);
        }
        else
        {
            Skin.SkinIndex = 0;
            Skin.Element = Skin.List[Skin.SkinIndex];
            Notify.Post($"Skin disappeared, defaulting to {Skin.List[0].Name}.");
            SettingsOperator.SetSetting("skin", null);
            GD.Print($"[Qlute] Can't find skin, defaulting to default skin");
        }
    }

    private void ImportSkin(string[] files)
    {
        foreach (string file in files)
        {
            if (file.EndsWith(".osk", StringComparison.OrdinalIgnoreCase))
            {
                ImportOsuSkin(file);
                continue;
            }
            if (file.EndsWith(".qsk"))
            {
                ZipFile.ExtractToDirectory(file, SettingsOperator.skinsdir);
                Notify.Post($"Imported skin {file}");
                using (ZipArchive archive = ZipFile.OpenRead(file))
                {
                    // find the first directory at zip root
                    string rootDir = archive.Entries
                        .Select(e => e.FullName.Split('/')[0]) // first segment before slash
                        .Where(s => !string.IsNullOrEmpty(s))
                        .Distinct()
                        .FirstOrDefault();

                    if (rootDir != null)
                        Skin.LoadSkin(SettingsOperator.skinsdir.PathJoin(rootDir));
                    else
                        GD.Print("No directory found in zip root 😬");
                }
            }
        }
    }

    /// <summary>
    /// Imports an osu! skin (.osk = zip of the skin folder's files) into its own folder under the skins directory.
    /// </summary>
    public static void ImportOsuSkin(string file)
    {
        try
        {
            string name = Path.GetFileNameWithoutExtension(file);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            string dest = SettingsOperator.skinsdir.PathJoin(name);
            for (int n = 2; Directory.Exists(dest); n++) dest = SettingsOperator.skinsdir.PathJoin($"{name} ({n})");
            Directory.CreateDirectory(dest);
            string root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(file))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue; // a folder
                    string target = Path.GetFullPath(Path.Combine(dest, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.Ordinal)) continue; // no writing outside the skin folder
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, true);
                }
            }
            // Some .osk files wrap everything in one folder.
            string skinDir = dest;
            if (Directory.GetFiles(dest).Length == 0 && Directory.GetDirectories(dest) is { Length: 1 } only) skinDir = only[0];
            int id = Skin.LoadSkin(skinDir);
            Notify.Post($"Imported osu! skin {Skin.List[id].Name}");
        }
        catch (Exception e)
        {
            GD.PrintErr($"[skin] .osk import failed: {e}");
            Notify.Post($"Couldn't import {Path.GetFileName(file)}: {e.Message}", Type: NotificationIcons.NotificationType.Warning);
        }
    }
}

public class SkinningLegend
{
    public int ID { get; set; }
    public string Name { get; set; } = "Untitled";
    public string SkinPath { get; set; } = "res://SelectableSkins/Slia/";
    public Texture2D NoteBack { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Backgroundnote.png");
    public Texture2D NoteFore { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Foregroundnote.png");
    public Texture2D Perfect { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/EndScreen/MAX.png");
    public Texture2D FullCombo { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/EndScreen/FC.png");
    public Texture2D Good { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/EndScreen/Good.png");
    public Texture2D Bad { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/EndScreen/Bad.png");
    public Texture2D JudgePerfect { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Judgement/JudgePerfect.png");
    public Texture2D JudgeGreat { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Judgement/JudgeGreat.png");
    public Texture2D JudgeMeh { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Judgement/JudgeMeh.png");
    public Texture2D JudgeMiss { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/Judgement/JudgeMiss.png");
    public List<Color> LaneNotes { get; set; } = new()
    {
        new Color("8f00ff"),
        new Color("8f00ff"),
        new Color("8f00ff"),
        new Color("8f00ff"),
    };
    public Texture2D Cursor { get; set; } = GD.Load<Texture2D>("res://SelectableSkins/Slia/System/cursor.png");
    /// <summary>Set when this is an osu! skin: the osu! and osu!taiko modes draw with its elements.</summary>
    public LegacySkin Legacy { get; set; }

    /// <summary>
    /// Path of a sound ("normal-hitnormal.wav", "combobreak.wav", ...): the skin's own file if it has one, else Qlute's default
    /// (null when neither has it; <see cref="Sample.PlaySample"/> ignores null).
    /// <paramref name="prefixes"/> are tried first (e.g. "taiko-" for osu!taiko skin sounds).
    /// </summary>
    public string SoundPath(string fileName, params string[] prefixes)
    {
        if (Legacy != null)
        {
            string bare = Path.GetFileNameWithoutExtension(fileName);
            foreach (var prefix in prefixes)
                if (Legacy.GetSample(prefix + bare) is { } prefixed) return prefixed;
            if (Legacy.GetSample(bare) is { } own) return own;
        }
        string builtIn = "res://SelectableSkins/Slia/Sounds/" + fileName;
        if (ResourceLoader.Exists(builtIn)) return builtIn;
        // Slia has no file for every bank (e.g. soft-slidertick): use the normal bank's, else play nothing.
        int dash = fileName.IndexOf('-');
        string normal = dash > 0 ? "res://SelectableSkins/Slia/Sounds/normal-" + fileName[(dash + 1)..] : null;
        return normal != null && ResourceLoader.Exists(normal) ? normal : null;
    }
    /// <summary>Gameplay HUD placement, keyed by component name (see SkinLayout).</summary>
    public Dictionary<string, SkinLayoutEntry> Layout { get; set; } = new();
}
public class Skin
{
    private static string FindFile(string dir, string target)
    {
        try
        {
            foreach (string file in Directory.GetFiles(dir))
            {
                if (Path.GetFileName(file).Equals(target, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }

            foreach (string subDir in Directory.GetDirectories(dir))
            {
                string result = FindFile(subDir, target);
                if (result != null)
                    return result;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // skip folders without perms
        }
        catch (PathTooLongException)
        {
            // skip cursed long paths
        }

        return null;
    }
    private static Texture2D LoadIfFound(string dir, string name)
    {
        string file = FindFile(dir, name);
        return file == null ? null : SettingsOperator.LoadImage(file);
    }
    public static SkinningLegend Element = new SkinningLegend();
    public static List<SkinningLegend> List = new List<SkinningLegend>();
    public static SkinningLegend  PreElement = new SkinningLegend();
    public static int SkinIndex { get; set; }
    public static List<string> ImageNames = new List<string>(["Backgroundnote.png","Foregroundnote.png","cursor.png","MAX.png","Good.png","Bad.png","FC.png", "JudgePerfect.png", "JudgeGreat.png", "JudgeMeh.png", "JudgeMiss.png"]);
    public static SkinningLegend ReloadSkin(string path)
    {
        SkinningLegend PreElement = new SkinningLegend();
        if (LegacySkin.IsLegacySkin(path))
        {
            // An osu! skin: the osu!/taiko modes draw with its elements; mania keeps Slia's look.
            // (A settings.json next to it, e.g. from the skin editor, still sets the name and HUD layout below.)
            PreElement.Legacy = new LegacySkin(path);
            PreElement.Name = $"{PreElement.Legacy.Name} (osu! skin)";
        }
        using var saveFile = Godot.FileAccess.Open(path.PathJoin("settings.json"), Godot.FileAccess.ModeFlags.Read) ?? null;
        if (saveFile != null)
        {
            var prejson = saveFile.GetAsText();
            var json = JsonSerializer.Deserialize<Dictionary<string, object>>(prejson);
            PreElement.Name = json["Name"].ToString();
            if (json.TryGetValue("Layout", out var layout) && layout is JsonElement layoutJson && layoutJson.ValueKind == JsonValueKind.Object)
            {
                PreElement.Layout = SkinLayout.Deserialize(layoutJson.GetRawText());
                // Layouts saved before the 1920x1080 base (no "LayoutBase") are in 1280x720 layout pixels.
                bool base1080 = json.TryGetValue(SkinLayout.BaseKey, out var lb) && lb is JsonElement lbj
                    && lbj.ValueKind == JsonValueKind.Number && lbj.TryGetInt32(out var lbv) && lbv >= SkinLayout.BaseHeight;
                if (!base1080)
                    foreach (var e in PreElement.Layout.Values) { e.X *= UiScale.Factor; e.Y *= UiScale.Factor; }
            }
            foreach (int i in Enumerable.Range(0, 4))
            {
                try
                {
                    string raw = json[$"NoteLane{i + 1}"]?.ToString();
                    PreElement.LaneNotes[i] = !string.IsNullOrEmpty(raw)
                        ? new Color(raw)
                        : new SkinningLegend().LaneNotes[i];
                }
                catch
                {
                    PreElement.LaneNotes[i] = new SkinningLegend().LaneNotes[i];
                }
                if (PreElement.LaneNotes[i] == new SkinningLegend().LaneNotes[i])
                {
                    GD.Print($"[Qlute] [skin] Lane{i} is not coloured?");
                }
            }
        }
        PreElement.SkinPath = path;
        PreElement.NoteBack = LoadIfFound(path, "Backgroundnote.png") ?? new SkinningLegend().NoteBack;
        PreElement.NoteFore = LoadIfFound(path, "Foregroundnote.png") ?? new SkinningLegend().NoteFore;
        PreElement.Perfect = LoadIfFound(path, "MAX.png") ?? new SkinningLegend().Perfect;
        PreElement.FullCombo = LoadIfFound(path, "FC.png") ?? new SkinningLegend().FullCombo;
        PreElement.Good = LoadIfFound(path, "Good.png") ?? new SkinningLegend().Good;
        PreElement.Bad = LoadIfFound(path, "Bad.png") ?? new SkinningLegend().Bad;
        PreElement.JudgePerfect = LoadIfFound(path, "JudgePerfect.png") ?? new SkinningLegend().JudgePerfect;
        PreElement.JudgeGreat = LoadIfFound(path, "JudgeGreat.png") ?? new SkinningLegend().JudgeGreat;
        PreElement.JudgeMeh = LoadIfFound(path, "JudgeMeh.png") ?? new SkinningLegend().JudgeMeh;
        PreElement.JudgeMiss = LoadIfFound(path, "JudgeMiss.png") ?? new SkinningLegend().JudgeMiss;
        PreElement.ID = List.Count;
        return PreElement;
    }
    public static int LoadSkin(string path)
    {
        GD.Print(path);
        if (!List.Any(legend => legend.SkinPath == path))
        {
            List.Add(ReloadSkin(path));
            return List.Last().ID;
        }
        return List.First(legend => legend.SkinPath == path).ID;
    }
}