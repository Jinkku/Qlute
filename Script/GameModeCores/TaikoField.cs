using Godot;

/// <summary>
/// Draw layer for the osu!taiko mode, covering the TaikoTable bar: notes, drum rolls, swells, bar lines,
/// judgements and (with an osu! skin) the skin's playfield, drum and hit target. Drawn by <see cref="TaikoGameCore.DrawField"/>.
/// </summary>
public partial class TaikoField : Control
{
	public TaikoGameCore Core { get; set; }

	public override void _Ready()
	{
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		MouseFilter = MouseFilterEnum.Ignore;
		TextureFilter = TextureFilterEnum.LinearWithMipmaps;
	}

	public override void _Process(double delta) => QueueRedraw();

	public override void _Draw() => Core?.DrawField(this);
}
