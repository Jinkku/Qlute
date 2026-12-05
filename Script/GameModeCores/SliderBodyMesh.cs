using Godot;
using Qlute.Rules;
using System;
using System.Collections.Generic;

/// <summary>
/// Builds a Tap! slider body as one static mesh for Shaders/SliderBodyMesh.gdshader, once per slider.
/// The mesh is in osu! units relative to the slider's start, so the node's transform places it on screen; snaking only
/// changes shader uniforms (no geometry is rebuilt while the slider is on screen).
///
/// The look is the same stack of bands the body always had: each band is the whole body at some fraction of its width,
/// filled with one value (the distance from the edge that SliderBody.gdshader turns into colours), drawn from the
/// outside in. A pixel ends up with the value of the deepest band covering it, so overlapping parts of the path never
/// fight; each band's edge is antialiased into the one below, like the old antialiased Line2Ds.
/// </summary>
public static class SliderBodyMesh
{
	private const float KindBody = 0, KindStartCap = 1, KindEndCap = 2;
	private const int CapSegments = 32;
	private const float MaxJoinStep = Mathf.Pi / 12f; // one fan triangle per 15 degrees of turn
	private const float MinJoinAngle = 0.001f;        // below this the gap on the outside of a bend is far under a pixel
	private const float MinSpacing = 0.5f;            // osu! units: closer path points add triangles but no shape

	/// <summary>(encoded distance from the edge, width as a fraction of the body diameter) for each band, outermost first.</summary>
	private static readonly (float p, float w)[] LegacyBands = BuildLegacyBands();
	private static readonly (float p, float w)[] QluteBands = BuildQluteBands();

	/// <summary>Qlute's slider body: shadow (outer 7%), a thin border, then a track shaded in 16 steps towards the middle.</summary>
	private static (float, float)[] BuildQluteBands()
	{
		const int steps = 16;
		var list = new List<(float, float)> { (0.03f, 1f), (0.09f, 0.93f) };
		for (int k = 0; k < steps; k++) list.Add((0.12f + 0.88f * (k + 0.5f) / steps, 0.84f * (1f - (float)k / steps)));
		return list.ToArray();
	}

	private static (float, float)[] BuildLegacyBands()
	{
		const float shadow = 1f - 59f / 64f, border = 0.1875f;
		const int steps = 8;
		var list = new List<(float, float)> { (shadow / 2f, 1f), ((shadow + border) / 2f, 1f - shadow) };
		for (int k = 0; k < steps; k++)
		{
			float p0 = border + (1f - border) * k / steps;
			list.Add((p0 + (1f - border) / steps / 2f, 1f - p0));
		}
		return list.ToArray();
	}

	private static readonly Vector2[] CapDirs = BuildCapDirs();

	private static Vector2[] BuildCapDirs()
	{
		var dirs = new Vector2[CapSegments];
		for (int i = 0; i < CapSegments; i++) dirs[i] = Vector2.FromAngle(Mathf.Tau * i / CapSegments);
		return dirs;
	}

	// Scratch buffers, reused between sliders (only ever touched from the main thread).
	private static readonly List<Vector2> RawPoints = new();
	private static readonly List<float> RawDist = new();
	private static readonly List<Vector2> Points = new();
	private static readonly List<float> Dist = new();
	private static readonly List<Vector2> Verts = new();
	private static readonly List<float> Custom0 = new();
	private static readonly List<float> Custom1 = new();
	private static readonly List<int> Indices = new();
	private static float _bandValue;

	/// <param name="path">The slider's path (osu! units, relative to its start).</param>
	/// <param name="radius">Body radius in osu! units (the hit circle radius).</param>
	/// <param name="legacy">osu! skin look (true) or Qlute's own look.</param>
	public static ArrayMesh Build(OsuSliderPath path, float radius, bool legacy)
	{
		path.GetVerticesWithDistance(RawPoints, RawDist);
		Simplify();
		Verts.Clear();
		Custom0.Clear();
		Custom1.Clear();
		Indices.Clear();

		foreach (var (p, wFraction) in legacy ? LegacyBands : QluteBands)
		{
			_bandValue = p;
			float w = radius * wFraction;
			for (int j = 0; j + 1 < Points.Count; j++) AddSegment(Points[j], Points[j + 1], Dist[j], Dist[j + 1], w);
			for (int j = 1; j + 1 < Points.Count; j++) AddJoin(Points[j - 1], Points[j], Points[j + 1], Dist[j], w);
			AddCap(KindStartCap, w);
			AddCap(KindEndCap, w);
		}

		var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = Verts.ToArray();
		arrays[(int)Mesh.ArrayType.Custom0] = Custom0.ToArray();
		arrays[(int)Mesh.ArrayType.Custom1] = Custom1.ToArray();
		arrays[(int)Mesh.ArrayType.Index] = Indices.ToArray();
		var format = (Mesh.ArrayFormat)(
			((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift) |
			((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift));
		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format);
		// The caps are moved along the path by the shader, so the computed bounds (caps around the start) are too small:
		// the slider's CanvasGroup would cut the end cap off. Cover the whole path plus the body radius.
		mesh.CustomAabb = PathBounds(radius);
		return mesh;
	}

	private static Aabb PathBounds(float radius)
	{
		if (Points.Count == 0) return new Aabb(new Vector3(-radius, -radius, 0), new Vector3(radius * 2, radius * 2, 0));
		Vector2 min = Points[0], max = Points[0];
		foreach (var p in Points)
		{
			min = min.Min(p);
			max = max.Max(p);
		}
		min -= new Vector2(radius, radius);
		max += new Vector2(radius, radius);
		return new Aabb(new Vector3(min.X, min.Y, 0), new Vector3(max.X - min.X, max.Y - min.Y, 0));
	}

	/// <summary>Drops points that sit on top of the previous one (keeps the first and last).</summary>
	private static void Simplify()
	{
		Points.Clear();
		Dist.Clear();
		for (int i = 0; i < RawPoints.Count; i++)
		{
			bool last = i == RawPoints.Count - 1;
			if (Points.Count > 0 && RawPoints[i].DistanceTo(Points[^1]) < MinSpacing)
			{
				if (!last || Points.Count == 1) continue;
				// Keep the true end point (and its distance) in place of the one just before it.
				Points[^1] = RawPoints[i];
				Dist[^1] = RawDist[i];
				continue;
			}
			Points.Add(RawPoints[i]);
			Dist.Add(RawDist[i]);
		}
	}

	/// <param name="rx">Position across the band, -1..1 from edge to edge (its length antialiases the band's edge).</param>
	private static int AddVertex(Vector2 pos, float rx, float ry, float along, float kind)
	{
		Verts.Add(pos);
		Custom0.Add(rx);
		Custom0.Add(ry);
		Custom0.Add(along);
		Custom0.Add(kind);
		Custom1.Add(_bandValue);
		return Verts.Count - 1;
	}

	private static void AddSegment(Vector2 a, Vector2 b, float da, float db, float w)
	{
		var u = b - a;
		float len = u.Length();
		if (len < 1e-4f) return;
		u /= len;
		var n = new Vector2(-u.Y, u.X);
		int i0 = AddVertex(a + n * w, 1, 0, da, KindBody);
		int i1 = AddVertex(a - n * w, -1, 0, da, KindBody);
		int i2 = AddVertex(b + n * w, 1, 0, db, KindBody);
		int i3 = AddVertex(b - n * w, -1, 0, db, KindBody);
		Indices.Add(i0); Indices.Add(i1); Indices.Add(i2);
		Indices.Add(i1); Indices.Add(i3); Indices.Add(i2);
	}

	/// <summary>Round join: fills the wedge on the outside of a bend at <paramref name="p"/>.</summary>
	private static void AddJoin(Vector2 prev, Vector2 p, Vector2 next, float d, float w)
	{
		var u0 = p - prev;
		var u1 = next - p;
		if (u0.LengthSquared() < 1e-8f || u1.LengthSquared() < 1e-8f) return;
		u0 = u0.Normalized();
		u1 = u1.Normalized();
		float cross = u0.X * u1.Y - u0.Y * u1.X;
		float turn = Mathf.Atan2(cross, u0.Dot(u1));
		if (Math.Abs(turn) < MinJoinAngle) return;
		// The outside of the bend is on the side the path turns away from.
		float side = cross > 0 ? -1f : 1f;
		var start = new Vector2(-u0.Y, u0.X) * side;
		int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn) / MaxJoinStep));
		int centre = AddVertex(p, 0, 0, d, KindBody);
		int prevRim = -1;
		for (int k = 0; k <= steps; k++)
		{
			var dir = start.Rotated(turn * k / steps);
			int rim = AddVertex(p + dir * w, dir.X, dir.Y, d, KindBody);
			if (prevRim >= 0) { Indices.Add(centre); Indices.Add(prevRim); Indices.Add(rim); }
			prevRim = rim;
		}
	}

	/// <summary>A disc around the origin; the shader moves it to the current start or end of the snaking body.</summary>
	private static void AddCap(float kind, float w)
	{
		int centre = AddVertex(Vector2.Zero, 0, 0, 0, kind);
		int first = Verts.Count;
		foreach (var dir in CapDirs) AddVertex(dir * w, dir.X, dir.Y, 0, kind);
		for (int k = 0; k < CapSegments; k++)
		{
			Indices.Add(centre);
			Indices.Add(first + k);
			Indices.Add(first + (k + 1) % CapSegments);
		}
	}
}
