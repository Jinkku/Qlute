using Godot;
using Qlute.Rules;
using System;
using System.Collections.Generic;
using System.Linq;

public enum DrumTypeGroup
{
	Inside = 0,  // Centre / Don
	Outside = 1  // Rim / Kat
}

public class DKeyL
{
	public Sprite2D Node { get; set; }
	/// <summary>Inside = centre (don), Outside = rim (kat).</summary>
	public DrumTypeGroup DrumType { get; set; }
	public string KeyCode { get; set; }
	public bool Held { get; set; }
	public Tween Ani { get; set; }
	/// <summary>Game time of the last press (skin drum flash).</summary>
	public float PressedAt { get; set; } = float.MinValue;
}

/// <summary>The chart as the loading screen's worker parses it (<see cref="ChartPreload"/>).</summary>
public sealed class TaikoChart
{
	public LegacyBeatmap Map;
	public List<TaikoObject> Objects;
	public List<(double Time, double Multiplier, bool Major)> BarLines;
}

/// <summary>
/// osu!taiko. Hit windows, drum rolls, swells, strong notes, beatmap conversion and scroll speed follow
/// osu! (lazer), see <see cref="TaikoRuleset"/>. Draws with the selected osu! skin's taiko elements when it is one.
/// </summary>
public partial class TaikoGameCore : Control
{
	private string oldtitle = "";
	private SettingsOperator SettingsOperator { get; set; }
	private int BadCombo { get; set; }
	public static ApiOperator ApiOperator { get; set; }
	public Control Road { get; set; }
	private Tween MainScreenAnimation { get; set; }
	public List<DKeyL> Keys = new List<DKeyL>();
	public bool HideHUD { get; set; }
	public long startedtime { get; set; } = 0;
	public bool songstarted = false;
	public TextureRect hittext { get; set; }
	public Tween hittextani { get; set; }
	private Tween HurtAnimation { get; set; }
	public Vector2 hittextoldpos { get; set; }
	public Timer WaitClock { get; set; }
	public List<TaikoObject> Notes = new List<TaikoObject>();
	private List<(double Time, double Multiplier, bool Major)> BarLines = new();
	private LegacyBeatmap Map;
	private TaikoRuleset.Windows Windows;
	public TextureRect Beatmap_Background { get; set; }
	private Node PauseMenu { get; set; }
	private bool Finished { get; set; }
	public static int score { get; set; }
	public static List<DanceCounter> dance { get; set; }
	private int DanceIndex { get; set; }
	public static int ReplayINT { get; set; } // Track the progress of replay...
	public static bool Dead { get; set; }
	private int scoreint { get; set; }
	private Control SpectatorPanel { get; set; }
	private Tween scoretween { get; set; }
	private Label ComboCounter { get; set; }
	public static int seed = 0;
	private Control HUD { get; set; }
	private float speedold = 1f;
	// pp v3 / competitive score state (see Game.PerformanceCalculator).
	private long comboPortion;
	private double scoreMult = 1.0;
	private double maxPpMods;
	private void AddComboWeight(int judgementWeight) =>
		comboPortion += Game.PerformanceCalculator.ComboWeight(judgementWeight, SettingsOperator.Gameplaycfg.Combo);
	private double CurrentPerformance(bool final) => final
		? Game.PerformanceCalculator.Performance(maxPpMods, SettingsOperator.Gameplaycfg.NoteCount,
			SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad)
		: Game.PerformanceCalculator.LivePerformance(maxPpMods, SettingsOperator.Gameplaycfg.NoteCount,
			SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad);
	private float audioOffset { get; set; } = 0;
	private Control TaikoTable { get; set; }
	private TextureRect Back { get; set; }
	private Sprite2D HitBoxNode { get; set; }
	private Control DrumsNode { get; set; }
	private TaikoField Field { get; set; }
	private static LegacySkin LSkin => Skin.Element?.Legacy;

	// Unstable Rate: stores raw hit offsets (ms) to compute std-dev * 10
	private RunningUnstableRate HitOffsets;
	private static readonly Game.ScoreCalculator ScoreCalc = new Game.ScoreCalculator();

	private readonly List<(TaikoResult result, bool strong, float time)> Judgements = new();
	private readonly List<float> StrongHits = new();

	private static readonly Color RollColour = new Color("#eeaa00");

	private void ShowPauseMenu()
	{
		Cursor.CursorVisible = true;
		PauseMenu = GD.Load<PackedScene>("res://Panels/Screens/PauseMenu.tscn").Instantiate().GetNode<Control>(".");
		GetTree().Root.AddChild(PauseMenu);
	}

	private void FailAnimation()
	{
		var Interval = 1f; // Interval of speed that the animation will go.
		MainScreenAnimation?.Kill();
		MainScreenAnimation = CreateTween();
		PivotOffset = new Vector2(Size.X / 2, Size.Y / 2);
		MainScreenAnimation.TweenInterval(0.5f);
		MainScreenAnimation.Parallel().TweenProperty(this, "modulate", new Color(1f, 0.8f, 0.8f, 1f), Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "position", new Vector2(Position.X, Position.Y + 25), Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "rotation", 0.05f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(AudioPlayer.Instance, "pitch_scale", 0.01f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "scale", Scale * 0.7f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Connect("finished", new Callable(this, nameof(ShowPauseMenu)));
	}

	/// <summary>
	/// Parses a .osu (any mode) into taiko objects. Pure (no Godot nodes or settings), so
	/// <see cref="ChartPreload"/> runs it on a worker thread while the loading screen shows.
	/// </summary>
	public static TaikoChart ParseChart(IEnumerable<string> lines)
	{
		var map = LegacyBeatmap.Parse(lines);
		var objects = TaikoRuleset.Build(map);
		return new TaikoChart { Map = map, Objects = objects, BarLines = TaikoRuleset.BarLines(map, objects) };
	}

	public void ReloadBeatmap(string filepath)
	{
		Notes.Clear();
		BeatmapLegend beatmap = SettingsOperator.Beatmaps[SettingsOperator.SessionConfig.SongID];
		dance = beatmap.Dance;
		// Normally already parsed by the loading screen (ChartPreload); else parse it here.
		var chart = ChartPreload.TakeChart<TaikoChart>(filepath, 1, out _) ?? ParseChart(ChartPreload.ReadLines(filepath));
		Map = chart.Map;
		Notes.AddRange(chart.Objects);
		BarLines = chart.BarLines;
		Windows = TaikoRuleset.HitWindows(Map.OverallDifficulty);
		UnstableRate.SetWindows(((float)-Windows.Great, (float)Windows.Great), ((float)-Windows.Ok, (float)Windows.Ok), ((float)-Windows.Miss, (float)Windows.Miss));
		SettingsOperator.Gameplaycfg.NoteCount = Notes.Count(n => n.Kind == TaikoKind.Hit);
		LastEndTime = Notes.Count > 0 ? Notes.Max(n => n.EndTime) : 0;
		// Taiko's own pp: this chart's stars at the play's speed, with the pp mod factors.
		string alias = ModsOperator.AliasOf(ModsOperator.Mods);
		maxPpMods = Game.HitObjectPerformance.MaxPerformance(Game.HitObjectPerformance.FromTaiko(Notes, Map.OverallDifficulty),
			Game.PerformanceCalculator.GetRate(alias, AudioPlayer.Instance.PitchScale), alias);
		SettingsOperator.Gameplaycfg.maxpp = maxPpMods;
	}

	public override void _EnterTree()
	{
		SettingsOperator.inGameplay = true;
		oldtitle = GetWindow().Title;
		DisplayServer.WindowSetTitle($"{oldtitle} - {SettingsOperator.SessionConfig.BeatmapArtist ?? ""} - {SettingsOperator.SessionConfig.BeatmapTitle ?? ""}");
		SettingsOperator.Gameplaycfg.Username = ApiOperator.Username;
		SettingsOperator.Gameplaycfg.EpochTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		SettingsOperator.ResetScore();
		SettingsOperator.Resetms();
	}

	public override void _Ready()
	{
		if (!LanNetwork.InMatch) LanNetwork.ShowingMatchResults = false; // a solo play: its results get Play Again
		FocusPause.Reset();
		speedold = AudioPlayer.Instance.PitchScale;
		seed = new Random().Next(1, 214562543);
		ReplayINT = 0;
		SettingsOperator = GetNode<SettingsOperator>("/root/SettingsOperator");
		SpectatorPanel = GD.Load<PackedScene>("res://Panels/Overlays/SpectatorSettings.tscn").Instantiate().GetNode<Control>(".");
		ApiOperator = GetNode<ApiOperator>("/root/ApiOperator");
		Beatmap_Background = GetNode<TextureRect>("./Beatmap_Background");
		BeatmapVisuals.Attach(this, Beatmap_Background);
		WaitClock = GetNode<Timer>("Wait");
		AudioPlayer.Instance.Stop();
		ClipContents = true;
		HUD = GetNode<Control>("HUD");
		HideHUD = Check.CheckBoolValue(SettingsOperator.GetSetting("hidehud").ToString());
		HUD.Visible = !HideHUD;
		if (HasNode("Combo")) ComboCounter = GetNode<Label>("Combo");

		Dead = false;
		BeatmapBackground.FlashEnable = false;

		HealthBar.Reset(10);
		TaikoTable = GetNode<Control>("TaikoTable");
		Back = TaikoTable.GetNode<TextureRect>("Back");
		Road = Back.GetNode<Control>("Road");
		HitBoxNode = Back.GetNode<Sprite2D>("HitBox");
		DrumsNode = Back.GetNode<Control>("Drums");
		hittext = GD.Load<PackedScene>("res://Panels/GameplayElements/Static/hittext.tscn").Instantiate().GetNode<TextureRect>(".");
		hittext.Modulate = new Color(1f, 1f, 1f, 0f);
		hittext.ZIndex = 100;
		HitBoxNode.AddChild(hittext);
		hittextoldpos = hittext.Position;
		var TaikoDrums = DrumsNode.GetChildren();
		Keys.Add(new DKeyL { Node = (Sprite2D)TaikoDrums[0], KeyCode = SettingsOperator.GetSetting("Key0").ToString(), DrumType = DrumTypeGroup.Outside });
		Keys.Add(new DKeyL { Node = (Sprite2D)TaikoDrums[2], KeyCode = SettingsOperator.GetSetting("Key1").ToString(), DrumType = DrumTypeGroup.Inside });
		Keys.Add(new DKeyL { Node = (Sprite2D)TaikoDrums[3], KeyCode = SettingsOperator.GetSetting("Key2").ToString(), DrumType = DrumTypeGroup.Inside });
		Keys.Add(new DKeyL { Node = (Sprite2D)TaikoDrums[1], KeyCode = SettingsOperator.GetSetting("Key3").ToString(), DrumType = DrumTypeGroup.Outside });

		Field = new TaikoField { Core = this, Name = "TaikoField" };
		Back.AddChild(Field);
		ApplySkinVisibility();

		comboPortion = 0;
		scoreMult = ModsOperator.ScoreMultiplierExact(ModsOperator.Mods);

		HitOffsets.Reset();
		if (SettingsOperator.SessionConfig.BeatmapURL != null) ReloadBeatmap(SettingsOperator.SessionConfig.BeatmapURL.ToString());
		// Auto plays a generated replay (like osu!'s TaikoAutoGenerator), so it goes through the same judging as a player.
		if (ModsOperator.Mods["auto"])
		{
			Replay.ResetReplay();
			SettingsOperator.SpectatorMode = true;
			foreach (var (time, key) in GenerateAuto()) Replay.AddReplay(time, key);
		}

		if (SettingsOperator.SpectatorMode)
		{
			AddChild(SpectatorPanel);
			Cursor.CursorVisible = true;
			Exact = Replay.HasTicks;
		}
		else
		{
			Replay.ResetReplay();
			Cursor.CursorVisible = false;
		}
		audioOffset = !SettingsOperator.SpectatorMode ? SettingsOperator.AudioOffset * 0.001f : 0f;
		// LAN match: send the chart once so spectators can draw this playfield live (hits only; judgements use HitIndex).
		var hits = Notes.Where(n => n.Kind == TaikoKind.Hit).ToList();
		if (LanNetwork.InMatch) LanNetwork.Instance.SpecSendChart(new LanSpecChart
		{
			Mode = 1,
			Height = (int)(GetViewportRect().Size.X / UiScale.ScreenRatio), // old 1280-wide units, what spectators expect
			Times = hits.Select(n => (int)n.StartTime).ToArray(),
			Lanes = hits.Select(n => (byte)((n.Rim ? 1 : 0) + (n.Strong ? 2 : 0))).ToArray(),
		});
		GD.Print($"[Taiko] {Notes.Count} objects ({hits.Count} hits), OD {Map?.OverallDifficulty}, spectator {SettingsOperator.SpectatorMode}, offset {audioOffset / 0.001}ms");
	}

	/// <summary>The field draws the playfield, drum and hit target; the old TaikoTable art stays hidden.</summary>
	private void ApplySkinVisibility()
	{
		Back.SelfModulate = new Color(1, 1, 1, 0);
		DrumsNode.Visible = false;
		HitBoxNode.SelfModulate = new Color(1, 1, 1, 0);
	}

	/// <summary>Key presses that play the chart perfectly: alternating hands, both keys on strong notes, rolls and swells.</summary>
	private List<(int time, int key)> GenerateAuto()
	{
		var presses = new List<(int, int)>();
		bool hand = false;
		int Key(bool rim, bool right) => rim ? (right ? 3 : 0) : (right ? 2 : 1);
		foreach (var o in Notes)
		{
			switch (o.Kind)
			{
				case TaikoKind.Hit:
					presses.Add(((int)Math.Round(o.StartTime), Key(o.Rim, hand)));
					if (o.Strong) presses.Add(((int)Math.Round(o.StartTime), Key(o.Rim, !hand)));
					hand = !hand;
					break;
				case TaikoKind.DrumRoll:
					foreach (var t in o.Ticks)
					{
						presses.Add(((int)Math.Round(t.Time), Key(false, hand)));
						hand = !hand;
					}
					break;
				case TaikoKind.Swell:
				{
					// Spread over the swell (finishing a little before its end), alternating centre and rim.
					double step = o.Duration * 0.9 / (o.RequiredHits + 1);
					bool rim = false;
					for (int i = 0; i < o.RequiredHits; i++)
					{
						presses.Add(((int)Math.Round(o.StartTime + step * (i + 1)), Key(rim, hand)));
						rim = !rim;
						hand = !hand;
					}
					break;
				}
			}
		}
		return presses.OrderBy(p => p.Item1).ToList();
	}

	private string Bank => SettingsOperator.Gameplaycfg.SampleSet == SampleSet.Type[1] ? "soft"
		: SettingsOperator.Gameplaycfg.SampleSet == SampleSet.Type[2] ? "drum" : "normal";

	/// <summary>A drum key went down (player, replay or auto) at song time <paramref name="time"/> ms.</summary>
	public void hitnote(int Keyx, bool hit, int est) => KeyEvent(Keyx, hit, est);

	private void KeyEvent(int keyIndex, bool down, double time)
	{
		var key = Keys[keyIndex];
		if (!SettingsOperator.SpectatorMode && LanNetwork.InMatch) LanNetwork.Instance.SpecKey(keyIndex, down, (float)time);
		key.Held = down;
		if (!SettingsOperator.SpectatorMode) Replay.AddInput((float)time, down ? keyIndex : Replay.ReleaseBase + keyIndex);
		if (!down) return;

		// osu!taiko: centre hits play hitnormal, rim hits hitclap ("taiko-" skin sounds first).
		bool centre = key.DrumType == DrumTypeGroup.Inside;
		Sample.PlaySample(Skin.Element.SoundPath($"{Bank}-{(centre ? "hitnormal" : "hitclap")}.wav", "taiko-"));
		key.PressedAt = (float)time;
		key.Node.SelfModulate = new Color(1.2f, 1.2f, 1.2f, 1f);
		key.Ani?.Kill();
		key.Ani = key.Node.CreateTween();
		key.Ani.TweenProperty(key.Node, "self_modulate", new Color(1f, 1f, 1f, 0.5f), 0.5f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		OnPress(keyIndex, time);
	}

	/// <summary>
	/// A press goes to the earliest object that takes it (osu!: DrawableHit / DrawableDrumRollTick / DrawableSwell.OnPressed;
	/// strong notes take a second hit of the same colour within 30 ms).
	/// </summary>
	private void OnPress(int keyIndex, double now)
	{
		bool centre = Keys[keyIndex].DrumType == DrumTypeGroup.Inside;
		for (int i = NoteTick; i < Notes.Count; i++)
		{
			var o = Notes[i];
			if (o.StartTime - Windows.Miss > now) break;
			switch (o.Kind)
			{
				case TaikoKind.Hit:
					if (o.Judged)
					{
						if (o.Strong && !o.StrongJudged && o.Result != TaikoResult.Miss && o.HitKey >= 0 && o.HitKey != keyIndex
							&& Keys[o.HitKey].DrumType == Keys[keyIndex].DrumType && Keys[o.HitKey].Held
							&& Math.Abs(now - (o.StartTime + o.HitOffset)) <= TaikoRuleset.SecondHitWindow)
						{
							o.StrongJudged = true;
							StrongHits.Add((float)now);
							return;
						}
						continue;
					}
					if (o.LastPressHandled == now) return; // a second key in the same instant doesn't fall through to the next note
					var result = TaikoRuleset.ResultFor(Windows, now - o.StartTime);
					if (result == null) continue;
					o.LastPressHandled = now;
					JudgeHit(o, centre == !o.Rim ? result.Value : TaikoResult.Miss, now - o.StartTime, keyIndex, now);
					return;

				case TaikoKind.DrumRoll:
					if (o.Judged) continue;
					foreach (var t in o.Ticks)
					{
						if (t.Judged || Math.Abs(now - t.Time) > o.TickSpacing / 2) continue;
						t.Judged = true;
						t.Hit = true;
						return;
					}
					continue;

				case TaikoKind.Swell:
					if (o.Judged || now < o.StartTime) continue;
					if (o.SwellLastWasCentre == centre) continue; // swells need alternating centre / rim
					if (o.LastPressHandled == now) return;
					o.SwellLastWasCentre = centre;
					o.LastPressHandled = now;
					o.SwellHits++;
					if (o.SwellHits >= o.RequiredHits)
					{
						o.Judged = true;
						o.JudgedAt = now;
						o.Result = TaikoResult.Great;
					}
					return;
			}
		}
	}

	private void JudgeHit(TaikoObject o, TaikoResult result, double offset, int keyIndex, double now)
	{
		o.Judged = true;
		o.Result = result;
		o.JudgedAt = now;
		o.HitOffset = offset;
		o.HitKey = result == TaikoResult.Miss ? -1 : keyIndex;
		if (!o.Strong || result == TaikoResult.Miss) o.StrongJudged = true;
		if (LanNetwork.InMatch) LanNetwork.Instance.SpecJudge(o.HitIndex, (int)result, (float)now);
		Judgements.Add((result, o.Strong, (float)now));
		switch (result)
		{
			case TaikoResult.Great:
				SettingsOperator.Gameplaycfg.Max++;
				SettingsOperator.Gameplaycfg.Combo++;
				AddComboWeight(Game.PerformanceCalculator.WPerfect);
				BadCombo = 0;
				Hittext(Skin.Element.JudgePerfect);
				ComboAnimation();
				HealthBar.Heal((5 * (SettingsOperator.Gameplaycfg.Combo / 100)) + 1);
				break;
			case TaikoResult.Ok:
				SettingsOperator.Gameplaycfg.Great++;
				SettingsOperator.Gameplaycfg.Combo++;
				AddComboWeight(Game.PerformanceCalculator.WGreat);
				BadCombo = 0;
				Hittext(Skin.Element.JudgeGreat);
				ComboAnimation();
				HealthBar.Heal((3 * (SettingsOperator.Gameplaycfg.Combo / 300)) + 1);
				break;
			default:
				Hittext(Skin.Element.JudgeMiss);
				SettingsOperator.Gameplaycfg.Bad++;
				if (SettingsOperator.Gameplaycfg.Combo > 50) Sample.PlaySample(Skin.Element.SoundPath("combobreak.wav"));
				SettingsOperator.Gameplaycfg.Combo = 0;
				BadCombo++;
				ComboAnimation();
				HealthBar.Damage(5 * BadCombo);
				if (Gameplay.MissFlash)
				{
					if (HurtAnimation != null && HurtAnimation.IsRunning()) HurtAnimation.Stop();
					if (GetTree().CurrentScene is CanvasItem canvasScene) canvasScene.Modulate = new Color(1f, 0.5f, 0.5f, 1f);
					HurtAnimation = CreateTween();
					HurtAnimation.TweenProperty(GetTree().CurrentScene, "modulate", new Color(1f, 1f, 1f, 1f), 0.5f)
						.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
				}
				break;
		}
		if (result != TaikoResult.Miss && double.IsFinite(offset) && Math.Abs(offset) <= Windows.Miss)
		{
			SettingsOperator.Addms((float)offset, (int)result);
			HitOffsets.Add((float)offset);
			SettingsOperator.Gameplaycfg.ms = HitOffsets.Value;
		}
	}

	public const float MAX_TIME_RANGE = 11485;
	public static float ComputeScrollTime(float scrollSpeed) => MAX_TIME_RANGE / scrollSpeed;
	/// <summary>osu!taiko accuracy: Great = 1, Ok = 0.5 (Meh never happens in taiko).</summary>
	public static float ReloadAccuracy(int max, int great, int meh, int bad)
	{
		int total = max + great + meh + bad;
		return total == 0 ? 1f : (max + great / 2f + meh / 3f) / total;
	}

	private readonly SongClock Clock = new SongClock();

	/// <summary>Game clock (seconds).</summary>
	public float GetRemainingTime(float delta = 0f)
	{
		double songTime = Clock.Update(AudioPlayer.Instance, delta);
		SettingsOperator.Gameplaycfg.Time = -WaitClock.TimeLeft + songTime;
		SettingsOperator.Gameplaycfg.Time -= startedtime;
		SettingsOperator.Gameplaycfg.Time += audioOffset;
		return (float)SettingsOperator.Gameplaycfg.Time;
	}

	private void StartPlay()
	{
		BreakOver();
		songstarted = true;
		AudioPlayer.Instance.Play();
	}

	/// <summary>Watching a replay that has judge ticks: inputs and judging replay in recorded order (<see cref="PlayInputs"/>).</summary>
	private bool Exact;

	/// <summary>
	/// Plays every recorded input that is due, in the order the play had them: key downs / ups at their exact times, and the
	/// per-frame judging at the times it changed something. Same order, same times = the same judgements as the play.
	/// Once the recording runs out, judging goes on frame by frame.
	/// </summary>
	private void PlayInputs(double now)
	{
		var cache = Replay.ReplayCache;
		while (ReplayINT < cache.Count && cache[ReplayINT].T <= now)
		{
			var e = cache[ReplayINT++];
			if (e.NoteTap == Replay.Tick) JudgeTick(e.T);
			else if (e.NoteTap == Replay.ReleaseAll) ReleaseKeys();
			else if (e.NoteTap >= Replay.ReleaseBase && e.NoteTap - Replay.ReleaseBase < Keys.Count) KeyEvent(e.NoteTap - Replay.ReleaseBase, false, e.T);
			else if (e.NoteTap >= 0 && e.NoteTap < Keys.Count) KeyEvent(e.NoteTap, true, e.T);
		}
		if (ReplayINT >= cache.Count && !Dead) JudgeTick(now);
	}

	private void ReleaseKeys()
	{
		foreach (var k in Keys) k.Held = false;
	}

	public override void _Notification(int what)
	{
		// Keys let go while the pause menu was open never reach _Input.
		if (what != NotificationUnpaused || SettingsOperator.SpectatorMode || Keys.All(k => !k.Held)) return;
		ReleaseKeys();
		Replay.AddInput(gametime, Replay.ReleaseAll);
	}

	/// <summary>Auto / replays from before judge ticks: plays every recorded press that is due, at its recorded time.</summary>
	private void CheckReplayKey(double now)
	{
		if (!SettingsOperator.SpectatorMode || Replay.ReplayCache.Count == 0) return;
		while (ReplayINT < Replay.ReplayCache.Count && Replay.ReplayCache[ReplayINT].Time <= now)
		{
			var entry = Replay.ReplayCache[ReplayINT];
			if (entry.NoteTap >= 0 && entry.NoteTap < Keys.Count)
			{
				// A replay only stores presses: let the other keys go so strong notes see a fresh second hit.
				for (int k = 0; k < Keys.Count; k++) if (k != entry.NoteTap && now - Keys[k].PressedAt > TaikoRuleset.SecondHitWindow) Keys[k].Held = false;
				KeyEvent(entry.NoteTap, true, entry.Time);
			}
			ReplayINT++;
		}
	}

	/// <summary>Player input.</summary>
	public override void _Input(InputEvent @event)
	{
		if (SettingsOperator.SpectatorMode) return;
		if (@event is not InputEventKey keyEvent || keyEvent.Echo) return; // holding a key: the OS repeats it, but that's still one press
		bool pressed = keyEvent.IsPressed();
		string code = keyEvent.Keycode.ToString();
		for (int i = 0; i < Keys.Count; i++)
		{
			if (code != Keys[i].KeyCode) continue;
			if (pressed == Keys[i].Held) break;
			KeyEvent(i, pressed, GetRemainingTime(0f) / 0.001f);
			break;
		}
	}

	public override void _ExitTree()
	{
		// Only added to the tree when spectating; otherwise it was an orphan that leaked every play.
		if (IsInstanceValid(SpectatorPanel) && !SpectatorPanel.IsInsideTree()) SpectatorPanel.Free();
		SettingsOperator.inGameplay = false;
		DisplayServer.WindowSetTitle(oldtitle);
		HurtAnimation?.Kill();
		Modulate = new Color("#FFFFFF");
		Cursor.CursorVisible = true;
		SettingsOperator.SpectatorMode = false; // Disables Spectator mode.
		AudioPlayer.Instance.PitchScale = speedold;
	}

	private float gametime { get; set; }
	/// <summary>The song is over: past its length, and past the end of the last swell / drum roll.</summary>
	/// <summary>Past the last object and every note judged (a late hit on the last note still counts), or well past its miss window.</summary>
	private bool EndReached => SettingsOperator.Gameplaycfg.Time >= Math.Max(SettingsOperator.Gameplaycfg.TimeTotalGame, LastEndTime / 1000.0)
		&& (Notes.All(n => n.Judged) || SettingsOperator.Gameplaycfg.Time >= (LastEndTime + (Windows?.Miss ?? 0)) / 1000.0 + 1);
	private double LastEndTime { get; set; }
	private int NoteTick { get; set; }
	private bool BreakTime { get; set; } = true;
	private int NoteBreakTiming { get; set; }
	private Break Break { get; set; }
	private Tween BreakBGTween { get; set; }
	private void BreakNow()
	{
		BreakTime = true;
		BreakBGTween?.Kill();
		BreakBGTween = GetTree().CreateTween();
		BreakBGTween.SetTrans(Tween.TransitionType.Cubic);
		BreakBGTween.SetEase(Tween.EaseType.Out);
		BreakBGTween.TweenProperty(Beatmap_Background, "self_modulate", new Color(1f, 1f, 1f, 1f), 0.5f);
		if (IsInstanceValid(Break)) Break?.QueueFree();
		Break = GD.Load<PackedScene>("res://Panels/Screens/Break.tscn").Instantiate().GetNode<Break>(".");
		Break.MaxTick = NoteBreakTiming * 0.001;
		AddChild(Break);
		Break.BreakFinished += BreakOver;
	}

	private void BreakOver()
	{
		BreakBGTween?.Kill();
		BreakBGTween = GetTree().CreateTween();
		BreakBGTween.SetTrans(Tween.TransitionType.Cubic);
		BreakBGTween.SetEase(Tween.EaseType.Out);
		BreakBGTween.TweenProperty(Beatmap_Background, "self_modulate", new Color(dim, dim, dim, 1f), 0.5f);
		BreakBGTween.TweenCallback(Callable.From(() => { BreakTime = false; }));
	}

	/// <summary>Misses and ends what time has passed (CheckForResult(userTriggered: false) of each object).</summary>
	/// <summary>One frame of the game: judging (recorded as a tick for replays when it changed something), then the visuals.</summary>
	private void GameNoteTick(double now)
	{
		if (JudgeTick(now) && !SettingsOperator.SpectatorMode) Replay.AddInput((float)now, Replay.Tick);
		VisualTick(now);
	}

	/// <summary>Judging that happens with time (misses, strong-hit windows closing, rolls / swells ending). True if anything changed.</summary>
	private bool JudgeTick(double now)
	{
		bool changed = false;
		for (int i = NoteTick; i < Notes.Count; i++)
		{
			var o = Notes[i];
			if (o.StartTime - Windows.Miss > now) break;
			switch (o.Kind)
			{
				case TaikoKind.Hit:
					if (!o.Judged && now - o.StartTime > Windows.Ok) { JudgeHit(o, TaikoResult.Miss, double.NaN, -1, now); changed = true; }
					else if (o.Judged && !o.StrongJudged && now - (o.StartTime + o.HitOffset) > TaikoRuleset.SecondHitWindow) { o.StrongJudged = true; changed = true; }
					break;
				case TaikoKind.DrumRoll:
					foreach (var t in o.Ticks)
						if (!t.Judged && now - t.Time > o.TickSpacing / 2) { t.Judged = true; changed = true; }
					if (!o.Judged && now >= o.EndTime) { o.Judged = true; o.JudgedAt = now; changed = true; }
					break;
				case TaikoKind.Swell:
					if (!o.Judged && now >= o.EndTime)
					{
						o.Judged = true;
						o.JudgedAt = now;
						o.Result = o.SwellHits >= o.RequiredHits ? TaikoResult.Great : TaikoResult.Miss;
						changed = true;
					}
					break;
			}
		}
		while (NoteTick < Notes.Count && Notes[NoteTick].Judged && Notes[NoteTick].StrongJudged | Notes[NoteTick].Kind != TaikoKind.Hit
			&& now - Math.Max(Notes[NoteTick].JudgedAt, Notes[NoteTick].EndTime) > 1000)
		{
			NoteTick++;
			changed = true;
		}
		return changed;
	}

	private void VisualTick(double now)
	{
		// Break before a long gap
		if (!BreakTime && songstarted && NoteTick < Notes.Count)
		{
			int n = NoteTick;
			while (n < Notes.Count && Notes[n].Judged) n++;
			bool busy = false;
			for (int i = NoteTick; i < n; i++) if (Notes[i].EndTime > now) { busy = true; break; }
			if (n < Notes.Count && !busy && Notes[n].StartTime - now >= 4500)
			{
				NoteBreakTiming = (int)Notes[n].StartTime;
				BreakNow();
			}
		}
		Judgements.RemoveAll(j => now - j.time > 1000);
		StrongHits.RemoveAll(t => now - t > 500);
	}

	private Tween HUDTween { get; set; }
	private void HUDAni(bool value)
	{
		HUDTween?.Kill();
		HUDTween = CreateTween();
		HUDTween.SetEase(Tween.EaseType.Out);
		HUDTween.SetTrans(Tween.TransitionType.Cubic);
		if (value)
		{
			HUDTween.TweenProperty(HUD, "modulate:a", 0f, 0.5f);
			HUDTween.TweenCallback(Callable.From(() => HUD.Hide()));
		}
		else
		{
			HUDTween.TweenProperty(HUD, "modulate:a", 0f, 0f);
			HUDTween.TweenCallback(Callable.From(() => HUD.Show()));
			HUDTween.TweenProperty(HUD, "modulate:a", 1f, 0.5f);
		}
	}
	private float dim { get; set; }

	public override void _Process(double delta)
	{
		dim = 1f - (1f * (SettingsOperator.SessionConfig.Backgrounddim * 0.01f));
		// While playing: counts up from 0 to the final score. Once finished: the exact final score.
		score = Finished
			? ScoreCalc.ProcessScore(SettingsOperator.Gameplaycfg.NoteCount, SettingsOperator.Gameplaycfg.Max,
				SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad, comboPortion, scoreMult)
			: Game.PerformanceCalculator.LiveScore(SettingsOperator.Gameplaycfg.NoteCount, SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great,
				SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad, comboPortion, scoreMult);
		if (!Finished) SettingsOperator.Gameplaycfg.pp = CurrentPerformance(false);
		if ((scoretween == null || !scoretween.IsRunning()) & scoreint != score)
		{
			scoretween?.Kill();
			scoretween = CreateTween();
			scoretween.TweenProperty(this, "scoreint", score, 0.3f);
			scoretween.Play();
		}
		SettingsOperator.Gameplaycfg.Score = scoreint; // Set the score of the player
		try
		{
			gametime = GetRemainingTime((float)delta) / 0.001f;

			// End Game
			if (EndReached && !Finished && (HealthBar.Health >= HealthBar.MaxHealth / 2 || ModsOperator.Mods["no-fail"] || LanNetwork.InMatch)) // LAN matches are no-fail
			{
				Finished = true;
				SettingsOperator.Gameplaycfg.pp = CurrentPerformance(true);
				score = ScoreCalc.ProcessScore(SettingsOperator.Gameplaycfg.NoteCount, SettingsOperator.Gameplaycfg.Max,
					SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad, comboPortion, scoreMult);
				Gameplay.score = score; // the replay's "#Score"
				Replay.SaveReplay();
				ApiOperator.SS();
				if (!SettingsOperator.Marathon)
					AddChild(GD.Load<PackedScene>("res://Panels/Screens/EndScreen.tscn").Instantiate());
				else
					MarathonRun.SongFinished(this, score); // next song, or the end of the run
			}
			else if (EndReached && !Finished && (HealthBar.Health <= HealthBar.MaxHealth / 2 || !ModsOperator.Mods["no-fail"]) && !Dead)
			{
				// DEATH
				Dead = !Dead;
				FailAnimation();
			}

			if (SettingsOperator.Gameplaycfg.Combo > SettingsOperator.Gameplaycfg.MaxCombo)
				SettingsOperator.Gameplaycfg.MaxCombo = SettingsOperator.Gameplaycfg.Combo;

			if (!BreakTime)
				Beatmap_Background.SelfModulate = new Color(dim, dim, dim);
			SettingsOperator.Gameplaycfg.Accuracy = ReloadAccuracy(SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad);
			if (Input.IsActionJustPressed("pausemenu") && SettingsOperator.SpectatorMode)
			{
				BeatmapBackground.FlashEnable = true;
				SettingsOperator.toppaneltoggle(true);
				GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/song_select.tscn");
			}
			else if (Input.IsActionJustPressed("pausemenu") && LanNetwork.InMatch)
			{
				// Can't pause a LAN match (the others keep playing): Esc forfeits back to the room.
				LanNetwork.Instance.ReportFinished(quit: true);
				Cursor.CursorVisible = true;
				BeatmapBackground.FlashEnable = true;
				SettingsOperator.toppaneltoggle(true);
				AudioPlayer.Instance.PitchScale = speedold;
				GetNode<SceneTransition>("/root/Transition").Switch(LanNetwork.Instance.ReturnScene);
			}
			else if (Input.IsActionJustPressed("pausemenu") || FocusPause.Take(Dead))
			{
				Cursor.CursorVisible = true;
				ShowPauseMenu();
			}
			else if (Input.IsActionJustPressed("retry") && !SettingsOperator.Marathon && !LanNetwork.InMatch)
			{
				BeatmapBackground.FlashEnable = true;
				SettingsOperator.toppaneltoggle(true);
				MainScreenAnimation?.Kill();
				AudioPlayer.Instance.PitchScale = speedold;
				GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/SongLoadingScreen.tscn");
			}
			else if (Input.IsActionJustPressed("HideHUD"))
			{
				SettingsOperator.SetSetting("hidehud", !HideHUD);
				HideHUD = !HideHUD;
				HUDAni(HideHUD);
			}

			if (dance != null && dance.Count > 0)
			{
				if ((int)gametime >= dance[DanceIndex].time + BeatmapBackground.bpm && BeatmapBackground.FlashEnable)
				{
					Transitioning(dance[DanceIndex].flash);
					IncreaseDanceIndex();
				}
				else if ((int)gametime >= dance[DanceIndex].time && !BeatmapBackground.FlashEnable)
				{
					Transitioning(dance[DanceIndex].flash);
					IncreaseDanceIndex();
				}
			}

			if (Exact)
			{
				PlayInputs(gametime);
				if (!Dead) VisualTick(gametime);
			}
			else
			{
				CheckReplayKey(gametime);
				if (!Dead) GameNoteTick(gametime);
			}
			if (LanNetwork.InMatch) LanNetwork.Instance.SpecTime(gametime); // spectators follow this clock
		}
		catch (Exception e)
		{
			if (!erroredout)
			{
				erroredout = true;
				GD.PrintErr(e);
				GD.PushError(e);
				Notify.Post("Can't play the beatmap because\n" + e.Message, Type: NotificationIcons.NotificationType.Warning);
				SettingsOperator.toppaneltoggle(true);
				BeatmapBackground.FlashEnable = true;
				GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/song_select.tscn");
			}
		}
	}

	// ───────────────────────────── Drawing ─────────────────────────────
	// Field units: the bar is 200 tall, the drum panel takes the first 180, the hit target sits at 256.

	private const float PlayfieldUnits = 200f, DrumWidthUnits = 180f, HitTargetUnits = 256f;
	private static readonly (Color top, Color bottom) DonTone = (new Color("#ff8db0"), new Color("#e8396a"));
	private static readonly (Color top, Color bottom) KatTone = (new Color("#86e9ff"), new Color("#3389f0"));
	private static readonly (Color top, Color bottom) RollTone = (new Color("#ffd977"), new Color("#f08f28"));
	private static readonly (Color top, Color bottom) SwellTone = (new Color("#d9bbff"), new Color("#8a55f2"));
	private static readonly Color Accent = new Color("#b98cff");
	private static readonly Color LaneTop = new Color(0.08f, 0.06f, 0.12f, 0.9f), LaneBottom = new Color(0.035f, 0.025f, 0.06f, 0.9f);
	private static readonly Color PadIdle = new Color("#41365e"), RimIdle = new Color("#5a4a82");

	private static void DrawTex(Control c, SkinTexture t, Vector2 centre, float pxPerUnit, Color mod, bool flipH = false)
	{
		if (t == null || mod.A <= 0.001f) return;
		var size = t.Size * pxPerUnit;
		var rect = new Rect2(centre - size / 2f, size);
		if (flipH) { rect.Position = new Vector2(rect.End.X, rect.Position.Y); rect.Size = new Vector2(-size.X, size.Y); }
		c.DrawTextureRect(t.Texture, rect, false, mod);
	}

	private bool _layoutPlaced;

	/// <summary>How lit drum key <paramref name="k"/> still is (1 right after a press, 0 after ~220 ms).</summary>
	private float KeyGlow(int k, float now, float length = 220f)
	{
		float t = (now - Keys[k].PressedAt) / length;
		return t < 0 || t >= 1 ? 0 : 1f - Mathf.Ease(t, 0.4f);
	}

	/// <summary>0..1, 1 right on each beat and fading towards the next one.</summary>
	private float BeatPulse(float now)
	{
		if (Map == null || !songstarted) return 0;
		var tp = Map.ControlPoints.TimingAt(now);
		if (tp.BeatLength <= 0) return 0;
		double phase = (now - tp.Time) / tp.BeatLength;
		phase -= Math.Floor(phase);
		float p = 1f - (float)phase;
		return p * p * p;
	}

	/// <summary>Puts the combo above the drum panel and the judgement above the lane at the hit target.</summary>
	private void PlaceLabels(Control c, Vector2 hit, float drumW, float u)
	{
		var toRoot = GetGlobalTransform().AffineInverse() * c.GetGlobalTransform();
		if (ComboCounter != null)
		{
			ComboCounter.Size = new Vector2(Math.Max(drumW, ComboCounter.Size.X), ComboCounter.Size.Y);
			ComboCounter.Position = toRoot * new Vector2(drumW / 2f, -6 * u) - new Vector2(ComboCounter.Size.X / 2f, ComboCounter.Size.Y);
		}
		var judgeSize = new Vector2(260, 57);
		hittext.CustomMinimumSize = judgeSize;
		hittext.Size = judgeSize;
		hittext.PivotOffset = judgeSize / 2f;
		float halfLane = c.Size.Y / 2f / HitBoxNode.Scale.Y;
		float noteR = c.Size.Y * 0.475f / 2f / HitBoxNode.Scale.X;
		hittextoldpos = new Vector2(-noteR * 0.8f, -halfLane - judgeSize.Y - 4 * u);
		hittext.Position = hittextoldpos;
	}

	/// <summary>Draws the playfield contents in the TaikoTable bar's local space.</summary>
	public void DrawField(Control c)
	{
		var skin = LSkin;
		float now = gametime;
		var size = c.Size;
		float u = size.Y / PlayfieldUnits;
		float drumW = DrumWidthUnits * u;
		var hit = new Vector2(HitTargetUnits * u, size.Y / 2f);
		if (!_layoutPlaced || HitBoxNode.Position != hit)
		{
			// The judgement text hangs off HitBox, so it follows the hit target.
			HitBoxNode.Position = hit;
			PlaceLabels(c, hit, drumW, u);
			_layoutPlaced = true;
		}
		float screenH = GetViewportRect().Size.Y;
		// Skin image units: a 128 px taikohitcircle is 0.475 of the bar height.
		float px = size.Y / PlayfieldUnits * (95f / 128f);
		float noteR = size.Y * 0.475f / 2f;
		float bigR = noteR / 0.65f;
		bool taikoSkin = skin?.GetTexture("taikohitcircle") != null;
		float beat = BeatPulse(now);
		bool kiai = Map != null && Map.ControlPoints.EffectAt(now).Kiai;

		// Lane
		var barRight = skin?.GetTexture("taiko-bar-right");
		if (barRight != null) c.DrawTextureRect(barRight.Texture, new Rect2(drumW, 0, size.X - drumW, size.Y), false);
		else
		{
			var lane = new Rect2(drumW, 0, size.X - drumW, size.Y);
			GradientRect(c, lane, LaneTop, LaneBottom);
			if (kiai) GradientRect(c, lane, new Color(Accent, 0.1f + 0.1f * beat), new Color(Accent, 0.02f));
			float glow = 16 * u * (kiai ? 1.4f : 1f);
			GradientRect(c, new Rect2(0, -glow, size.X, glow), new Color(Accent, 0), new Color(Accent, kiai ? 0.3f : 0.18f));
			GradientRect(c, new Rect2(0, size.Y, size.X, glow), new Color(Accent, kiai ? 0.3f : 0.18f), new Color(Accent, 0));
			c.DrawRect(new Rect2(0, -2 * u, size.X, 2 * u), new Color(Accent, 0.85f));
			c.DrawRect(new Rect2(0, size.Y, size.X, 2 * u), new Color(Accent, 0.85f));
			c.DrawLine(new Vector2(hit.X, hit.Y), new Vector2(size.X, hit.Y), new Color(1, 1, 1, 0.035f), Math.Max(1f, 2 * u));

			// The last drum hit washes over the start of the lane in its colour.
			for (int k = 0; k < Keys.Count; k++)
			{
				float g = KeyGlow(k, now, 180f);
				if (g <= 0) continue;
				var tone = Keys[k].DrumType == DrumTypeGroup.Outside ? KatTone.top : DonTone.top;
				float reach = hit.X + bigR * 1.6f;
				c.DrawPolygon(
					new[] { new Vector2(drumW, 0), new Vector2(reach, 0), new Vector2(reach, size.Y), new Vector2(drumW, size.Y) },
					new[] { new Color(tone, 0.16f * g), new Color(tone, 0), new Color(tone, 0), new Color(tone, 0.16f * g) });
			}
		}

		// Hit target
		var bigTarget = skin?.GetTexture("taikobigcircle");
		if (bigTarget != null)
		{
			DrawTex(c, bigTarget, hit, px, new Color(1, 1, 1, 0.5f));
			DrawTex(c, skin.GetTexture("approachcircle"), hit, px * 0.73f, Colors.White);
		}
		else DrawReceptor(c, hit, noteR, bigR, u, beat, now);

		// Bar lines
		var barTex = taikoSkin ? skin.GetTexture("taiko-barline") : null;
		foreach (var (time, mult, major) in BarLines)
		{
			float x = hit.X + (float)((time - now) * 0.1 * TaikoRuleset.VelocityMultiplier * mult) * screenH / 480f;
			if (x < drumW || x > size.X) continue;
			if (barTex != null) c.DrawTextureRect(barTex.Texture, new Rect2(x - 1, 0, Math.Max(2, barTex.Size.X * px), size.Y), false, new Color(1, 1, 1, 0.8f));
			else
			{
				c.DrawLine(new Vector2(x, 0), new Vector2(x, size.Y), new Color(1, 1, 1, major ? 0.4f : 0.14f), Math.Max(1f, (major ? 1.6f : 1f) * u), true);
				if (major)
				{
					Diamond(c, new Vector2(x, 0), 5 * u, new Color(Accent, 0.9f));
					Diamond(c, new Vector2(x, size.Y), 5 * u, new Color(Accent, 0.9f));
				}
			}
		}

		// Objects: farthest first so the next one to hit is on top.
		int last = NoteTick;
		while (last < Notes.Count && Notes[last].StartTime - now < 20000) last++;
		for (int i = last - 1; i >= NoteTick; i--)
		{
			var o = Notes[i];
			float speed = TaikoRuleset.PxPerMs(o, screenH);
			float x = hit.X + (float)(o.StartTime - now) * speed;
			switch (o.Kind)
			{
				case TaikoKind.Hit:
				{
					float r = o.Strong ? bigR : noteR;
					if (o.Judged && o.Result != TaikoResult.Miss)
					{
						if (!taikoSkin) DrawHitBurst(c, hit, r, o.Rim ? KatTone : DonTone, o.Strong, now - (float)o.JudgedAt);
						continue;
					}
					float age = o.Judged ? now - (float)o.JudgedAt : 0;
					float alpha = 1f - Mathf.Clamp(age / (taikoSkin ? 150f : 260f), 0, 1);
					if (alpha <= 0 || x > size.X + r || x < drumW - r) continue;
					var pos = new Vector2(x, hit.Y);
					if (taikoSkin) DrawLegacyNote(c, skin, pos, o.Strong, alpha, px, o.Rim ? Color.Color8(67, 142, 172) : Color.Color8(235, 69, 44));
					else
					{
						float sink = o.Judged ? Mathf.Clamp(age / 260f, 0, 1) : 0;
						DrawNote(c, pos + new Vector2(0, r * 0.45f * sink), r, o.Rim ? KatTone : DonTone, o.Rim, o.Strong, alpha, sink);
					}
					break;
				}
				case TaikoKind.DrumRoll:
				{
					float endX = hit.X + (float)(o.EndTime - now) * speed;
					float r = o.Strong ? bigR : noteR;
					if (endX < drumW - r || x > size.X + r) continue;
					float alpha = o.Judged ? 1f - Mathf.Clamp((float)((now - o.JudgedAt) / 150.0), 0, 1) : 1f;
					if (alpha <= 0) continue;
					if (taikoSkin && skin.GetTexture("taiko-roll-middle") != null) DrawLegacyRoll(c, skin, o, x, endX, hit.Y, alpha, px, now, speed, hit.X);
					else DrawRoll(c, o, x, endX, hit.Y, alpha, r, now, speed, hit.X);
					break;
				}
				case TaikoKind.Swell:
				{
					if (o.Judged && now - o.JudgedAt > 300) continue;
					float alpha = o.Judged ? 1f - Mathf.Clamp((float)((now - o.JudgedAt) / 300.0), 0, 1) : 1f;
					var at = new Vector2(Math.Max(hit.X, x), hit.Y); // a swell waits at the hit target until it's over
					if (at.X > size.X + bigR) continue;
					DrawSwell(c, taikoSkin ? skin : null, o, at, alpha, px, noteR, now);
					break;
				}
			}
		}

		// Drum (left), with key flashes
		var barLeft = skin?.GetTexture("taiko-bar-left");
		if (barLeft != null) DrawLegacyDrum(c, skin, barLeft, drumW, size, now);
		else DrawDrumPad(c, drumW, size, u, now);

		// Judgements (skin) above the hit target
		if (taikoSkin)
		{
			foreach (var (result, strong, time) in Judgements)
			{
				string name = result switch { TaikoResult.Great => "taiko-hit300", TaikoResult.Ok => "taiko-hit100", _ => "taiko-hit0" };
				var frames = skin.GetAnimation(strong && result != TaikoResult.Miss ? name + "g" : name, true);
				if (frames.Count == 0) frames = skin.GetAnimation(name, true);
				float age = now - time;
				var tex = skin.FrameAt(frames, age, false);
				if (tex == null) continue;
				float a = age < 500 ? 1f : 1f - Mathf.Clamp((age - 500) / 200f, 0, 1);
				DrawTex(c, tex, hit - new Vector2(0, size.Y * 0.05f + Mathf.Clamp(age / 500f, 0, 1) * size.Y * 0.05f), px, new Color(1, 1, 1, a));
			}
		}
		// A strong note's second hit: a quick double ring at the target.
		foreach (var t in StrongHits)
		{
			float e = Mathf.Ease(Mathf.Clamp((now - t) / 300f, 0, 1), 0.4f);
			var col = new Color(1, 0.92f, 0.75f, 1f - e);
			c.DrawArc(hit, bigR * (1.05f + 0.35f * e), 0, Mathf.Tau, 56, col, Math.Max(1.5f, 3 * u * (1 - e)), true);
			c.DrawArc(hit, bigR * (1.05f + 0.6f * e), 0, Mathf.Tau, 56, new Color(col, col.A * 0.5f), Math.Max(1f, 1.5f * u * (1 - e)), true);
		}
	}

	private static void GradientRect(Control c, Rect2 r, Color top, Color bottom)
	{
		c.DrawPolygon(
			new[] { r.Position, new Vector2(r.End.X, r.Position.Y), r.End, new Vector2(r.Position.X, r.End.Y) },
			new[] { top, top, bottom, bottom });
	}

	private static void Diamond(Control c, Vector2 p, float s, Color col)
	{
		if (s < 0.5f || col.A <= 0.001f) return;
		c.DrawColoredPolygon(new[] { p + new Vector2(0, -s), p + new Vector2(s, 0), p + new Vector2(0, s), p + new Vector2(-s, 0) }, col);
	}

	/// <summary>A filled disc shaded from <paramref name="top"/> to <paramref name="bottom"/>.</summary>
	private static void GradientDisc(Control c, Vector2 centre, float r, Color top, Color bottom, float alpha, int segments = 40)
	{
		var pts = new Vector2[segments];
		var cols = new Color[segments];
		for (int i = 0; i < segments; i++)
		{
			float a = Mathf.Tau * i / segments;
			pts[i] = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
			var col = top.Lerp(bottom, (Mathf.Sin(a) + 1f) / 2f);
			cols[i] = new Color(col, col.A * alpha);
		}
		c.DrawPolygon(pts, cols);
	}

	/// <summary>A ring between two radii, shaded top to bottom.</summary>
	private static void GradientRing(Control c, Vector2 centre, float outer, float inner, Color top, Color bottom, float alpha, int segments = 40)
	{
		var pts = new Vector2[4];
		var cols = new Color[4];
		for (int i = 0; i < segments; i++)
		{
			float a0 = Mathf.Tau * i / segments, a1 = Mathf.Tau * (i + 1) / segments;
			var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
			var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
			pts[0] = centre + d0 * outer; pts[1] = centre + d1 * outer; pts[2] = centre + d1 * inner; pts[3] = centre + d0 * inner;
			for (int k = 0; k < 4; k++)
			{
				float t = Mathf.Clamp((pts[k].Y - (centre.Y - outer)) / (2 * outer), 0, 1);
				var col = top.Lerp(bottom, t);
				cols[k] = new Color(col, col.A * alpha);
			}
			c.DrawPrimitive(pts, cols, null);
		}
	}

	/// <summary>Centre notes carry a white dot, rim notes a small white ring.</summary>
	private static void DrawNote(Control c, Vector2 pos, float r, (Color top, Color bottom) tone, bool ring, bool strong, float alpha, float faded = 0)
	{
		if (faded > 0)
		{
			var grey = new Color(0.45f, 0.42f, 0.5f);
			tone = (tone.top.Lerp(grey, faded), tone.bottom.Lerp(grey, faded));
		}
		c.DrawCircle(pos + new Vector2(0, r * 0.08f), r, new Color(0, 0, 0, 0.35f * alpha));
		if (strong)
		{
			c.DrawCircle(pos, r * 1.12f, new Color(tone.bottom, 0.18f * alpha));
			c.DrawArc(pos, r * 1.12f, 0, Mathf.Tau, 56, new Color(tone.top, 0.75f * alpha), Math.Max(2f, r * 0.05f), true);
		}
		GradientDisc(c, pos, r, tone.top, tone.bottom, alpha);
		if (ring) c.DrawArc(pos, r * 0.2f, 0, Mathf.Tau, 28, new Color(1, 1, 1, 0.92f * alpha), Math.Max(1.5f, r * 0.08f), true);
		else c.DrawCircle(pos, r * 0.18f, new Color(1, 1, 1, 0.92f * alpha));
		c.DrawArc(pos, r * 0.76f, -Mathf.Pi * 0.82f, -Mathf.Pi * 0.18f, 20, new Color(1, 1, 1, 0.3f * alpha), Math.Max(1.5f, r * 0.1f), true);
		float edge = Math.Max(2f, r * 0.085f);
		c.DrawArc(pos, r - edge / 2f, 0, Mathf.Tau, 56, new Color(1, 1, 1, 0.95f * alpha), edge, true);
	}

	/// <summary>A hit note pops at the target and leaves an expanding ring (sparks too when it's a big one).</summary>
	private static void DrawHitBurst(Control c, Vector2 hit, float r, (Color top, Color bottom) tone, bool strong, float age)
	{
		if (age < 0 || age > 320) return;
		float pop = Mathf.Clamp(age / 110f, 0, 1);
		if (pop < 1) DrawNote(c, hit, r * (1f + 0.22f * Mathf.Ease(pop, 0.4f)), tone, false, false, (1f - pop) * 0.8f);
		float e = Mathf.Ease(age / 320f, 0.35f);
		c.DrawArc(hit, r * (1f + 0.55f * e), 0, Mathf.Tau, 56, new Color(tone.top, 1f - e), Math.Max(1.5f, r * 0.14f * (1f - e)), true);
		c.DrawCircle(hit, r * (1f + 0.2f * e), new Color(tone.top, 0.18f * (1f - e)));
		if (!strong) return;
		for (int k = 0; k < 8; k++)
		{
			float a = Mathf.Tau * k / 8f + Mathf.Pi / 8f;
			var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
			Diamond(c, hit + dir * r * (1.05f + 0.9f * e), r * 0.11f * (1f - e), new Color(1, 1, 1, 1f - e));
		}
	}

	private void DrawReceptor(Control c, Vector2 hit, float noteR, float bigR, float u, float beat, float now)
	{
		c.DrawLine(new Vector2(hit.X, 0), new Vector2(hit.X, c.Size.Y), new Color(1, 1, 1, 0.05f), Math.Max(1f, 2 * u));
		float pulse = 1f + 0.05f * beat;
		c.DrawCircle(hit, noteR * pulse, new Color(1, 1, 1, 0.05f + 0.05f * beat));
		const int dashes = 18;
		for (int i = 0; i < dashes; i++)
		{
			float a0 = Mathf.Tau * i / dashes;
			c.DrawArc(hit, bigR, a0, a0 + Mathf.Tau / dashes * 0.5f, 4, new Color(1, 1, 1, 0.18f), Math.Max(1f, 1.5f * u), true);
		}
		c.DrawArc(hit, noteR * pulse, 0, Mathf.Tau, 64, new Color(1, 1, 1, 0.5f + 0.3f * beat), Math.Max(1.5f, 2.5f * u), true);

		int lastKey = -1;
		for (int k = 0; k < Keys.Count; k++)
			if (lastKey < 0 || Keys[k].PressedAt > Keys[lastKey].PressedAt) lastKey = k;
		float g = lastKey >= 0 ? KeyGlow(lastKey, now) : 0;
		if (g <= 0) return;
		var tone = Keys[lastKey].DrumType == DrumTypeGroup.Outside ? KatTone.top : DonTone.top;
		c.DrawCircle(hit, noteR, new Color(tone, 0.2f * g));
		c.DrawArc(hit, noteR * (1f + 0.12f * (1f - g)), 0, Mathf.Tau, 64, new Color(tone, g), Math.Max(1.5f, 3.5f * u), true);
	}

	private static Vector2[] Capsule(float x0, float x1, float y, float r, int capSegments = 16)
	{
		var pts = new List<Vector2>();
		for (int i = 0; i <= capSegments; i++) { float a = -Mathf.Pi / 2f + Mathf.Pi * i / capSegments; pts.Add(new Vector2(x1 + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r)); }
		for (int i = 0; i <= capSegments; i++) { float a = Mathf.Pi / 2f + Mathf.Pi * i / capSegments; pts.Add(new Vector2(x0 + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r)); }
		return pts.ToArray();
	}

	/// <summary>A drum roll: a glassy capsule with a disc head and the ticks still to hit.</summary>
	private static void DrawRoll(Control c, TaikoObject o, float x, float endX, float y, float alpha, float r, float now, float speed, float hitX)
	{
		var (top, bottom) = RollTone;
		float start = Math.Max(x, hitX);
		float end = Math.Max(start + 1, endX);
		float body = r * 0.74f;
		var shape = Capsule(start, end, y, body);
		c.DrawColoredPolygon(shape, new Color(bottom, 0.3f * alpha));
		var outline = new Vector2[shape.Length + 1];
		shape.CopyTo(outline, 0);
		outline[^1] = shape[0];
		c.DrawPolyline(outline, new Color(top, 0.95f * alpha), Math.Max(2f, r * 0.08f), true);
		c.DrawLine(new Vector2(start, y), new Vector2(end, y), new Color(top, 0.25f * alpha), Math.Max(1.5f, r * 0.05f), true);
		foreach (var t in o.Ticks)
		{
			if (t.Judged) continue;
			float tx = hitX + (float)(t.Time - now) * speed;
			if (tx > start + r * 0.5f && tx <= end + 1) Diamond(c, new Vector2(tx, y), r * 0.15f, new Color(1, 1, 1, 0.9f * alpha));
		}
		DrawNote(c, new Vector2(start, y), r, RollTone, false, o.Strong, alpha);
	}

	private static void Sparkle(Control c, Vector2 at, float s, Color col)
	{
		var pts = new Vector2[8];
		for (int i = 0; i < 8; i++)
		{
			float a = -Mathf.Pi / 2f + Mathf.Pi * i / 4f;
			pts[i] = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? s : s * 0.3f);
		}
		c.DrawColoredPolygon(pts, col);
	}

	/// <summary>Round drum in two halves: outer ring = rim, inner disc = centre.</summary>
	private void DrawDrumPad(Control c, float drumW, Vector2 size, float u, float now)
	{
		GradientRect(c, new Rect2(0, 0, drumW, size.Y), new Color(0.065f, 0.05f, 0.1f, 0.97f), new Color(0.03f, 0.02f, 0.05f, 0.97f));
		c.DrawLine(new Vector2(drumW, 0), new Vector2(drumW, size.Y), new Color(Accent, 0.4f), Math.Max(1f, 2 * u));
		float radius = Math.Min(drumW, size.Y) * 0.4f;
		var centre = new Vector2(drumW / 2f, size.Y / 2f);
		float gap = 2.5f * u, band = radius * 0.24f, inset = 3 * u;
		for (int half = 0; half < 2; half++)
		{
			bool right = half == 1;
			float rimGlow = KeyGlow(right ? 3 : 0, now), padGlow = KeyGlow(right ? 2 : 1, now);
			float r = radius * (1f - 0.05f * Math.Max(rimGlow, padGlow));
			var at = centre + new Vector2(right ? gap : -gap, 0);
			float from = right ? -Mathf.Pi / 2f : Mathf.Pi / 2f, to = from + Mathf.Pi;

			if (rimGlow > 0) GlowHalf(c, at, r + 10 * u * rimGlow, from, to, KatTone.top, 0.35f * rimGlow);
			c.DrawArc(at, r - band / 2f, from, to, 40, RimIdle.Lerp(KatTone.top, rimGlow), band, true);

			float padR = r - band - inset;
			if (padGlow > 0) GlowHalf(c, at, padR + 8 * u * padGlow, from, to, DonTone.top, 0.35f * padGlow);
			var pts = new Vector2[34];
			pts[0] = at;
			for (int i = 0; i <= 32; i++)
			{
				float a = from + Mathf.Pi * i / 32f;
				pts[i + 1] = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * padR;
			}
			c.DrawColoredPolygon(pts, PadIdle.Lerp(DonTone.top, padGlow));
			c.DrawArc(at, padR * 0.7f, from + 0.35f, to - 0.35f, 20, new Color(1, 1, 1, 0.06f + 0.1f * padGlow), Math.Max(1f, 1.5f * u), true);
		}
	}

	private static void GlowHalf(Control c, Vector2 at, float r, float from, float to, Color tone, float alpha)
	{
		for (int k = 0; k < 4; k++)
		{
			var pts = new Vector2[34];
			pts[0] = at;
			float rr = r * (1f - 0.06f * k);
			for (int i = 0; i <= 32; i++)
			{
				float a = from + Mathf.Pi * i / 32f;
				pts[i + 1] = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
			}
			c.DrawColoredPolygon(pts, new Color(tone, alpha * 0.3f));
		}
	}

	private void DrawLegacyDrum(Control c, LegacySkin skin, SkinTexture barLeft, float drumW, Vector2 size, float now)
	{
		float scale = Math.Min(drumW / barLeft.Size.X, size.Y / barLeft.Size.Y);
		var dsize = barLeft.Size * scale;
		var origin = new Vector2((drumW - dsize.X) / 2f, (size.Y - dsize.Y) / 2f);
		c.DrawRect(new Rect2(0, 0, drumW, size.Y), Colors.Black);
		c.DrawTextureRect(barLeft.Texture, new Rect2(origin, dsize), false);
		var drumCentre = origin + dsize / 2f;
		var inner = skin.GetTexture("taiko-drum-inner");
		var outer = skin.GetTexture("taiko-drum-outer");
		for (int k = 0; k < Keys.Count; k++)
		{
			float a = 1f - Mathf.Clamp((now - Keys[k].PressedAt) / 150f, 0, 1);
			if (a <= 0) continue;
			bool right = k >= 2;
			var tex = Keys[k].DrumType == DrumTypeGroup.Inside ? inner : outer;
			if (tex == null) continue;
			var half = tex.Size * scale;
			var rect = new Rect2(new Vector2(right ? drumCentre.X : drumCentre.X - half.X, drumCentre.Y - half.Y / 2f), half);
			if (right) { rect.Position = new Vector2(rect.End.X, rect.Position.Y); rect.Size = new Vector2(-half.X, half.Y); }
			c.DrawTextureRect(tex.Texture, rect, false, new Color(1, 1, 1, a));
		}
	}

	private static void DrawLegacyNote(Control c, LegacySkin skin, Vector2 pos, bool strong, float alpha, float px, Color tint)
	{
		var circle = (strong ? skin.GetTexture("taikobigcircle") : null) ?? skin.GetTexture("taikohitcircle");
		float s = strong && skin.GetTexture("taikobigcircle") == null ? px / 0.65f : px;
		DrawTex(c, circle, pos, s, new Color(tint, alpha));
		var overlayFrames = strong ? skin.GetAnimation("taikobigcircleoverlay", true) : skin.GetAnimation("taikohitcircleoverlay", true);
		if (strong && overlayFrames.Count == 0) overlayFrames = skin.GetAnimation("taikohitcircleoverlay", true);
		if (overlayFrames.Count > 0) DrawTex(c, overlayFrames[0], pos, s, new Color(1, 1, 1, alpha));
	}

	private static void DrawLegacyRoll(Control c, LegacySkin skin, TaikoObject o, float x, float endX, float y, float alpha, float px, float now, float speed, float hitX)
	{
		var middle = skin.GetTexture("taiko-roll-middle");
		var end = skin.GetTexture("taiko-roll-end");
		var colour = new Color(RollColour, alpha);
		float k = o.Strong ? 1f / 0.65f : 1f;
		float h = middle.Size.Y * px * k;
		c.DrawTextureRect(middle.Texture, new Rect2(x, y - h / 2f, Math.Max(0, endX - x), h), false, colour);
		if (end != null)
		{
			var es = end.Size * px * k;
			c.DrawTextureRect(end.Texture, new Rect2(endX, y - es.Y / 2f, es.X, es.Y), false, colour);
		}
		var tickTex = skin.GetTexture("sliderscorepoint");
		foreach (var t in o.Ticks)
		{
			if (t.Judged) continue;
			float tx = hitX + (float)(t.Time - now) * speed;
			if (tx < x || tx > endX + 1) continue;
			if (tickTex != null) DrawTex(c, tickTex, new Vector2(tx, y), px, new Color(1, 1, 1, alpha));
			else c.DrawCircle(new Vector2(tx, y), Math.Max(3f, h * 0.08f), new Color(1, 1, 1, alpha));
		}
		DrawLegacyNote(c, skin, new Vector2(x, y), o.Strong, alpha, px, RollColour);
	}

	private static void DrawSwell(Control c, LegacySkin skin, TaikoObject o, Vector2 at, float alpha, float px, float r, float now)
	{
		var warning = skin?.GetTexture("spinner-warning");
		if (warning == null)
		{
			DrawQluteSwell(c, o, at, alpha, r, now);
			return;
		}
		DrawTex(c, warning, at, px, new Color(1, 1, 1, alpha));
		if (now < o.StartTime) return;
		float progress = o.RequiredHits == 0 ? 1 : (float)o.SwellHits / o.RequiredHits;
		var spinner = skin.GetTexture("spinner-circle");
		if (spinner != null) DrawTex(c, spinner, at, px * (0.5f + 0.5f * progress), new Color(1, 1, 1, alpha * 0.8f));
		var font = c.GetThemeDefaultFont();
		int fs = (int)Math.Max(14, r * 0.8f);
		string text = Math.Max(0, o.RequiredHits - o.SwellHits).ToString();
		c.DrawString(font, at + new Vector2(r * 1.4f, fs * 0.35f), text, HorizontalAlignment.Left, -1, fs, new Color(1, 1, 1, alpha));
	}

	/// <summary>A swell: a violet disc that fills a ring around itself as it's drummed, with the hits left in the middle.</summary>
	private static void DrawQluteSwell(Control c, TaikoObject o, Vector2 at, float alpha, float r, float now)
	{
		bool active = now >= o.StartTime;
		float bump = 0;
		if (active && double.IsFinite(o.LastPressHandled))
		{
			float since = now - (float)o.LastPressHandled;
			if (since >= 0 && since < 120) bump = 1f - since / 120f;
		}
		float rr = r * (1f + 0.1f * bump);
		DrawNote(c, at, rr, SwellTone, false, false, alpha);
		if (!active)
		{
			c.DrawCircle(at, r * 0.2f, new Color(SwellTone.bottom, alpha));
			Sparkle(c, at, r * 0.48f, new Color(1, 1, 1, alpha));
			return;
		}
		float progress = o.RequiredHits == 0 ? 1 : Mathf.Clamp((float)o.SwellHits / o.RequiredHits, 0, 1);
		float ringR = r * 1.38f, width = Math.Max(3f, r * 0.13f);
		c.DrawArc(at, ringR, 0, Mathf.Tau, 64, new Color(1, 1, 1, 0.12f * alpha), width, true);
		if (progress > 0)
			c.DrawArc(at, ringR, -Mathf.Pi / 2f, -Mathf.Pi / 2f + Mathf.Tau * progress, 64, new Color(SwellTone.top, alpha), width, true);
		if (bump > 0) c.DrawCircle(at, rr, new Color(1, 1, 1, 0.25f * bump * alpha));

		c.DrawCircle(at, r * 0.55f, new Color(0.07f, 0.05f, 0.11f, 0.85f * alpha));
		var font = c.GetThemeDefaultFont();
		int fs = (int)Math.Max(14, r * 0.62f);
		string text = Math.Max(0, o.RequiredHits - o.SwellHits).ToString();
		var ts = font.GetStringSize(text, HorizontalAlignment.Left, -1, fs);
		float baseline = at.Y + (font.GetAscent(fs) - font.GetDescent(fs)) / 2f;
		c.DrawString(font, new Vector2(at.X - ts.X / 2f, baseline), text, HorizontalAlignment.Left, -1, fs, new Color(1, 1, 1, alpha));
	}

	private void IncreaseDanceIndex()
	{
		if (DanceIndex + 1 < dance.Count) DanceIndex++;
	}
	private Tween DancePrepare { get; set; }
	private void Transitioning(bool value)
	{
		if (value)
		{
			DancePrepare?.Kill();
			DancePrepare = GetTree().CreateTween();
			DancePrepare.TweenProperty(GetTree().CurrentScene, "modulate", new Color(1f, 1f, 1f, 0.6f), BeatmapBackground.bpm)
				.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
			DancePrepare.TweenCallback(Callable.From(() => BeatmapBackground.FlashEnable = true));
			DancePrepare.TweenProperty(GetTree().CurrentScene, "modulate", new Color(1f, 1f, 1f, 1f), 0.5)
				.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
			DancePrepare.Play();
		}
		else BeatmapBackground.FlashEnable = value;
	}
	private bool erroredout = false;
	public void Hittext(Texture2D Image)
	{
		// An osu! skin's taiko-hit300/100/0 are drawn by the field instead.
		if (LSkin?.GetTexture("taiko-hit300") != null || LSkin?.GetAnimation("taiko-hit300", true).Count > 0) return;
		hittext.Modulate = new Color(1f, 1f, 1f, 1f);
		hittext.Position = new Vector2(hittextoldpos.X, hittextoldpos.Y - 13);
		if (hittext.Texture != Image)
			hittext.Texture = Image;
		if (hittextani != null && hittextani.IsRunning()) hittextani.Stop();
		hittextani = hittext.CreateTween();
		hittextani.Parallel().TweenProperty(hittext, "modulate", new Color(0f, 0f, 0f, 0f), 0.5).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		hittextani.Parallel().TweenProperty(hittext, "position", hittextoldpos, 0.5).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		hittextani.Play();
	}
	private Tween ComboTween { get; set; }

	private void ComboAnimation()
	{
		if (ComboCounter == null) return;
		ComboCounter.Scale = new Vector2(1.0f, 1.2f);
		ComboTween?.Kill();
		ComboTween = CreateTween();
		ComboTween.TweenProperty(ComboCounter, "scale", new Vector2(1f, 1f), 0.5f)
			.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		ComboTween.Play();
	}
}
