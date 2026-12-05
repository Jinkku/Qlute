using Godot;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Dev-only: plays a replay through the real mania judging and prints the result, so it can be
/// compared with the server's ppv2calc.py (they must match exactly). Run headless:
///   ... --headless --path /Storage/Qlute -- --replay-test=/path/file.qrf [--replay-test-version=DiffName]
/// Prints one "[REPLAYTEST] result ..." line and quits. Use an XDG_DATA_HOME sandbox.
/// --replay-test-seeks=20000:5000,30000:60000 seeks the replay (Gameplay.SeekTo) to 5000 ms once the song passes
/// 20000 ms, then to 60000 once it passes 30000...: the result must match a run without seeks.
/// </summary>
public partial class ReplaySelfTest : Node
{
	private static readonly string[] Args = OS.GetCmdlineUserArgs();
	private static string Value(string prefix) => Args.FirstOrDefault(a => a.StartsWith(prefix))?[prefix.Length..];
	public static bool Enabled => Value("--replay-test=") != null || Value("--replay-codec-test=") != null;

	private double _t;
	private bool _started, _done;
	/// <summary>--replay-test-probes=5000,40000: print the counts once the song passes each time (to compare with seeks).</summary>
	private readonly Queue<float> _probes = new(
		(Value("--replay-test-probes=") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => float.Parse(p, CultureInfo.InvariantCulture)).OrderBy(p => p));
	private readonly Queue<(float at, float to)> _seeks = new(
		(Value("--replay-test-seeks=") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(p => p.Split(':')).Select(p => (float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture))));

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		if (Value("--replay-codec-test=") is { } dir) { GetTree().Quit(CodecTest(dir, Value("--replay-codec-out="))); SetProcess(false); }
	}

	/// <summary>
	/// --replay-codec-test=&lt;folder&gt; [--replay-codec-out=&lt;folder&gt;]: every old text replay in the folder is compressed,
	/// read back (codec + Replay.ReloadReplay) and compared input by input, bit for bit ("[CODECTEST] ok/MISMATCH").
	/// With an out folder the compressed copies are kept there (to watch them / check them against the server).
	/// </summary>
	private static int CodecTest(string dir, string outDir)
	{
		int bad = 0;
		if (outDir != null) System.IO.Directory.CreateDirectory(outDir);
		foreach (string path in System.IO.Directory.GetFiles(dir, "*.qrf").OrderBy(p => p))
		{
			byte[] raw = System.IO.File.ReadAllBytes(path);
			if (ReplayCodec.FindData(raw, out int headerEnd) >= 0) { GD.Print($"[CODECTEST] skip (already compressed) {path}"); continue; }
			Replay.ReloadReplay(path);
			var want = Replay.ReplayCache.ToList();
			bool precise = Replay.WatchMode is 1 or 3;
			string header = System.Text.Encoding.UTF8.GetString(raw, 0, headerEnd).TrimStart('\uFEFF').Replace("\r", "");
			byte[] packed = ReplayCodec.Encode(header, want, precise);
			string outPath = System.IO.Path.Combine(outDir ?? System.IO.Path.GetTempPath(), "codec-" + System.IO.Path.GetFileName(path));
			System.IO.File.WriteAllBytes(outPath, packed);
			Replay.ReloadReplay(outPath);
			var got = Replay.ReplayCache.ToList();
			string why = got.Count != want.Count ? $"count {got.Count} != {want.Count}" : null;
			for (int i = 0; why == null && i < want.Count; i++)
			{
				var (a, b) = (want[i], got[i]);
				if (a.Time != b.Time || a.NoteTap != b.NoteTap || a.HasPos != b.HasPos || Bits(a.T) != Bits(b.T) || Bits(a.X) != Bits(b.X) || Bits(a.Y) != Bits(b.Y))
					why = $"input {i}: {a.Time},{a.NoteTap},{a.T:R},{a.X:R},{a.Y:R},{a.HasPos} != {b.Time},{b.NoteTap},{b.T:R},{b.X:R},{b.Y:R},{b.HasPos}";
			}
			var h = Replay.ReadHeader(outPath);
			if (why == null && (!h.TryGetValue("BeatmapID", out var id) || id != Replay.ReadHeader(path).GetValueOrDefault("BeatmapID"))) why = "header";
			if (outDir == null) System.IO.File.Delete(outPath);
			if (why != null) bad++;
			GD.Print($"[CODECTEST] {(why == null ? "ok" : "MISMATCH " + why)} mode={Replay.WatchMode ?? 0} inputs={want.Count} {raw.Length} -> {packed.Length} bytes ({100.0 * packed.Length / raw.Length:0.0}%) {System.IO.Path.GetFileName(path)}");
		}
		GD.Print(bad == 0 ? "[CODECTEST] all ok" : $"[CODECTEST] {bad} MISMATCH");
		return bad == 0 ? 0 : 2;
	}
	private static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

	public override void _Process(double delta)
	{
		_t += delta;
		if (_t > 600) { GD.Print("[REPLAYTEST] timeout"); GetTree().Quit(1); return; }
		if (!_started && _t > 3 && SettingsOperator.Beatmaps.Count > 0) Start();
		if (_started && (int)(_t / 10) != (int)((_t - delta) / 10))
			GD.Print($"[REPLAYTEST] t={_t:0} song={SettingsOperator.Gameplaycfg.Time:0.00}/{SettingsOperator.Gameplaycfg.TimeTotalGame:0.00} playing={AudioPlayer.Instance.Playing} inst={Gameplay.Instance != null} started={Gameplay.Instance?.songstarted} paused={GetTree().Paused} scene={GetTree().CurrentScene?.Name}");
		if (_started && _seeks.Count > 0 && Gameplay.Instance is { } g && g.CanSeek && g.gametime >= _seeks.Peek().at)
		{
			var (at, to) = _seeks.Dequeue();
			g.SeekTo(to);
			GD.Print($"[REPLAYTEST] seek at {at:0} -> {to:0}: now {g.gametime:0} P{SettingsOperator.Gameplaycfg.Max} G{SettingsOperator.Gameplaycfg.Great} M{SettingsOperator.Gameplaycfg.Meh} B{SettingsOperator.Gameplaycfg.Bad} combo {SettingsOperator.Gameplaycfg.Combo}");
		}
		while (_started && _probes.Count > 0 && Gameplay.Instance is { songstarted: true } pg && pg.gametime >= _probes.Peek())
			GD.Print($"[REPLAYTEST] probe {_probes.Dequeue():0}: now {pg.gametime:0} P{SettingsOperator.Gameplaycfg.Max} G{SettingsOperator.Gameplaycfg.Great} M{SettingsOperator.Gameplaycfg.Meh} B{SettingsOperator.Gameplaycfg.Bad} combo {SettingsOperator.Gameplaycfg.Combo}");
		if (_started && !_done && Gameplay.Instance is { Finished: true })
		{
			_done = true;
			GD.Print(string.Create(CultureInfo.InvariantCulture,
				$"[REPLAYTEST] result P{SettingsOperator.Gameplaycfg.Max} G{SettingsOperator.Gameplaycfg.Great} M{SettingsOperator.Gameplaycfg.Meh} B{SettingsOperator.Gameplaycfg.Bad} pp={SettingsOperator.Gameplaycfg.pp:R}"));
			GetTree().Quit();
		}
	}

	private void Start()
	{
		_started = true;
		string path = Value("--replay-test=");
		var header = Replay.ReadHeader(path);
		int id = int.Parse(header["BeatmapID"]);
		string version = Value("--replay-test-version=");
		int index = SettingsOperator.Beatmaps.FindIndex(b => b.BeatmapID == id && (version == null || b.Version == version));
		if (index < 0) { GD.Print($"[REPLAYTEST] beatmap {id} not found"); GetTree().Quit(1); return; }
		ModsOperator.SetMods((header.TryGetValue("Mods", out var mods) ? mods : ""));
		ModsOperator.Mods["no-fail"] = true; // a fail would stop the run; compare against the server with NF
		SettingsOperator.Marathon = false;
		GetNode<SettingsOperator>("/root/SettingsOperator").SelectSongID(index);
		SettingsOperator.SessionConfig.GameMode = 0;
		Replay.ReloadReplay(path); // sets SpectatorMode
		GD.Print($"[REPLAYTEST] playing {SettingsOperator.Beatmaps[index].Title} [{SettingsOperator.Beatmaps[index].Version}]");
		GetNode<SceneTransition>("/root/Transition").Switch("res://Panels/Screens/SongLoadingScreen.tscn");
	}
}
