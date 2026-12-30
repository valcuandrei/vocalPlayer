using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VocalPlayer.Localization;
using VocalPlayer.UI;

namespace VocalPlayer;

public partial class SettingsWindow : Window
{
	private readonly MainViewModel _viewModel;
	private readonly Dictionary<UserAction, Button> _shortcutButtons = [];
	private UserAction? _capturing;
	private double _scale;

	public SettingsWindow(MainViewModel viewModel)
	{
		_viewModel = viewModel;
		DataContext = viewModel;
		InitializeComponent();
		Native.UseDarkTitleBar(this);
		ApplyScale();
		CreateShortcutList();

		viewModel.PropertyChanged += OnViewModelChanged;
		viewModel.VoiceManager.PropertyChanged += OnVoicesChanged;
		viewModel.ShortcutsReset += ShowShortcuts;
		Closed += (_, _) =>
		{
			viewModel.PropertyChanged -= OnViewModelChanged;
			viewModel.VoiceManager.PropertyChanged -= OnVoicesChanged;
			viewModel.ShortcutsReset -= ShowShortcuts;
		};
		KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
		Tabs.SelectionChanged += (_, e) => { if (e.Source == Tabs && StorageTab.IsSelected) _ = viewModel.UpdateCacheSizeAsync(); };
		Loaded += (_, _) => ((TabItem)Tabs.Items[0]).Focus();
	}

	private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is "" or nameof(MainViewModel.ScaleFactor)) ApplyScale();
		if (e.PropertyName is not nameof(MainViewModel.InterfaceLanguage)) return;
		ShortcutMessage.Text = "";
		ShowShortcuts();
	}

	private void OnVoicesChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(VoiceManagerViewModel.Message)) ControlBar.Announce(VoiceMessage);
	}

	private void ApplyScale()
	{
		if (_scale == _viewModel.ScaleFactor) return;
		_scale = _viewModel.ScaleFactor;
		WindowScale.SetMinimum(this, new Size(520, 400), _scale);
		WindowScale.Grow(this, new Size(900, 720), _scale);
		Tabs.LayoutTransform = new ScaleTransform(_scale, _scale);
	}

	private void CreateShortcutList()
	{
		foreach (var action in _viewModel.Shortcuts.Actions)
		{
			var button = new Button { Width = 260 };
			button.Click += (_, _) => Capture(action);
			button.PreviewKeyDown += (_, e) => { if (_capturing == action) OnShortcutKey(action, e); };
			button.LostKeyboardFocus += (_, _) => { if (_capturing == action) Capture(null); };
			var label = new TextBlock { Style = (Style)FindResource("Text") };
			label.SetBinding(TextBlock.TextProperty, new Binding($"[{action.NameKey}]") { Source = Localizer.Instance, Mode = BindingMode.OneWay });
			var row = new SideBySide { Margin = new Thickness(0, 0, 0, 6) };
			row.Children.Add(label);
			row.Children.Add(button);
			ShortcutList.Children.Add(row);
			_shortcutButtons[action] = button;
		}
		ShowShortcuts();
	}

	private void ShowShortcuts()
	{
		foreach (var (action, button) in _shortcutButtons)
		{
			var keys = _viewModel.Shortcuts.Get(action)?.DisplayName ?? Localizer.Text("ShortcutNone");
			button.Content = _capturing == action ? Localizer.Text("ShortcutPress") : keys;
			AutomationProperties.SetName(button, $"{action.Name}, {keys}");
		}
	}

	private void Capture(UserAction? action)
	{
		_capturing = action;
		ShowShortcuts();
		if (action is null) return;
		ShortcutMessage.Text = Localizer.Text("ShortcutPrompt", action.Name);
		ControlBar.Announce(ShortcutMessage);
	}

	private void OnShortcutKey(UserAction action, KeyEventArgs e)
	{
		var shortcut = Shortcut.From(e);
		var remove = shortcut is { Key: Key.Delete or Key.Back, Modifiers: ModifierKeys.None };
		if (shortcut.Key == Key.Tab || (shortcut.Key == Key.F4 && shortcut.Modifiers == ModifierKeys.Alt)) return;
		e.Handled = true;
		if (shortcut.Key == Key.Escape) Capture(null);
		if (_capturing is null || (!remove && !shortcut.IsAllowed)) return; // for example Ctrl alone, before the actual key
		_capturing = null;
		var previous = _viewModel.Shortcuts.Set(action, remove ? null : shortcut);
		_viewModel.OnShortcutsChanged();
		ShowShortcuts();
		ShortcutMessage.Text = remove ? Localizer.Text("ShortcutRemoved", action.Name)
			: Localizer.Text("ShortcutChanged", action.Name, shortcut.DisplayName) + (previous is null ? "" : " " + Localizer.Text("ShortcutTaken", previous.Name));
		ControlBar.Announce(ShortcutMessage);
	}

	private void OnResetShortcuts(object sender, RoutedEventArgs e)
	{
		_viewModel.Shortcuts.Reset();
		_viewModel.OnShortcutsChanged();
		ShowShortcuts();
		ShortcutMessage.Text = Localizer.Text("ShortcutsRestored");
		ControlBar.Announce(ShortcutMessage);
	}
}
