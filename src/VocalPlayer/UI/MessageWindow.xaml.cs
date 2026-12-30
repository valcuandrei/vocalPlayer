using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using VocalPlayer.Localization;

namespace VocalPlayer.UI;

/// <summary>Replaces the Windows message box, whose buttons are in the language of Windows and ignore the interface size.</summary>
public partial class MessageWindow : Window
{
	internal MessageWindow(string text, bool question, double scale)
	{
		InitializeComponent();
		Native.UseDarkTitleBar(this);
		Message.Text = text;
		Accept.Content = Localizer.Text(question ? "Yes" : "Ok");
		Decline.Visibility = question ? Visibility.Visible : Visibility.Collapsed;
		Accept.IsCancel = !question;
		// Nothing is deleted by pressing Enter too early. The screen reader reads the text along with the button.
		var first = question ? Decline : Accept;
		AutomationProperties.SetHelpText(first, text);
		Loaded += (_, _) => first.Focus();
		Body.LayoutTransform = new ScaleTransform(scale, scale);
		MaxWidth = SystemParameters.WorkArea.Width;
		MaxHeight = SystemParameters.WorkArea.Height;
	}

	/// <returns>True when a question was answered with yes.</returns>
	public static bool Show(string text, bool question, double scale)
	{
		var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
		var window = new MessageWindow(text, question, scale)
		{
			Owner = owner,
			WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
		};
		return window.ShowDialog() == true;
	}

	private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
