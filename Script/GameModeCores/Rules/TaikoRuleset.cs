// The rules in this file are ported from the osu!taiko ruleset of osu! (https://github.com/ppy/osu),
// Copyright (c) ppy Pty Ltd <contact@ppy.sh>, licensed under the MIT Licence.
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Qlute.Rules;

public enum TaikoKind { Hit, DrumRoll, Swell }

/// <summary>osu!taiko hit results; Great/Ok/Miss map onto Qlute's Max/Great/Bad counters.</summary>
public enum TaikoResult { Great = 0, Ok = 1, Miss = 3 }

/// <summary>A taiko hit object (osu! Hit / DrumRoll / Swell).</summary>
public sealed class TaikoObject
{
	public TaikoKind Kind;
	public double StartTime;
	public double EndTime;
	public bool Rim; // Hit: kat (rim) instead of don (centre)
	public bool Strong;
	/// <summary>Scroll multiplier at the start time (MultiplierControlPoint.Multiplier).</summary>
	public double ScrollMultiplier = 1;

	// Drum roll
	public List<TaikoTick> Ticks;
	public double TickSpacing;
	// Swell
	public int RequiredHits;
	public int SwellHits;
	public bool? SwellLastWasCentre;

	/// <summary>Index among the Hits only (what counts towards accuracy and is sent to LAN spectators).</summary>
	public int HitIndex = -1;

	// Runtime
	public bool Judged;
	public TaikoResult Result;
	public double JudgedAt;
	public double HitOffset;
	/// <summary>Which side group hit it (for the strong second hit), -1 = none.</summary>
	public int HitKey = -1;
	public bool StrongJudged;
	public double LastPressHandled = double.NaN;
	public Node2D Node;

	public double Duration => EndTime - StartTime;
}

public sealed class TaikoTick
{
	public double Time;
	public bool Judged, Hit;
}

public static class TaikoRuleset
{
	public const float VelocityMultiplier = 1.4f;
	private const float SwellHitMultiplier = 1.65f;
	/// <summary>Max ms between the two hits of a strong (big) note (DrawableHit.StrongNestedHit.SECOND_HIT_WINDOW).</summary>
	public const double SecondHitWindow = 30;

	public sealed class Windows
	{
		public double Great, Ok, Miss;
	}

	public static Windows HitWindows(float od) => new()
	{
		Great = LegacyBeatmap.Window(od, 50, 35, 20),
		Ok = LegacyBeatmap.Window(od, 120, 80, 50),
		Miss = LegacyBeatmap.Window(od, 135, 95, 70),
	};

	/// <summary>null = too early to count (HitWindows.ResultFor returning None).</summary>
	public static TaikoResult? ResultFor(Windows w, double offset)
	{
		offset = Math.Abs(offset);
		if (offset <= w.Great) return TaikoResult.Great;
		if (offset <= w.Ok) return TaikoResult.Ok;
		if (offset <= w.Miss) return TaikoResult.Miss;
		return null;
	}

	public static double RequiredSwellHitsPerSecond(double od) => LegacyBeatmap.DifficultyRange(od, 3, 5, 7.5) * SwellHitMultiplier;

	private static bool IsRim(LegacyHitSound s) => (s & (LegacyHitSound.Clap | LegacyHitSound.Whistle)) != 0;
	private static bool IsStrong(LegacyHitSound s) => (s & LegacyHitSound.Finish) != 0;

	/// <summary>
	/// Converts any .osu (taiko, osu!, mania) into taiko objects, as TaikoBeatmapConverter does,
	/// then sets drum roll ticks, swell hit counts and per-object scroll speed.
	/// </summary>
	public static List<TaikoObject> Build(LegacyBeatmap map)
	{
		bool native = map.Mode == 1;
		var cp = map.ControlPoints;
		var list = new List<TaikoObject>();

		foreach (var h in map.HitObjects)
		{
			if (h.IsSlider && h.Path != null)
			{
				int spans = h.SpanCount;
				double distance = h.Path.ExpectedDistance ?? 0;
				distance *= VelocityMultiplier; // do not combine (stable float error parity)
				distance *= spans;
				var timing = cp.TimingAt(h.StartTime);
				double svAsBeatLength = -100 / h.SliderVelocity;
				double bpmMultiplier = svAsBeatLength < 0 ? Math.Clamp((float)-svAsBeatLength, 10, 10000) / 100.0 : 1;
				double beatLength = timing.BeatLength * bpmMultiplier;
				double scoringPointDistance = 100 * (map.SliderMultiplier * VelocityMultiplier) / map.SliderTickRate;
				double taikoVelocity = scoringPointDistance * map.SliderTickRate;
				int taikoDuration = (int)(distance / taikoVelocity * beatLength);

				bool toHits = false;
				double tickSpacing = 0;
				if (!native)
				{
					double osuVelocity = taikoVelocity * (1000f / beatLength);
					if (map.FormatVersion >= 8) beatLength = timing.BeatLength;
					tickSpacing = Math.Min(beatLength / map.SliderTickRate, (double)taikoDuration / spans);
					toHits = tickSpacing > 0 && distance / osuVelocity * 1000 < 2 * beatLength;
				}

				if (toHits)
				{
					int i = 0;
					var sounds = h.NodeSounds.Count > 0 ? h.NodeSounds : new List<LegacyHitSound> { h.Sound };
					for (double j = h.StartTime; j <= h.StartTime + taikoDuration + tickSpacing / 8; j += tickSpacing)
					{
						var s = sounds[i];
						list.Add(new TaikoObject { Kind = TaikoKind.Hit, StartTime = j, EndTime = j, Rim = IsRim(s), Strong = IsStrong(s) });
						i = (i + 1) % sounds.Count;
						if (Math.Abs(tickSpacing) < 1e-7) break;
					}
				}
				else
				{
					list.Add(new TaikoObject
					{
						Kind = TaikoKind.DrumRoll, StartTime = h.StartTime, EndTime = h.StartTime + taikoDuration, Strong = IsStrong(h.Sound),
					});
				}
			}
			else if (h.IsSpinner || h.IsHold)
			{
				double duration = h.EndTime - h.StartTime;
				list.Add(new TaikoObject
				{
					Kind = TaikoKind.Swell, StartTime = h.StartTime, EndTime = h.EndTime,
					RequiredHits = (int)Math.Max(1, duration / 1000 * RequiredSwellHitsPerSecond(map.OverallDifficulty)),
				});
			}
			else
			{
				list.Add(new TaikoObject { Kind = TaikoKind.Hit, StartTime = h.StartTime, EndTime = h.StartTime, Rim = IsRim(h.Sound), Strong = IsStrong(h.Sound) });
			}
		}

		// Converted osu! maps: slider velocity changes become scroll speed changes.
		var effects = new List<(double Time, double Scroll)>();
		if (map.Mode == 0)
		{
			double lastScroll = 1;
			foreach (var h in map.HitObjects)
			{
				if (!h.IsSlider) continue;
				if (Math.Abs(lastScroll - h.SliderVelocity) > 0.01)
					effects.Add((h.StartTime, lastScroll = h.SliderVelocity));
			}
		}
		// Converted mania maps: notes at the same time become one strong note.
		if (map.Mode == 3)
		{
			list = list.GroupBy(t => t.StartTime).Select(g =>
			{
				var first = g.First();
				if (g.Skip(1).Any() && first.Kind != TaikoKind.Swell) first.Strong = true;
				return first;
			}).ToList();
		}
		list.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));

		double ScrollAt(double time)
		{
			if (map.Mode == 0)
			{
				double s = 1;
				foreach (var e in effects) { if (e.Time > time) break; s = e.Scroll; }
				return s;
			}
			return cp.EffectAt(time).ScrollSpeed;
		}

		int hitIndex = 0;
		foreach (var o in list)
		{
			var timing = cp.TimingAt(o.StartTime);
			double scroll = ScrollAt(o.StartTime);
			o.ScrollMultiplier = map.SliderMultiplier * scroll * 1000.0 / timing.BeatLength;
			if (o.Kind == TaikoKind.Hit) o.HitIndex = hitIndex++;
			if (o.Kind == TaikoKind.DrumRoll)
			{
				// DrumRoll.ApplyDefaultsToSelf / createTicks
				int tickRate = map.SliderTickRate == 3 ? 3 : 4;
				o.TickSpacing = timing.BeatLength / tickRate;
				o.Ticks = new List<TaikoTick>();
				if (o.TickSpacing > 0)
					for (double t = o.StartTime; t < o.EndTime + o.TickSpacing / 2; t += o.TickSpacing)
						o.Ticks.Add(new TaikoTick { Time = t });
			}
		}
		return list;
	}

	/// <summary>Scroll speed in px/ms for an object, for a screen <paramref name="screenHeight"/> px tall (stable: 0.1 px/ms x 1.4 in a 480-tall field).</summary>
	public static float PxPerMs(TaikoObject o, float screenHeight) => (float)(0.1 * VelocityMultiplier * o.ScrollMultiplier) * screenHeight / 480f;

	/// <summary>Bar lines (osu! BarLineGenerator): one per measure; every meter-th one is major.</summary>
	public static List<(double Time, double Multiplier, bool Major)> BarLines(LegacyBeatmap map, List<TaikoObject> objects)
	{
		var bars = new List<(double, double, bool)>();
		if (objects.Count == 0) return bars;
		var timing = map.ControlPoints.Timing;
		double firstHitTime = objects[0].StartTime;
		double lastHitTime = 1 + objects.Max(o => o.EndTime);
		double generationStartTime = Math.Min(0, firstHitTime);
		for (int i = 0; i < timing.Count; i++)
		{
			var tp = timing[i];
			double barLength = tp.BeatLength * tp.Meter;
			if (barLength <= 0) continue;
			double endTime = i < timing.Count - 1 ? timing[i + 1].Time : lastHitTime + barLength;
			double startTime = tp.Time > generationStartTime
				? tp.Time
				: tp.Time + (int)Math.Ceiling((generationStartTime - tp.Time) / barLength) * barLength;
			if (tp.OmitFirstBarLine) startTime += barLength;
			int beat = 0;
			for (double t = startTime; endTime > t - 1e-7; t += barLength, beat++)
			{
				double rounded = Math.Round(t, MidpointRounding.AwayFromZero);
				if (Math.Abs(t - rounded) <= 1e-7) t = rounded;
				double mult = map.SliderMultiplier * map.ControlPoints.EffectAt(t).ScrollSpeed * 1000.0 / map.ControlPoints.TimingAt(t).BeatLength;
				bars.Add((t, mult, beat % tp.Meter == 0));
				if (bars.Count > 50000) return bars;
			}
		}
		return bars;
	}
}
