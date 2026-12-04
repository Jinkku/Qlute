using Godot;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Levels of song select's difficulty rows with the selected mods and speed (DT/HT re-rate the chart, NF etc. scale pp).
/// Rating a map parses its .osu, so maps other than the selected one are rated one at a time on a worker; until a
/// map's result is in, <see cref="Get"/> gives its plain level. <see cref="Stamp"/> changes whenever what the rows
/// should show changes (mods, speed, mode, or a new result), so the carousel knows to rebind them.
/// </summary>
public static class ModdedLevels
{
	private static readonly ConcurrentDictionary<(string path, int mode, string alias, double rate), int> Done = new();
	private static readonly ConcurrentQueue<(BeatmapLegend map, int mode, string alias, double rate)> Queue = new();
	private static readonly ConcurrentDictionary<(string path, int mode, string alias, double rate), byte> Queued = new();
	private static int _working;
	private static int _results;

	/// <summary>Current mod key (alias, rate, mode) plus a count of finished results.</summary>
	public static string Stamp
	{
		get
		{
			var (mode, alias, rate) = Current();
			return $"{mode}|{alias}|{rate}|{Volatile.Read(ref _results)}";
		}
	}

	private static (int mode, string alias, double rate) Current()
	{
		string alias = ModsOperator.AliasOf(ModsOperator.Mods);
		double rate = Game.PerformanceCalculator.GetRate(alias, AudioPlayer.Instance.PitchScale);
		return (SettingsOperator.GetSelectedGameMode(), alias, rate);
	}

	/// <summary>True when the selected mods change a map's level at all.</summary>
	public static bool Active
	{
		get
		{
			var (_, alias, rate) = Current();
			return rate != 1.0 || Game.PerformanceCalculator.PpMultiplier(alias) != 1.0;
		}
	}

	/// <summary>Level of beatmap <paramref name="songId"/> with the selected mods (its plain level while that is being worked out).</summary>
	public static float Get(int songId)
	{
		var b = SettingsOperator.Beatmaps[songId];
		var (mode, alias, rate) = Current();
		if (rate == 1.0 && Game.PerformanceCalculator.PpMultiplier(alias) == 1.0) return b.Levelrating;
		// the selected map: the same number as the top-left info and the loading screen
		if (songId == SettingsOperator.SessionConfig.SongID) return SettingsOperator.GetLevelWithMods();
		var key = (b.Rawurl ?? "", mode, alias, rate);
		if (Done.TryGetValue(key, out int level)) return level;
		if (Queued.TryAdd(key, 0))
		{
			Queue.Enqueue((b, mode, alias, rate));
			if (Interlocked.CompareExchange(ref _working, 1, 0) == 0) Task.Run(Work);
		}
		return b.Levelrating;
	}

	private static void Work()
	{
		while (true)
		{
			while (Queue.TryDequeue(out var job))
			{
				var key = (job.map.Rawurl ?? "", job.mode, job.alias, job.rate);
				int level;
				try { level = Game.PerformanceCalculator.LevelFromPp(SettingsOperator.MaxPpWithMods(job.map, job.mode, job.alias, job.rate, cacheChart: false)); }
				catch (Exception e) { GD.PrintErr($"[Qlute] Couldn't rate {job.map.Rawurl} with mods: {e.Message}"); level = Game.PerformanceCalculator.LevelFromPp(job.map.PpFor(job.mode)); }
				Done[key] = level;
				Queued.TryRemove(key, out _);
				Interlocked.Increment(ref _results);
			}
			Volatile.Write(ref _working, 0);
			// a job queued between the last TryDequeue and the reset would otherwise wait for the next Get
			if (Queue.IsEmpty || Interlocked.CompareExchange(ref _working, 1, 0) != 0) return;
		}
	}
}
