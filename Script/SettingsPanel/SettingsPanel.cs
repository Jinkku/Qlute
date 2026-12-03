using Godot;
using System;

public partial class SettingsPanel : Control
{
	[Signal]
	public delegate void UpdateInfoEventHandler();

	private SettingsOperator SettingsOperator { get; set; }
	public ScrollContainer Scrolls { get; set; }

	public override void _Ready()
	{
		Scrolls = GetNode<ScrollContainer>("Panels/Scroll");
		FitToPanel(GetNode("Panels/Scroll/Sections"));
	}

	/// <summary>
	/// Keeps every row inside the panel: long choices (skin names, audio devices) are cut short with "…"
	/// and long labels / switches wrap, instead of pushing the whole column past the panel's edge.
	/// </summary>
	private static void FitToPanel(Node node)
	{
		foreach (var child in node.GetChildren())
		{
			switch (child)
			{
				case OptionButton option:
					option.FitToLongestItem = false;
					option.ClipText = true;
					option.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
					option.TooltipText = option.Text;
					option.ItemSelected += i => option.TooltipText = option.GetItemText((int)i);
					break;
				case Button button when button.GetParent() is VBoxContainer:
					button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
					break;
				case Label label when label.GetParent() is VBoxContainer && label.AutowrapMode == TextServer.AutowrapMode.Off:
					label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
					break;
			}
			FitToPanel(child);
		}
	}
	private void _display()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Display").Position.Y;
	}

	private void _gameplay()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Gameplay").Position.Y;
	}
	private void _audio()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Audio").Position.Y;
	}
	private void _updates()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Updates").Position.Y;
	}
	private void _debug()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Debug").Position.Y;
	}
	private void _skinning()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Skinning").Position.Y;
	}
	private void _input()
	{
		Scrolls.GetVScrollBar().Value = GetNode<PanelContainer>("Panels/Scroll/Sections/Input").Position.Y;
	}
	public override void _Process(double delta)
	{
		Size = new Vector2(Size.X, GetViewportRect().Size.Y - (GetNode<ColorRect>("..").Position.Y + 50));
	}
	private void _SkinEditor()
	{	
		if (!Global._SkinStart) {
			var Settings = new Settings();
			Global._SkinStart = !Global._SkinStart;
			Settings.togglesettingspanel();
		}
	}
}
