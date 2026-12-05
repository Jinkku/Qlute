// The rules in this file are ported from the osu! ruleset of osu! (https://github.com/ppy/osu),
// Copyright (c) ppy Pty Ltd <contact@ppy.sh>, licensed under the MIT Licence.
using Godot;
using System;
using System.Collections.Generic;

namespace Qlute.Rules;

public enum TapObjectType { Circle, Slider, Spinner }

public enum TapNestedKind { Head, Tick, Repeat, Tail }

/// <summary>osu! hit results, mapped onto Qlute's four judgement counters by <see cref="OsuRuleset.ToQlute"/>.</summary>
public enum OsuResult { Great = 0, Ok = 1, Meh = 2, Miss = 3 }

/// <summary>A slider's head, tick, repeat or tail (osu! SliderHeadCircle / SliderTick / SliderRepeat / SliderTailCircle).</summary>
public sealed class TapNested
{
	public TapNestedKind Kind;
	public double Time;
	public double PathProgress;
	public int SpanIndex;
	public double SpanStartTime;
	/// <summary>When it starts to show (osu! TimePreempt of the nested object).</summary>
	public double Preempt;
	public bool Judged;
	public bool Hit;
	public double JudgedAt;
}

/// <summary>Spin counting as osu!'s SpinnerSpinHistory does it (forward play only).</summary>
public sealed class SpinHistory
{
	private int completedSpins;
	private float totalAccumulated, accumulatedAtLastCompletion, currentSpinMax;
	public float TotalRotation => 360f * completedSpins + currentSpinMax;

	public void ReportDelta(float delta)
	{
		if (delta == 0) return;
		totalAccumulated += delta;
		float current = totalAccumulated - accumulatedAtLastCompletion;
		currentSpinMax = Math.Max(currentSpinMax, Math.Abs(current));
		while (currentSpinMax >= 360)
		{
			int direction = Math.Sign(current);
			completedSpins++;
			accumulatedAtLastCompletion += direction * 360;
			current = totalAccumulated - accumulatedAtLastCompletion;
			currentSpinMax = Math.Abs(current);
		}
	}
}

/// <summary>A hit object of the Tap! (osu!) mode. Positions are osu! playfield units (512x384).</summary>
public sealed class TapObject
{
	public TapObjectType Type;
	public double StartTime;
	public double EndTime;
	public Vector2 Position;
	public LegacyHitSound Sound;
	public List<LegacyHitSound> NodeSounds;

	// Combo (OsuHitObject.UpdateComboInformation)
	public bool NewCombo;
	public int ComboOffset;
	public int ComboIndex, ComboIndexWithOffsets, IndexInCurrentCombo;
	public int ComboNumber => IndexInCurrentCombo + 1;

	// Stacking
	public int StackHeight;
	public float Scale;
	public Vector2 StackOffset => Type == TapObjectType.Spinner ? Vector2.Zero : new Vector2(StackHeight * Scale * -6.4f, StackHeight * Scale * -6.4f);
	public Vector2 StackedPosition => Position + StackOffset;
	public Vector2 EndPosition => Type == TapObjectType.Slider ? Position + Path.PositionAt(SpanCount % 2) : Position;
	public Vector2 StackedEndPosition => EndPosition + StackOffset;

	// Slider
	public OsuSliderPath Path;
	public int RepeatCount;
	public int SpanCount => RepeatCount + 1;
	public double Velocity;
	public double TickDistance;
	public double Duration => EndTime - StartTime;
	public double SpanDuration => Duration / SpanCount;
	public readonly List<TapNested> Nested = new();
	public TapNested Head => Nested.Count > 0 ? Nested[0] : null;
	public TapNested Tail => Nested.Count > 0 ? Nested[^1] : null;

	// Spinner
	public int SpinsRequired = 1;
	public int MaximumBonusSpins;
	public int SpinsRequiredForBonus => SpinsRequired + 2;

	/// <summary>Position in the object list (judgements go to LAN spectators by index).</summary>
	public int Index;

	// ── Runtime state ──
	public bool Judged;
	public OsuResult Result = OsuResult.Miss;
	public double JudgedAt;
	public float ShakeAt = float.MinValue;
	public bool Tracking;
	/// <summary>Which button (0 = left, 1 = right) hit the slider head; -1 if none.</summary>
	public int HeadAction = -1;
	public double? AcceptAnyKeyAfter;
	public bool OtherKeyWasDown;
	public SpinHistory Spin;
	public float SpinLastAngle = float.NaN;
	public int CompletedSpins;
	public double? SpinCompletedAt;

	// Slider body visual (CanvasGroup drawn by TapGameCore; the body is one static mesh, see SliderBodyMesh)
	public CanvasGroup BodyGroup;
	public MeshInstance2D BodyMesh;
	public ShaderMaterial BodyMeshMaterial;
	public double BodyShownFrom = -1, BodyShownTo = -1;
	public float BodyShownAlpha = -1;

	public float SpinProgress => SpinsRequired == 0 ? 1f : Math.Clamp(Spin.TotalRotation / 360f / SpinsRequired, 0f, 1f);

	/// <summary>Path progress at a time (SliderExtensions.ProgressAt).</summary>
	public double ProgressAt(double time)
	{
		double progress = Duration <= 0 ? 1 : Math.Clamp((time - StartTime) / Duration, 0, 1);
		double p = progress * SpanCount % 1;
		if ((int)(progress * SpanCount) % 2 == 1) p = 1 - p;
		return p;
	}

	/// <summary>Stacked slider ball position at a song time (ms).</summary>
	public Vector2 BallAt(double time) => StackedPosition + Path.PositionAt(ProgressAt(time));
}

public static class OsuRuleset
{
	public const float ObjectRadius = 64;
	public const float FollowArea = 2.4f;
	public const double MissWindow = 400;
	public const double TailLeniency = -36;
	public static readonly Vector2 PlayfieldSize = new(512, 384);
	public static readonly Vector2 SpinnerCentre = new(256, 192);
	public const int StackDistance = 3;

	public sealed class Difficulty
	{
		public double Preempt, FadeIn;
		public float Scale, Radius;
		public double Great, Ok, Meh;
		public LegacyBeatmap Map;
	}

	/// <summary>Hit result for a press <paramref name="offset"/> ms from the object's time; null = too early ("shake").</summary>
	public static OsuResult? ResultFor(Difficulty d, double offset)
	{
		offset = Math.Abs(offset);
		if (offset <= d.Great) return OsuResult.Great;
		if (offset <= d.Ok) return OsuResult.Ok;
		if (offset <= d.Meh) return OsuResult.Meh;
		if (offset <= MissWindow) return OsuResult.Miss;
		return null;
	}

	/// <summary>Qlute's counters: 0 = Max, 1 = Great, 2 = Meh, 3 = Bad.</summary>
	public static int ToQlute(OsuResult r) => (int)r;

	public static Difficulty BuildDifficulty(LegacyBeatmap map)
	{
		var d = new Difficulty { Map = map };
		d.Preempt = (int)LegacyBeatmap.DifficultyRange(map.ApproachRate, 1800, 1200, 450);
		d.FadeIn = 400 * Math.Min(1, d.Preempt / 450);
		d.Scale = (float)(1.0f - 0.7f * (map.CircleSize - 5) / 5) / 2 * 1.00041f;
		d.Radius = ObjectRadius * d.Scale;
		d.Great = LegacyBeatmap.Window(map.OverallDifficulty, 80, 50, 20);
		d.Ok = LegacyBeatmap.Window(map.OverallDifficulty, 140, 100, 60);
		d.Meh = LegacyBeatmap.Window(map.OverallDifficulty, 200, 150, 100);
		return d;
	}

	/// <summary>Builds the playable objects: slider ticks/repeats, spinner spins, combo numbers and stacking.</summary>
	public static List<TapObject> Build(LegacyBeatmap map, Difficulty d)
	{
		var list = new List<TapObject>();
		foreach (var h in map.HitObjects)
		{
			var o = new TapObject
			{
				StartTime = h.StartTime,
				EndTime = h.StartTime,
				Position = h.Position,
				NewCombo = h.NewCombo,
				ComboOffset = h.ComboOffset,
				Sound = h.Sound,
				NodeSounds = h.NodeSounds,
				Scale = d.Scale,
			};
			if (h.IsSlider && h.Path != null && h.Path.CalculatedPath.Count > 0)
			{
				o.Type = TapObjectType.Slider;
				o.Path = h.Path;
				o.RepeatCount = h.RepeatCount;
				ApplySliderDefaults(o, h, map, d);
			}
			else if (h.IsSpinner || h.IsHold)
			{
				o.Type = TapObjectType.Spinner;
				o.Position = SpinnerCentre;
				o.EndTime = h.EndTime;
				double minRps = LegacyBeatmap.DifficultyRange(map.OverallDifficulty, 90, 150, 225) / 60;
				double maxRps = LegacyBeatmap.DifficultyRange(map.OverallDifficulty, 250, 380, 430) / 60;
				double seconds = o.Duration / 1000;
				const double durationError = 0.0001;
				o.SpinsRequired = (int)(minRps * seconds + durationError);
				o.MaximumBonusSpins = Math.Max(0, (int)(maxRps * seconds + durationError) - o.SpinsRequired - 2);
				o.Spin = new SpinHistory();
			}
			else o.Type = TapObjectType.Circle;
			list.Add(o);
		}

		// OsuBeatmapProcessor.PreProcess: the first object and the first object after a spinner start a new combo.
		TapObject last = null;
		foreach (var o in list)
		{
			if (o.Type != TapObjectType.Spinner && (last == null || last.Type == TapObjectType.Spinner)) o.NewCombo = true;
			last = o;
		}
		last = null;
		foreach (var o in list)
		{
			int index = last?.ComboIndex ?? 0;
			int indexWithOffsets = last?.ComboIndexWithOffsets ?? 0;
			int inCurrentCombo = last != null ? last.IndexInCurrentCombo + 1 : 0;
			if (o.Type != TapObjectType.Spinner && (o.NewCombo || last == null || last.Type == TapObjectType.Spinner))
			{
				inCurrentCombo = 0;
				index++;
				indexWithOffsets += o.ComboOffset + 1;
			}
			o.ComboIndex = index;
			o.ComboIndexWithOffsets = indexWithOffsets;
			o.IndexInCurrentCombo = inCurrentCombo;
			last = o;
		}

		ApplyStacking(map, list, d);
		for (int i = 0; i < list.Count; i++) list[i].Index = i;
		return list;
	}

	private static void ApplySliderDefaults(TapObject o, LegacyHitObject h, LegacyBeatmap map, Difficulty d)
	{
		var timing = map.ControlPoints.TimingAt(o.StartTime);
		// LegacyRulesetExtensions.GetPrecisionAdjustedBeatLength (osu!: slider velocity 0.1x..10x)
		double svAsBeatLength = -100 / h.SliderVelocity;
		double bpmMultiplier = svAsBeatLength < 0 ? Math.Clamp((float)-svAsBeatLength, 10, 1000) / 100.0 : 1;
		o.Velocity = 100 * map.SliderMultiplier / (timing.BeatLength * bpmMultiplier);
		double scoringDistance = o.Velocity * timing.BeatLength;
		o.TickDistance = h.GenerateTicks ? scoringDistance / map.SliderTickRate : double.PositiveInfinity;
		o.EndTime = o.StartTime + o.SpanCount * o.Path.Distance / o.Velocity;

		// SliderEventGenerator.Generate
		double spanDuration = o.SpanDuration;
		double length = Math.Min(100000, o.Path.Distance);
		double tickDistance = Math.Clamp(o.TickDistance, 0, length);
		double minDistanceFromEnd = o.Velocity * 10;

		o.Nested.Add(new TapNested { Kind = TapNestedKind.Head, Time = o.StartTime, PathProgress = 0, SpanStartTime = o.StartTime, Preempt = d.Preempt });
		for (int span = 0; span < o.SpanCount; span++)
		{
			double spanStartTime = o.StartTime + span * spanDuration;
			bool reversed = span % 2 == 1;
			var ticks = new List<TapNested>();
			if (tickDistance != 0)
			{
				for (double dist = tickDistance; dist <= length; dist += tickDistance)
				{
					if (dist >= length - minDistanceFromEnd) break;
					double pathProgress = dist / length;
					double timeProgress = reversed ? 1 - pathProgress : pathProgress;
					double time = spanStartTime + timeProgress * spanDuration;
					// SliderTick.ApplyDefaultsToSelf
					double offset = span > 0 ? 200 : d.Preempt * 0.66f;
					ticks.Add(new TapNested
					{
						Kind = TapNestedKind.Tick, Time = time, PathProgress = pathProgress, SpanIndex = span,
						SpanStartTime = spanStartTime, Preempt = (time - spanStartTime) / 2 + offset,
					});
				}
				if (reversed) ticks.Reverse();
			}
			o.Nested.AddRange(ticks);
			if (span < o.SpanCount - 1)
			{
				o.Nested.Add(new TapNested
				{
					Kind = TapNestedKind.Repeat, Time = o.StartTime + (span + 1) * spanDuration, PathProgress = (span + 1) % 2,
					SpanIndex = span, SpanStartTime = spanStartTime,
					// SliderEndCircle: the first repeat fades in with the slider, later ones right after the previous one on that end.
					Preempt = span > 0 ? spanDuration * 2 : d.Preempt + (o.StartTime + (span + 1) * spanDuration - o.StartTime),
				});
			}
		}
		o.Nested.Add(new TapNested
		{
			Kind = TapNestedKind.Tail, Time = o.StartTime + o.SpanCount * spanDuration, PathProgress = o.SpanCount % 2,
			SpanIndex = o.SpanCount - 1, SpanStartTime = o.StartTime + (o.SpanCount - 1) * spanDuration, Preempt = d.Preempt + o.Duration,
		});
	}

	// ── Stacking (OsuBeatmapProcessor.ApplyStacking) ──

	private static float StackThreshold(LegacyBeatmap map, Difficulty d) => (int)d.Preempt * map.StackLeniency;

	private static void ApplyStacking(LegacyBeatmap map, List<TapObject> objects, Difficulty d)
	{
		if (objects.Count == 0) return;
		foreach (var h in objects) h.StackHeight = 0;
		if (map.FormatVersion >= 6) ApplyStackingNew(map, objects, d, 0, objects.Count - 1);
		else ApplyStackingOld(map, objects, d);
	}

	private static void ApplyStackingNew(LegacyBeatmap map, List<TapObject> objects, Difficulty d, int startIndex, int endIndex)
	{
		float stackThreshold = StackThreshold(map, d);
		int extendedEndIndex = endIndex;
		if (endIndex < objects.Count - 1)
		{
			for (int i = endIndex; i >= startIndex; i--)
			{
				int stackBaseIndex = i;
				for (int n = stackBaseIndex + 1; n < objects.Count; n++)
				{
					var stackBase = objects[stackBaseIndex];
					if (stackBase.Type == TapObjectType.Spinner) break;
					var objectN = objects[n];
					if (objectN.Type == TapObjectType.Spinner) continue;
					if (objectN.StartTime - stackBase.EndTime > stackThreshold) break;
					if (stackBase.Position.DistanceTo(objectN.Position) < StackDistance
						|| (stackBase.Type == TapObjectType.Slider && stackBase.EndPosition.DistanceTo(objectN.Position) < StackDistance))
					{
						stackBaseIndex = n;
						objectN.StackHeight = 0;
					}
				}
				if (stackBaseIndex > extendedEndIndex)
				{
					extendedEndIndex = stackBaseIndex;
					if (extendedEndIndex == objects.Count - 1) break;
				}
			}
		}

		int extendedStartIndex = startIndex;
		for (int i = extendedEndIndex; i > startIndex; i--)
		{
			int n = i;
			var objectI = objects[i];
			if (objectI.StackHeight != 0 || objectI.Type == TapObjectType.Spinner) continue;

			if (objectI.Type == TapObjectType.Circle)
			{
				while (--n >= 0)
				{
					var objectN = objects[n];
					if (objectN.Type == TapObjectType.Spinner) continue;
					if ((int)objectI.StartTime - (int)objectN.EndTime > stackThreshold) break;
					if (n < extendedStartIndex)
					{
						objectN.StackHeight = 0;
						extendedStartIndex = n;
					}
					if (objectN.Type == TapObjectType.Slider && objectN.EndPosition.DistanceTo(objectI.Position) < StackDistance)
					{
						int offset = objectI.StackHeight - objectN.StackHeight + 1;
						for (int j = n + 1; j <= i; j++)
						{
							var objectJ = objects[j];
							if (objectN.EndPosition.DistanceTo(objectJ.Position) < StackDistance)
								objectJ.StackHeight -= offset;
						}
						break;
					}
					if (objectN.Position.DistanceTo(objectI.Position) < StackDistance)
					{
						objectN.StackHeight = objectI.StackHeight + 1;
						objectI = objectN;
					}
				}
			}
			else if (objectI.Type == TapObjectType.Slider)
			{
				while (--n >= startIndex)
				{
					var objectN = objects[n];
					if (objectN.Type == TapObjectType.Spinner) continue;
					if (objectI.StartTime - objectN.StartTime > stackThreshold) break;
					if (objectN.EndPosition.DistanceTo(objectI.Position) < StackDistance)
					{
						objectN.StackHeight = objectI.StackHeight + 1;
						objectI = objectN;
					}
				}
			}
		}
	}

	private static void ApplyStackingOld(LegacyBeatmap map, List<TapObject> objects, Difficulty d)
	{
		float stackThreshold = StackThreshold(map, d);
		for (int i = 0; i < objects.Count; i++)
		{
			var curr = objects[i];
			if (curr.StackHeight != 0 && curr.Type != TapObjectType.Slider) continue;
			double startTime = curr.EndTime;
			int sliderStack = 0;
			for (int j = i + 1; j < objects.Count; j++)
			{
				if (objects[j].StartTime - stackThreshold > startTime) break;
				var position2 = curr.Type == TapObjectType.Slider ? curr.Position + curr.Path.PositionAt(1) : curr.Position;
				if (objects[j].Position.DistanceTo(curr.Position) < StackDistance)
				{
					curr.StackHeight++;
					startTime = objects[j].StartTime;
				}
				else if (objects[j].Position.DistanceTo(position2) < StackDistance)
				{
					sliderStack++;
					objects[j].StackHeight -= sliderStack;
					startTime = objects[j].StartTime;
				}
			}
		}
	}
}
