using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using VocalPlayer.Localization;

namespace VocalPlayer.UI;

/// <summary>A labelled number that can be typed, or changed with large buttons or the up and down keys.</summary>
public partial class NumberSetting : UserControl
{
	public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(NumberSetting), new PropertyMetadata("", OnChanged));
	public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(NumberSetting), new PropertyMetadata("", OnChanged));
	public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(NumberSetting),
		new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnChanged));

	public NumberSetting()
	{
		InitializeComponent();
		Show();
	}

	public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
	public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
	public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
	public double Minimum { get; set; }
	public double Maximum { get; set; } = 100;
	public double Step { get; set; } = 5;

	private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((NumberSetting)sender).Show();

	private void Show()
	{
		Number.Text = Value.ToString("0.##", CultureInfo.CurrentCulture);
		var name = Unit.Length > 0 ? $"{Label}, {Unit}" : Label;
		AutomationProperties.SetName(Number, name);
		AutomationProperties.SetName(Less, Localizer.Text("NumberLess", Label));
		AutomationProperties.SetName(More, Localizer.Text("NumberMore", Label));
	}

	private void Change(double value) => SetCurrentValue(ValueProperty, Math.Round(Math.Clamp(value, Minimum, Maximum), 2));

	private void Commit()
	{
		// Accept both decimal separators; none of these numbers needs grouping.
		if (double.TryParse(Number.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) Change(value);
		Show();
	}

	private void OnCommit(object sender, KeyboardFocusChangedEventArgs e) => Commit();
	private void OnLess(object sender, RoutedEventArgs e) => Change(Value - Step);
	private void OnMore(object sender, RoutedEventArgs e) => Change(Value + Step);

	private void OnKeyDown(object sender, KeyEventArgs e)
	{
		switch (e.Key)
		{
			case Key.Up: Commit(); Change(Value + Step); break;
			case Key.Down: Commit(); Change(Value - Step); break;
			case Key.Enter: Commit(); break;
			default: return;
		}
		e.Handled = true;
	}
}
