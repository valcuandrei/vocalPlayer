using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VocalPlayer.UI;

/// <summary>The player's controls. There is one instance, which moves between the window and the fullscreen overlay.</summary>
public partial class ControlBar : UserControl
{
	private readonly MainViewModel _viewModel;
	private bool _showingPosition;
	private string _status = "";

	public ControlBar(MainViewModel viewModel)
	{
		_viewModel = viewModel;
		DataContext = viewModel;
		InitializeComponent();

		viewModel.PropertyChanged += OnPropertyChanged;
		// Any change not made below is user input. While the thumb is held, wait for its release.
		Position.ValueChanged += (_, _) =>
		{
			if (!_showingPosition && !Position.IsMouseCaptureWithin) viewModel.PositionSeconds = Position.Value;
		};
		Position.LostMouseCapture += (_, _) => viewModel.PositionSeconds = Position.Value;
	}

	private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(MainViewModel.PositionSeconds) && !Position.IsMouseCaptureWithin)
		{
			_showingPosition = true;
			Position.Value = _viewModel.PositionSeconds;
			_showingPosition = false;
		}
		else if (e.PropertyName is nameof(MainViewModel.Status) && _viewModel.Status != _status)
		{
			_status = _viewModel.Status;
			Announce(StatusText);
		}
	}

	/// <summary>WPF does not tell screen readers about live regions by itself.</summary>
	public static void Announce(TextBlock text) => text.Dispatcher.BeginInvoke(() =>
		UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
}
