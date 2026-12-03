// Parts of this file are ported from osu! (https://github.com/ppy/osu),
// Copyright (c) ppy Pty Ltd <contact@ppy.sh>, licensed under the MIT Licence.
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Qlute.Rules;

/// <summary>osu! hit sound bits (LegacyHitSoundType).</summary>
[Flags]
public enum LegacyHitSound
{
	None = 0,
	Normal = 1,
	Whistle = 2,
	Finish = 4,
	Clap = 8,
}

/// <summary>One line of [HitObjects], decoded the way osu!'s legacy decoder does it.</summary>
public sealed class LegacyHitObject
{
	public double StartTime;
	public Vector2 Position;
	public bool NewCombo;
	public int ComboOffset;
	public LegacyHitSound Sound;

	public bool IsSlider, IsSpinner, IsHold;
	public double EndTime; // spinners / holds

	// Sliders
	public OsuSliderPath Path;
	public int RepeatCount;
	public int SpanCount => RepeatCount + 1;
	/// <summary>Hit sounds of each node (head, every repeat, tail).</summary>
	public List<LegacyHitSound> NodeSounds = new();
	/// <summary>Slider velocity multiplier of the difficulty point at the start time.</summary>
	public double SliderVelocity = 1;
	public bool GenerateTicks = true;
}

/// <summary>Timing, difficulty (slider velocity) and effect (scroll speed) points, looked up like osu!'s ControlPointInfo.</summary>
public sealed class LegacyControlPoints
{
	public readonly List<(double Time, double BeatLength, int Meter, bool OmitFirstBarLine)> Timing = new();
	public readonly List<(double Time, double SliderVelocity, bool GenerateTicks)> Difficulty = new();
	public readonly List<(double Time, double ScrollSpeed, bool Kiai)> Effect = new();

	private static int Find<T>(List<T> list, double time, Func<T, double> key)
	{
		int lo = 0, hi = list.Count - 1, found = -1;
		while (lo <= hi)
		{
			int mid = (lo + hi) / 2;
			if (key(list[mid]) <= time) { found = mid; lo = mid + 1; }
			else hi = mid - 1;
		}
		return found;
	}

	/// <summary>Timing point in effect at <paramref name="time"/>; the first one if before all of them.</summary>
	public (double Time, double BeatLength, int Meter, bool OmitFirstBarLine) TimingAt(double time)
	{
		if (Timing.Count == 0) return (0, 1000, 4, false);
		int i = Find(Timing, time, t => t.Time);
		return Timing[Math.Max(0, i)];
	}

	public (double Time, double SliderVelocity, bool GenerateTicks) DifficultyAt(double time)
	{
		int i = Find(Difficulty, time, t => t.Time);
		return i < 0 ? (0, 1, true) : Difficulty[i];
	}

	public (double Time, double ScrollSpeed, bool Kiai) EffectAt(double time)
	{
		int i = Find(Effect, time, t => t.Time);
		return i < 0 ? (0, 1, false) : Effect[i];
	}
}

/// <summary>
/// Just enough of an .osu file for the osu! (Tap!) and osu!taiko rules: difficulty, combo colours,
/// control points, breaks and hit objects, decoded like osu!'s LegacyBeatmapDecoder.
/// </summary>
public sealed class LegacyBeatmap
{
	public int FormatVersion = 14;
	public int Mode;
	public float CircleSize = 5, OverallDifficulty = 5, ApproachRate = 5, DrainRate = 5;
	public double SliderMultiplier = 1.4, SliderTickRate = 1;
	public float StackLeniency = 0.7f;
	public readonly List<Color> ComboColours = new();
	public readonly LegacyControlPoints ControlPoints = new();
	public readonly List<(double Start, double End)> Breaks = new();
	public readonly List<LegacyHitObject> HitObjects = new();

	/// <summary>Lazer-written maps (v128+) keep fractional coordinates.</summary>
	private const int FirstLazerVersion = 128;
	private const double MaxCoordinate = 131072;

	private static double ParseD(string s, double def = 0) =>
		double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;

	private static int ParseI(string s, int def = 0)
	{
		s = s.Trim();
		if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
		return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)d : def;
	}

	private double Offset => FormatVersion < 5 ? 24 : 0;

	public static LegacyBeatmap Parse(IEnumerable<string> lines)
	{
		var b = new LegacyBeatmap();
		bool approachRateSet = false;
		string section = "";
		var pending = new List<(object point, bool timingChange)>();
		double pendingTime = double.NaN;

		void flushPending()
		{
			// Non-timing changes are appended and win over timing-point changes at the same time (LegacyBeatmapDecoder.flushPendingPoints).
			var seen = new HashSet<Type>();
			for (int i = pending.Count - 1; i >= 0; i--)
			{
				var p = pending[i].point;
				if (!seen.Add(p.GetType())) continue;
				switch (p)
				{
					case TimingP t: b.ControlPoints.Timing.Add((pendingTime, t.BeatLength, t.Meter, t.Omit)); break;
					case DiffP d: b.ControlPoints.Difficulty.Add((pendingTime, d.Sv, d.Ticks)); break;
					case EffP e: b.ControlPoints.Effect.Add((pendingTime, e.Scroll, e.Kiai)); break;
				}
			}
			pending.Clear();
		}

		foreach (var raw in lines)
		{
			var line = raw.TrimEnd();
			if (line.StartsWith("osu file format v"))
			{
				b.FormatVersion = ParseI(line["osu file format v".Length..], 14);
				continue;
			}
			if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//")) continue;
			if (line.StartsWith("[")) { section = line.Trim(); continue; }

			switch (section)
			{
				case "[General]":
				{
					var kv = line.Split(':', 2);
					if (kv.Length < 2) break;
					switch (kv[0].Trim())
					{
						case "Mode": b.Mode = ParseI(kv[1]); break;
						case "StackLeniency": b.StackLeniency = (float)ParseD(kv[1], 0.7); break;
					}
					break;
				}
				case "[Difficulty]":
				{
					var kv = line.Split(':', 2);
					if (kv.Length < 2) break;
					float v = (float)ParseD(kv[1], 5);
					switch (kv[0].Trim())
					{
						case "CircleSize": b.CircleSize = Math.Clamp(v, 0, 10); break;
						case "OverallDifficulty":
							b.OverallDifficulty = Math.Clamp(v, 0, 10);
							if (!approachRateSet) b.ApproachRate = b.OverallDifficulty;
							break;
						case "ApproachRate": b.ApproachRate = Math.Clamp(v, 0, 10); approachRateSet = true; break;
						case "HPDrainRate": b.DrainRate = Math.Clamp(v, 0, 10); break;
						case "SliderMultiplier": b.SliderMultiplier = Math.Clamp(ParseD(kv[1], 1.4), 0.4, 3.6); break;
						case "SliderTickRate": b.SliderTickRate = Math.Clamp(ParseD(kv[1], 1), 0.5, 8); break;
					}
					break;
				}
				case "[Events]":
				{
					var p = line.Split(',');
					if (p.Length >= 3 && (p[0].Trim() == "2" || p[0].Trim() == "Break"))
						b.Breaks.Add((ParseD(p[1]) + b.Offset, ParseD(p[2]) + b.Offset));
					break;
				}
				case "[Colours]":
				{
					var kv = line.Split(':', 2);
					if (kv.Length < 2 || !kv[0].Trim().StartsWith("Combo")) break;
					var rgb = kv[1].Split(',');
					if (rgb.Length >= 3)
						b.ComboColours.Add(Color.Color8((byte)Math.Clamp(ParseI(rgb[0]), 0, 255), (byte)Math.Clamp(ParseI(rgb[1]), 0, 255), (byte)Math.Clamp(ParseI(rgb[2]), 0, 255)));
					break;
				}
				case "[TimingPoints]":
				{
					var p = line.Split(',');
					if (p.Length < 2) break;
					double time = ParseD(p[0]) + b.Offset;
					double beatLength = ParseD(p[1], double.NaN);
					double speed = beatLength < 0 ? 100.0 / -beatLength : 1;
					int meter = 4;
					if (p.Length >= 3 && p[2].Trim().Length > 0 && p[2].Trim()[0] != '0') meter = Math.Max(1, ParseI(p[2], 4));
					bool timingChange = p.Length < 7 || (p[6].Trim().Length > 0 && p[6].Trim()[0] == '1');
					int effects = p.Length >= 8 ? ParseI(p[7]) : 0;
					if (time != pendingTime) { flushPending(); pendingTime = time; }
					if (timingChange && !double.IsNaN(beatLength))
						pending.Insert(0, (new TimingP { BeatLength = Math.Clamp(beatLength, 6, 60000), Meter = meter, Omit = (effects & 8) != 0 }, true));
					var diff = new DiffP { Sv = Math.Clamp(speed, 0.1, 10), Ticks = !double.IsNaN(beatLength) };
					if (timingChange) pending.Insert(0, (diff, true)); else pending.Add((diff, false));
					// osu!taiko and osu!mania maps scroll with effect points instead of difficulty points.
					var eff = new EffP { Scroll = b.Mode is 1 or 3 ? Math.Clamp(speed, 0.01, 10) : 1, Kiai = (effects & 1) != 0 };
					if (timingChange) pending.Insert(0, (eff, true)); else pending.Add((eff, false));
					break;
				}
				case "[HitObjects]":
				{
					flushPending();
					// Like osu!'s decoder, a line that can't be read is skipped (not the whole map).
					LegacyHitObject obj;
					try { obj = b.ParseHitObject(line); }
					catch (Exception) { obj = null; }
					if (obj != null) b.HitObjects.Add(obj);
					break;
				}
			}
		}
		flushPending();
		b.HitObjects.Sort((x, y) => x.StartTime.CompareTo(y.StartTime));

		// New combo after every break (LegacyBeatmapDecoder.ApplyLegacyDefaults).
		int brk = 0;
		bool force = false;
		foreach (var h in b.HitObjects)
		{
			while (brk < b.Breaks.Count && b.Breaks[brk].End < h.StartTime) { force = true; brk++; }
			h.NewCombo |= force;
			force = false;
		}

		foreach (var h in b.HitObjects)
		{
			var d = b.ControlPoints.DifficultyAt(h.StartTime);
			h.SliderVelocity = d.SliderVelocity;
			h.GenerateTicks = d.GenerateTicks;
		}
		return b;
	}

	private sealed class TimingP { public double BeatLength; public int Meter; public bool Omit; }
	private sealed class DiffP { public double Sv; public bool Ticks; }
	private sealed class EffP { public double Scroll; public bool Kiai; }

	/// <summary>A coordinate as osu!'s Parsing.ParseFloat reads it: out of range (or not a number) fails the whole line.</summary>
	private float ReadCoord(string s)
	{
		float v = float.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
		if (float.IsNaN(v) || v < -MaxCoordinate || v > MaxCoordinate) throw new OverflowException("coordinate out of range");
		return FormatVersion >= FirstLazerVersion ? v : (int)v;
	}

	private LegacyHitObject ParseHitObject(string line)
	{
		var split = line.Split(',');
		if (split.Length < 5) return null;
		var h = new LegacyHitObject
		{
			Position = new Vector2(ReadCoord(split[0]), ReadCoord(split[1])),
			StartTime = ParseD(split[2]) + Offset,
		};
		int type = ParseI(split[3]);
		h.ComboOffset = (type & 0b1110000) >> 4;
		h.NewCombo = (type & 4) != 0;
		h.Sound = (LegacyHitSound)ParseI(split[4]);

		if ((type & 2) != 0 && split.Length > 5)
		{
			h.IsSlider = true;
			int repeatCount = split.Length > 6 ? ParseI(split[6], 1) : 1;
			if (repeatCount > 9000) return null;
			h.RepeatCount = Math.Max(0, repeatCount - 1);
			double? length = null;
			if (split.Length > 7)
			{
				double raw = double.Parse(split[7].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
				if (double.IsNaN(raw) || raw < -MaxCoordinate || raw > MaxCoordinate) throw new OverflowException("slider length out of range");
				length = Math.Max(0, raw);
				if (length == 0) length = null;
			}
			h.Path = new OsuSliderPath(ConvertPathString(split[5], h.Position), length);

			int nodes = h.RepeatCount + 2;
			for (int i = 0; i < nodes; i++) h.NodeSounds.Add(h.Sound);
			if (split.Length > 8 && split[8].Length > 0)
			{
				var adds = split[8].Split('|');
				for (int i = 0; i < nodes && i < adds.Length; i++)
					h.NodeSounds[i] = (LegacyHitSound)ParseI(adds[i]);
			}
		}
		else if ((type & 8) != 0)
		{
			h.IsSpinner = true;
			h.EndTime = Math.Max(h.StartTime, (split.Length > 5 ? ParseD(split[5]) : h.StartTime) + Offset);
		}
		else if ((type & 128) != 0)
		{
			h.IsHold = true;
			double end = h.StartTime;
			if (split.Length > 5) end = ParseD(split[5].Split(':')[0]) + Offset;
			h.EndTime = Math.Max(h.StartTime, end);
		}
		return h;
	}

	// ── Slider path strings (ConvertHitObjectParser.convertPathString / convertPoints) ──

	private List<OsuSliderPath.ControlPoint> ConvertPathString(string pointString, Vector2 offset)
	{
		var split = pointString.Split('|');
		var points = new List<Vector2>(split.Length + 1);
		var segments = new List<(OsuPathType Type, int StartIndex)>();
		foreach (var s in split)
		{
			if (s.Length == 0) continue;
			if (char.IsLetter(s[0]))
			{
				segments.Add((ConvertPathType(s), points.Count));
				if (points.Count == 0) points.Add(Vector2.Zero); // the first segment starts at the slider's position
			}
			else
			{
				var xy = s.Split(':');
				if (xy.Length < 2) continue;
				points.Add(new Vector2(ReadCoord(xy[0]), ReadCoord(xy[1])) - offset);
			}
		}
		if (segments.Count == 0) { segments.Add((OsuPathType.Catmull, 0)); if (points.Count == 0 || points[0] != Vector2.Zero) points.Insert(0, Vector2.Zero); }

		var result = new List<OsuSliderPath.ControlPoint>();
		for (int i = 0; i < segments.Count; i++)
		{
			int start = segments[i].StartIndex;
			int end = i < segments.Count - 1 ? segments[i + 1].StartIndex : points.Count;
			Vector2? endPoint = i < segments.Count - 1 && end < points.Count ? points[end] : null;
			result.AddRange(ConvertPoints(segments[i].Type, points.GetRange(start, end - start), endPoint));
		}
		return result;
	}

	private static OsuPathType ConvertPathType(string input)
	{
		switch (input[0])
		{
			case 'B':
				if (input.Length > 1 && int.TryParse(input.AsSpan(1), out int degree) && degree > 0)
					return OsuPathType.BSpline(degree);
				return OsuPathType.Bezier;
			case 'L': return OsuPathType.Linear;
			case 'P': return OsuPathType.PerfectCurve;
			default: return OsuPathType.Catmull;
		}
	}

	private IEnumerable<OsuSliderPath.ControlPoint> ConvertPoints(OsuPathType type, List<Vector2> points, Vector2? endPoint)
	{
		var vertices = new OsuSliderPath.ControlPoint[points.Count];
		for (int i = 0; i < points.Count; i++) vertices[i] = new OsuSliderPath.ControlPoint { Position = points[i] };
		// osu! fails on an empty segment (e.g. "B|C|..." with nothing between the letters) and drops the object.
		if (vertices.Length == 0) throw new FormatException("empty slider path segment");

		if (type.Kind == OsuSplineKind.PerfectCurve)
		{
			int endPointLength = endPoint == null ? 0 : 1;
			if (FormatVersion < FirstLazerVersion)
			{
				if (vertices.Length + endPointLength != 3)
					type = OsuPathType.Bezier;
				else if (IsLinear(points[0], points[1], endPoint ?? points[2]))
					type = OsuPathType.Linear; // osu-stable special-cased colinear perfect curves to a linear path
			}
			else if (vertices.Length + endPointLength > 3)
				type = OsuPathType.Bezier;
		}

		vertices[0].Type = type;

		// A repeated point (a "red anchor") starts a new implicit segment of the same type.
		int startIndex = 0, endIndex = 0;
		while (++endIndex < vertices.Length)
		{
			if (vertices[endIndex].Position != vertices[endIndex - 1].Position) continue;
			if (type.Kind == OsuSplineKind.Catmull && endIndex > 1 && FormatVersion < FirstLazerVersion) continue;
			if (endIndex == vertices.Length - 1) continue;
			vertices[endIndex - 1].Type = type;
			for (int i = startIndex; i < endIndex; i++) yield return vertices[i];
			startIndex = endIndex + 1;
		}
		for (int i = startIndex; i < endIndex; i++) yield return vertices[i];

		static bool IsLinear(Vector2 p0, Vector2 p1, Vector2 p2)
			=> Math.Abs((p1.Y - p0.Y) * (p2.X - p0.X) - (p1.X - p0.X) * (p2.Y - p0.Y)) <= 1e-3f;
	}

	// ── Shared difficulty helpers (IBeatmapDifficultyInfo) ──

	/// <summary>Maps a 0..10 difficulty value onto a min/mid/max range (IBeatmapDifficultyInfo.DifficultyRange).</summary>
	public static double DifficultyRange(double difficulty, double min, double mid, double max)
	{
		if (difficulty > 5) return mid + (max - mid) * (difficulty - 5) / 5;
		if (difficulty < 5) return mid + (mid - min) * (difficulty - 5) / 5;
		return mid;
	}

	/// <summary>Hit window half-width as osu! computes it: floor(range) - 0.5.</summary>
	public static double Window(double difficulty, double min, double mid, double max)
		=> Math.Floor(DifficultyRange(difficulty, min, mid, max)) - 0.5;
}
