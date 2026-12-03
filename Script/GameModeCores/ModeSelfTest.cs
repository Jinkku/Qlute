using Godot;
using System;
using System.IO;
using System.Linq;
using Qlute.Rules;
using G = SettingsOperator.Gameplaycfg;

/// <summary>
/// Dev-only check for the osu! (Tap!) and osu!taiko modes. Use an XDG_DATA_HOME sandbox (it imports skins / changes settings).
///   -- --mode-test=/path/map.osu --mode-test-mode=3|1 [--mode-test-skin=/path/skin.osk] [--mode-test-noauto]
///      [--mode-test-shot=DIR] [--mode-test-at=MS,MS,...] [--mode-test-end=MS]
/// Plays the map with Auto (unless --mode-test-noauto), logs the judgement counts at each capture and at the end. Grep [MODETEST].
/// --mode-test-bot: a sloppy player presses keys / moves the cursor through the real input path instead of Auto, then the
/// saved replay is watched and its counts must equal the play's ("replay match" / "replay MISMATCH").
/// </summary>
public partial class ModeSelfTest : Node
{
	private static readonly string[] Args = OS.GetCmdlineUserArgs();
	private static string Value(string prefix) => Args.FirstOrDefault(a => a.StartsWith(prefix))?[prefix.Length..];
	public static bool Enabled => Value("--mode-test=") != null;
	private static void Log(string s) => GD.Print("[MODETEST] " + s);

	private double _t;
	private int _step;
	private int[] _times = Array.Empty<int>();
	private int _shot;
	private string _scene;
	private bool _focus;
	private int _end = int.MaxValue;
	private string ShotDir => Value("--mode-test-shot=");
	private static bool BotOn => Args.Contains("--mode-test-bot");
	private string _liveCounts, _replayPath;
	private bool _replayShot, _sawRed;
	private readonly Random _rng = new(1234);

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		_times = (Value("--mode-test-at=") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
		if (Value("--mode-test-end=") is { } end) _end = int.Parse(end);
	}

	private static string Counts()
	{
		return $"notes={G.NoteCount} max={G.Max} great={G.Great} meh={G.Meh} bad={G.Bad} combo={G.Combo} maxcombo={G.MaxCombo} acc={G.Accuracy * 100:0.00} score={G.Score} ur={G.ms:0.0} pp={G.pp:0.00}/{G.maxpp:0.00}";
	}

	public override void _Process(double delta)
	{
		_t += delta;
		var cur = GetTree().CurrentScene?.Name.ToString();
		if (cur != _scene) { _scene = cur; Log($"scene {cur} t={_t:0.0}"); }
		bool focus = DisplayServer.WindowIsFocused();
		if (focus != _focus) { _focus = focus; Log($"focus={focus}"); }
		if (_t > 900) { Log("timeout " + Counts()); GetTree().Quit(1); return; }
		switch (_step)
		{
			case 19 when GetTree().Root.GetChildren().All(n => n is not (TapGameCore or TaikoGameCore)):
				// the play's scene is gone (it resets spectator mode on its way out): watch what it saved
				Replay.ReloadReplay(_replayPath);
				Log($"watching mode={SettingsOperator.SessionConfig.GameMode} inputs={Replay.ReplayCache.Count}");
				_step = 20;
				break;
			case 20 when GetTree().CurrentScene is TapGameCore or TaikoGameCore:
				_step = 21;
				Log("watching started");
				break;
			case 21:
			{
				var scene = GetTree().CurrentScene;
				if (scene is not (TapGameCore or TaikoGameCore)) { Log("left the replay early " + Counts()); GetTree().Quit(1); break; }
				if (!_replayShot && SettingsOperator.Gameplaycfg.Time * 1000 >= 15000) { _replayShot = true; Shot("replay_15000"); }
				if (!scene.FindChildren("*", "", true, false).OfType<EndScreen>().Any()) break;
				string counts = Counts();
				// the score's count-up and pp are shown values: compare the judgement counts, combo and offsets
				string Key(string c) => string.Join(' ', c.Split(' ').Where(x => !x.StartsWith("score=") && !x.StartsWith("pp=")));
				bool same = Key(counts) == Key(_liveCounts);
				Log($"replay end {counts}");
				Log(same ? "replay match" : "replay MISMATCH");
				GetTree().Quit(same ? 0 : 2);
				break;
			}
			case 0 when _t > 3 && SettingsOperator.Beatmaps.Count > 0:
				_step = 1;
				Start();
				break;
			case 10:
			{
				var scene = GetTree().CurrentScene;
				if (scene is not (TapGameCore or TaikoGameCore)) break;
				double now = SettingsOperator.Gameplaycfg.Time * 1000;
				if (_shot < _times.Length && now >= _times[_shot])
				{
					Log($"t={now:0} {Counts()}");
					Shot($"mode{Value("--mode-test-mode=")}_{_times[_shot]}");
					_shot++;
				}
				if (BotOn && _step == 10) Bot(scene, now);
				if (scene is CanvasItem ci && ci.Modulate.G < 0.99f && !_sawRed) { _sawRed = true; Log("red flash seen"); }
				bool ended = scene.FindChildren("*", "", true, false).OfType<EndScreen>().Any();
				if (BotOn && ended && _liveCounts == null)
				{
					_liveCounts = Counts();
					Log($"live end t={now:0} {_liveCounts} replay={Replay.FilePath} inputs={Replay.ReplayCache.Count} bytes={new FileInfo(Replay.FilePath).Length}");
					ReleaseAll();
					TapGameCore.TestMouse = null;
					_replayPath = Replay.FilePath;
					GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/SongLoadingScreen.tscn");
					_step = 19;
					break;
				}
				if (ended || now >= _end)
				{
					string extra = scene is TaikoGameCore taiko
						? $" swells={taiko.Notes.Count(n => n.Kind == Qlute.Rules.TaikoKind.Swell && n.Result == Qlute.Rules.TaikoResult.Great)}/{taiko.Notes.Count(n => n.Kind == Qlute.Rules.TaikoKind.Swell)}"
						  + $" rollticks={taiko.Notes.Where(n => n.Ticks != null).Sum(n => n.Ticks.Count(t => t.Hit))}/{taiko.Notes.Where(n => n.Ticks != null).Sum(n => n.Ticks.Count)}"
						: scene is TapGameCore tap ? $" sliders={tap.Objects.Count(o => o.Type == Qlute.Rules.TapObjectType.Slider)} spinners={tap.Objects.Count(o => o.Type == Qlute.Rules.TapObjectType.Spinner)}" : "";
					Log($"end t={now:0} ended={ended} {Counts()}{extra}");
					GetTree().Quit();
				}
				break;
			}
		}
	}

	// ───────────── bot ─────────────
	private readonly System.Collections.Generic.Dictionary<Key, double> _heldUntil = new();
	private readonly System.Collections.Generic.HashSet<object> _planned = new();
	private readonly System.Collections.Generic.List<(double at, Key key, double hold)> _presses = new();
	private int _alt;

	private static void SendKey(Key key, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });

	private void ReleaseAll()
	{
		foreach (var k in _heldUntil.Keys.ToList()) SendKey(k, false);
		_heldUntil.Clear();
		_presses.Clear();
	}

	private double Gauss(double sd) => sd * Math.Sqrt(-2 * Math.Log(1 - _rng.NextDouble())) * Math.Cos(2 * Math.PI * _rng.NextDouble());

	private void Bot(Node scene, double now)
	{
		if (scene is TapGameCore tap) PlanTap(tap, now);
		else if (scene is TaikoGameCore taiko) PlanTaiko(taiko, now);
		foreach (var (k, until) in _heldUntil.ToList())
			if (now >= until) { SendKey(k, false); _heldUntil.Remove(k); }
		for (int i = 0; i < _presses.Count; i++)
		{
			var p = _presses[i];
			if (now < p.at) continue;
			_presses.RemoveAt(i--);
			if (_heldUntil.ContainsKey(p.key)) { SendKey(p.key, false); _heldUntil.Remove(p.key); }
			SendKey(p.key, true);
			_heldUntil[p.key] = now + p.hold;
		}
	}

	private void PlanTap(TapGameCore tap, double now)
	{
		var objs = tap.Objects;
		// cursor: follow the active slider / spinner (shaky), else drift toward the next object
		Vector2 target = new(256, 192);
		TapObject active = objs.FirstOrDefault(o => o.Type != TapObjectType.Circle && o.StartTime <= now && now <= o.EndTime);
		if (active != null && active.Type == TapObjectType.Slider) target = active.BallAt(now) + new Vector2((float)Gauss(18), (float)Gauss(18));
		else if (active != null)
		{
			float a = (float)(now * 0.03);
			target = OsuRuleset.SpinnerCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 70f;
		}
		else
		{
			var next = objs.FirstOrDefault(o => o.StartTime >= now);
			if (next != null)
			{
				var prev = objs.LastOrDefault(o => o.EndTime < now);
				Vector2 from = prev?.StackedEndPosition ?? next.StackedPosition;
				double start = prev?.EndTime ?? next.StartTime - 1000;
				float t = Mathf.Clamp((float)((now - start) / Math.Max(1, next.StartTime - start)), 0, 1);
				target = from.Lerp(next.StackedPosition, Mathf.Clamp(t * 1.3f, 0, 1)) + new Vector2((float)Gauss(6), (float)Gauss(6));
			}
		}
		TapGameCore.TestMouse = tap.OsuToField(target);
		foreach (var o in objs)
		{
			if (o.StartTime > now + 400) break;
			if (!_planned.Add(o) || _rng.NextDouble() < 0.05) continue; // sometimes doesn't press at all
			double hold = o.Type == TapObjectType.Circle ? 40 : o.EndTime - o.StartTime + (_rng.NextDouble() < 0.15 ? -o.Duration * 0.5 : 30);
			_presses.Add((o.StartTime + Gauss(28), (_alt++ % 2) == 0 ? Key.Z : Key.X, Math.Max(20, hold)));
		}
	}

	private void PlanTaiko(TaikoGameCore taiko, double now)
	{
		foreach (var o in taiko.Notes)
		{
			if (o.StartTime > now + 400) break;
			if (!_planned.Add(o)) continue;
			bool left = (_alt++ % 2) == 0;
			switch (o.Kind)
			{
				case Qlute.Rules.TaikoKind.Hit:
				{
					if (_rng.NextDouble() < 0.05) break;
					bool rim = o.Rim ^ (_rng.NextDouble() < 0.07); // sometimes the wrong colour
					double at = o.StartTime + Gauss(22);
					_presses.Add((at, rim ? (left ? Key.D : Key.K) : (left ? Key.F : Key.J), 30));
					if (o.Strong && _rng.NextDouble() < 0.8) _presses.Add((at + Math.Abs(Gauss(12)), rim ? (left ? Key.K : Key.D) : (left ? Key.J : Key.F), 30));
					break;
				}
				case Qlute.Rules.TaikoKind.DrumRoll:
					foreach (var t in o.Ticks)
						if (_rng.NextDouble() < 0.7) _presses.Add((t.Time + Gauss(10), (_alt++ % 2) == 0 ? Key.F : Key.J, 20));
					break;
				case Qlute.Rules.TaikoKind.Swell:
					for (double t = o.StartTime + 20; t < o.EndTime; t += 55)
						_presses.Add((t, (_alt++ % 2) == 0 ? Key.F : Key.D, 20));
					break;
			}
		}
	}

	private void Shot(string name)
	{
		if (ShotDir == null) return;
		Directory.CreateDirectory(ShotDir);
		var path = Path.Combine(ShotDir, name + ".png");
		GetViewport().GetTexture().GetImage().SavePng(path);
		Log("shot " + path);
	}

	private void Start()
	{
		var osu = Value("--mode-test=");
		int index = SettingsOperator.Beatmaps.FindIndex(b => b.Rawurl != null && Path.GetFullPath(b.Rawurl) == Path.GetFullPath(osu));
		if (index < 0) { Log("map not found " + osu); GetTree().Quit(1); return; }

		if (Value("--mode-test-skin=") is { } osk)
		{
			int before = Skin.List.Count;
			Skinning.ImportOsuSkin(osk);
			if (Skin.List.Count == before) { Log("skin import failed"); GetTree().Quit(1); return; }
			Skin.Element = Skin.List[^1];
			Skin.SkinIndex = Skin.Element.ID;
			var l = Skin.Element.Legacy;
			Log($"skin {Skin.Element.Name} legacy={l != null} combos={l?.ComboColours.Count} hitcircle={l?.GetTexture("hitcircle")?.ScaleAdjust} sliderb frames={l?.GetAnimation("sliderb", true, "").Count} hitsound={Skin.Element.SoundPath("normal-hitnormal.wav")}");
		}

		ModsOperator.Mods["auto"] = !Args.Contains("--mode-test-noauto") && !BotOn;
		ModsOperator.Mods["no-fail"] = true;
		SettingsOperator.Marathon = false;
		GetNode<SettingsOperator>("/root/SettingsOperator").SelectSongID(index);
		SettingsOperator.SessionConfig.GameMode = int.Parse(Value("--mode-test-mode=") ?? "3");
		SettingsOperator.Configuration["gamemode"] = SettingsOperator.SessionConfig.GameMode; // song select's pp / level follow the picked mode
		var b = SettingsOperator.Beatmaps[index];
		Log($"playing {b.Title} mode {SettingsOperator.SessionConfig.GameMode} ssPp mania={b.pp:0.00} taiko={b.PpTaiko:0.00} tap={b.PpTap:0.00} level={b.Levelrating:0} withMods={SettingsOperator.GetMaxPpWithMods():0.00}");
		GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/SongLoadingScreen.tscn");
		_step = 10;
	}
}
