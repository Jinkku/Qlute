// Ported from osu! (https://github.com/ppy/osu) SliderPath and osu-framework PathApproximator,
// Copyright (c) ppy Pty Ltd <contact@ppy.sh>, licensed under the MIT Licence.
using Godot;
using System;
using System.Collections.Generic;

namespace Qlute.Rules;

public enum OsuSplineKind { Catmull, BSpline, Linear, PerfectCurve }

public readonly struct OsuPathType : IEquatable<OsuPathType>
{
	public readonly OsuSplineKind Kind;
	/// <summary>B-spline degree; null for a plain bezier.</summary>
	public readonly int? Degree;
	private OsuPathType(OsuSplineKind kind, int? degree = null) { Kind = kind; Degree = degree; }

	public static readonly OsuPathType Catmull = new(OsuSplineKind.Catmull);
	public static readonly OsuPathType Bezier = new(OsuSplineKind.BSpline);
	public static readonly OsuPathType Linear = new(OsuSplineKind.Linear);
	public static readonly OsuPathType PerfectCurve = new(OsuSplineKind.PerfectCurve);
	public static OsuPathType BSpline(int degree) => new(OsuSplineKind.BSpline, degree);

	public bool Equals(OsuPathType o) => Kind == o.Kind && Degree == o.Degree;
	public override bool Equals(object obj) => obj is OsuPathType o && Equals(o);
	public override int GetHashCode() => HashCode.Combine(Kind, Degree);
}

/// <summary>A slider's path in osu! playfield units, relative to the slider's position (osu! SliderPath).</summary>
public sealed class OsuSliderPath
{
	public sealed class ControlPoint
	{
		public Vector2 Position;
		public OsuPathType? Type;
	}

	public readonly List<ControlPoint> ControlPoints;
	public readonly double? ExpectedDistance;

	private readonly List<Vector2> calculatedPath = new();
	private readonly List<double> cumulativeLength = new();
	private double optimisedLength;

	public IReadOnlyList<Vector2> CalculatedPath => calculatedPath;
	public double Distance => cumulativeLength.Count == 0 ? 0 : cumulativeLength[^1];

	public OsuSliderPath(List<ControlPoint> controlPoints, double? expectedDistance)
	{
		ControlPoints = controlPoints;
		ExpectedDistance = expectedDistance;
		CalculatePath();
		CalculateLength();
	}

	/// <summary>Position at a 0..1 progress along the path.</summary>
	public Vector2 PositionAt(double progress)
	{
		double d = Math.Clamp(progress, 0, 1) * Distance;
		return InterpolateVertices(IndexOfDistance(d), d);
	}

	/// <summary>The path between two progress values (for snaking slider bodies).</summary>
	public void GetPathToProgress(List<Vector2> path, double p0, double p1)
	{
		double d0 = Math.Clamp(p0, 0, 1) * Distance, d1 = Math.Clamp(p1, 0, 1) * Distance;
		path.Clear();
		int i = 0;
		for (; i < calculatedPath.Count && cumulativeLength[i] < d0; ++i) { }
		path.Add(InterpolateVertices(i, d0));
		for (; i < calculatedPath.Count && cumulativeLength[i] <= d1; ++i) path.Add(calculatedPath[i]);
		path.Add(InterpolateVertices(i, d1));
	}

	/// <summary>
	/// Every path vertex with its distance along the path: the same table <see cref="PositionAt"/> and
	/// <see cref="GetPathToProgress"/> interpolate, so progress * <see cref="Distance"/> lands on the same spot.
	/// </summary>
	public void GetVerticesWithDistance(List<Vector2> points, List<float> distances)
	{
		points.Clear();
		distances.Clear();
		int n = Math.Min(calculatedPath.Count, cumulativeLength.Count);
		for (int i = 0; i < n; i++)
		{
			points.Add(calculatedPath[i]);
			distances.Add((float)cumulativeLength[i]);
		}
	}

	private void CalculatePath()
	{
		calculatedPath.Clear();
		optimisedLength = 0;
		if (ControlPoints.Count == 0) return;

		var vertices = new Vector2[ControlPoints.Count];
		for (int i = 0; i < ControlPoints.Count; i++) vertices[i] = ControlPoints[i].Position;

		int start = 0;
		for (int i = 0; i < ControlPoints.Count; i++)
		{
			if (ControlPoints[i].Type == null && i < ControlPoints.Count - 1) continue;

			var segment = vertices.AsSpan().Slice(start, i - start + 1);
			var segmentType = ControlPoints[start].Type ?? OsuPathType.Linear;

			if (segment.Length == 1)
				calculatedPath.Add(segment[0]);
			else if (segment.Length > 1)
			{
				var subPath = CalculateSubPath(segment, segmentType);
				bool skipFirst = calculatedPath.Count > 0 && subPath.Count > 0 && calculatedPath[^1] == subPath[0];
				for (int j = skipFirst ? 1 : 0; j < subPath.Count; j++) calculatedPath.Add(subPath[j]);
			}
			start = i;
		}
	}

	private List<Vector2> CalculateSubPath(ReadOnlySpan<Vector2> points, OsuPathType type)
	{
		switch (type.Kind)
		{
			case OsuSplineKind.Linear:
				return new List<Vector2>(points.ToArray());

			case OsuSplineKind.PerfectCurve:
			{
				if (points.Length != 3) break;
				var arc = new CircularArc(points);
				if (!arc.IsValid) break;
				int subPoints = (2f * arc.Radius <= 0.1f) ? 2 : Math.Max(2, (int)Math.Ceiling(arc.ThetaRange / (2.0 * Math.Acos(1f - (0.1f / arc.Radius)))));
				if (subPoints >= 1000) break;
				var sub = PathApproximator.CircularArc(points);
				if (sub.Count == 0) break;
				return sub;
			}

			case OsuSplineKind.Catmull:
			{
				var sub = PathApproximator.Catmull(points);
				// osu!stable only keeps catmull vertices 6px apart; mirrored so "bulbs" don't extend the path (SliderPath.OptimiseCatmull).
				var optimised = new List<Vector2>(sub.Count);
				Vector2? lastStart = null;
				double removedSinceStart = 0;
				for (int i = 0; i < sub.Count; i++)
				{
					if (lastStart == null)
					{
						optimised.Add(sub[i]);
						lastStart = sub[i];
						continue;
					}
					double distFromStart = lastStart.Value.DistanceTo(sub[i]);
					removedSinceStart += sub[i - 1].DistanceTo(sub[i]);
					const int catmullSegmentLength = PathApproximator.CatmullDetail * 2;
					if (distFromStart > 6 || (i + 1) % catmullSegmentLength == 0 || i == sub.Count - 1)
					{
						optimised.Add(sub[i]);
						optimisedLength += removedSinceStart - distFromStart;
						lastStart = null;
						removedSinceStart = 0;
					}
				}
				return optimised;
			}
		}
		return PathApproximator.BSpline(points, type.Degree ?? points.Length);
	}

	private void CalculateLength()
	{
		double calculatedLength = optimisedLength;
		cumulativeLength.Clear();
		cumulativeLength.Add(0);
		for (int i = 0; i < calculatedPath.Count - 1; i++)
		{
			calculatedLength += (calculatedPath[i + 1] - calculatedPath[i]).Length();
			cumulativeLength.Add(calculatedLength);
		}

		if (ExpectedDistance is double expected && calculatedLength != expected)
		{
			// In osu-stable, if the last two path points of a slider are equal, extension is not performed.
			if (calculatedPath.Count >= 2 && calculatedPath[^1] == calculatedPath[^2] && expected > calculatedLength)
			{
				cumulativeLength.Add(calculatedLength);
				return;
			}

			cumulativeLength.RemoveAt(cumulativeLength.Count - 1);
			int pathEndIndex = calculatedPath.Count - 1;

			if (calculatedLength > expected)
			{
				while (cumulativeLength.Count > 0 && cumulativeLength[^1] >= expected)
				{
					cumulativeLength.RemoveAt(cumulativeLength.Count - 1);
					calculatedPath.RemoveAt(pathEndIndex--);
				}
			}

			if (pathEndIndex <= 0)
			{
				cumulativeLength.Add(0);
				return;
			}

			var dir = NormalizedOsuTK(calculatedPath[pathEndIndex] - calculatedPath[pathEndIndex - 1]);
			calculatedPath[pathEndIndex] = calculatedPath[pathEndIndex - 1] + dir * (float)(expected - cumulativeLength[^1]);
			cumulativeLength.Add(expected);
		}
	}

	/// <summary>osuTK's Vector2.Normalized (multiplies by 1/length; Godot divides, which rounds differently).</summary>
	private static Vector2 NormalizedOsuTK(Vector2 v)
	{
		float scale = 1.0f / MathF.Sqrt(v.X * v.X + v.Y * v.Y);
		return new Vector2(v.X * scale, v.Y * scale);
	}

	private int IndexOfDistance(double d)
	{
		int i = cumulativeLength.BinarySearch(d);
		return i < 0 ? ~i : i;
	}

	private Vector2 InterpolateVertices(int i, double d)
	{
		if (calculatedPath.Count == 0) return Vector2.Zero;
		if (i <= 0) return calculatedPath[0];
		if (i >= calculatedPath.Count) return calculatedPath[^1];
		var p0 = calculatedPath[i - 1];
		var p1 = calculatedPath[i];
		double d0 = cumulativeLength[i - 1], d1 = cumulativeLength[i];
		if (Math.Abs(d0 - d1) <= 1e-7) return p0;
		double w = (d - d0) / (d1 - d0);
		return p0 + (p1 - p0) * (float)w;
	}

	internal readonly struct CircularArc
	{
		public readonly bool IsValid;
		public readonly double ThetaStart, ThetaRange, Direction;
		public readonly float Radius;
		public readonly Vector2 Centre;

		public CircularArc(ReadOnlySpan<Vector2> p)
		{
			Vector2 a = p[0], b = p[1], c = p[2];
			IsValid = false; ThetaStart = ThetaRange = Direction = 0; Radius = 0; Centre = default;
			// Degenerate triangle: fall back to a numerically stable bezier.
			if (Math.Abs((b.Y - a.Y) * (c.X - a.X) - (b.X - a.X) * (c.Y - a.Y)) <= 1e-3f) return;

			float d = 2 * (a.X * (b - c).Y + b.X * (c - a).Y + c.X * (a - b).Y);
			float aSq = a.LengthSquared(), bSq = b.LengthSquared(), cSq = c.LengthSquared();
			Centre = new Vector2(
				aSq * (b - c).Y + bSq * (c - a).Y + cSq * (a - b).Y,
				aSq * (c - b).X + bSq * (a - c).X + cSq * (b - a).X) / d;

			Vector2 dA = a - Centre, dC = c - Centre;
			Radius = dA.Length();
			ThetaStart = Math.Atan2(dA.Y, dA.X);
			double thetaEnd = Math.Atan2(dC.Y, dC.X);
			while (thetaEnd < ThetaStart) thetaEnd += 2 * Math.PI;

			Direction = 1;
			ThetaRange = thetaEnd - ThetaStart;
			var orthoAtoC = c - a;
			orthoAtoC = new Vector2(orthoAtoC.Y, -orthoAtoC.X);
			if (orthoAtoC.Dot(b - a) < 0)
			{
				Direction = -Direction;
				ThetaRange = 2 * Math.PI - ThetaRange;
			}
			IsValid = true;
		}
	}
}

/// <summary>Curve flattening, as osu-framework's PathApproximator does it.</summary>
public static class PathApproximator
{
	private const float BezierTolerance = 0.25f;
	public const int CatmullDetail = 50;
	private const float CircularArcTolerance = 0.1f;

	public static List<Vector2> BSpline(ReadOnlySpan<Vector2> controlPoints, int degree)
	{
		if (controlPoints.Length < 2)
			return controlPoints.Length == 0 ? new List<Vector2>() : new List<Vector2> { controlPoints[0] };

		degree = Math.Clamp(degree, 1, controlPoints.Length - 1);
		var output = new List<Vector2>();
		int pointCount = controlPoints.Length - 1;
		var toFlatten = BSplineToBezier(controlPoints, degree);
		var freeBuffers = new Stack<Vector2[]>();

		var subdivisionBuffer1 = new Vector2[degree + 1];
		var subdivisionBuffer2 = new Vector2[degree * 2 + 1];
		var leftChild = subdivisionBuffer2;

		while (toFlatten.Count > 0)
		{
			var parent = toFlatten.Pop();
			if (BezierIsFlatEnough(parent))
			{
				BezierApproximate(parent, output, subdivisionBuffer1, subdivisionBuffer2, degree + 1);
				freeBuffers.Push(parent);
				continue;
			}
			var rightChild = freeBuffers.Count > 0 ? freeBuffers.Pop() : new Vector2[degree + 1];
			BezierSubdivide(parent, leftChild, rightChild, subdivisionBuffer1, degree + 1);
			for (int i = 0; i < degree + 1; ++i) parent[i] = leftChild[i];
			toFlatten.Push(rightChild);
			toFlatten.Push(parent);
		}
		output.Add(controlPoints[pointCount]);
		return output;
	}

	/// <summary>Splits a B-spline into bezier pieces (pushed so the first piece is on top).</summary>
	private static Stack<Vector2[]> BSplineToBezier(ReadOnlySpan<Vector2> controlPoints, int degree)
	{
		var result = new Stack<Vector2[]>();
		int pointCount = controlPoints.Length - 1;
		var points = controlPoints.ToArray();

		if (degree == pointCount)
		{
			result.Push(points);
			return result;
		}

		// Knot insertion (Boehm) turning each uniform B-spline span into a bezier.
		var pieces = new List<Vector2[]>();
		for (int i = 0; i < pointCount - degree; i++)
		{
			var subBezier = new Vector2[degree + 1];
			subBezier[0] = points[i];
			for (int j = 0; j < degree - 1; j++)
			{
				subBezier[j + 1] = points[i + 1];
				for (int k = 1; k < degree - j; k++)
				{
					int l = Math.Min(k, pointCount - degree - i);
					points[i + k] = (l * points[i + k] + points[i + k + 1]) / (l + 1);
				}
			}
			subBezier[degree] = points[i + 1];
			pieces.Add(subBezier);
		}
		pieces.Add(points[(pointCount - degree)..]);
		for (int i = pieces.Count - 1; i >= 0; i--) result.Push(pieces[i]);
		return result;
	}

	private static bool BezierIsFlatEnough(Vector2[] cp)
	{
		for (int i = 1; i < cp.Length - 1; i++)
			if ((cp[i - 1] - 2 * cp[i] + cp[i + 1]).LengthSquared() > BezierTolerance * BezierTolerance * 4)
				return false;
		return true;
	}

	private static void BezierSubdivide(Vector2[] cp, Vector2[] l, Vector2[] r, Vector2[] subdivisionBuffer, int count)
	{
		var midpoints = subdivisionBuffer;
		for (int i = 0; i < count; ++i) midpoints[i] = cp[i];
		for (int i = 0; i < count; i++)
		{
			l[i] = midpoints[0];
			r[count - i - 1] = midpoints[count - i - 1];
			for (int j = 0; j < count - i - 1; j++)
				midpoints[j] = (midpoints[j] + midpoints[j + 1]) / 2;
		}
	}

	private static void BezierApproximate(Vector2[] cp, List<Vector2> output, Vector2[] subdivisionBuffer1, Vector2[] subdivisionBuffer2, int count)
	{
		var l = subdivisionBuffer2;
		var r = subdivisionBuffer1;
		BezierSubdivide(cp, l, r, subdivisionBuffer1, count);
		for (int i = 0; i < count - 1; ++i) l[count + i] = r[i + 1];
		output.Add(cp[0]);
		for (int i = 1; i < count - 1; ++i)
		{
			int index = 2 * i;
			output.Add(0.25f * (l[index - 1] + 2 * l[index] + l[index + 1]));
		}
	}

	public static List<Vector2> Catmull(ReadOnlySpan<Vector2> cp)
	{
		var result = new List<Vector2>((cp.Length - 1) * CatmullDetail * 2);
		for (int i = 0; i < cp.Length - 1; i++)
		{
			var v1 = i > 0 ? cp[i - 1] : cp[i];
			var v2 = cp[i];
			var v3 = i < cp.Length - 1 ? cp[i + 1] : v2 + v2 - v1;
			var v4 = i < cp.Length - 2 ? cp[i + 2] : v3 + v3 - v2;
			for (int c = 0; c < CatmullDetail; c++)
			{
				result.Add(CatmullPoint(v1, v2, v3, v4, (float)c / CatmullDetail));
				result.Add(CatmullPoint(v1, v2, v3, v4, (float)(c + 1) / CatmullDetail));
			}
		}
		return result;
	}

	private static Vector2 CatmullPoint(Vector2 v1, Vector2 v2, Vector2 v3, Vector2 v4, float t)
	{
		float t2 = t * t, t3 = t * t2;
		return new Vector2(
			0.5f * (2f * v2.X + (-v1.X + v3.X) * t + (2f * v1.X - 5f * v2.X + 4f * v3.X - v4.X) * t2 + (-v1.X + 3f * v2.X - 3f * v3.X + v4.X) * t3),
			0.5f * (2f * v2.Y + (-v1.Y + v3.Y) * t + (2f * v1.Y - 5f * v2.Y + 4f * v3.Y - v4.Y) * t2 + (-v1.Y + 3f * v2.Y - 3f * v3.Y + v4.Y) * t3));
	}

	public static List<Vector2> CircularArc(ReadOnlySpan<Vector2> cp)
	{
		var pr = new OsuSliderPath.CircularArc(cp);
		if (!pr.IsValid) return BSpline(cp, cp.Length);
		int amountPoints = 2 * pr.Radius <= CircularArcTolerance ? 2 : Math.Max(2, (int)Math.Ceiling(pr.ThetaRange / (2 * Math.Acos(1 - CircularArcTolerance / pr.Radius))));
		var output = new List<Vector2>(amountPoints);
		for (int i = 0; i < amountPoints; ++i)
		{
			double fract = (double)i / (amountPoints - 1);
			double theta = pr.ThetaStart + pr.Direction * fract * pr.ThetaRange;
			output.Add(pr.Centre + new Vector2((float)Math.Cos(theta), (float)Math.Sin(theta)) * pr.Radius);
		}
		return output;
	}
}
