using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Input;
using VocalPlayer.Localization;
using VocalPlayer.Speech;

namespace VocalPlayer;

/// <summary>One downloadable voice in the list.</summary>
public sealed class VoiceItem(CatalogVoice voice) : INotifyPropertyChanged
{
	private LocalizedText? _state;

	public CatalogVoice Voice => voice;
	public string Name => $"{Voices.Neural(voice.Key).ShortName} ({Subtitles.Languages.CountryName(voice.Locale)})";
	public string Details => Localizer.Text("VoiceDetails", $"{voice.Size / 1e6:N0}", License, voice.Source);
	public string DownloadName => Localizer.Text("DownloadVoice", Name);
	public string RemoveName => Localizer.Text("RemoveVoice", Name);
	public string State => _state?.ToString() ?? "";
	public bool CanDownload { get; private set; }
	public bool CanRemove { get; private set; }
	public bool IsDownloading { get; private set; }

	/// <summary>License names stay as they are; only the words around them are translated.</summary>
	private string License
	{
		get
		{
			var parts = voice.License.Split(", base voice ");
			var own = parts[0] == "Public domain" ? Localizer.Text("LicensePublicDomain") : parts[0];
			return parts.Length == 1 ? own : Localizer.Text("LicenseWithBase", own, parts[1]);
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	public override string ToString() => Name;

	public void OnLanguageChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

	public void Update(LocalizedText? state, bool canDownload, bool canRemove, bool downloading)
	{
		(_state, CanDownload, CanRemove, IsDownloading) = (state, canDownload, canRemove, downloading);
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
	}
}

/// <param name="Code">Two letters.</param>
public sealed record VoiceLanguage(string Code)
{
	/// <summary>What the list shows and screen readers say.</summary>
	public override string ToString() => Localizer.Capitalize(Subtitles.Languages.DisplayName(Code) ?? Code);
}

/// <summary>Downloading and removing neural voices. The only part of the application that uses the network, and only on request.</summary>
public sealed class VoiceManagerViewModel : INotifyPropertyChanged, IDisposable
{
	private readonly MainViewModel _main;
	private readonly Voices _voices;
	private CancellationTokenSource? _download;
	private VoiceLanguage _language = new("ro");
	private LocalizedText? _message;

	public VoiceManagerViewModel(MainViewModel main, Voices voices)
	{
		_main = main;
		_voices = voices;
		Languages = SortedLanguages();
		DownloadCommand = new RelayCommand(item => _ = DownloadAsync((VoiceItem)item!), _ => _download is null);
		CancelCommand = new RelayCommand(() => _download?.Cancel());
		RemoveCommand = new RelayCommand(item => Remove((VoiceItem)item!), _ => _download is null);
		Load();
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	public VoiceLanguage[] Languages { get; private set; }
	public IReadOnlyList<VoiceItem> Items { get; private set; } = [];
	public string Message => _message?.ToString() ?? "";
	public ICommand DownloadCommand { get; }
	public ICommand CancelCommand { get; }
	public ICommand RemoveCommand { get; }

	public VoiceLanguage Language
	{
		get => _language;
		set
		{
			if (value is null) return;
			_language = value;
			Load();
		}
	}

	private static VoiceLanguage[] SortedLanguages() =>
		[.. Voices.Catalog.Select(v => v.Language).Distinct().Select(l => new VoiceLanguage(l)).OrderBy(l => l.ToString(), StringComparer.CurrentCulture)];

	/// <summary>Keeps the items, because one of them may be downloading.</summary>
	public void OnLanguageChanged()
	{
		Languages = SortedLanguages();
		foreach (var item in Items) item.OnLanguageChanged();
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
	}

	private void Load()
	{
		Items = [.. Voices.Catalog.Where(v => v.Language == _language.Code).Select(v => new VoiceItem(v))];
		foreach (var item in Items) ShowState(item);
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
	}

	private void ShowState(VoiceItem item)
	{
		var installed = _voices.IsInstalled(item.Voice);
		item.Update(installed ? new("VoiceInstalled") : null, !installed, _voices.CanRemove(item.Voice), false);
	}

	private async Task DownloadAsync(VoiceItem item)
	{
		if (_download is not null) return;
		_download = new CancellationTokenSource();
		Show("VoiceDownloadStarted", item);
		item.Update(new("VoiceDownloading"), false, false, true);
		try
		{
			var last = -1;
			var progress = new Progress<double>(value =>
			{
				var percent = (int)(value * 100);
				if (percent == last || !item.IsDownloading) return;
				last = percent;
				item.Update(new("VoiceDownloadingPercent", percent), false, false, true);
			});
			await _voices.DownloadAsync(item.Voice, progress, _download.Token);
			Show("VoiceReady", item);
			_main.OnVoicesChanged();
		}
		catch (OperationCanceledException)
		{
			Show("VoiceDownloadCancelled");
		}
		catch (Exception e) when (e is UserException or HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
		{
			Show("VoiceDownloadFailed", Errors.Describe(e));
		}
		finally
		{
			_download?.Dispose();
			_download = null;
			ShowState(item);
			CommandManager.InvalidateRequerySuggested();
		}
	}

	private void Remove(VoiceItem item)
	{
		try
		{
			_main.ReleaseVoices();
			_voices.Remove(item.Voice);
			Show("VoiceRemoved", item);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Show("VoiceRemoveFailed", Errors.Describe(e));
		}
		_main.OnVoicesChanged();
		ShowState(item);
	}

	private void Show(string key, params object[] values)
	{
		_message = new LocalizedText(key, values);
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Message)));
	}

	public void Dispose() => _download?.Cancel();
}
