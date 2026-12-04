using Godot;
using System.Collections.Generic;
using System;

public partial class ModsOperator : Node
{
	public static float DTSpeedMultiplier { get; set; } = 1.25f;
	public static float HTSpeedMultiplier { get; set; } = 0.5f;
	public static void Reset()
	{
		foreach(var mod in Mods)
		{
			Mods[mod.Key] = false;
		}
		DtCustom.Speed = DtCustom.DTSpeed;
		HtCustom.Speed = HtCustom.HTSpeed;
		Refresh();
	}
	// The player's own mods while a leaderboard score (which shows / replays with its own mods) is open.
	private static (Dictionary<string, bool> mods, float dt, float ht, float pitch)? _stashed;

	/// <summary>Remembers the selected mods and speed (once: a stash that's already there is kept).</summary>
	public static void StashMods()
	{
		_stashed ??= (new Dictionary<string, bool>(Mods), DtCustom.Speed, HtCustom.Speed, AudioPlayer.Instance.PitchScale);
	}

	/// <summary>Puts back the mods and speed from <see cref="StashMods"/>, if any.</summary>
	public static void RestoreStashedMods()
	{
		if (_stashed is not { } s) return;
		_stashed = null;
		foreach (var (key, on) in s.mods) Mods[key] = on;
		DtCustom.Speed = s.dt;
		HtCustom.Speed = s.ht;
		AudioPlayer.Instance.PitchScale = s.pitch; // not Refresh(): that would drop a custom DT / HT speed
		GetModAlias();
	}

	public static void Refresh()
	{
		if (Mods["ht"])
		{
			AudioPlayer.Instance.PitchScale = 0.5f;
		}
		else if (Mods["dt"])
		{
			AudioPlayer.Instance.PitchScale = 1.25f;
		}
		else
		{
			AudioPlayer.Instance.PitchScale = 1f;
		}
		var modalias = GetModAlias();
	}

	/// <summary>
	/// Score multiplier of a mod alias string (e.g. "NFDT"). Uses the current playback speed;
	/// pass <paramref name="speed"/> for a score played at another speed.
	/// Same as the server (Game.PerformanceCalculator / ppv2calc.py).
	/// </summary>
	public static float ProcessMultiplierByMod(string Mods, float? speed = null)
	{
		return (float)Game.PerformanceCalculator.ScoreMultiplier(Mods ?? "", speed ?? AudioPlayer.Instance.PitchScale);
	}
	/// <summary>
	/// Score multiplier of the selected mods at the current playback speed.
	/// </summary>
	public static float ProcessMultiplierByModList(Dictionary<string, bool> Mods)
	{
		return (float)ScoreMultiplierExact(Mods);
	}
	/// <summary>Unrounded (double) score multiplier, used for the score itself.</summary>
	public static double ScoreMultiplierExact(Dictionary<string, bool> Mods)
	{
		return Game.PerformanceCalculator.ScoreMultiplier(AliasOf(Mods), AudioPlayer.Instance.PitchScale);
	}

	/// <summary>Mod alias string ("NFDT"...) of a mod list, without touching ModsEnabled.</summary>
	public static string AliasOf(Dictionary<string, bool> Mods)
	{
		var alias = "";
		foreach (var mod in Mods)
		{
			if (!mod.Value) continue;
			alias += mod.Key switch
			{
				"auto" => "AT", "dt" => "DT", "ht" => "HT", "random" => "RND",
				"slice" => "SL", "black-out" => "BT", "no-fail" => "NF", "am" => "AM", _ => "",
			};
		}
		return alias;
	}

	// Called every frame. 'delta' is the elapsed time since the previous frame.
	public static List<string> ModsEnabled { get; set; } = new List<string>();

	public static List<string> ParseModAlias(string modalias)
	{
		var modsparsed = new List<string>();
		if (modalias.Contains("AT"))
		{
			modsparsed.Add("AT");
		}
		else if (modalias.Contains("DT"))
		{
			modsparsed.Add("DT");
		}
		else if (modalias.Contains("HT"))
		{
			modsparsed.Add("HT");
		}
		else if (modalias.Contains("RND"))
		{
			modsparsed.Add("RND");
		}
		else if (modalias.Contains("SL"))
		{
			modsparsed.Add("SL");
		}
		else if (modalias.Contains("BT"))
		{
			modsparsed.Add("BT");
		}
		else if (modalias.Contains("NF"))
		{
			modsparsed.Add("NF");
		}
		else if (modalias.Contains("AM"))
		{
			modsparsed.Add("AM");
		}
		return modsparsed;
	}
	public static string GetModAlias()
	{
		var modalias = "";
		ModsEnabled.Clear();
		foreach (var modst in Mods.Keys)
		{
			if (Mods[modst])
			{
				if (modst == "auto")
				{
					modalias += "AT";
					ModsEnabled.Add("AT");
				}
				else if (modst == "dt")
				{
					modalias += "DT";
					ModsEnabled.Add("DT");
				}
				else if (modst == "ht")
				{
					modalias += "HT";
					ModsEnabled.Add("HT");
				}
				else if (modst == "random")
				{
					modalias += "RND";
					ModsEnabled.Add("RND");
				}
				else if (modst == "slice")
				{
					modalias += "SL";
					ModsEnabled.Add("SL");
				}
				else if (modst == "black-out")
				{
					modalias += "BT";
					ModsEnabled.Add("BT");
				}
				else if (modst == "no-fail")
				{
					modalias += "NF";
					ModsEnabled.Add("NF");
				}
				else if (modst == "am")
				{
					modalias += "AM";
					ModsEnabled.Add("AM");
				}
			}
		}
		return modalias;
	}

	public static void SetMods(string modalias)
	{
		Reset();
		ModsEnabled.Clear();
		if (modalias == "AT")
		{
			Mods["auto"] = true;
			ModsEnabled.Add("AT");
		}
		else if (modalias == "DT")
		{
			Mods["dt"] = true;
			ModsEnabled.Add("DT");
		}
		else if (modalias == "HT")
		{
			Mods["ht"] = true;
			ModsEnabled.Add("HT");
		}
		else if (modalias == "RND")
		{
			Mods["random"] = true;
			ModsEnabled.Add("RND");
		}
		else if (modalias == "SL")
		{
			Mods["slice"] = true;
			ModsEnabled.Add("SL");
		}
		else if (modalias == "BT")
		{
			Mods["black-out"] = true;
			ModsEnabled.Add("BT");
		}
		else if (modalias == "NF")
		{
			Mods["no-fail"] = true;
			ModsEnabled.Add("NF");
		}
		else if (modalias == "AM")
		{
			Mods["am"] = true;
			ModsEnabled.Add("AM");
		}
		Refresh();
	}
    public static Dictionary<string, bool> Mods { get; set; } = new Dictionary<string, bool>
	{
		{"auto", false},
		{"no-fail", false},
		{"dt", false},
		{"ht", false},
		{"random", false},
		{"slice", false},
		{"black-out", false},
		{"am", false},
	};
}
