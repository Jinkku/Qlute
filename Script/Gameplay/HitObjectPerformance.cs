using System;
using System.Collections.Generic;
using Godot;
using Qlute.Rules;
namespace Game;

/// <summary>
/// pp for the hit-object modes: Tap! and Taiko. Mania keeps its own model (<see cref="PerformanceCalculator"/>).
///
/// Each mode rates its own objects with a few strain skills (same idea as mania: every object adds to a strain
/// that decays over real, rate-adjusted time; the peak of every 400 ms section is kept and the sorted peaks are
/// summed with weight 0.9^k):
///   Tap!  - aim (cursor speed between objects, sharp back-and-forth snaps, slider travel)
///           speed (taps per second, a little more when the taps are spread out)
///   Taiko - stamina (how fast each finger has to hit: notes alternate between the two keys of a colour)
///           colour (don/kat switches, more when the pattern lengths keep changing)
///           rhythm (changes in the gap between notes, odd ratios like 3:4 more than 1:2)
/// The skills are combined into a star rating that is calibrated to read like the usual star scale for that
/// mode. Stars turn into pp with the same curve as mania (so a 5 star map is worth the same in every mode),
/// times an accuracy bonus for tight hit windows (and a reading bonus for very high approach rates in Tap!).
/// A play's pp uses the same Great/Meh/Miss penalties as mania (<see cref="PerformanceCalculator.Performance"/>).
/// </summary>
public static class HitObjectPerformance
{
	const double SectionMs = 400.0;
	const double PeakWeight = 0.90;
	const double MinDeltaMs = 25.0; // closer objects are rated as if 25 ms apart (no infinite strain on stacked notes)
	const double ChordMs = 10.0;    // objects this close to the previous one (map time) are a chord: rated as one (converted mania maps)

	// ------------------------------------------------------------------ charts

	/// <summary>What the Tap! rating needs from one object (times in ms, positions in osu! pixels, stacked).</summary>
	public struct TapPoint
	{
		public double Time, EndTime;
		public Vector2 Start, End;
		/// <summary>Distance the cursor travels along a slider (path length x spans), 0 for circles.</summary>
		public double Travel;
		public bool Spinner;
	}

	/// <summary>A map as one of the hit-object modes plays it, ready to rate at any speed.</summary>
	public sealed class Chart
	{
		public int Mode; // 1 Taiko, 3 Tap!
		/// <summary>The play's note count (Gameplaycfg.NoteCount): Tap! = objects, Taiko = drum hits.</summary>
		public int NoteCount;
		public double OverallDifficulty;
		// Tap!
		public List<TapPoint> Tap;
		public double Radius, Preempt, GreatWindow;
		// Taiko
		public List<(double time, bool rim)> Taiko;
	}

	public static Chart FromTap(List<Qlute.Rules.TapObject> objects, OsuRuleset.Difficulty d)
	{
		var pts = new List<TapPoint>(objects.Count);
		foreach (var o in objects)
		{
			var p = new TapPoint { Time = o.StartTime, EndTime = o.EndTime, Start = o.StackedPosition, End = o.StackedPosition, Spinner = o.Type == Qlute.Rules.TapObjectType.Spinner };
			if (o.Type == Qlute.Rules.TapObjectType.Slider && o.Path != null)
			{
				p.End = o.StackedEndPosition;
				p.Travel = o.Path.Distance * o.SpanCount;
			}
			pts.Add(p);
		}
		pts.Sort((a, b) => a.Time.CompareTo(b.Time));
		return new Chart
		{
			Mode = 3, NoteCount = objects.Count, OverallDifficulty = d.Map?.OverallDifficulty ?? 5,
			Tap = pts, Radius = d.Radius, Preempt = d.Preempt, GreatWindow = d.Great,
		};
	}

	public static Chart FromTaiko(List<TaikoObject> objects, float od)
	{
		var hits = new List<(double, bool)>();
		foreach (var o in objects)
			if (o.Kind == TaikoKind.Hit) hits.Add((o.StartTime, o.Rim));
		hits.Sort((a, b) => a.Item1.CompareTo(b.Item1));
		return new Chart
		{
			Mode = 1, NoteCount = hits.Count, OverallDifficulty = od, Taiko = hits,
			GreatWindow = TaikoRuleset.HitWindows(od).Great,
		};
	}

	/// <summary>Parses a .osu (its lines) the way the mode's gameplay does. null for mania (mode 0) or no objects.</summary>
	public static Chart FromLines(IEnumerable<string> lines, int mode)
	{
		if (mode != 1 && mode != 3) return null;
		var map = LegacyBeatmap.Parse(lines);
		if (mode == 3)
		{
			var d = OsuRuleset.BuildDifficulty(map);
			return FromTap(OsuRuleset.Build(map, d), d);
		}
		return FromTaiko(TaikoRuleset.Build(map), map.OverallDifficulty);
	}

	// ------------------------------------------------------------------ stars

	/// <summary>Star rating of the chart at a playback rate (DT/HT change the difficulty itself).</summary>
	public static double StarRating(Chart c, double rate) => c == null ? 0 : c.Mode == 3 ? TapSkills(c, rate).stars : TaikoSkills(c, rate).stars;

	// Tap!
	const double AimDecay = 0.15, SpeedDecay = 0.30;
	const double NormalRadius = 52.0;        // distances are measured in this circle size, so small circles count as further apart
	const double AcuteBonus = 1.0;           // a snap back towards where the cursor came from
	const double SliderTravelWeight = 0.6;
	const double SpeedSpacingBonus = 0.6;    // taps a whole jump apart are harder to stream than stacked ones
	// skill rating = scale * (weighted peak sum)^power; fitted so the stars track the usual star scale for this mode
	const double AimScale = 0.187466, AimPower = 0.593701;
	const double SpeedScale = 0.283304, SpeedPower = 0.3611;
	const double SkillCombine = 1.1; // p-norm of the skill ratings: the hardest skill counts most, the others still add

	public static (double stars, double aim, double speed) TapSkills(Chart c, double rate)
	{
		var pts = c.Tap;
		if (pts == null || pts.Count == 0) return (0, 0, 0);
		double norm = NormalRadius / Math.Max(1.0, c.Radius);
		var aimPeaks = new List<double>();
		var speedPeaks = new List<double>();
		double aim = 0, speed = 0, aimPeak = 0, speedPeak = 0;
		double sectionEnd = double.NaN;
		int prev = -1, prev2 = -1;
		double prevVel = 0;
		for (int i = 0; i < pts.Count; i++)
		{
			var p = pts[i];
			double t = p.Time / rate;
			if (double.IsNaN(sectionEnd)) sectionEnd = t + SectionMs;
			while (t > sectionEnd)
			{
				aimPeaks.Add(aimPeak); speedPeaks.Add(speedPeak);
				aimPeak = speedPeak = 0;
				sectionEnd += SectionMs;
			}
			if (p.Spinner) { prev2 = -1; prev = -1; prevVel = 0; continue; } // a spinner resets the cursor flow
			if (prev < 0) { prev = i; continue; }
			if (p.Time - pts[prev].Time < ChordMs) continue;

			var q = pts[prev];
			double dt = Math.Max(t - q.Time / rate, MinDeltaMs);
			double jump = (p.Start - q.End).Length() * norm;
			double vel = jump / dt;

			// slider travel of the previous object, at its own (rate-adjusted) speed
			double travelVel = q.Travel > 0 ? q.Travel * norm / Math.Max((q.EndTime - q.Time) / rate, MinDeltaMs) : 0;

			// sharp angles: snapping back is harder than flowing on (only while the rhythm is fast enough to matter)
			double angleBonus = 0;
			if (prev2 >= 0 && jump > 0)
			{
				var a = q.Start - pts[prev2].End;
				var b = p.Start - q.End;
				if (a.LengthSquared() > 0 && b.LengthSquared() > 0)
				{
					double cos = Math.Clamp(a.Normalized().Dot(-b.Normalized()), -1f, 1f);
					double angle = Math.Acos(cos); // 0 = straight back, pi = straight on
					double sharp = Math.Clamp((Math.PI * 2 / 3 - angle) / (Math.PI * 2 / 3), 0, 1);
					double fast = Math.Clamp((300 - dt) / 150, 0, 1);
					angleBonus = AcuteBonus * Math.Min(vel, prevVel) * sharp * sharp * fast;
				}
			}

			aim = aim * Math.Pow(AimDecay, dt / 1000) + vel + angleBonus + SliderTravelWeight * travelVel;
			double spread = Math.Clamp(jump / (NormalRadius * 2), 0, 1);
			speed = speed * Math.Pow(SpeedDecay, dt / 1000) + (1 + SpeedSpacingBonus * spread) * (1000 / dt);
			if (aim > aimPeak) aimPeak = aim;
			if (speed > speedPeak) speedPeak = speed;

			prevVel = vel;
			prev2 = prev;
			prev = i;
		}
		aimPeaks.Add(aimPeak); speedPeaks.Add(speedPeak);
		double aimRating = AimScale * Math.Pow(Weighted(aimPeaks), AimPower);
		double speedRating = SpeedScale * Math.Pow(Weighted(speedPeaks), SpeedPower);
		return (Norm(SkillCombine, aimRating, speedRating), aimRating, speedRating);
	}

	// Taiko
	const double StaminaDecay = 0.40, ColourDecay = 0.30, RhythmDecay = 0.30;
	const double MinFingerMs = 50.0;
	// converted maps are rated like native ones: the same pattern is played on the same four keys
	const double StaminaScale = 0.000170179, StaminaPower = 1.3;
	const double ColourScale = 0.174033, ColourPower = 0.590927;
	const double RhythmScale = 0.318221, RhythmPower = 0.3;

	public static (double stars, double stamina, double colour, double rhythm) TaikoSkills(Chart c, double rate)
	{
		var hits = c.Taiko;
		if (hits == null || hits.Count == 0) return (0, 0, 0, 0);
		var stPeaks = new List<double>();
		var coPeaks = new List<double>();
		var rhPeaks = new List<double>();
		double stamina = 0, colour = 0, rhythm = 0, stPeak = 0, coPeak = 0, rhPeak = 0;
		double sectionEnd = hits[0].time / rate + SectionMs;
		// per colour: the last two hit times (a colour is played on two keys, alternating)
		double[] last = { double.NaN, double.NaN }, last2 = { double.NaN, double.NaN };
		double prevT = double.NaN, prevDt = double.NaN;
		int runLength = 0, prevRunLength = 0;
		bool prevRim = false;
		for (int i = 0; i < hits.Count; i++)
		{
			var (time, rim) = hits[i];
			if (i > 0 && time - hits[i - 1].time < ChordMs) continue; // a chord: rated as one hit
			double t = time / rate;
			while (t > sectionEnd)
			{
				stPeaks.Add(stPeak); coPeaks.Add(coPeak); rhPeaks.Add(rhPeak);
				stPeak = coPeak = rhPeak = 0;
				sectionEnd += SectionMs;
			}
			int col = rim ? 1 : 0;
			if (double.IsNaN(prevT))
			{
				prevT = t; prevRim = rim; runLength = 1;
				last2[col] = last[col]; last[col] = t;
				continue;
			}
			double dt = Math.Max(t - prevT, MinDeltaMs);
			double decay = dt / 1000;

			// stamina: the gap each finger gets (same colour, two notes back), plus a little for the overall speed
			double finger = double.IsNaN(last2[col]) ? 1000 : Math.Max(t - last2[col], MinFingerMs);
			stamina = stamina * Math.Pow(StaminaDecay, decay) + 1000 / finger + 0.25 * 1000 / dt;

			// colour: a switch adds, more when this run's length differs from the one before (patterns that don't repeat)
			double colourAdd = 0;
			if (rim != prevRim)
			{
				double novelty = prevRunLength > 0 && runLength != prevRunLength ? 1.0 : 0.4;
				colourAdd = novelty * Math.Clamp(300 / dt, 0, 4); // switches only matter when notes are close
				prevRunLength = runLength;
				runLength = 1;
			}
			else runLength++;
			colour = colour * Math.Pow(ColourDecay, decay) + colourAdd;

			// rhythm: a change of gap; simple doublings are easier than odd ratios
			double rhythmAdd = 0;
			if (!double.IsNaN(prevDt))
			{
				double ratio = Math.Max(dt, prevDt) / Math.Min(dt, prevDt);
				if (ratio > 1.15)
				{
					double l = Math.Log2(ratio);
					double odd = Math.Abs(l - Math.Round(l)); // 0 for 1:2, 1:4; up to 0.5 for 2:3, 3:4
					rhythmAdd = (0.5 + 2 * odd) * Math.Clamp(300 / Math.Min(dt, prevDt), 0, 4);
				}
			}
			rhythm = rhythm * Math.Pow(RhythmDecay, decay) + rhythmAdd;

			if (stamina > stPeak) stPeak = stamina;
			if (colour > coPeak) coPeak = colour;
			if (rhythm > rhPeak) rhPeak = rhythm;
			prevDt = dt; prevT = t; prevRim = rim;
			last2[col] = last[col]; last[col] = t;
		}
		stPeaks.Add(stPeak); coPeaks.Add(coPeak); rhPeaks.Add(rhPeak);
		double st = StaminaScale * Math.Pow(Weighted(stPeaks), StaminaPower);
		double co = ColourScale * Math.Pow(Weighted(coPeaks), ColourPower);
		double rh = RhythmScale * Math.Pow(Weighted(rhPeaks), RhythmPower);
		return (Norm(SkillCombine, st, co, rh), st, co, rh);
	}

	static double Weighted(List<double> peaks)
	{
		peaks.Sort((a, b) => b.CompareTo(a));
		double total = 0, w = 1;
		foreach (var p in peaks) { total += p * w; w *= PeakWeight; }
		return total;
	}

	static double Norm(double p, params double[] xs)
	{
		double s = 0;
		foreach (var x in xs) s += Math.Pow(Math.Max(x, 0), p);
		return Math.Pow(s, 1 / p);
	}

	// ------------------------------------------------------------------ pp

	/// <summary>
	/// pp of an SS: the mania curve on this mode's stars (<see cref="PerformanceCalculator.MaxPerformance"/>),
	/// times the accuracy bonus (and, in Tap!, the reading bonus).
	/// </summary>
	public static double MaxPerformance(Chart c, double rate, string mods)
	{
		if (c == null || c.NoteCount <= 0) return 0;
		double stars = StarRating(c, rate);
		return PerformanceCalculator.MaxPerformance(stars, c.NoteCount, mods) * AccuracyBonus(c, rate) * ReadingBonus(c, rate);
	}

	/// <summary>0.92 (loosest windows) .. 1.08 (OD 10), up to 1.12 when DT tightens them further.</summary>
	public static double AccuracyBonus(Chart c, double rate)
	{
		double w = c.GreatWindow / rate;
		double tight = c.Mode == 3 ? (80 - w) / 60 : (50 - w) / 30;
		return 0.92 + 0.16 * Math.Clamp(tight, 0, 1.25);
	}

	/// <summary>Tap! only: up to +10% when objects show up less than 450 ms before they're hit (AR above 10).</summary>
	public static double ReadingBonus(Chart c, double rate)
	{
		if (c.Mode != 3) return 1;
		double preempt = c.Preempt / rate;
		return 1 + 0.10 * Math.Clamp((450 - preempt) / 150, 0, 1);
	}
}
