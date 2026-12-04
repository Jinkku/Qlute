using Godot;
using System;

public partial class Mods : PanelContainer
{
	private SettingsOperator SettingsOperator { get; set; }
	private GridContainer ModEntry { get; set; }
	private float _columnsFor = -1;
	public override void _Ready()
	{
		SettingsOperator = GetNode<SettingsOperator>("/root/SettingsOperator");
		ModEntry = GetNode<GridContainer>("ModsEntries");
	}

	public override void _Process(double delta)
	{
		// The width the anchors give us, not Size: Size can't go below the grid's minimum, so
		// columns worked out from it never shrink and the list spills past the screen edge.
		var parent = GetParentControl();
		if (parent == null || ModEntry == null) return;
		float width = parent.Size.X * (AnchorRight - AnchorLeft) + OffsetRight - OffsetLeft;
		if (Mathf.IsEqualApprox(width, _columnsFor)) return;
		_columnsFor = width;
		UpdateColumns(width);
	}

	private void UpdateColumns(float width)
	{
		var style = GetThemeStylebox("panel");
		if (style != null) width -= style.GetMargin(Side.Left) + style.GetMargin(Side.Right);
		float sep = ModEntry.GetThemeConstant("h_separation");
		float cell = 0;
		foreach (var child in ModEntry.GetChildren())
			if (child is Control c) cell = Math.Max(cell, c.GetCombinedMinimumSize().X);
		if (cell <= 0) return;
		ModEntry.Columns = Math.Max(1, (int)((width + sep) / (cell + sep)));
	}

	private void _on_resized() { _columnsFor = -1; }
	private void _reset()
	{
		ModsOperator.Reset();
		GD.Print("Mods Reset");
	}
}
