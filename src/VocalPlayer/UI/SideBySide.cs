using System.Windows;
using System.Windows.Controls;

namespace VocalPlayer.UI;

/// <summary>A text and its controls. The controls move below the text when they would squeeze it, as at large interface sizes.</summary>
public sealed class SideBySide : Panel
{
	private const double Gap = 12;
	private const double NarrowestText = 220;

	private bool _stacked;

	protected override Size MeasureOverride(Size available)
	{
		var (text, controls) = (InternalChildren[0], InternalChildren[1]);
		controls.Measure(new Size(available.Width, double.PositiveInfinity));
		text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		var left = available.Width - controls.DesiredSize.Width - Gap;
		_stacked = left < Math.Min(NarrowestText, text.DesiredSize.Width);
		text.Measure(new Size(_stacked ? available.Width : left, double.PositiveInfinity));
		var (first, second) = (text.DesiredSize, controls.DesiredSize);
		return _stacked
			? new Size(Math.Max(first.Width, second.Width), first.Height + second.Height)
			: new Size(double.IsInfinity(available.Width) ? first.Width + Gap + second.Width : available.Width, Math.Max(first.Height, second.Height));
	}

	protected override Size ArrangeOverride(Size size)
	{
		var (text, controls) = (InternalChildren[0], InternalChildren[1]);
		var second = controls.DesiredSize;
		if (_stacked)
		{
			text.Arrange(new Rect(0, 0, size.Width, text.DesiredSize.Height));
			controls.Arrange(new Rect(0, text.DesiredSize.Height, Math.Min(second.Width, size.Width), second.Height));
		}
		else
		{
			text.Arrange(new Rect(0, 0, Math.Max(0, size.Width - second.Width - Gap), size.Height));
			controls.Arrange(new Rect(size.Width - second.Width, (size.Height - second.Height) / 2, second.Width, second.Height));
		}
		return size;
	}
}
