using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VocalPlayer.Localization;
using VocalPlayer.UI;

namespace VocalPlayer;

public partial class MainWindow : Window
{
	private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(4);

	private readonly ControlBar _controls;
	private readonly DispatcherTimer _hide;
	private SettingsWindow? _settings;
	private Window? _overlay;
	private bool _fullscreen;
	private bool _controlsHidden;
	private WindowState _previousState;
	private Point _lastMouse;
	private double _scale = 1;
	private string _notice = "";
	private string _startStatus = "";

	public MainWindow(MainViewModel viewModel)
	{
		ViewModel = viewModel;
		DataContext = viewModel;
		InitializeComponent();
		Native.UseDarkTitleBar(this);
		Native.UseBlackVideoBackground(this);
		_controls = new ControlBar(viewModel);
		DockedControls.Child = _controls;
		Overlay.DataContext = viewModel;
		Video.MediaPlayer = viewModel.MediaPlayer;
		_hide = new DispatcherTimer(HideDelay, DispatcherPriority.Normal, (_, _) => HideControls(), Dispatcher) { IsEnabled = false };

		viewModel.PropertyChanged += OnViewModelChanged;
		viewModel.FullscreenRequested += () => SetFullscreen(!_fullscreen);
		viewModel.SettingsRequested += ShowSettings;

		// The overlay is a separate window on top of the video, so it needs the same input handling.
		Overlay.Loaded += (_, _) => AttachOverlay();
		Overlay.MouseMove += OnMouseMove;
		Overlay.MouseLeftButtonDown += OnVideoClick;
		Overlay.MouseWheel += (_, e) => Run(e.Delta > 0 ? "MovieLouder" : "MovieQuieter");
		foreach (var target in (UIElement[])[this, Overlay])
		{
			target.DragOver += OnDragOver;
			target.Drop += OnDrop;
		}
		AttachKeyboard(this);
		// After a mouse click the keyboard returns to the movie, so that Space keeps meaning play or pause.
		_controls.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusMovie);

		Loaded += (_, _) =>
		{
			ShowMovieOrStart();
			ApplyScale();
			OpenButton.Focus();
		};
		Closing += (_, _) => _settings?.Close();
		Closed += (_, _) =>
		{
			Video.MediaPlayer = null;
			ViewModel.Dispose();
		};
	}

	public MainViewModel ViewModel { get; }

	private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case "":
				ShowMovieOrStart();
				ApplyScale();
				break;
			case nameof(MainViewModel.ScaleFactor):
				ApplyScale();
				break;
			case nameof(MainViewModel.SubtitleText):
				SubtitleBox.Visibility = ViewModel.SubtitleText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
				break;
			case nameof(MainViewModel.Notice) when ViewModel.Notice != _notice:
				_notice = ViewModel.Notice;
				NoticeBox.Visibility = _notice.Length > 0 && ViewModel.HasMovie ? Visibility.Visible : Visibility.Collapsed;
				if (_notice.Length > 0) ControlBar.Announce(NoticeText);
				break;
			case nameof(MainViewModel.Status) when !ViewModel.HasMovie && ViewModel.Status != _startStatus:
				_startStatus = ViewModel.Status;
				ControlBar.Announce(StartStatus);
				break;
			case nameof(MainViewModel.IsPlaying) when _controlsHidden && !ViewModel.IsPlaying:
				ShowControls();
				break;
		}
	}

	private void ShowMovieOrStart()
	{
		var movie = ViewModel.HasMovie;
		if (!movie && _fullscreen) SetFullscreen(false);
		var wasStart = StartScreen.IsVisible;
		StartScreen.Visibility = movie ? Visibility.Collapsed : Visibility.Visible;
		DockedControls.Visibility = movie ? Visibility.Visible : Visibility.Collapsed;
		Video.Visibility = movie ? Visibility.Visible : Visibility.Hidden;
		// Nearly transparent: enough to receive the mouse, which fully transparent pixels do not.
		Overlay.Background = movie ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : null;
		if (!movie) SubtitleBox.Visibility = NoticeBox.Visibility = Visibility.Collapsed;
		if (movie && wasStart) FocusMovie();
		else if (!movie && !wasStart && IsLoaded) OpenButton.Focus();
	}

	private void ApplyScale()
	{
		if (_scale == ViewModel.ScaleFactor) return;
		// Larger controls need a larger window, or they leave no room for the movie.
		WindowScale.SetMinimum(this, new Size(640, 480), ViewModel.ScaleFactor);
		if (WindowState == WindowState.Normal && !_fullscreen) WindowScale.Grow(this, new Size(1180, 800), ViewModel.ScaleFactor);
		_scale = ViewModel.ScaleFactor;
		var scale = new ScaleTransform(ViewModel.ScaleFactor, ViewModel.ScaleFactor);
		_controls.LayoutTransform = scale;
		StartContent.LayoutTransform = scale;
		NoticeBox.LayoutTransform = scale;
	}

	// ---- Keyboard ----

	private void AttachKeyboard(Window window)
	{
		// Focused controls act first, except when they cannot be seen.
		window.PreviewKeyDown += (_, e) =>
		{
			if (_controlsHidden) OnKey(e);
			if (_fullscreen) ShowControls();
		};
		window.KeyDown += (_, e) => OnKey(e);
	}

	private void OnKey(KeyEventArgs e)
	{
		if (e.Handled) return;
		if (e.Key == Key.Escape && _fullscreen) SetFullscreen(false);
		else if (e.Key == Key.MediaPlayPause) Run("PlayPause");
		else if (e.Key == Key.F11) ViewModel.FullscreenCommand.Execute(null);
		else if (ViewModel.Shortcuts.Find(Shortcut.From(e)) is { } action) action.Execute();
		else return;
		e.Handled = true;
	}

	private void Run(string action) => ViewModel.Shortcuts.Actions.First(a => a.Id == action).Execute();

	private void FocusMovie()
	{
		if (_fullscreen && _overlay is not null) Keyboard.Focus(Overlay);
		else Stage.Focus();
	}

	// ---- Video overlay and fullscreen ----

	private void AttachOverlay()
	{
		var window = GetWindow(Overlay);
		if (window is null || window == this || window == _overlay) return;
		_overlay = window;
		_overlay.SetBinding(TitleProperty, new Binding("[VideoWindow]") { Source = Localizer.Instance, Mode = BindingMode.OneWay });
		_overlay.SetBinding(LanguageProperty, new Binding(nameof(Localizer.XmlLanguage)) { Source = Localizer.Instance });
		Overlay.Focusable = true;
		Overlay.FocusVisualStyle = null;
		AttachKeyboard(window);
	}

	private void SetFullscreen(bool on)
	{
		if (_fullscreen == on || (on && !ViewModel.HasMovie)) return;
		_fullscreen = on;
		if (on)
		{
			_previousState = WindowState;
			DockedControls.Child = null;
			FloatingControls.Child = _controls;
			// A window that is already maximized would keep leaving room for the taskbar.
			WindowState = WindowState.Normal;
			WindowStyle = WindowStyle.None;
			ResizeMode = ResizeMode.NoResize;
			WindowState = WindowState.Maximized;
			Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
			{
				_overlay?.Activate();
				FocusMovie();
			});
			ShowControls();
		}
		else
		{
			ShowControls();
			_hide.Stop();
			FloatingControls.Child = null;
			DockedControls.Child = _controls;
			WindowState = WindowState.Normal;
			WindowStyle = WindowStyle.SingleBorderWindow;
			ResizeMode = ResizeMode.CanResize;
			WindowState = _previousState;
			Activate();
			FocusMovie();
		}
	}

	private void ShowControls()
	{
		_controlsHidden = false;
		_controls.Opacity = 1;
		_controls.IsHitTestVisible = true;
		FloatingControls.Visibility = Visibility.Visible;
		Overlay.Cursor = null;
		if (!_fullscreen) return;
		_hide.Stop();
		_hide.Start();
	}

	private void HideControls()
	{
		if (!_fullscreen || !ViewModel.IsPlaying || _controls.IsMouseOver || _settings is { IsActive: true }) return;
		_hide.Stop();
		_controlsHidden = true;
		// Collapsed, so that subtitles move down; the keyboard goes back to the movie.
		FloatingControls.Visibility = Visibility.Collapsed;
		if (_overlay is { IsActive: true }) FocusMovie();
		Overlay.Cursor = Cursors.None;
	}

	private void OnMouseMove(object sender, MouseEventArgs e)
	{
		// Windows also reports movement when only the content below the pointer changed.
		var position = e.GetPosition(Overlay);
		if ((position - _lastMouse).Length < 3) return;
		_lastMouse = position;
		if (_fullscreen) ShowControls();
	}

	private void OnVideoClick(object sender, MouseButtonEventArgs e)
	{
		if (_controls.IsMouseOver && _fullscreen) return;
		if (e.ClickCount == 2) SetFullscreen(!_fullscreen);
		if (!_fullscreen)
		{
			Activate();
			FocusMovie();
		}
	}

	// ---- Files and settings ----

	private static void OnDragOver(object sender, DragEventArgs e)
	{
		e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
		e.Handled = true;
	}

	private void OnDrop(object sender, DragEventArgs e)
	{
		e.Handled = true;
		if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) ViewModel.OpenFiles(files);
	}

	private void ShowSettings()
	{
		if (_settings is null)
		{
			_settings = new SettingsWindow(ViewModel) { Owner = _fullscreen && _overlay is not null ? _overlay : this };
			_settings.Closed += (_, _) =>
			{
				_settings = null;
				if (_fullscreen) _overlay?.Activate();
				else Activate();
			};
			_settings.Show();
		}
		_settings.Activate();
	}
}
