using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

/// <summary>A texture from an osu! skin. <see cref="Size"/> is in SD pixels: an @2x image counts half its pixel size.</summary>
public sealed class SkinTexture
{
	public Texture2D Texture;
	public float ScaleAdjust = 1f;
	public Vector2 Size => Texture.GetSize() / ScaleAdjust;
}

/// <summary>
/// An osu! (stable/legacy) skin folder: skin.ini plus images and sounds, looked up by element name
/// the way osu! does (case-insensitive, "@2x" preferred, "name-0, name-1, ..." animations).
/// Used by the osu! (Tap!) and osu!taiko modes.
/// </summary>
public sealed class LegacySkin
{
	public string Dir { get; }
	public string Name = "";
	public string Author = "";
	public float Version = 1.0f;
	public readonly List<Color> ComboColours = new();
	public Color? SliderBorder, SliderTrackOverride, SliderBall, SpinnerBackground;
	public string HitCirclePrefix = "default";
	public float HitCircleOverlap = -2;
	public bool HitCircleOverlayAboveNumber = true;
	public bool AllowSliderBallTint;
	public bool CursorCentre = true, CursorRotate = true, CursorExpand = true;
	public int AnimationFramerate = -1;

	private static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg" };
	private static readonly string[] SoundExts = { ".wav", ".ogg", ".mp3" };
	/// <summary>Lower-case file name without extension → full path (root folder only, like osu!).</summary>
	private readonly Dictionary<string, string> images = new();
	private readonly Dictionary<string, string> sounds = new();
	private readonly Dictionary<string, SkinTexture> textureCache = new();
	private readonly Dictionary<string, List<SkinTexture>> animationCache = new();

	/// <summary>True when the folder looks like an osu! skin (has skin.ini or osu! element images).</summary>
	public static bool IsLegacySkin(string dir)
	{
		if (string.IsNullOrEmpty(dir) || dir.StartsWith("res://") || !Directory.Exists(dir)) return false;
		foreach (var f in Directory.EnumerateFiles(dir))
		{
			var n = Path.GetFileName(f).ToLowerInvariant();
			if (n == "skin.ini" || n.StartsWith("hitcircle") || n.StartsWith("taikohitcircle")) return true;
		}
		return false;
	}

	public LegacySkin(string dir)
	{
		Dir = dir;
		foreach (var f in Directory.EnumerateFiles(dir))
		{
			string ext = Path.GetExtension(f).ToLowerInvariant();
			string key = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
			if (Array.IndexOf(ImageExts, ext) >= 0) { if (!images.ContainsKey(key) || ext == ".png") images[key] = f; }
			else if (Array.IndexOf(SoundExts, ext) >= 0) sounds.TryAdd(key, f);
		}
		Name = Path.GetFileName(dir.TrimEnd('/', '\\'));
		var ini = Path.Combine(dir, "skin.ini");
		foreach (var f in Directory.EnumerateFiles(dir))
			if (Path.GetFileName(f).Equals("skin.ini", StringComparison.OrdinalIgnoreCase)) { ini = f; break; }
		if (File.Exists(ini)) ParseIni(File.ReadAllLines(ini));
	}

	private static Color? ParseColour(string v)
	{
		var p = v.Split(',');
		if (p.Length < 3) return null;
		byte c(string s) => (byte)Math.Clamp(int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 255, 0, 255);
		return Color.Color8(c(p[0]), c(p[1]), c(p[2]), p.Length > 3 ? c(p[3]) : (byte)255);
	}

	private static bool ParseBool(string v) => v.Trim() == "1" || v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

	private void ParseIni(string[] lines)
	{
		string section = "";
		var combos = new SortedDictionary<int, Color>();
		foreach (var raw in lines)
		{
			var line = raw.Trim();
			if (line.Length == 0 || line.StartsWith("//")) continue;
			if (line.StartsWith("[")) { section = line.ToLowerInvariant(); continue; }
			int c = line.IndexOf(':');
			if (c < 0) continue;
			string key = line[..c].Trim(), val = line[(c + 1)..].Trim();
			int comment = val.IndexOf("//", StringComparison.Ordinal);
			if (comment >= 0) val = val[..comment].Trim();
			switch (section)
			{
				case "[general]":
					switch (key)
					{
						case "Name": Name = val; break;
						case "Author": Author = val; break;
						case "Version":
							Version = val.Equals("latest", StringComparison.OrdinalIgnoreCase) ? 2.7f
								: float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ver) ? ver : 1f;
							break;
						case "HitCircleOverlayAboveNumber":
						case "HitCircleOverlayAboveNumer": HitCircleOverlayAboveNumber = ParseBool(val); break;
						case "AllowSliderBallTint": AllowSliderBallTint = ParseBool(val); break;
						case "CursorCentre": CursorCentre = ParseBool(val); break;
						case "CursorRotate": CursorRotate = ParseBool(val); break;
						case "CursorExpand": CursorExpand = ParseBool(val); break;
						case "AnimationFramerate": AnimationFramerate = int.TryParse(val, out var fr) ? fr : -1; break;
					}
					break;
				case "[colours]":
				{
					var col = ParseColour(val);
					if (col == null) break;
					if (key.StartsWith("Combo") && int.TryParse(key[5..], out int n)) combos[n] = col.Value;
					else if (key == "SliderBorder") SliderBorder = col;
					else if (key == "SliderTrackOverride") SliderTrackOverride = col;
					else if (key == "SliderBall") SliderBall = col;
					else if (key == "SpinnerBackground") SpinnerBackground = col;
					break;
				}
				case "[fonts]":
					if (key == "HitCirclePrefix") HitCirclePrefix = val.Replace('\\', '/');
					else if (key == "HitCircleOverlap" && float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ov)) HitCircleOverlap = ov;
					break;
			}
		}
		ComboColours.AddRange(combos.Values);
	}

	private string FindImage(string name)
	{
		name = name.ToLowerInvariant();
		if (images.TryGetValue(name, out var p)) return p;
		// Prefixes may point into a subfolder (e.g. HitCirclePrefix: fonts/default).
		if (name.Contains('/'))
		{
			foreach (var ext in ImageExts)
			{
				var full = Path.Combine(Dir, name + ext);
				if (File.Exists(full)) return full;
			}
		}
		return null;
	}

	/// <summary>The "name@2x" or "name" image, or null when the skin doesn't have it.</summary>
	public SkinTexture GetTexture(string name)
	{
		if (textureCache.TryGetValue(name, out var cached)) return cached;
		SkinTexture result = null;
		var hd = FindImage(name + "@2x");
		var sd = hd == null ? FindImage(name) : null;
		var path = hd ?? sd;
		if (path != null)
		{
			var tex = LoadTexture(path);
			if (tex != null) result = new SkinTexture { Texture = tex, ScaleAdjust = hd != null ? 2f : 1f };
		}
		textureCache[name] = result;
		return result;
	}

	/// <summary>Animation frames "name-0", "name-1", ... (or the single "name" image). Empty when missing.</summary>
	public List<SkinTexture> GetAnimation(string name, bool animatable, string separator = "-")
	{
		string cacheKey = name + "|" + animatable + separator;
		if (animationCache.TryGetValue(cacheKey, out var frames)) return frames;
		frames = new List<SkinTexture>();
		if (animatable)
		{
			for (int i = 0; ; i++)
			{
				var t = GetTexture($"{name}{separator}{i}");
				if (t == null) break;
				frames.Add(t);
			}
		}
		if (frames.Count == 0)
		{
			var t = GetTexture(name);
			if (t != null) frames.Add(t);
		}
		animationCache[cacheKey] = frames;
		return frames;
	}

	/// <summary>Frame for a time (ms) since the animation started; osu!: AnimationFramerate fps, else the whole animation takes 1 s.</summary>
	public SkinTexture FrameAt(List<SkinTexture> frames, double elapsedMs, bool loop = true)
	{
		if (frames == null || frames.Count == 0) return null;
		if (frames.Count == 1) return frames[0];
		double frameLength = AnimationFramerate > 0 ? 1000.0 / AnimationFramerate : 1000.0 / frames.Count;
		int i = (int)(Math.Max(0, elapsedMs) / frameLength);
		return frames[loop ? i % frames.Count : Math.Min(i, frames.Count - 1)];
	}

	/// <summary>Full path of a skin sound ("normal-hitnormal", "taiko-normal-hitclap", ...), or null.</summary>
	public string GetSample(string name) => sounds.TryGetValue(name.ToLowerInvariant(), out var p) ? p : null;

	public static Texture2D LoadTexture(string path)
	{
		try
		{
			var bytes = File.ReadAllBytes(path);
			var image = new Image();
			// Some skins have JPEGs named .png (and the other way round): try both decoders.
			if (image.LoadPngFromBuffer(bytes) != Error.Ok && image.LoadJpgFromBuffer(bytes) != Error.Ok
				&& image.LoadWebpFromBuffer(bytes) != Error.Ok && image.LoadBmpFromBuffer(bytes) != Error.Ok)
				return null;
			if (image.IsEmpty()) return null;
			image.GenerateMipmaps();
			return ImageTexture.CreateFromImage(image);
		}
		catch (Exception e)
		{
			GD.PrintErr($"[skin] can't load {path}: {e.Message}");
			return null;
		}
	}
}
