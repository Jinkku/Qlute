using Godot;
using System;

public partial class CustomizeMenu : PanelContainer
{
	// Width of the customize side panel; the mod list gives up exactly this much room.
	private const float PanelWidth = 500f;
	private Tween _customizeTween;
	private Mods _modmenuPanel;
	private bool _isCustomizing = false;
	private ButtonFade customizebtn { get; set; }
	public override void _Ready()
	{
		_modmenuPanel = GetNode<Mods>("../Mods");
		customizebtn = GetNode<ButtonFade>("../Title/Info/Customize");
	}
	private void _customize()
	{
		_isCustomizing = !_isCustomizing;
		_customizeTween?.Kill();
		customizebtn.StringText = _isCustomizing ? "Close Customize" : "Customize";
		// Animate the anchored offsets (not size/position): the panels always land on the same
		// spot, however often it's toggled, and the mod grid can't push the list past the edge.
		float slide = _isCustomizing ? -PanelWidth : 0f;
		_customizeTween = CreateTween();
		_customizeTween.SetParallel(true);
		_customizeTween.SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		_customizeTween.TweenProperty(_modmenuPanel, "offset_right", slide, 0.5f);
		_customizeTween.TweenProperty(this, "offset_left", slide, 0.5f);
		_customizeTween.TweenProperty(this, "offset_right", slide + PanelWidth, 0.5f);
	}
}
