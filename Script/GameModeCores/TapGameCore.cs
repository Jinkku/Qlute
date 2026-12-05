using Godot;
using Qlute.Rules;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Tap! - Qlute's osu! mode. Hit objects, hit windows, slider ticks/repeats/tails, spinners, stacking and
/// hit order follow osu! (lazer) with classic slider judging (one judgement per slider from how much of it was hit);
/// see <see cref="OsuRuleset"/>. Draws with the selected osu! skin's elements when it is one.
/// </summary>
public partial class TapGameCore : Control
{
	public static readonly Vector2 FieldSize = OsuRuleset.PlayfieldSize;
	private static readonly Vector2 SpinnerCenter = OsuRuleset.SpinnerCentre;

	private string oldtitle = "";
	private SettingsOperator SettingsOperator { get; set; }
	public static ApiOperator ApiOperator { get; set; }
	public static int score { get; set; }
	public static List<DanceCounter> dance { get; set; }
	public static bool Dead { get; set; }
	public static int seed = 0;

	public List<TapObject> Objects = new List<TapObject>();
	private readonly List<Color> ComboColours = new List<Color>();
	/// <summary>Beatmap colours are picked by ComboIndexWithOffsets, skin colours by ComboIndex (as osu! does).</summary>
	private bool BeatmapColours;
	private LegacyBeatmap Map;
	private OsuRuleset.Difficulty Diff;
	private static LegacySkin LSkin => Skin.Element?.Legacy;

	public float Radius => Diff?.Radius ?? 36f;
	private double Preempt => Diff?.Preempt ?? 600;
	private double FadeIn => Diff?.FadeIn ?? 400;

	// Runtime
	private TapPlayfield Field { get; set; }
	private TextureRect Beatmap_Background { get; set; }
	private Timer WaitClock { get; set; }
	private Control HUD { get; set; }
	private Label ComboCounter { get; set; }
	private Control SpectatorPanel { get; set; }
	private Node PauseMenu { get; set; }
	private bool HideHUD { get; set; }
	private bool songstarted = false;
	private bool Finished { get; set; }
	private bool erroredout = false;
	private bool Auto { get; set; }
	/// <summary>Watching a replay: inputs come from the recording (<see cref="PlayInputs"/>), not the mouse / keys.</summary>
	private bool Watching { get; set; }
	/// <summary>A live play: inputs and judge ticks go into the replay.</summary>
	private bool Recording => !SettingsOperator.SpectatorMode && !Auto;
	private float _lastTickTime = float.MinValue;
	private Vector2 _lastTickPos = new(float.NaN, float.NaN);
	/// <summary>
	/// How often the cursor is sampled for drawing replays while it moves (ms). ~30 a second keeps an hour of Tap! well under
	/// 1 MB; playback curves through the samples. Judging never reads these (judge ticks and presses carry exact positions).
	/// </summary>
	private const float CursorSampleMs = 33f;
	private int BadCombo { get; set; }
	private int FirstActive { get; set; }
	private double LastEndTime { get; set; }
	private float speedold = 1f;
	// pp v3 / competitive score state (see Game.PerformanceCalculator).
	private long comboPortion;
	/// <summary>Combo counted in objects only (no slider ticks), so the score's combo part can't pass its maximum.</summary>
	private int scoreCombo;
	private double scoreMult = 1.0;
	private double maxPpMods;
	private double CurrentPerformance(bool final) => final
		? Game.PerformanceCalculator.Performance(maxPpMods, SettingsOperator.Gameplaycfg.NoteCount,
			SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad)
		: Game.PerformanceCalculator.LivePerformance(maxPpMods, SettingsOperator.Gameplaycfg.NoteCount,
			SettingsOperator.Gameplaycfg.Max, SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad);
	private float audioOffset { get; set; } = 0;
	private float gametime { get; set; }
	private readonly SongClock Clock = new SongClock();
	private long startedtime { get; set; } = 0;
	private int scoreint { get; set; }
	private Tween scoretween { get; set; }
	private Tween MainScreenAnimation { get; set; }
	private Tween HurtAnimation { get; set; }
	private Tween ComboTween { get; set; }
	private Tween HUDTween { get; set; }
	private int DanceIndex { get; set; }
	private float dim { get; set; }
	private bool BreakTime { get; set; } = true;
	private Break Break { get; set; }
	private Tween BreakBGTween { get; set; }
	private static readonly Game.ScoreCalculator ScoreCalc = new Game.ScoreCalculator();

	// Input: [0],[1] = keyboard keys, [2],[3] = left/right mouse buttons. Key 1 / left mouse = osu! LeftButton, key 2 / right mouse = RightButton.
	private readonly bool[] Pressed = new bool[4];
	private readonly string[] KeyCodes = new string[2];
	private bool ActionDown(int action) => Auto ? action == 0 && AutoHeld : Pressed[action] || Pressed[action + 2];
	private bool Held => ActionDown(0) || ActionDown(1);
	/// <summary>Which actions were down last frame (slider tracking's "other key released" check).</summary>
	private readonly bool[] PrevActions = new bool[2];
	private Vector2 CursorPos { get; set; } // osu units
	private bool AutoHeld { get; set; }
	private float AutoSpinAngle;

	// Visual state
	private Vector2 FieldOffset;
	private float FieldScale = 1f;
	private readonly List<(Vector2 pos, OsuResult result, float time)> Popups = new();
	private RunningUnstableRate HitOffsets;
	private readonly List<(Vector2 pos, float time)> CursorTrail = new();
	private float CursorPressedAt = float.MinValue;

	private string Bank => SettingsOperator.Gameplaycfg.SampleSet == SampleSet.Type[1] ? "soft"
		: SettingsOperator.Gameplaycfg.SampleSet == SampleSet.Type[2] ? "drum" : "normal";

	/// <summary>osu! plays hitnormal plus each addition (whistle / finish / clap) of the object's hit sound.</summary>
	private void PlayHitSound(LegacyHitSound sound)
	{
		var skin = Skin.Element;
		Sample.PlaySample(skin.SoundPath($"{Bank}-hitnormal.wav"));
		if ((sound & LegacyHitSound.Whistle) != 0) Sample.PlaySample(skin.SoundPath($"{Bank}-hitwhistle.wav"));
		if ((sound & LegacyHitSound.Finish) != 0) Sample.PlaySample(skin.SoundPath($"{Bank}-hitfinish.wav"));
		if ((sound & LegacyHitSound.Clap) != 0) Sample.PlaySample(skin.SoundPath($"{Bank}-hitclap.wav"));
	}

	private Color ColourOf(TapObject o)
	{
		int i = BeatmapColours ? o.ComboIndexWithOffsets : o.ComboIndex;
		return ComboColours[((i % ComboColours.Count) + ComboColours.Count) % ComboColours.Count];
	}

	// ───────────────────────────── Beatmap ─────────────────────────────

	public void ReloadBeatmap(string filepath)
	{
		Objects.Clear();
		ComboColours.Clear();
		var lines = ChartPreload.TakeLines(filepath); // read by the loading screen's worker when it could
		BeatmapLegend beatmap = SettingsOperator.Beatmaps[SettingsOperator.SessionConfig.SongID];
		dance = beatmap.Dance;

		Map = LegacyBeatmap.Parse(lines);
		Diff = OsuRuleset.BuildDifficulty(Map);
		Objects = OsuRuleset.Build(Map, Diff);
		UnstableRate.SetWindows(((float)-Diff.Great, (float)Diff.Great), ((float)-Diff.Ok, (float)Diff.Ok), ((float)-Diff.Meh, (float)Diff.Meh));

		BeatmapColours = Map.ComboColours.Count > 0;
		if (BeatmapColours) ComboColours.AddRange(Map.ComboColours);
		else if (LSkin != null && LSkin.ComboColours.Count > 0) ComboColours.AddRange(LSkin.ComboColours);
		else if (LSkin != null)
			ComboColours.AddRange(new[] { Color.Color8(255, 192, 0), Color.Color8(0, 202, 0), Color.Color8(18, 124, 255), Color.Color8(242, 24, 57) });
		else
			ComboColours.AddRange(new[] { new Color("#ff7eac"), new Color("#62c8ff"), new Color("#ffc95e"), new Color("#b48cff") });

		LastEndTime = Objects.Count > 0 ? Objects.Max(o => o.EndTime) : 0;
		SettingsOperator.Gameplaycfg.NoteCount = Objects.Count;
		comboPortion = 0;
		scoreCombo = 0;
		scoreMult = ModsOperator.ScoreMultiplierExact(ModsOperator.Mods);
		// Tap!'s own pp: this chart's stars at the play's speed, with the pp mod factors.
		string alias = ModsOperator.AliasOf(ModsOperator.Mods);
		maxPpMods = Game.HitObjectPerformance.MaxPerformance(Game.HitObjectPerformance.FromTap(Objects, Diff),
			Game.PerformanceCalculator.GetRate(alias, AudioPlayer.Instance.PitchScale), alias);
		SettingsOperator.Gameplaycfg.maxpp = maxPpMods;
		GD.Print($"[Tap!] Loaded {Objects.Count} objects (CS {Map.CircleSize}, AR {Map.ApproachRate}, OD {Map.OverallDifficulty}, v{Map.FormatVersion})");
	}

	// ───────────────────────────── Lifecycle ─────────────────────────────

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
		Gameplay.seed = seed;
		SettingsOperator = GetNode<SettingsOperator>("/root/SettingsOperator");
		SpectatorPanel = GD.Load<PackedScene>("res://Panels/Overlays/SpectatorSettings.tscn").Instantiate().GetNode<Control>(".");
		ApiOperator = GetNode<ApiOperator>("/root/ApiOperator");
		Beatmap_Background = GetNode<TextureRect>("./Beatmap_Background");
		WaitClock = GetNode<Timer>("Wait");
		AudioPlayer.Instance.Stop();
		ClipContents = true;
		HUD = GetNode<Control>("HUD");
		HideHUD = Check.CheckBoolValue(SettingsOperator.GetSetting("hidehud").ToString());
		HUD.Visible = !HideHUD;
		if (HUD.HasNode("Combo")) ComboCounter = HUD.GetNode<Label>("Combo");

		Dead = false;
		Gameplay.Dead = false;
		BeatmapBackground.FlashEnable = false;
		HealthBar.Reset();

		Field = new TapPlayfield { Core = this, Name = "TapPlayfield" };
		AddChild(Field);
		MoveChild(Field, Beatmap_Background.GetIndex() + 1);
		BeatmapVisuals.Attach(this, Beatmap_Background);

		KeyCodes[0] = SettingsOperator.GetSetting("TapKey0")?.ToString() ?? "Z";
		KeyCodes[1] = SettingsOperator.GetSetting("TapKey1")?.ToString() ?? "X";

		HitOffsets.Reset();
		if (SettingsOperator.SessionConfig.BeatmapURL != null) ReloadBeatmap(SettingsOperator.SessionConfig.BeatmapURL.ToString());
		WarmSkin();
		if (Objects.Count > 0) CursorPos = Objects[0].StackedPosition;

		Auto = ModsOperator.Mods["auto"];
		if (Auto)
		{
			Replay.ResetReplay();
			SettingsOperator.SpectatorMode = true; // Auto never saves a replay or submits a score
			AddChild(SpectatorPanel);
		}
		else if (SettingsOperator.SpectatorMode)
		{
			Watching = true;
			AddChild(SpectatorPanel);
		}
		else Replay.ResetReplay();
		Cursor.CursorVisible = !HasSkinCursor || Watching;
		audioOffset = !SettingsOperator.SpectatorMode ? SettingsOperator.AudioOffset * 0.001f : 0f;
		if (LanNetwork.InMatch) LanNetwork.Instance.SpecSendChart(BuildSpecChart());
	}

	/// <summary>The chart as LAN spectators draw it: object kind, times and a few points along each slider.</summary>
	private LanSpecChart BuildSpecChart()
	{
		const int SliderSamples = 12;
		var pts = new List<float>();
		var starts = new int[Objects.Count];
		for (int i = 0; i < Objects.Count; i++)
		{
			var o = Objects[i];
			starts[i] = pts.Count / 2;
			if (o.Type == TapObjectType.Slider && o.Path.Distance > 0)
			{
				for (int k = 0; k <= SliderSamples; k++)
				{
					var p = o.StackedPosition + o.Path.PositionAt((double)k / SliderSamples);
					pts.Add(p.X); pts.Add(p.Y);
				}
			}
			else
			{
				var p = o.Type == TapObjectType.Spinner ? SpinnerCenter : o.StackedPosition;
				pts.Add(p.X); pts.Add(p.Y);
			}
		}
		return new LanSpecChart
		{
			Mode = 3,
			Height = 384,
			Preempt = (float)Preempt,
			Radius = Radius,
			Times = Objects.Select(o => (int)o.StartTime).ToArray(),
			Ends = Objects.Select(o => o.Type == TapObjectType.Circle ? (int)o.StartTime : (int)o.EndTime).ToArray(),
			Lanes = Objects.Select(o => (byte)((int)o.Type | (Math.Clamp(o.SpanCount, 1, 63) << 2))).ToArray(), // type + repeats
			PtStart = starts,
			Pts = pts.ToArray(),
		};
	}

	public override void _Notification(int what)
	{
		// Keys released while the pause menu was open never reach _Input
		if (what != NotificationUnpaused || Watching) return;
		if (Recording && Pressed.Any(p => p)) Replay.AddInput(gametime, Replay.ReleaseAll);
		Array.Fill(Pressed, false);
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
		SettingsOperator.SpectatorMode = false;
		AudioPlayer.Instance.PitchScale = speedold;
	}

	private void StartPlay()
	{
		BreakOver();
		songstarted = true;
		AudioPlayer.Instance.Play();
	}

	public float GetRemainingTime(float delta = 0f)
	{
		double songTime = Clock.Update(AudioPlayer.Instance, delta);
		SettingsOperator.Gameplaycfg.Time = -WaitClock.TimeLeft + songTime;
		SettingsOperator.Gameplaycfg.Time -= startedtime;
		SettingsOperator.Gameplaycfg.Time += audioOffset;
		return (float)SettingsOperator.Gameplaycfg.Time;
	}

	// ───────────────────────────── Input ─────────────────────────────

	public override void _Input(InputEvent @event)
	{
		if (Auto || Watching || Dead || Finished) return;
		int slot = -1;
		bool down = false;
		if (@event is InputEventKey key && !key.Echo)
		{
			var code = key.Keycode.ToString();
			if (code == KeyCodes[0]) slot = 0;
			else if (code == KeyCodes[1]) slot = 1;
			down = key.Pressed;
		}
		else if (@event is InputEventMouseButton mb)
		{
			if (mb.ButtonIndex == MouseButton.Left) slot = 2;
			else if (mb.ButtonIndex == MouseButton.Right) slot = 3;
			down = mb.Pressed;
		}
		if (slot < 0) return;
		int action = slot % 2;
		bool actionWasDown = ActionDown(action);
		bool wasDown = Pressed[slot];
		Pressed[slot] = down;
		if (wasDown != down && LanNetwork.InMatch) LanNetwork.Instance.SpecKey(slot, down, gametime);
		if (wasDown == down) return;
		// An action already held by its other source doesn't press again (osu!'s SimultaneousBindingMode.Unique).
		if (down && !actionWasDown)
		{
			if (Field != null) CursorPos = FromScreen(MouseLocal);
			CursorPressedAt = gametime;
			float now = GetRemainingTime(0f) / 0.001f;
			if (Recording) Replay.AddInput(now, slot, CursorPos);
			OnPress(now, action);
		}
		else if (Recording) Replay.AddInput(GetRemainingTime(0f) / 0.001f, down ? slot : Replay.ReleaseBase + slot, CursorPos);
	}

	/// <summary>
	/// Replays: plays every recorded input that is due, in the play's order. Key downs / ups at their exact times and cursor
	/// positions, and the judging frames at their times: the same order and numbers as the play, so the same judgements.
	/// </summary>
	private void PlayInputs(double now)
	{
		var cache = Replay.ReplayCache;
		ReplayLegend last = null;
		while (ReplayINT < cache.Count && cache[ReplayINT].T <= now)
		{
			var e = cache[ReplayINT++];
			if (e.HasPos)
			{
				if (last != null || _replayCursorFrom != null) _replayCursorBefore = last ?? _replayCursorFrom;
				last = e;
			}
			if (e.NoteTap == Replay.CursorSample) continue; // drawing only: that frame judged nothing
			if (e.NoteTap == Replay.Tick)
			{
				CursorPos = new Vector2(e.X, e.Y);
				JudgeTick(e.T);
			}
			else if (e.NoteTap == Replay.ReleaseAll) Array.Fill(Pressed, false);
			else
			{
				bool down = e.NoteTap < Replay.ReleaseBase;
				int slot = down ? e.NoteTap : e.NoteTap - Replay.ReleaseBase;
				if (slot < 0 || slot >= Pressed.Length) continue;
				int action = slot % 2;
				bool actionWasDown = ActionDown(action);
				Pressed[slot] = down;
				if (down && !actionWasDown)
				{
					CursorPos = new Vector2(e.X, e.Y);
					CursorPressedAt = e.T;
					OnPress(e.T, action);
				}
			}
		}
		// Between recorded positions the cursor glides on a curve through its neighbours (Catmull-Rom), so ~30 samples a
		// second still look smooth. Drawing only: judging always sets it from the recording first.
		var prev = last ?? _replayCursorFrom;
		if (last != null) _replayCursorFrom = last;
		ReplayLegend next = null, after = null;
		for (int i = ReplayINT; i < cache.Count && after == null; i++)
			if (cache[i].HasPos) { if (next == null) next = cache[i]; else after = cache[i]; }
		if (prev != null && next != null && next.T > prev.T)
		{
			float t = Mathf.Clamp((float)((now - prev.T) / (next.T - prev.T)), 0f, 1f);
			Vector2 p1 = new(prev.X, prev.Y), p2 = new(next.X, next.Y);
			Vector2 p0 = _replayCursorBefore is { } b ? new(b.X, b.Y) : p1, p3 = after != null ? new(after.X, after.Y) : p2;
			CursorPos = p1.CubicInterpolate(p2, p0, p3, t);
		}
		else if (prev != null) CursorPos = new Vector2(prev.X, prev.Y);
	}
	private ReplayLegend _replayCursorFrom, _replayCursorBefore;
	/// <summary>Next replay input to play.</summary>
	private int ReplayINT;

	/// <summary>A press goes to the first hovered circle / slider head that can still be hit (DrawableHitCircle.HitReceptor).</summary>
	private void OnPress(double now, int action)
	{
		for (int i = FirstActive; i < Objects.Count; i++)
		{
			var o = Objects[i];
			if (o.StartTime - Preempt > now) break;
			if (o.Type == TapObjectType.Spinner) continue;
			bool done = o.Type == TapObjectType.Circle ? o.Judged : o.Head.Judged;
			if (done) continue;
			if (CursorPos.DistanceTo(o.StackedPosition) > Radius) continue;
			TryHit(o, now, action);
			return;
		}
	}

	private static bool CanBlock(TapObject o) => o.Type != TapObjectType.Spinner;
	private static bool HeadJudged(TapObject o) => o.Type == TapObjectType.Circle ? o.Judged : o.Head.Judged;

	/// <summary>DrawableHitCircle.CheckForResult(userTriggered) with osu!'s StartTimeOrderedHitPolicy.</summary>
	private void TryHit(TapObject o, double now, int action)
	{
		double offset = now - o.StartTime;
		var result = OsuRuleset.ResultFor(Diff, offset);

		// Notelock: an earlier circle that isn't judged yet blocks this one until its own time has come.
		bool blocked = false;
		for (int i = FirstActive; i < Objects.Count && Objects[i] != o; i++)
		{
			var e = Objects[i];
			if (e.StartTime >= o.StartTime) break;
			if (CanBlock(e) && !HeadJudged(e) && now < e.StartTime) { blocked = true; break; }
		}
		if (blocked || result == null)
		{
			o.ShakeAt = (float)now;
			return;
		}

		if (o.Type == TapObjectType.Circle) JudgeObject(o, result.Value, offset, o.StackedPosition, now, true);
		else HitHead(o, result.Value, offset, now, action);

		// Everything earlier that could have been hit is missed now.
		for (int i = FirstActive; i < Objects.Count && Objects[i] != o; i++)
		{
			var e = Objects[i];
			if (e.StartTime >= o.StartTime) break;
			if (!CanBlock(e) || HeadJudged(e)) continue;
			if (e.Type == TapObjectType.Circle) JudgeObject(e, OsuResult.Miss, 0, e.StackedPosition, now, false);
			else MissHead(e, now);
		}
	}

	// ───────────────────────────── Judgement ─────────────────────────────

	/// <summary>A full judgement (circle, slider, spinner): one of Qlute's four counters.</summary>
	private void JudgeObject(TapObject o, OsuResult result, double offset, Vector2 popupPos, double now, bool countOffset)
	{
		o.Judged = true;
		o.Result = result;
		o.JudgedAt = now;
		if (LanNetwork.InMatch) LanNetwork.Instance.SpecJudge(o.Index, OsuRuleset.ToQlute(result), (float)now);
		switch (result)
		{
			case OsuResult.Great:
				SettingsOperator.Gameplaycfg.Max++;
				AddCombo(Game.PerformanceCalculator.WPerfect);
				HealthBar.Heal((5 * (SettingsOperator.Gameplaycfg.Combo / 100)) + 1);
				break;
			case OsuResult.Ok:
				SettingsOperator.Gameplaycfg.Great++;
				AddCombo(Game.PerformanceCalculator.WGreat);
				HealthBar.Heal((3 * (SettingsOperator.Gameplaycfg.Combo / 300)) + 1);
				break;
			case OsuResult.Meh:
				SettingsOperator.Gameplaycfg.Meh++;
				AddCombo(Game.PerformanceCalculator.WMeh);
				HealthBar.Heal((1 * (SettingsOperator.Gameplaycfg.Combo / 500)) + 1);
				break;
			default:
				SettingsOperator.Gameplaycfg.Bad++;
				BadCombo++;
				HealthBar.Damage(5 * BadCombo);
				ComboBreak();
				break;
		}
		Popups.Add((popupPos, result, (float)now));
		if (result != OsuResult.Miss)
		{
			BadCombo = 0;
			if (o.Type == TapObjectType.Circle) PlayHitSound(o.Sound);
			if (countOffset) AddOffset(offset, result);
		}
	}

	private void AddOffset(double offset, OsuResult result)
	{
		SettingsOperator.Addms((float)offset, OsuRuleset.ToQlute(result));
		HitOffsets.Add((float)offset);
		SettingsOperator.Gameplaycfg.ms = HitOffsets.Value;
	}

	private void AddCombo(int weight)
	{
		SettingsOperator.Gameplaycfg.Combo++;
		scoreCombo++;
		comboPortion += Game.PerformanceCalculator.ComboWeight(weight, scoreCombo);
		ComboAnimation();
	}

	/// <summary>Slider head / tick / repeat: combo only (osu! classic slider scoring).</summary>
	private void TickCombo()
	{
		SettingsOperator.Gameplaycfg.Combo++;
		BadCombo = 0;
		ComboAnimation();
	}

	private void HitHead(TapObject o, OsuResult result, double offset, double now, int action)
	{
		var head = o.Head;
		head.Judged = true;
		head.Hit = result != OsuResult.Miss;
		head.JudgedAt = now;
		o.HeadAction = action;
		if (head.Hit)
		{
			TickCombo();
			PlayHitSound(o.NodeSounds.Count > 0 ? o.NodeSounds[0] : o.Sound);
			AddOffset(offset, result);
			PostProcessHeadJudgement(o, now);
		}
		else HeadMissed(o);
	}

	private void MissHead(TapObject o, double now)
	{
		o.Head.Judged = true;
		o.Head.Hit = false;
		o.Head.JudgedAt = now;
		HeadMissed(o);
	}

	private void HeadMissed(TapObject o)
	{
		HealthBar.Damage(3);
		ComboBreak();
	}

	private bool InFollowArea(TapObject o, double now, bool expanded)
	{
		float radius = Radius * (expanded ? OsuRuleset.FollowArea : 1f);
		return CursorPos.DistanceSquaredTo(o.BallAt(now)) <= radius * radius;
	}

	/// <summary>SliderInputManager.PostProcessHeadJudgement: a late head hit settles the ticks it skipped.</summary>
	private void PostProcessHeadJudgement(TapObject o, double now)
	{
		if (!o.Head.Hit || !InFollowArea(o, now, true)) return;
		float radius = Radius * OsuRuleset.FollowArea;
		bool allInRange = true;
		foreach (var n in o.Nested)
		{
			if (n.Judged) continue;
			if (n.Time > now) break;
			if ((o.BallAt(n.Time) - CursorPos).LengthSquared() > radius * radius) { allInRange = false; break; }
		}
		foreach (var n in o.Nested)
		{
			if (n.Judged) continue;
			if (n.Time > now) break;
			NestedResult(o, n, allInRange, now);
		}
		UpdateTracking(o, now, allInRange || InFollowArea(o, now, false));
	}

	/// <summary>SliderInputManager.updateTracking.</summary>
	private void UpdateTracking(TapObject o, double now, bool validPosition)
	{
		int? headAction = o.Head.Judged && o.HeadAction >= 0 ? o.HeadAction : null;
		if (headAction == null) o.AcceptAnyKeyAfter = null;
		if (headAction != null && o.AcceptAnyKeyAfter == null && !PrevActions[1 - headAction.Value])
			o.AcceptAnyKeyAfter = now;

		bool validAction = false;
		for (int a = 0; a < 2; a++)
		{
			if (!ActionDown(a)) continue;
			if (headAction.HasValue && (!o.AcceptAnyKeyAfter.HasValue || now <= o.AcceptAnyKeyAfter.Value))
				validAction |= a == headAction.Value;
			else validAction = true;
		}
		o.Tracking = (!o.Judged || now <= o.EndTime) && validPosition && validAction;
	}

	private void NestedResult(TapObject o, TapNested n, bool hit, double now)
	{
		n.Judged = true;
		n.Hit = hit;
		n.JudgedAt = now;
		if (n.Kind == TapNestedKind.Tail)
		{
			// Classic tail: no combo either way, but it counts towards the slider's judgement.
			if (hit) PlayHitSound(o.NodeSounds.Count > 0 ? o.NodeSounds[^1] : o.Sound);
			return;
		}
		if (hit)
		{
			TickCombo();
			if (n.Kind == TapNestedKind.Tick) Sample.PlaySample(Skin.Element.SoundPath($"{Bank}-slidertick.wav"));
			else if (n.Kind == TapNestedKind.Repeat) PlayHitSound(o.NodeSounds.Count > n.SpanIndex + 1 ? o.NodeSounds[n.SpanIndex + 1] : o.Sound);
		}
		else
		{
			HealthBar.Damage(2);
			ComboBreak();
		}
	}

	private void ComboBreak()
	{
		if (SettingsOperator.Gameplaycfg.Combo > 50) Sample.PlaySample(Skin.Element.SoundPath("combobreak.wav"));
		SettingsOperator.Gameplaycfg.Combo = 0;
		scoreCombo = 0;
		ComboAnimation();
		if (Gameplay.MissFlash)
		{
			if (HurtAnimation != null && HurtAnimation.IsRunning()) HurtAnimation.Stop();
			if (GetTree().CurrentScene is CanvasItem canvasScene) canvasScene.Modulate = new Color(1f, 0.5f, 0.5f, 1f);
			HurtAnimation = CreateTween();
			HurtAnimation.TweenProperty(GetTree().CurrentScene, "modulate", new Color(1f, 1f, 1f, 1f), 0.5f)
				.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		}
	}

	public static float ReloadAccuracy(int max, int great, int meh, int bad) => Gameplay.ReloadAccuracy(max, great, meh, bad);

	// ───────────────────────────── Game tick ─────────────────────────────

	private void UpdateAuto(double now)
	{
		AutoHeld = false;
		int next = -1;
		for (int i = FirstActive; i < Objects.Count; i++)
		{
			var o = Objects[i];
			if (o.StartTime > now) { next = i; break; }
			// Keep holding a slider until it's judged: a long frame can jump past its end before the tail is checked.
			if (o.Type != TapObjectType.Circle && !o.Judged && (o.EndTime >= now || o.Type == TapObjectType.Slider))
			{
				AutoHeld = true;
				if (o.Type == TapObjectType.Slider) CursorPos = o.BallAt(now);
				else
				{
					AutoSpinAngle = (float)(now * 0.0503); // 8 turns a second
					CursorPos = SpinnerCenter + new Vector2(Mathf.Cos(AutoSpinAngle), Mathf.Sin(AutoSpinAngle)) * 60f;
				}
				return;
			}
		}
		if (next < 0) return;
		var target = Objects[next];
		var prev = next > 0 ? Objects[next - 1] : null;
		Vector2 from = prev == null ? target.StackedPosition : prev.Type == TapObjectType.Spinner ? CursorPos : prev.StackedEndPosition;
		double start = prev?.EndTime ?? (target.StartTime - 1000);
		double span = Math.Max(1, target.StartTime - start);
		float t = Mathf.Clamp((float)((now - start) / span), 0, 1);
		t = 1f - (1f - t) * (1f - t); // ease out
		Vector2 to = target.Type == TapObjectType.Spinner ? SpinnerCenter + new Vector2(60, 0) : target.StackedPosition;
		CursorPos = from.Lerp(to, t);
	}

	private void GameTick(double delta)
	{
		double now = gametime;
		if (Watching)
		{
			PlayInputs(now);
			VisualTick(now);
			return;
		}

		if (Auto) UpdateAuto(now);
		else if (Field != null) CursorPos = FromScreen(MouseLocal);
		if (LanNetwork.InMatch) LanNetwork.Instance.SpecCursor((float)now, CursorPos);

		VisualTick(now);
		if (!Recording)
		{
			JudgeTick(now, delta);
			return;
		}
		// Replays keep the frames that changed the judging exactly, and the cursor's path ~30 times a second for drawing.
		int before = JudgeStamp(now);
		JudgeTick(now, delta);
		bool judged = JudgeStamp(now) != before;
		if (judged || (CursorPos != _lastTickPos && now - _lastTickTime >= CursorSampleMs))
		{
			Replay.AddInput((float)now, judged ? Replay.Tick : Replay.CursorSample, CursorPos);
			_lastTickTime = (float)now;
			_lastTickPos = CursorPos;
		}
	}

	/// <summary>
	/// Everything the judging changes on its own with time. A frame that leaves it the same can be left out of a replay:
	/// playing it back without that frame ends up in the same place.
	/// </summary>
	private int JudgeStamp(double now)
	{
		var h = new HashCode();
		h.Add(FirstActive);
		h.Add(PrevActions[0]);
		h.Add(PrevActions[1]);
		h.Add(SettingsOperator.Gameplaycfg.Combo);
		for (int i = FirstActive; i < Objects.Count; i++)
		{
			var o = Objects[i];
			if (o.StartTime - Preempt > now) break;
			h.Add(o.Judged);
			h.Add(o.Tracking);
			h.Add(o.AcceptAnyKeyAfter);
			h.Add(o.SpinLastAngle);
			h.Add(o.CompletedSpins);
			h.Add(o.SpinCompletedAt);
			if (o.Spin != null) h.Add(o.Spin.TotalRotation);
			foreach (var n in o.Nested) h.Add(n.Judged);
		}
		return h.ToHashCode();
	}

	/// <summary>Breaks and judgement popups going away (drawing only).</summary>
	private void VisualTick(double now)
	{
		// Break detection (long gap before the next object)
		if (!BreakTime && songstarted)
		{
			int n = FirstActive;
			while (n < Objects.Count && Objects[n].Judged) n++;
			bool busy = false;
			for (int i = FirstActive; i < Objects.Count && i <= n; i++)
				if (Objects[i].StartTime <= now && !Objects[i].Judged) { busy = true; break; }
			if (n < Objects.Count && !busy && Objects[n].StartTime - Preempt - now >= 4500)
				BreakNow((int)(Objects[n].StartTime - Preempt));
		}
		Popups.RemoveAll(p => now - p.time > 1000);
	}

	/// <summary>One frame of judging at <paramref name="now"/>, with the cursor at <see cref="CursorPos"/>.</summary>
	private void JudgeTick(double now, double delta = 0)
	{
		float rate = Math.Abs(AudioPlayer.Instance.PitchScale);
		for (int i = FirstActive; i < Objects.Count; i++)
		{
			var o = Objects[i];
			if (o.StartTime - Preempt > now) break;
			if (o.Judged) continue;

			switch (o.Type)
			{
				case TapObjectType.Circle:
					if (Auto && now >= o.StartTime) JudgeObject(o, OsuResult.Great, now - o.StartTime, o.StackedPosition, now, true);
					else if (now - o.StartTime > Diff.Meh) JudgeObject(o, OsuResult.Miss, 0, o.StackedPosition, now, false);
					break;

				case TapObjectType.Slider:
					TickSlider(o, now);
					break;

				case TapObjectType.Spinner:
					TickSpinner(o, now, (float)delta, rate);
					break;
			}
		}

		while (FirstActive < Objects.Count && Objects[FirstActive].Judged && now - Objects[FirstActive].JudgedAt > 300)
			FirstActive++;

		PrevActions[0] = ActionDown(0);
		PrevActions[1] = ActionDown(1);
	}

	private void TickSlider(TapObject o, double now)
	{
		var head = o.Head;
		if (!head.Judged)
		{
			if (Auto && now >= o.StartTime) HitHead(o, OsuResult.Great, now - o.StartTime, now, 0);
			else if (now - o.StartTime > Diff.Meh) MissHead(o, now);
		}

		UpdateTracking(o, now, InFollowArea(o, now, o.Tracking));

		// SliderInputManager.TryJudgeNestedObject, in order.
		for (int k = 1; k < o.Nested.Count; k++)
		{
			var n = o.Nested[k];
			if (n.Judged) continue;
			double offset = now - n.Time;
			if (n.Kind == TapNestedKind.Tail)
			{
				if (offset < OsuRuleset.TailLeniency) break;
				// The tail only goes after every tick / repeat before it.
				if (k > 1 && !o.Nested[k - 1].Judged) break;
			}
			else if (offset < 0) break;
			if (!head.Judged) break;
			if (o.Tracking) NestedResult(o, n, true, now);
			else if (offset >= 0) NestedResult(o, n, false, now);
			else break;
		}

		// DrawableSlider.CheckForResult with classic slider behaviour.
		if (o.Tail.Judged && now >= o.EndTime)
		{
			int total = o.Nested.Count, hit = o.Nested.Count(x => x.Hit);
			OsuResult result = hit == total ? OsuResult.Great
				: hit == 0 ? OsuResult.Miss
				: (double)hit / total >= 0.5 ? OsuResult.Ok : OsuResult.Meh;
			o.Tracking = false;
			JudgeObject(o, result, 0, o.StackedEndPosition, now, false);
		}
	}

	private void TickSpinner(TapObject o, double now, float delta, float rate)
	{
		if (now < o.StartTime) return;
		bool spinnable = now >= o.StartTime && now < o.EndTime;
		var screenCentre = ToScreen(SpinnerCenter);
		float delta180;
		if (Auto)
		{
			delta180 = Math.Min(179f, delta * 2880f * rate); // 480 rpm
			o.Tracking = spinnable;
			if (o.Tracking) o.Spin.ReportDelta(delta180);
		}
		else
		{
			var v = ToScreen(CursorPos) - screenCentre;
			float thisAngle = -Mathf.RadToDeg(Mathf.Atan2(v.X, v.Y));
			delta180 = float.IsNaN(o.SpinLastAngle) ? 0 : thisAngle - o.SpinLastAngle;
			if (delta180 > 180) delta180 -= 360;
			if (delta180 < -180) delta180 += 360;
			o.SpinLastAngle = thisAngle;
			o.Tracking = spinnable && Held;
			if (o.Tracking) o.Spin.ReportDelta(delta180 * rate);
		}

		if (o.SpinProgress >= 1) o.SpinCompletedAt ??= now;

		// One spinner tick per full spin; spins past the requirement (+2) are bonus.
		int spins = (int)(o.Spin.TotalRotation / 360);
		while (o.CompletedSpins < spins)
		{
			o.CompletedSpins++;
			if (o.CompletedSpins > o.SpinsRequiredForBonus)
				Sample.PlaySample(Skin.Element.SoundPath("spinnerbonus.wav"));
		}

		if (now >= o.EndTime)
		{
			float p = o.SpinProgress;
			var result = p >= 1 ? OsuResult.Great : p > 0.9f ? OsuResult.Ok : p > 0.75f ? OsuResult.Meh : OsuResult.Miss;
			o.Tracking = false;
			if (result != OsuResult.Miss) PlayHitSound(o.Sound);
			JudgeObject(o, result, 0, SpinnerCenter, now, false);
		}
	}

	// ───────────────────────────── Per-frame ─────────────────────────────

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
		Gameplay.score = score;
		if ((scoretween == null || !scoretween.IsRunning()) & scoreint != score)
		{
			scoretween?.Kill();
			scoretween = CreateTween();
			scoretween.TweenProperty(this, "scoreint", score, 0.3f);
			scoretween.Play();
		}
		SettingsOperator.Gameplaycfg.Score = scoreint;
		// An osu! skin's cursor is drawn on the playfield while playing; the normal one is back for the results / fail menu.
		Cursor.CursorVisible = !HasSkinCursor || Watching || Finished || Dead;

		try
		{
			gametime = GetRemainingTime((float)delta) / 0.001f;

			if (HealthBar.Health == 0 && !Dead && !ModsOperator.Mods["no-fail"] && !LanNetwork.InMatch) // LAN matches are no-fail
			{
				Dead = true;
				Gameplay.Dead = true;
				FailAnimation();
			}

			if (songstarted && !Finished && !Dead && gametime > LastEndTime + 1000 && Objects.All(o => o.Judged))
			{
				Finished = true;
				SettingsOperator.Gameplaycfg.pp = CurrentPerformance(true);
				score = ScoreCalc.ProcessScore(SettingsOperator.Gameplaycfg.NoteCount, SettingsOperator.Gameplaycfg.Max,
					SettingsOperator.Gameplaycfg.Great, SettingsOperator.Gameplaycfg.Meh, SettingsOperator.Gameplaycfg.Bad, comboPortion, scoreMult);
				Gameplay.score = score; // the replay's "#Score"
				Replay.SaveReplay();
				ApiOperator.SS();
				if (!SettingsOperator.Marathon)
				{
					AddChild(GD.Load<PackedScene>("res://Panels/Screens/EndScreen.tscn").Instantiate());
				}
				else
				{
					MarathonRun.SongFinished(this, score); // next song, or the end of the run
				}
			}

			if (SettingsOperator.Gameplaycfg.Combo > SettingsOperator.Gameplaycfg.MaxCombo)
				SettingsOperator.Gameplaycfg.MaxCombo = SettingsOperator.Gameplaycfg.Combo;

			if (!BreakTime) Beatmap_Background.SelfModulate = new Color(dim, dim, dim);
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
				BeatmapBackground.FlashEnable = true;
				SettingsOperator.toppaneltoggle(true);
				AudioPlayer.Instance.PitchScale = speedold;
				GetNode<SceneTransition>("/root/Transition").Switch(LanNetwork.Instance.ReturnScene);
			}
			else if (Input.IsActionJustPressed("pausemenu") || FocusPause.Take(Dead))
			{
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

			if (!Dead) GameTick(delta);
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

	private Vector2 ToScreen(Vector2 p) => FieldOffset + p * FieldScale;
	/// <summary>Dev self-test (ModeSelfTest's bot): stands in for the mouse, in playfield pixels.</summary>
	public static Vector2? TestMouse;
	private Vector2 MouseLocal => TestMouse ?? Field.GetLocalMousePosition();
	/// <summary>osu! units → playfield pixels (for the self-test bot).</summary>
	public Vector2 OsuToField(Vector2 p) => ToScreen(p);
	private Vector2 FromScreen(Vector2 s) => (s - FieldOffset) / FieldScale;

	private void UpdateFieldTransform(Vector2 size)
	{
		FieldScale = Math.Min(size.X / 640f, size.Y / 480f);
		FieldOffset = new Vector2((size.X - FieldSize.X * FieldScale) / 2f, (size.Y - FieldSize.Y * FieldScale) / 2f + 8f * FieldScale);
	}

	private bool HasSkinCursor => LSkin?.GetTexture("cursor") != null;

	// ── Skin elements: looked up (and loaded from disk) before the map starts, not the first time they show up ──
	private static readonly string[] TapSkinElements =
	{
		"hitcircle", "hitcircleoverlay", "sliderstartcircle", "sliderstartcircleoverlay", "sliderendcircle",
		"sliderendcircleoverlay", "approachcircle", "followpoint", "sliderscorepoint", "reversearrow", "sliderb-nd",
		"cursor", "cursortrail", "cursormiddle", "spinner-background", "spinner-metre", "spinner-circle", "spinner-glow",
		"spinner-bottom", "spinner-top", "spinner-middle2", "spinner-middle", "spinner-approachcircle", "spinner-spin",
		"spinner-clear",
	};
	private static readonly string[] JudgementNames = { "hit300", "hit100", "hit50", "hit0" };
	private LegacySkin _warmSkin;
	private SkinTexture[] _skinDigits;
	private List<SkinTexture> _sliderBallFrames, _followCircleFrames;
	private readonly List<SkinTexture>[] _judgementFrames = new List<SkinTexture>[4];

	/// <summary>Loads every skin image Tap! can draw now, so none is read from disk and decoded in the middle of a song.</summary>
	private void WarmSkin()
	{
		var skin = LSkin;
		_warmSkin = skin;
		if (skin == null) return;
		foreach (var name in TapSkinElements) skin.GetTexture(name);
		_skinDigits = new SkinTexture[10];
		for (int d = 0; d < 10; d++) _skinDigits[d] = skin.GetTexture($"{skin.HitCirclePrefix}-{d}");
		_sliderBallFrames = skin.GetAnimation("sliderb", true, "");
		_followCircleFrames = skin.GetAnimation("sliderfollowcircle", true);
		for (int i = 0; i < JudgementNames.Length; i++) _judgementFrames[i] = skin.GetAnimation(JudgementNames[i], true);
	}

	/// <summary>The current skin, warmed up (again, if it was changed since).</summary>
	private LegacySkin WarmedSkin()
	{
		var skin = LSkin;
		if (skin != _warmSkin) WarmSkin();
		return skin;
	}

	/// <summary>Draws a skin texture centred on <paramref name="centre"/>; <paramref name="pxPerUnit"/> = screen px per SD pixel.</summary>
	private static void DrawTex(Control c, SkinTexture t, Vector2 centre, float pxPerUnit, Color mod, float rotation = 0f)
	{
		if (t == null || mod.A <= 0.001f) return;
		var size = t.Size * pxPerUnit;
		if (rotation == 0f)
		{
			c.DrawTextureRect(t.Texture, new Rect2(centre - size / 2f, size), false, mod);
			return;
		}
		c.DrawSetTransform(centre, rotation, Vector2.One);
		c.DrawTextureRect(t.Texture, new Rect2(-size / 2f, size), false, mod);
		c.DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
	}

	public void DrawField(Control c)
	{
		UpdateFieldTransform(c.Size);
		float now = gametime;
		float r = Radius * FieldScale;
		var font = ThemeDB.FallbackFont;
		var skin = WarmedSkin();
		SweepSliderBodies(now);

		// Visible range, drawn back-to-front so earlier objects sit on top
		int last = FirstActive;
		while (last < Objects.Count && Objects[last].StartTime - Preempt <= now) last++;
		if (skin == null || skin.GetTexture("followpoint") == null) DrawFollowPoints(c, now, last);
		for (int i = last - 1; i >= FirstActive; i--)
		{
			var o = Objects[i];
			float fadeOut = FadeOutMs(o);
			if (o.Judged && now - o.JudgedAt > fadeOut) continue;
			float alpha = Mathf.Clamp((float)((now - (o.StartTime - Preempt)) / FadeIn), 0f, 1f);
			var col = ColourOf(o);

			switch (o.Type)
			{
				case TapObjectType.Spinner:
					if (o.Judged) alpha *= 1f - Mathf.Clamp((float)((now - o.JudgedAt) / fadeOut), 0f, 1f);
					if (skin != null && (skin.GetTexture("spinner-background") != null || skin.GetTexture("spinner-top") != null))
						DrawLegacySpinner(c, o, now, alpha, skin);
					else DrawSpinner(c, o, now, alpha, font);
					break;

				case TapObjectType.Slider:
				{
					float bodyAlpha = alpha;
					if (o.Judged) bodyAlpha *= 1f - Mathf.Clamp((float)((now - o.JudgedAt) / fadeOut), 0f, 1f);
					DrawSliderBody(c, o, now, bodyAlpha, r, col);
					DrawSliderNested(c, o, now, bodyAlpha, r, col, skin);
					DrawCircleObject(c, o, o.Head.Judged, o.Head.Hit, o.Head.JudgedAt, now, alpha, r, col, font, skin, true);
					if (now >= o.StartTime && !o.Judged) DrawSliderBall(c, o, now, r, col, skin);
					break;
				}

				default:
					DrawCircleObject(c, o, o.Judged, o.Result != OsuResult.Miss, o.JudgedAt, now, alpha, r, col, font, skin, false);
					break;
			}
		}

		// Approach circles go above every object (osu! proxies them to the top layer).
		for (int i = FirstActive; i < last; i++)
		{
			var o = Objects[i];
			if (o.Type == TapObjectType.Spinner || now >= o.StartTime || HeadJudged(o)) continue;
			float alpha = Mathf.Clamp((float)((now - (o.StartTime - Preempt)) / Math.Min(FadeIn * 2, Preempt)), 0f, 1f);
			float scale = 1f + 3f * Mathf.Clamp((float)((o.StartTime - now) / Preempt), 0f, 1f);
			var col = ColourOf(o);
			var pos = ToScreen(o.StackedPosition);
			var tex = skin?.GetTexture("approachcircle");
			if (tex != null) DrawTex(c, tex, pos, FieldScale * Diff.Scale * scale, new Color(col, alpha));
			else
			{
				// A coloured ring with a soft glow, brightening as it closes in.
				float close = 1f - Mathf.Clamp((scale - 1f) / 3f, 0f, 1f);
				var ring = Top(col);
				float w = Math.Max(2f, r * 0.085f);
				c.DrawArc(pos, r * scale, 0, Mathf.Tau, 72, new Color(ring, alpha * (0.12f + 0.18f * close)), w * 3.2f, true);
				c.DrawArc(pos, r * scale, 0, Mathf.Tau, 72, new Color(ring.Lerp(Colors.White, 0.35f * close), alpha), w, true);
			}
		}

		DrawPopups(c, now, r, skin);
		DrawCursor(c, now, skin);
	}

	private void DrawPopups(Control c, float now, float r, LegacySkin skin)
	{
		foreach (var (pos, result, time) in Popups)
		{
			float age = now - time;
			var sp = ToScreen(pos);
			if (skin != null)
			{
				var frames = _judgementFrames[result switch { OsuResult.Great => 0, OsuResult.Ok => 1, OsuResult.Meh => 2, _ => 3 }];
				var tex = skin.FrameAt(frames, age, false);
				if (tex != null)
				{
					// Legacy judgement animations: hits pop in and settle, misses drop in from big.
					float life = result == OsuResult.Miss ? 500f : 600f;
					if (age > life + 200) continue;
					float a = age < 100 ? age / 100f : Mathf.Clamp(1f - (age - life) / 200f, 0f, 1f);
					float s = result == OsuResult.Miss
						? Mathf.Lerp(1.6f, 1f, Mathf.Clamp(age / 100f, 0, 1))
						: age < 100 ? Mathf.Lerp(0.6f, 1.1f, age / 100f) : Mathf.Lerp(1.1f, 1f, Mathf.Clamp((age - 100) / 300f, 0, 1));
					float drop = result == OsuResult.Miss ? Mathf.Clamp(age / life, 0, 1) * 20f * FieldScale : 0;
					DrawTex(c, tex, sp + new Vector2(0, drop), FieldScale * 0.625f * s, new Color(1, 1, 1, a));
					continue;
				}
			}
			if (age > 700) continue;
			var qtex = result switch
			{
				OsuResult.Great => Skin.Element.JudgePerfect,
				OsuResult.Ok => Skin.Element.JudgeGreat,
				OsuResult.Meh => Skin.Element.JudgeMeh,
				_ => Skin.Element.JudgeMiss,
			};
			if (qtex == null) continue;
			float t = Mathf.Clamp(age / 700f, 0f, 1f);
			float h = r * 0.45f;
			float w = h * qtex.GetWidth() / Math.Max(1, qtex.GetHeight());
			var p = sp + new Vector2(0, -r * 0.2f - t * r * 0.4f);
			c.DrawTextureRect(qtex, new Rect2(p - new Vector2(w, h) / 2f, new Vector2(w, h)), false, new Color(1, 1, 1, 1f - t * t));
		}
	}

	private void DrawCursor(Control c, float now, LegacySkin skin)
	{
		var cursor = skin?.GetTexture("cursor");
		var cp = ToScreen(CursorPos);
		if (Finished || Dead) return;
		if (cursor == null)
		{
			if (Auto || Watching)
			{
				// Replay / Auto cursor: a short fading trail, a soft glow and a ring that tightens while a key is down.
				if (CursorTrail.Count == 0 || CursorTrail[^1].pos.DistanceTo(cp) > 2f) CursorTrail.Add((cp, now));
				CursorTrail.RemoveAll(t => now - t.time > 120 || t.time > now);
				float cr = 11f * FieldScale;
				foreach (var (tp, tt) in CursorTrail)
				{
					float a = Mathf.Clamp(1f - (now - tt) / 120f, 0, 1);
					c.DrawCircle(tp, cr * 0.45f * a, new Color(Accent, 0.45f * a));
				}
				float press = Held ? Mathf.Clamp((now - CursorPressedAt) / 80f, 0, 1) : 0;
				c.DrawCircle(cp, cr * 1.6f, new Color(Accent, 0.18f));
				c.DrawCircle(cp, cr * 0.42f, Colors.White);
				c.DrawArc(cp, cr * (1f - 0.18f * press), 0, Mathf.Tau, 32, Colors.White, Math.Max(2f, 2.5f * FieldScale), true);
			}
			return;
		}
		// osu! cursor: SD pixels are 1024x768 screen pixels.
		float px = c.Size.Y / 768f;
		var trail = skin.GetTexture("cursortrail");
		if (trail != null)
		{
			if (CursorTrail.Count == 0 || CursorTrail[^1].pos.DistanceTo(cp) > 2f) CursorTrail.Add((cp, now));
			CursorTrail.RemoveAll(t => now - t.time > 150 || t.time > now);
			foreach (var (pos, time) in CursorTrail)
				DrawTex(c, trail, pos, px, new Color(1, 1, 1, Mathf.Clamp(1f - (now - time) / 150f, 0, 1) * 0.6f));
		}
		bool down = Held;
		float expand = skin.CursorExpand && down ? Mathf.Lerp(1f, 1.2f, Mathf.Clamp((now - CursorPressedAt) / 100f, 0, 1)) : 1f;
		float rot = skin.CursorRotate ? (float)(Time.GetTicksMsec() % 10000 / 10000.0 * Mathf.Tau) : 0f;
		var at = skin.CursorCentre ? cp : cp + cursor.Size * px * expand / 2f;
		DrawTex(c, cursor, at, px * expand, Colors.White, rot);
		var middle = skin.GetTexture("cursormiddle");
		if (middle != null) DrawTex(c, middle, skin.CursorCentre ? cp : cp + middle.Size * px / 2f, px, Colors.White);
	}

	/// <summary>Hit circle or slider head (+ number), with osu!'s legacy hit animation (scale to 1.4 and fade over 240 ms).</summary>
	private void DrawCircleObject(Control c, TapObject o, bool judged, bool hit, double judgedAt, float now, float alpha, float r, Color col, Font font, LegacySkin skin, bool sliderHead)
	{
		float scale = 1f;
		if (judged)
		{
			float t = (float)((now - judgedAt) / (hit ? 240.0 : 100.0));
			if (t >= 1f) return;
			alpha *= 1f - t;
			if (hit) scale = 1f + 0.4f * (1f - (1f - t) * (1f - t));
		}
		var pos = ToScreen(o.StackedPosition);
		float shake = now - o.ShakeAt < 200 ? Mathf.Sin((now - o.ShakeAt) * 0.12f) * 6f * FieldScale * (1f - (now - o.ShakeAt) / 200f) : 0f;
		pos.X += shake;

		var circle = skin == null ? null : sliderHead ? skin.GetTexture("sliderstartcircle") ?? skin.GetTexture("hitcircle") : skin.GetTexture("hitcircle");
		if (circle != null)
		{
			string overlayName = sliderHead && skin.GetTexture("sliderstartcircle") != null ? "sliderstartcircleoverlay" : "hitcircleoverlay";
			float px = FieldScale * Diff.Scale * scale;
			DrawTex(c, circle, pos, px, new Color(col, alpha));
			var overlay = skin.GetTexture(overlayName);
			if (!skin.HitCircleOverlayAboveNumber) DrawTex(c, overlay, pos, px, new Color(1, 1, 1, alpha));
			if (!judged) DrawSkinNumber(c, skin, _skinDigits, o.ComboNumber, pos, FieldScale * Diff.Scale * 0.8f, alpha);
			if (skin.HitCircleOverlayAboveNumber) DrawTex(c, overlay, pos, px, new Color(1, 1, 1, alpha));
			return;
		}

		if (judged)
		{
			float age = (float)(now - judgedAt);
			if (hit) DrawHitBurst(c, pos, r, col, age);
			else
			{
				// A miss greys out and sinks.
				float t = Mathf.Clamp(age / 100f, 0f, 1f);
				DrawQluteCircle(c, pos + new Vector2(0, r * 0.25f * t), r * (1f - 0.1f * t), col.Lerp(new Color(0.4f, 0.38f, 0.45f), 0.8f), alpha, 0, false);
			}
			return;
		}
		DrawQluteCircle(c, pos, r, col, alpha, o.ComboNumber, true);
	}

	// ───────────────────────────── Qlute look (no skin images) ─────────────────────────────

	private static Font _numberFont;
	private static Font NumberFont => _numberFont ??= GD.Load<Font>("res://Fonts/font-bold.otf") ?? ThemeDB.FallbackFont;
	private static readonly Color Accent = new("#b98cff");
	private static readonly Color Cleared = new("#8dffb8");
	private static readonly Color SpinnerTop = new("#211838"), SpinnerBottom = new("#0c0918");
	private static Color Top(Color c) => c.Lerp(Colors.White, 0.32f);
	private static Color Bottom(Color c) => c.Darkened(0.32f);

	/// <summary>A filled disc shaded from <paramref name="top"/> to <paramref name="bottom"/>.</summary>
	private static void GradientDisc(Control c, Vector2 centre, float r, Color top, Color bottom, float alpha, int segments = 48)
	{
		// Draw calls copy the arrays straight away, so the same buffers serve every disc (no garbage per frame).
		var disc = DiscScratch.TryGetValue(segments, out var cached) ? cached : DiscScratch[segments] = new Disc(segments);
		for (int i = 0; i < segments; i++)
		{
			disc.Points[i] = centre + disc.Unit[i] * r;
			var col = top.Lerp(bottom, (disc.Unit[i].Y + 1f) / 2f);
			disc.Colours[i] = new Color(col, col.A * alpha);
		}
		c.DrawPolygon(disc.Points, disc.Colours);
	}

	private sealed class Disc
	{
		public readonly Vector2[] Unit, Points;
		public readonly Color[] Colours;
		public Disc(int segments)
		{
			Unit = new Vector2[segments];
			Points = new Vector2[segments];
			Colours = new Color[segments];
			for (int i = 0; i < segments; i++) Unit[i] = Vector2.FromAngle(Mathf.Tau * i / segments);
		}
	}
	private static readonly Dictionary<int, Disc> DiscScratch = new();
	private static readonly Vector2[] QuadScratch = new Vector2[4];
	private static readonly Vector2[] ChevronScratch = new Vector2[3];

	private static void Diamond(Control c, Vector2 p, float s, Color col)
	{
		if (s < 0.5f || col.A <= 0.001f) return;
		QuadScratch[0] = p + new Vector2(0, -s);
		QuadScratch[1] = p + new Vector2(s, 0);
		QuadScratch[2] = p + new Vector2(0, s);
		QuadScratch[3] = p + new Vector2(-s, 0);
		c.DrawColoredPolygon(QuadScratch, col);
	}

	/// <summary>Text centred on a point (by its cap height), with a soft shadow.</summary>
	private static void CentredText(Control c, Font font, Vector2 centre, string text, int size, Color col)
	{
		float w = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
		float baseline = centre.Y + (font.GetAscent(size) - font.GetDescent(size)) * 0.5f - size * 0.08f;
		var at = new Vector2(centre.X - w / 2f, baseline);
		c.DrawString(font, at + new Vector2(0, Math.Max(1f, size * 0.05f)), text, HorizontalAlignment.Left, -1, size, new Color(0, 0, 0, 0.45f * col.A));
		c.DrawString(font, at, text, HorizontalAlignment.Left, -1, size, col);
	}

	/// <summary>A glossy hit circle: shadow, shaded disc, a sheen across the top, a crisp white edge and the combo number.</summary>
	private static void DrawQluteCircle(Control c, Vector2 pos, float r, Color col, float alpha, int number, bool showNumber)
	{
		if (alpha <= 0.001f) return;
		c.DrawCircle(pos + new Vector2(0, r * 0.1f), r * 1.02f, new Color(0, 0, 0, 0.3f * alpha));
		GradientDisc(c, pos, r * 0.95f, Top(col), Bottom(col), alpha);
		c.DrawArc(pos, r * 0.6f, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.14f * alpha), Math.Max(1f, r * 0.035f), true);
		c.DrawArc(pos, r * 0.74f, -Mathf.Pi * 0.83f, -Mathf.Pi * 0.17f, 24, new Color(1, 1, 1, 0.26f * alpha), Math.Max(1.5f, r * 0.1f), true);
		float edge = Math.Max(2f, r * 0.11f);
		c.DrawArc(pos, r - edge / 2f, 0, Mathf.Tau, 64, new Color(1, 1, 1, 0.96f * alpha), edge, true);
		if (showNumber) CentredText(c, NumberFont, pos, ComboText(number), Math.Max(10, (int)(r * 0.82f)), new Color(1, 1, 1, alpha));
	}

	private static readonly string[] ComboTexts = new string[1000];
	/// <summary>Combo numbers as text, made once each instead of every frame.</summary>
	private static string ComboText(int n) => (uint)n < ComboTexts.Length ? ComboTexts[n] ??= n.ToString() : n.ToString();

	/// <summary>A hit circle pops, leaves an expanding ring in its colour and a few sparks.</summary>
	private static void DrawHitBurst(Control c, Vector2 pos, float r, Color col, float age)
	{
		if (age < 0 || age > 360) return;
		float pop = Mathf.Clamp(age / 160f, 0f, 1f);
		if (pop < 1) DrawQluteCircle(c, pos, r * (1f + 0.3f * Mathf.Ease(pop, 0.4f)), col, (1f - pop) * (1f - pop), 0, false);
		float e = Mathf.Ease(age / 360f, 0.3f);
		var ring = Top(col);
		c.DrawCircle(pos, r * (1f + 0.25f * e), new Color(ring, 0.16f * (1f - e)));
		c.DrawArc(pos, r * (1.05f + 0.5f * e), 0, Mathf.Tau, 64, new Color(ring, 1f - e), Math.Max(1.5f, r * 0.12f * (1f - e)), true);
		for (int k = 0; k < 6; k++)
		{
			float a = Mathf.Tau * k / 6f + Mathf.Pi / 6f;
			var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
			Diamond(c, pos + dir * r * (1.1f + 0.8f * e), r * 0.1f * (1f - e), new Color(1, 1, 1, 1f - e));
		}
	}

	/// <summary>Dots leading from one object to the next of the same combo, travelling along as the next one approaches.</summary>
	private void DrawFollowPoints(Control c, float now, int last)
	{
		const float Spacing = 32f; // playfield units
		for (int i = Math.Max(0, FirstActive - 1); i < last - 1 && i + 1 < Objects.Count; i++)
		{
			var a = Objects[i];
			var b = Objects[i + 1];
			if (b.NewCombo || a.Type == TapObjectType.Spinner || b.Type == TapObjectType.Spinner) continue;
			Vector2 from = a.StackedEndPosition, to = b.StackedPosition;
			float dist = from.DistanceTo(to);
			if (dist < Radius * 2.6f) continue;
			var dir = (to - from) / dist;
			double t0 = a.EndTime, t1 = b.StartTime;
			var tint = Top(ColourOf(b));
			for (float d = Radius * 1.4f; d < dist - Radius * 1.4f; d += Spacing)
			{
				double at = t0 + (t1 - t0) * (d / dist);
				float fadeIn = Mathf.Clamp((float)((now - (at - Preempt)) / 280.0), 0f, 1f);
				float fadeOut = Mathf.Clamp((float)((at - now) / 160.0 + 1.0), 0f, 1f);
				float alpha = fadeIn * fadeOut * 0.7f;
				if (alpha <= 0.01f) continue;
				var p = ToScreen(from + dir * d);
				float s = Radius * FieldScale * 0.13f * (0.7f + 0.3f * fadeIn);
				var n = new Vector2(-dir.Y, dir.X);
				QuadScratch[0] = p + dir * s * 1.4f;
				QuadScratch[1] = p + n * s;
				QuadScratch[2] = p - dir * s * 0.4f;
				QuadScratch[3] = p - n * s;
				c.DrawColoredPolygon(QuadScratch, new Color(tint, alpha));
			}
		}
	}

	/// <summary>Combo number from the skin's HitCirclePrefix digits (<paramref name="digitTex"/>, 0-9), with HitCircleOverlap.</summary>
	private static void DrawSkinNumber(Control c, LegacySkin skin, SkinTexture[] digitTex, int number, Vector2 centre, float px, float alpha)
	{
		if (digitTex == null || number < 0) return;
		Span<int> digits = stackalloc int[10]; // least significant first
		int count = 0;
		do { digits[count++] = number % 10; number /= 10; } while (number > 0 && count < digits.Length);
		float width = 0;
		for (int i = 0; i < count; i++)
		{
			var t = digitTex[digits[i]];
			if (t == null) return;
			width += t.Size.X * px;
		}
		float overlap = skin.HitCircleOverlap * px;
		width -= overlap * (count - 1);
		float x = centre.X - width / 2f;
		for (int i = count - 1; i >= 0; i--)
		{
			var t = digitTex[digits[i]];
			var size = t.Size * px;
			c.DrawTextureRect(t.Texture, new Rect2(new Vector2(x, centre.Y - size.Y / 2f), size), false, new Color(1, 1, 1, alpha));
			x += size.X - overlap;
		}
	}

	private const float SliderFadeOutMs = 200f;
	private static float FadeOutMs(TapObject o) => o.Type == TapObjectType.Slider ? Math.Max(SliderFadeOutMs, 240f) : o.Type == TapObjectType.Spinner ? 150f : 240f;
	private readonly List<TapObject> ActiveBodies = new();

	/// <summary>Frees slider body nodes once their fade-out has finished.</summary>
	private void SweepSliderBodies(float now)
	{
		for (int i = ActiveBodies.Count - 1; i >= 0; i--)
		{
			var o = ActiveBodies[i];
			if (!o.Judged || now - o.JudgedAt <= FadeOutMs(o)) continue;
			if (IsInstanceValid(o.BodyGroup)) o.BodyGroup.QueueFree();
			o.BodyGroup = null;
			o.BodyMesh = null;
			o.BodyMeshMaterial = null;
			ActiveBodies.RemoveAt(i);
		}
	}

	private static Shader _bodyShader, _bodyMeshShader;
	private static Shader BodyShader => _bodyShader ??= GD.Load<Shader>("res://Shaders/SliderBody.gdshader");
	private static Shader BodyMeshShader => _bodyMeshShader ??= GD.Load<Shader>("res://Shaders/SliderBodyMesh.gdshader");
	private static readonly StringName SnakeFromParam = "snake_from", SnakeToParam = "snake_to";
	private static readonly StringName CapStartParam = "cap_start", CapEndParam = "cap_end";

	private void DrawSliderBody(Control c, TapObject o, float now, float alpha, float r, Color col)
	{
		var skin = LSkin;
		if (o.BodyGroup == null && Field?.Bodies != null)
		{
			bool legacy = skin != null;
			var mat = new ShaderMaterial { Shader = BodyShader };
			mat.SetShaderParameter("legacy", legacy);
			mat.SetShaderParameter("border_colour", legacy ? skin.SliderBorder ?? Colors.White : Colors.White);
			mat.SetShaderParameter("track_colour", legacy ? new Color(skin.SliderTrackOverride ?? col, 0.7f) : col);
			o.BodyGroup = new CanvasGroup { Material = mat };
			// The whole body is built once; snaking, moving and resizing only change uniforms and the node's transform.
			o.BodyMeshMaterial = new ShaderMaterial { Shader = BodyMeshShader };
			o.BodyMesh = new MeshInstance2D { Mesh = SliderBodyMesh.Build(o.Path, Radius, legacy), Material = o.BodyMeshMaterial };
			o.BodyGroup.AddChild(o.BodyMesh);
			Field.Bodies.AddChild(o.BodyGroup);
			Field.Bodies.MoveChild(o.BodyGroup, 0); // later sliders sit underneath earlier ones
			ActiveBodies.Add(o);
			o.BodyShownFrom = o.BodyShownTo = -1;
			o.BodyShownAlpha = -1;
		}
		if (o.BodyGroup == null) return;

		// Snaking in over the first third of the approach, snaking out behind the ball on the last span (osu! defaults).
		double snakeIn = Math.Clamp((now - (o.StartTime - Preempt)) / (Preempt / 3.0), 0, 1);
		double p0 = 0, p1 = snakeIn;
		if (now >= o.StartTime && o.Duration > 0)
		{
			double completion = Math.Clamp((now - o.StartTime) / o.Duration, 0, 1);
			int span = Math.Min((int)(completion * o.SpanCount), o.SpanCount - 1);
			if (span >= o.SpanCount - 1)
			{
				double spanProgress = completion * o.SpanCount - span;
				if (span % 2 == 1) { p0 = 0; p1 = 1 - spanProgress; }
				else { p0 = spanProgress; p1 = 1; }
			}
		}
		if (p0 != o.BodyShownFrom || p1 != o.BodyShownTo)
		{
			double distance = o.Path.Distance;
			var mat = o.BodyMeshMaterial;
			mat.SetShaderParameter(SnakeFromParam, (float)(Math.Clamp(p0, 0, 1) * distance));
			mat.SetShaderParameter(SnakeToParam, (float)(Math.Clamp(p1, 0, 1) * distance));
			mat.SetShaderParameter(CapStartParam, o.Path.PositionAt(p0));
			mat.SetShaderParameter(CapEndParam, o.Path.PositionAt(p1));
			o.BodyShownFrom = p0;
			o.BodyShownTo = p1;
		}
		var bodyPos = ToScreen(o.StackedPosition);
		var bodyScale = new Vector2(FieldScale, FieldScale);
		if (o.BodyMesh.Position != bodyPos) o.BodyMesh.Position = bodyPos;
		if (o.BodyMesh.Scale != bodyScale) o.BodyMesh.Scale = bodyScale;
		if (alpha != o.BodyShownAlpha)
		{
			o.BodyGroup.SelfModulate = new Color(1, 1, 1, alpha);
			o.BodyShownAlpha = alpha;
		}
	}

	/// <summary>Ticks, repeat arrows and the end circle.</summary>
	private void DrawSliderNested(Control c, TapObject o, float now, float alpha, float r, Color col, LegacySkin skin)
	{
		if (alpha <= 0) return;
		float px = FieldScale * Diff.Scale;

		// End circle (osu! draws one at the end of every slider)
		{
			var endCircle = skin == null ? null : skin.GetTexture("sliderendcircle") ?? skin.GetTexture("hitcircle");
			var endPos = ToScreen(o.StackedEndPosition);
			if (endCircle != null && !(o.Tail.Judged && o.Tail.Hit && now - o.Tail.JudgedAt > 240))
			{
				string overlayName = skin.GetTexture("sliderendcircle") != null ? "sliderendcircleoverlay" : "hitcircleoverlay";
				DrawTex(c, endCircle, endPos, px, new Color(col, alpha));
				DrawTex(c, skin.GetTexture(overlayName), endPos, px, new Color(1, 1, 1, alpha));
			}
			else if (skin == null && !o.Tail.Judged)
			{
				c.DrawCircle(endPos, r * 0.8f, new Color(Bottom(col), 0.35f * alpha));
				c.DrawArc(endPos, r * 0.8f, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.55f * alpha), Math.Max(1.5f, r * 0.06f), true);
			}
		}

		var tickTex = skin?.GetTexture("sliderscorepoint");
		foreach (var n in o.Nested)
		{
			if (n.Kind != TapNestedKind.Tick || n.Judged && n.Hit) continue;
			if (now < n.Time - n.Preempt) continue;
			if (n.Judged && now - n.JudgedAt > 150) continue;
			float a = alpha * Mathf.Clamp((float)((now - (n.Time - n.Preempt)) / 150.0), 0, 1);
			var p = ToScreen(o.StackedPosition + o.Path.PositionAt(n.PathProgress));
			if (tickTex != null) DrawTex(c, tickTex, p, px, new Color(1, 1, 1, a));
			else
			{
				c.DrawCircle(p, Math.Max(2.5f, r * 0.17f), new Color(Top(col), 0.5f * a));
				Diamond(c, p, Math.Max(2f, r * 0.12f), new Color(1, 1, 1, a));
			}
		}

		// Reverse arrow on the end that bounces next
		if (o.SpanCount > 1 && !o.Judged)
		{
			var pts = o.Path.CalculatedPath;
			if (pts.Count < 2) return;
			int span = now < o.StartTime ? 0 : Math.Min(o.SpanCount - 1, (int)((now - o.StartTime) / o.SpanDuration));
			if (span >= o.SpanCount - 1) return;
			bool atEnd = span % 2 == 0;
			var tipU = o.Path.PositionAt(atEnd ? 1 : 0);
			var backU = o.Path.PositionAt(atEnd ? Math.Max(0, 1 - 6 / Math.Max(1, o.Path.Distance)) : Math.Min(1, 6 / Math.Max(1, o.Path.Distance)));
			var tip = ToScreen(o.StackedPosition + tipU);
			var dir = (ToScreen(o.StackedPosition + backU) - tip).Normalized();
			var arrow = skin?.GetTexture("reversearrow");
			if (arrow != null)
			{
				float beat = (float)((now % 300) / 300.0);
				DrawTex(c, arrow, tip, px * Mathf.Lerp(1.3f, 1f, beat), new Color(1, 1, 1, alpha), dir.Angle());
				return;
			}
			// Two chevrons pointing back along the slider, nudging on the beat.
			var nrm = new Vector2(-dir.Y, dir.X);
			float nudge = (float)((now % 300) / 300.0);
			float w = Math.Max(2f, r * 0.11f);
			for (int k = 0; k < 2; k++)
			{
				var apex = tip + dir * r * (0.42f + 0.22f * k + 0.08f * (1f - nudge));
				var col2 = new Color(1, 1, 1, alpha * (k == 0 ? 1f : 0.6f));
				ChevronScratch[0] = apex - dir * r * 0.26f + nrm * r * 0.3f;
				ChevronScratch[1] = apex;
				ChevronScratch[2] = apex - dir * r * 0.26f - nrm * r * 0.3f;
				c.DrawPolyline(ChevronScratch, col2, w, true);
			}
		}
	}

	private void DrawSliderBall(Control c, TapObject o, float now, float r, Color col, LegacySkin skin)
	{
		var ballU = o.BallAt(now);
		var ball = ToScreen(ballU);
		float px = FieldScale * Diff.Scale;
		var frames = skin != null ? _sliderBallFrames : null;
		if (frames != null && frames.Count > 0)
		{
			var ahead = o.BallAt(now + 10);
			float angle = (ahead - ballU).LengthSquared() > 0.0001f ? (ahead - ballU).Angle() : 0f;
			DrawTex(c, skin.GetTexture("sliderb-nd"), ball, px, Color.Color8(5, 5, 5));
			var ballColour = skin.AllowSliderBallTint ? col : skin.SliderBall ?? Colors.White;
			DrawTex(c, skin.FrameAt(frames, now - o.StartTime), ball, px, ballColour, angle);
			if (o.Tracking)
			{
				var follow = skin.FrameAt(_followCircleFrames, now - o.StartTime);
				DrawTex(c, follow, ball, px, Colors.White);
			}
			return;
		}
		var followTex = o.Tracking ? skin?.FrameAt(_followCircleFrames, now - o.StartTime) : null;
		if (followTex != null) DrawTex(c, followTex, ball, px, Colors.White);
		else if (o.Tracking)
		{
			// The area the cursor has to stay in, breathing on the beat.
			float breathe = 1f + 0.04f * Mathf.Sin(now * 0.012f);
			float fr = r * OsuRuleset.FollowArea * breathe;
			c.DrawCircle(ball, fr, new Color(Top(col), 0.1f));
			c.DrawArc(ball, fr, 0, Mathf.Tau, 72, new Color(Top(col), 0.85f), Math.Max(2f, r * 0.07f), true);
		}
		c.DrawCircle(ball, r * 1.05f, new Color(Top(col), 0.22f));
		GradientDisc(c, ball, r * 0.78f, Colors.White, Top(col), 1f);
		c.DrawArc(ball, r * 0.78f, 0, Mathf.Tau, 56, Colors.White, Math.Max(2f, r * 0.09f), true);
		c.DrawCircle(ball, r * 0.2f, new Color(Bottom(col), 0.8f));
	}

	private void DrawSpinner(Control c, TapObject o, float now, float alpha, Font font)
	{
		if (alpha <= 0.001f) return;
		var center = ToScreen(SpinnerCenter);
		float maxR = 180f * FieldScale;
		float progress = o.SpinProgress;
		bool clear = progress >= 1f;
		float timeLeft = Mathf.Clamp((float)((o.EndTime - now) / Math.Max(1, o.Duration)), 0f, 1f);
		float spin = Mathf.DegToRad(o.Spin.TotalRotation);
		var tone = clear ? Cleared : Accent;
		float u = FieldScale;

		// Body: a dark violet disc, a faint inner rim
		c.DrawCircle(center + new Vector2(0, 6 * u), maxR * 1.02f, new Color(0, 0, 0, 0.3f * alpha));
		GradientDisc(c, center, maxR, SpinnerTop, SpinnerBottom, 0.88f * alpha, 96);
		c.DrawArc(center, maxR, 0, Mathf.Tau, 128, new Color(tone, 0.55f * alpha), Math.Max(2f, 3 * u), true);

		// Ring of dashes that turns with the player's spinning
		const int dashes = 28;
		for (int i = 0; i < dashes; i++)
		{
			float a0 = spin + Mathf.Tau * i / dashes;
			c.DrawArc(center, maxR * 0.86f, a0, a0 + Mathf.Tau / dashes * 0.45f, 4, new Color(1, 1, 1, (i % 4 == 0 ? 0.55f : 0.22f) * alpha), Math.Max(2f, 7 * u), true);
		}

		// Progress: a track and a glowing arc from the top
		float pr = maxR * 0.66f, pw = Math.Max(3f, 10 * u);
		c.DrawArc(center, pr, 0, Mathf.Tau, 96, new Color(1, 1, 1, 0.08f * alpha), pw, true);
		if (progress > 0)
		{
			float end = -Mathf.Pi / 2f + Mathf.Tau * progress;
			c.DrawArc(center, pr, -Mathf.Pi / 2f, end, 96, new Color(tone, 0.2f * alpha), pw * 2f, true);
			c.DrawArc(center, pr, -Mathf.Pi / 2f, end, 96, new Color(tone.Lerp(Colors.White, 0.25f), alpha), pw, true);
			Diamond(c, center + new Vector2(Mathf.Cos(end), Mathf.Sin(end)) * pr, pw * 0.75f, new Color(1, 1, 1, alpha));
		}

		// Time left: a ring closing in
		c.DrawArc(center, maxR * Math.Max(0.08f, timeLeft), 0, Mathf.Tau, 96, new Color(1, 1, 1, 0.5f * alpha), Math.Max(1.5f, 2.5f * u), true);

		// Centre hub turning with the spin
		GradientDisc(c, center, maxR * 0.2f, tone.Lerp(Colors.White, 0.3f), tone.Darkened(0.35f), alpha);
		for (int k = 0; k < 3; k++)
		{
			float a = spin + Mathf.Tau * k / 3f;
			Diamond(c, center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * maxR * 0.29f, 7 * u, new Color(1, 1, 1, 0.85f * alpha));
		}

		int fs = Math.Max(12, (int)(30 * u));
		string label = now < o.StartTime ? "SPIN!" : clear ? "CLEAR!" : $"{Math.Min(o.Spin.TotalRotation / 360f, o.SpinsRequired):0.0} / {o.SpinsRequired}";
		CentredText(c, NumberFont, center + new Vector2(0, maxR * 0.42f), label, fs, new Color(clear ? Cleared : Colors.White, alpha));
		int bonus = Math.Max(0, o.CompletedSpins - o.SpinsRequiredForBonus);
		if (bonus > 0) CentredText(c, NumberFont, center - new Vector2(0, maxR * 0.42f), $"+{bonus * 1000}", fs, new Color(1, 1, 1, alpha));
	}

	/// <summary>osu! skin spinners: old style (spinner-background/circle/metre) or new style (spinner-bottom/top/middle).</summary>
	private void DrawLegacySpinner(Control c, TapObject o, float now, float alpha, LegacySkin skin)
	{
		const float SpriteScale = 0.625f; // LegacySpinner.SPRITE_SCALE
		var centre = ToScreen(SpinnerCenter);
		float px = FieldScale * SpriteScale;
		float progress = o.SpinProgress;
		float rotation = Mathf.DegToRad(o.Spin.TotalRotation);
		float timeProgress = Mathf.Clamp((float)((now - o.StartTime) / Math.Max(1, o.Duration)), 0, 1);

		if (skin.GetTexture("spinner-background") != null)
		{
			DrawTex(c, skin.GetTexture("spinner-background"), centre, px, new Color(skin.SpinnerBackground ?? Color.Color8(100, 100, 100), alpha));
			var metre = skin.GetTexture("spinner-metre");
			if (metre != null)
			{
				// The metre fills up from the bottom in 10 bars.
				float bars = Mathf.Floor(progress * 10f) / 10f;
				var size = metre.Size * px;
				var texSize = metre.Texture.GetSize();
				var src = new Rect2(0, texSize.Y * (1 - bars), texSize.X, texSize.Y * bars);
				var dst = new Rect2(centre.X - size.X / 2f, centre.Y - size.Y / 2f + size.Y * (1 - bars), size.X, size.Y * bars);
				if (bars > 0) c.DrawTextureRectRegion(metre.Texture, dst, src, new Color(1, 1, 1, alpha));
			}
			DrawTex(c, skin.GetTexture("spinner-circle"), centre, px, new Color(1, 1, 1, alpha), rotation);
		}
		else
		{
			float s = px * (0.8f + 0.2f * (1f - (1f - progress) * (1f - progress)));
			var glow = skin.GetTexture("spinner-glow");
			if (glow != null) DrawTex(c, glow, centre, s, new Color(Color.Color8(3, 151, 255), alpha * progress * 0.8f));
			DrawTex(c, skin.GetTexture("spinner-bottom"), centre, s, new Color(1, 1, 1, alpha), rotation / 3f);
			DrawTex(c, skin.GetTexture("spinner-top"), centre, s, new Color(1, 1, 1, alpha), rotation);
			DrawTex(c, skin.GetTexture("spinner-middle2"), centre, s, new Color(1, 1, 1, alpha));
			var middle = new Color(1, 1 - timeProgress, 1 - timeProgress, alpha); // white to red over the spinner
			DrawTex(c, skin.GetTexture("spinner-middle"), centre, s, middle);
		}

		var approach = skin.GetTexture("spinner-approachcircle");
		if (approach != null && now >= o.StartTime)
			DrawTex(c, approach, centre, px * Mathf.Lerp(1.86f, 0.1f, timeProgress), new Color(1, 1, 1, alpha));
		if (now < o.StartTime + 400)
			DrawTex(c, skin.GetTexture("spinner-spin"), centre + new Vector2(0, 120 * FieldScale * SpriteScale * 1.6f), px, new Color(1, 1, 1, alpha));
		if (o.SpinCompletedAt is double done && now - done < 1000)
		{
			float t = (float)((now - done) / 240.0);
			float cs = t < 1 ? Mathf.Lerp(2f, 0.8f, t) : Mathf.Lerp(0.8f, 1f, Mathf.Clamp((float)((now - done - 240) / 160.0), 0, 1));
			DrawTex(c, skin.GetTexture("spinner-clear"), centre - new Vector2(0, 110 * FieldScale * SpriteScale * 1.6f), px * cs, new Color(1, 1, 1, alpha));
		}
	}

	// ───────────────────────────── Misc (mirrors the other cores) ─────────────────────────────

	private void ShowPauseMenu()
	{
		Cursor.CursorVisible = true;
		PauseMenu = GD.Load<PackedScene>("res://Panels/Screens/PauseMenu.tscn").Instantiate().GetNode<Control>(".");
		GetTree().Root.AddChild(PauseMenu);
	}

	private void FailAnimation()
	{
		var Interval = 1f;
		MainScreenAnimation?.Kill();
		MainScreenAnimation = CreateTween();
		PivotOffset = new Vector2(Size.X / 2, Size.Y / 2);
		MainScreenAnimation.TweenInterval(0.5f);
		MainScreenAnimation.Parallel().TweenProperty(this, "modulate", new Color(1f, 0.8f, 0.8f, 1f), Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "position", new Vector2(Position.X, Position.Y + 20), Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "rotation", 0.05f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(AudioPlayer.Instance, "pitch_scale", 0.01f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Parallel().TweenProperty(this, "scale", Scale * 0.7f, Interval).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		MainScreenAnimation.Connect("finished", new Callable(this, nameof(ShowPauseMenu)));
	}

	private void BreakNow(int untilMs)
	{
		BreakTime = true;
		BreakBGTween?.Kill();
		BreakBGTween = GetTree().CreateTween();
		BreakBGTween.SetTrans(Tween.TransitionType.Cubic);
		BreakBGTween.SetEase(Tween.EaseType.Out);
		BreakBGTween.TweenProperty(Beatmap_Background, "self_modulate", new Color(1f, 1f, 1f, 1f), 0.5f);
		if (IsInstanceValid(Break)) Break?.QueueFree();
		Break = GD.Load<PackedScene>("res://Panels/Screens/Break.tscn").Instantiate().GetNode<Break>(".");
		Break.MaxTick = untilMs * 0.001;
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
