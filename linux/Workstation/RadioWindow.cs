using System;
using Avalonia.Media.Imaging;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KiwiDX;
using NAudio.Wave;

internal sealed partial class RadioWindow : Window
{
	private record ProfileOption(string Id, string Name)
	{
		public override string ToString()
		{
			return Name;
		}
	}

	private sealed record Preferences(string Address, string Protocol, string Frequency, string Mode, double Volume, bool ScrollReceiverDetails = true, int Width = 0, bool Muted = false);

	private sealed record DesktopListeningSetup(string Name, ReceiverEntry Receiver, double Khz, string Mode, int Width)
	{
		public bool Valid()
		{
			bool flag = !string.IsNullOrWhiteSpace(Name) && Name.Length <= 60 && (object)Receiver != null;
			if (flag)
			{
				bool flag2;
				switch (Receiver.Protocol)
				{
				case "KiwiSDR":
				case "UberSDR":
				case "OpenWebRX":
				case "SDRconnect":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = flag2;
			}
			Uri uri;
			bool flag3 = flag && ReceiverCapabilities.TryAddress(Receiver.Protocol, Receiver.Address, out uri) && ReceiverCapabilities.Accepts(Receiver.Protocol, Khz);
			if (flag3)
			{
				bool flag2;
				switch (Mode)
				{
				case "AM":
				case "USB":
				case "LSB":
				case "CW":
				case "NFM":
				case "WFM":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag3 = flag2;
			}
			if (flag3 && ReceiverCapabilities.Mode(Receiver.Protocol, Mode) == Mode)
			{
				int width = Width;
				if (width >= 0)
				{
					return width <= 2;
				}
				return false;
			}
			return false;
		}

		public override string ToString()
		{
			return Name;
		}
	}

	private sealed record DesktopWeatherPreferences(bool Enabled = false, bool Fahrenheit = true, WeatherPlace? Place = null);

	private enum Workbench
	{
		Library,
		Cw,
		Image
	}

	private sealed record WorkbenchPrefs(List<Preset>? Favorites, List<string>? Pinned, List<LogEntry>? Catches, bool Animate = true);

	private static readonly IBrush Green = Ink("#A3F5A8");

	private static readonly IBrush Dim = Ink("#A2B1B9");

	private static readonly IBrush Slate = Ink("#303C43");

	private readonly DialFace face = new DialFace();

	private readonly TuningDisplay display = new TuningDisplay();

	private readonly ComboBox receivers = new ComboBox
	{
		HorizontalAlignment = HorizontalAlignment.Stretch
	};

	private readonly ComboBox protocol = new ComboBox
	{
		ItemsSource = new string[5] { "KiwiSDR", "UberSDR", "OpenWebRX", "SDRconnect", "WebSDR" },
		SelectedIndex = 0
	};

	private readonly ComboBox modes = new ComboBox
	{
		ItemsSource = new string[6] { "AM", "USB", "LSB", "CW", "NFM", "WFM" },
		SelectedIndex = 0
	};

	private readonly ComboBox profiles = new ComboBox
	{
		IsVisible = false,
		HorizontalAlignment = HorizontalAlignment.Stretch
	};

	private double? profileCenter;

	private double? profileSpan;

	private readonly TextBox address = new TextBox
	{
		Watermark = "Receiver URL or host:port"
	};

	internal const string PlatformTitle = "2.0.6 Linux";

	internal const string DialFont = "monospace";

	internal const string BodyFont = "Inter, DejaVu Sans, Arial";

	internal const string TitleFont = "serif";

	private const KeyModifiers QuickTuneModifier = KeyModifiers.Control;

	private readonly TextBox frequency = new TextBox
	{
		Text = "9395",
		FontSize = 29.0,
		Padding = new Thickness(8.0, 2.0),
		MinHeight = 40.0,
		FontFamily = new FontFamily("monospace"),
		Foreground = Green
	};

	private readonly TextBlock status = new TextBlock
	{
		Text = "Choose a receiver and start listening.",
		Foreground = Dim,
		TextTrimming = TextTrimming.CharacterEllipsis
	};

	private readonly ReceiverTicker ticker = new ReceiverTicker();

	private readonly CheckBox scroll = new CheckBox
	{
		Content = "Scroll details",
		IsChecked = true,
		FontSize = 12.0,
		MinHeight = 32.0,
		VerticalContentAlignment = VerticalAlignment.Center
	};

	private const string ReadyNotice = "Ready · start receiver.";

	private string notice = "Ready · start receiver.";

	private (string Address, string Protocol) savedRoute;

	private (Uri Address, string Protocol)? attemptedRoute;

	private bool loadingPreferences = true;

	private bool scrubPreferences;

	private readonly TextBlock utc = new TextBlock
	{
		Foreground = Dim
	};

	private readonly Slider volume = new Slider
	{
		Minimum = 0.0,
		Maximum = 100.0,
		Value = 65.0,
		Width = 145.0
	};

	private readonly Button connect = ButtonFor("Start receiver", primary: true);

	private readonly DispatcherTimer timer = new DispatcherTimer
	{
		Interval = TimeSpan.FromMilliseconds(60L)
	};

	private readonly string configPath;

	private readonly List<ReceiverEntry> entries = Catalog.Featured.Where(delegate(ReceiverEntry x)
	{
		switch (x.Protocol)
		{
		case "KiwiSDR":
		case "UberSDR":
		case "OpenWebRX":
		case "SDRconnect":
		case "WebSDR":
			return true;
		default:
			return false;
		}
	}).ToList();

	private KiwiClient? kiwi;

	private UberSdrClient? uber;

	private IDesktopProfiledReceiver? extra;

	private IAudioPlayer? audio;

	private readonly Func<double, IAudioPlayer> createAudio;

	private bool busy;

	private bool active;

	private bool shuttingDown;

	private readonly object sessionGate = new object();

	private Task transition = Task.CompletedTask;

	private CancellationTokenSource? pendingStart;

	private bool closingRequested;

	private int session;

	private int zoom = 10;

	private double hz = 9395000.0;

	private string currentMode = "AM";

	private readonly DecoderDesk decoderDesk;

	private readonly ComboBox bandwidthChoice = new ComboBox
	{
		ItemsSource = new string[3] { "Auto BW", "Narrow BW", "Wide BW" },
		SelectedIndex = 0
	};

	private readonly Button mute = ButtonFor("Mute");

	private bool muted;

	private double scanLevel = -127.0;

	private double scanThreshold = -90.0;

	private long scanTuneAt;

	private bool scanHold;

	private Preset[] activeScan = Array.Empty<Preset>();

	private DesktopScheduleFeeds? scheduleFeeds;

	private readonly List<ReceiverEntry> onAirUber = new List<ReceiverEntry>();

	private bool comparingOnAir;

	private CancellationTokenSource? onAirCompare;

	private DesktopWeatherPreferences weatherPreferences = new DesktopWeatherPreferences();

	private readonly TextBlock weatherText = new TextBlock
	{
		FontSize = 11.0,
		Foreground = Dim,
		VerticalAlignment = VerticalAlignment.Center,
		TextTrimming = TextTrimming.CharacterEllipsis,
		MaxWidth = 135.0
	};

	private readonly DispatcherTimer weatherTimer = new DispatcherTimer
	{
		Interval = TimeSpan.FromMinutes(15L)
	};

	private CancellationTokenSource? weatherRequest;

	private static readonly IBrush DeskOff = Ink("#25313A");

	private static readonly IBrush DeskOn = Ink("#245037");

	private const double DrawerWidth = 330.0;

	private readonly Button libraryButton = ButtonFor("Library");

	private readonly Button cwButton = ButtonFor("CW Desk");

	private readonly Button imagesButton = ButtonFor("Fax / SSTV");

	private readonly DispatcherTimer drawerTimer = new DispatcherTimer
	{
		Interval = TimeSpan.FromMilliseconds(15L)
	};

	private readonly TranslateTransform drawerPosition = new TranslateTransform();

	private Grid? workbenchGrid;

	private Border? drawer;

	private Control[] deskFaces = Array.Empty<Control>();

	private Workbench? activeDesk = Workbench.Library;

	private Workbench? shownDesk = Workbench.Library;

	private long drawerStart;

	private double drawerFrom;

	private double drawerTarget;

	private readonly ListBox libraryReceivers = new ListBox();

	private readonly ListBox presetList = new ListBox();

	private readonly ListBox onAirList = new ListBox();

	private readonly ListBox logList = new ListBox();

	private readonly TextBox receiverFilter = new TextBox
	{
		Watermark = "Find receiver"
	};

	private readonly TextBox presetFilter = new TextBox
	{
		Watermark = "Search presets"
	};

	private readonly TextBox scheduleFilter = new TextBox
	{
		Watermark = "Search station or kHz"
	};

	private readonly TextBox logNote = new TextBox
	{
		Watermark = "What did you hear?",
		MaxLength = 240
	};

	private readonly TextBlock onAirStatus = new TextBlock
	{
		Foreground = Dim,
		FontSize = 11.0,
		TextWrapping = TextWrapping.Wrap,
		VerticalAlignment = VerticalAlignment.Center
	};

	private readonly TextBlock routeSummary = new TextBlock
	{
		Foreground = Green,
		TextWrapping = TextWrapping.Wrap,
		FontSize = 12.0
	};

	private readonly TextBlock libraryHint = new TextBlock
	{
		Foreground = Dim,
		FontSize = 11.0,
		TextTrimming = TextTrimming.CharacterEllipsis
	};

	private readonly Button logAction = ButtonFor("Tune to catch");

	private readonly Button recordWav = ButtonFor("Record WAV");

	private readonly Button scanPresets = ButtonFor("Scan favorites");

	private readonly CheckBox animatePanels = new CheckBox
	{
		Content = "Animate desk",
		IsChecked = true,
		FontSize = 12.0
	};

	private readonly DispatcherTimer scanClock = new DispatcherTimer
	{
		Interval = TimeSpan.FromMilliseconds(350L)
	};

	private readonly HashSet<string> pinnedReceivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private List<Preset> stars = Catalog.FillFavorites(Array.Empty<Preset>(), seeded: false);

	private List<LogEntry> catches = new List<LogEntry>();

	private bool settingDial;

	private bool scanRunning;

	private bool updatingSchedule;

	private int scanIndex;

	private WaveFileWriter? wav;

	private string? recordingFailure;

	private LogEntry? recordingDetails;

	private Action? refreshPresetSchedule;

	private readonly HashSet<(long Hz, string Mode)> scheduledPresets = new HashSet<(long, string)>();

	private string Mode => (modes.SelectedItem as string) ?? "AM";

	private int Bandwidth
	{
		get
		{
			string mode = Mode;
			int selectedIndex = bandwidthChoice.SelectedIndex;
			return mode switch
			{
				"AM" => selectedIndex switch
				{
					1 => 4200,
					2 => 10000,
					_ => 6000,
				},
				"CW" => selectedIndex switch
				{
					1 => 350,
					2 => 850,
					_ => 500,
				},
				"NFM" => selectedIndex switch
				{
					1 => 6500,
					2 => 15000,
					_ => 8000,
				},
				"WFM" => selectedIndex switch
				{
					1 => 120000,
					2 => 180000,
					_ => 150000,
				},
				_ => selectedIndex switch
				{
					1 => 1800,
					2 => 3500,
					_ => 2600,
				},
			};
		}
	}

	private bool Connected
	{
		get
		{
			KiwiClient? kiwiClient = kiwi;
			if (kiwiClient == null || !kiwiClient.IsConnected)
			{
				UberSdrClient? uberSdrClient = uber;
				if (uberSdrClient == null || !uberSdrClient.IsConnected)
				{
					return extra?.IsConnected ?? false;
				}
			}
			return true;
		}
	}

	private string ProtocolName => (protocol.SelectedItem as string) ?? "KiwiSDR";

	private double EffectiveVolume
	{
		get
		{
			if (!muted)
			{
				return volume.Value / 100.0;
			}
			return 0.0;
		}
	}

	private string SetupsPath => Path.Combine(ProfileFolder, "listening-setups.json");

	private string WeatherFile => configPath + ".weather";

	private string ProfileFolder => Path.GetDirectoryName(Path.GetFullPath(configPath));

	private string DeskFile => configPath + ".workbench";

	private string AirchecksFolder => Path.Combine(ProfileFolder, "airchecks");

	private static IBrush Ink(string hex)
	{
		return new SolidColorBrush(Color.Parse(hex));
	}

	private static string ConfigurationPath()
	{
		string text = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
		if (!Path.IsPathFullyQualified(text ?? ""))
		{
			text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
		}
		return Path.Combine(text, "undercroft-receiver", "settings.json");
	}

	private static IAudioPlayer DefaultAudio(double value)
	{
		return new OpenAlPlayer(value);
	}

	public RadioWindow()
		: this(DefaultAudio)
	{
	}

	internal RadioWindow(Func<double, IAudioPlayer> createAudio, string? preferencesFile = null)
	{
		this.createAudio = createAudio;
		configPath = preferencesFile ?? ConfigurationPath();
		decoderDesk = new DecoderDesk(createAudio, delegate(double khz)
		{
			SetDial(khz, "USB");
		}, () => active, () => busy || active);
		LoadWorkbench();
		savedRoute = (Address: entries[0].Address, Protocol: "KiwiSDR");
		AutomationProperties.SetName(frequency, "Frequency in kHz");
		AutomationProperties.SetName(modes, "Demodulation mode");
		AutomationProperties.SetName(receivers, "Preset receiver");
		AutomationProperties.SetName(protocol, "Receiver protocol");
		AutomationProperties.SetName(address, "Receiver address");
		AutomationProperties.SetName(profiles, "OpenWebRX profile");
		profiles.SelectionChanged += delegate
		{
			if (profiles.IsVisible && profiles.SelectedItem is ProfileOption profileOption)
			{
				extra?.SelectProfile(profileOption.Id);
			}
		};
		AutomationProperties.SetName(volume, "Audio volume");
		AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
		ticker.DetailsRequested += async delegate
		{
			await ShowDetailsAsync();
		};
		base.Title = "Undercroft Receiver · 2.0.7 Linux";
		base.Icon = new WindowIcon(DialFace.ReceiverMark);
		base.Width = 1190.0;
		base.Height = 765.0;
		base.MinWidth = 810.0;
		base.MinHeight = 675.0;
		base.Background = Ink("#080D11");
		base.Foreground = Ink("#E5EAEE");
		address.Text = entries[0].Address;
		receivers.ItemsSource = entries;
		receivers.SelectedIndex = 0;
		receivers.SelectionChanged += delegate
		{
			if (receivers.SelectedItem is ReceiverEntry receiverEntry)
			{
				protocol.SelectedItem = receiverEntry.Protocol;
				address.Text = receiverEntry.Address;
			}
		};
		address.TextChanged += delegate
		{
			TargetChanged();
		};
		protocol.SelectionChanged += delegate
		{
			TargetChanged();
		};
		scroll.IsCheckedChanged += delegate
		{
			ticker.SetMotion(scroll.IsChecked == true);
			if (!loadingPreferences)
			{
				SavePreferences();
			}
		};
		ToolTip.SetTip(scroll, "Scroll long receiver details. Hover over the line or focus it with Tab to pause.");
		connect.Click += delegate
		{
			Toggle();
		};
		volume.PropertyChanged += delegate(object? _, AvaloniaPropertyChangedEventArgs e)
		{
			if (e.Property == RangeBase.ValueProperty)
			{
				audio?.SetVolume(EffectiveVolume);
			}
		};
		frequency.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				Tune();
				e.Handled = true;
			}
		};
		mute.Click += delegate
		{
			muted = !muted;
			mute.Content = (muted ? "Unmute" : "Mute");
			audio?.SetVolume(EffectiveVolume);
			SavePreferences();
		};
		AutomationProperties.SetName(bandwidthChoice, "Receive filter bandwidth");
		bandwidthChoice.SelectionChanged += delegate
		{
			if (!settingDial && !loadingPreferences)
			{
				if (active)
				{
					Tune();
				}
				SavePreferences();
			}
		};
		modes.SelectionChanged += delegate
		{
			if (active && !settingDial)
			{
				Tune();
			}
		};
		base.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				Workbench? workbench = activeDesk;
				if (workbench.HasValue && !receivers.IsDropDownOpen && !profiles.IsDropDownOpen && !protocol.IsDropDownOpen && !modes.IsDropDownOpen)
				{
					SetDesk(null);
					e.Handled = true;
					return;
				}
			}
			if ((e.KeyModifiers & KeyModifiers.Control) != KeyModifiers.None && e.Key == Key.L)
			{
				frequency.Focus();
				frequency.SelectAll();
				e.Handled = true;
			}
		};
		base.Content = BuildLayout();
		LoadPreferences();
		loadingPreferences = false;
		ticker.SetMotion(scroll.IsChecked == true);
		RefreshTicker();
		Tune();
		if (scrubPreferences)
		{
			SavePreferences();
		}
		long lastSecond = -1L;
		timer.Tick += delegate
		{
			PollAudioFailure();
			AdvanceWorkbench();
			face.Advance();
			display.Advance();
			ticker.Advance(Environment.TickCount64, base.IsActive && base.WindowState != WindowState.Minimized);
			DateTimeOffset utcNow = DateTimeOffset.UtcNow;
			if (utcNow.ToUnixTimeSeconds() != lastSecond)
			{
				lastSecond = utcNow.ToUnixTimeSeconds();
				utc.Text = utcNow.ToString("HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
			}
		};
		timer.Start();
		base.Closed += delegate
		{
			FinishRecording();
			decoderDesk.Dispose();
		};
		base.Closing += async delegate(object? _, WindowClosingEventArgs e)
		{
			if (!shuttingDown)
			{
				if (!busy && !active)
				{
					SavePreferences();
					timer.Stop();
				}
				else
				{
					e.Cancel = true;
					if (!closingRequested)
					{
						closingRequested = true;
						pendingStart?.Cancel();
						await transition;
						if (active)
						{
							await StopWithStatusAsync("Receiver stopped.");
						}
						SavePreferences();
						timer.Stop();
						shuttingDown = true;
						Close();
					}
				}
			}
		};
	}

	private Control BuildLayout()
	{
		Grid layout = new Grid
		{
			RowDefinitions = new RowDefinitions("112,Auto,*,Auto"),
			RowSpacing = 10.0,
			Margin = new Thickness(16.0)
		};
		Add(face, 0);
		layout.SizeChanged += delegate
		{
			GridLength gridLength = new GridLength((layout.Bounds.Height < 570.0) ? 90 : 112);
			if (layout.RowDefinitions[0].Height != gridLength)
			{
				layout.RowDefinitions[0].Height = gridLength;
			}
		};
		Grid grid = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("295,*"),
			ColumnSpacing = 10.0
		};
		Grid grid2 = new Grid
		{
			RowDefinitions = new RowDefinitions("18,40,34,34"),
			RowSpacing = 5.0
		};
		StackPanel child = Horizontal(modes, Click("Tune", delegate
		{
			Tune();
		}), bandwidthChoice);
		TextBlock textBlock = Legend("01  /  FREQUENCY");
		textBlock.ZIndex = 1;
		textBlock.Height = 16.0;
		Place(grid2, textBlock, 0);
		Place(grid2, new TextBlock
		{
			Text = "kHz  ·  add MHz to enter MHz",
			FontSize = 11.0,
			Height = 18.0,
			Foreground = Dim,
			TextTrimming = TextTrimming.CharacterEllipsis,
			VerticalAlignment = VerticalAlignment.Center
		}, 2);
		Place(grid2, frequency, 1);
		Place(grid2, child, 3);
		grid.Children.Add(Case(grid2));
		Grid grid3 = new Grid
		{
			RowDefinitions = new RowDefinitions("18,40,34,34"),
			RowSpacing = 5.0
		};
		grid3.Children.Add(Legend("02  /  RECEIVER  /  INPUT"));
		Grid grid4 = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto"),
			ColumnSpacing = 7.0
		};
		grid4.Children.Add(address);
		Place(grid4, protocol, 0, 1);
		Grid grid5 = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto"),
			ColumnSpacing = 7.0
		};
		grid5.Children.Add(receivers);
		Place(grid5, profiles, 0, 1);
		Place(grid3, grid5, 1);
		Place(grid3, grid4, 2);
		Grid grid6 = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto"),
			ColumnSpacing = 5.0
		};
		grid6.Children.Add(Horizontal(connect, Click("Refresh", async delegate
		{
			await RefreshAsync();
		})));
		Place(grid6, scroll, 0, 1);
		Place(grid3, grid6, 3);
		Place(grid, Case(grid3), 0, 1);
		Grid grid7 = new Grid
		{
			RowDefinitions = new RowDefinitions("Auto,Auto"),
			RowSpacing = 5.0
		};
		grid7.Children.Add(grid);
		Place(grid7, new Border
		{
			Background = Ink("#10191C"),
			BorderBrush = Slate,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(5.0),
			Child = ticker
		}, 1);
		Add(grid7, 1);
		Add(BuildWorkbench(), 2);
		var focus = ButtonFor("Listening View");
		Workbench? previousDesk = null;
		focus.Click += (_, _) => {
			if (grid7.IsVisible) { previousDesk = activeDesk; SetDesk(null); grid7.IsVisible = false; focus.Content = "Show controls"; focus.Background = DeskOn; focus.Foreground = Green; }
			else { grid7.IsVisible = true; focus.Content = "Listening View"; focus.Background = DeskOff; focus.Foreground = base.Foreground; SetDesk(previousDesk); }
		};
		var freeze = ButtonFor("Freeze display");
		freeze.Click += (_, _) => display.Frozen = !display.Frozen;
		var refreshDisplayControls = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
		refreshDisplayControls.Tick += (_, _) => { freeze.IsEnabled = display.Active && !display.IsAudioOnly; freeze.Content = display.Frozen ? "Resume display" : "Freeze display"; };
		refreshDisplayControls.Start();
		Closed += (_, _) => refreshDisplayControls.Stop();
		Grid grid8 = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,Auto"),
			RowDefinitions = new RowDefinitions("Auto,Auto"),
			ColumnSpacing = 12.0,
			RowSpacing = 6.0
		};
		var actionBar = BuildActionBar(focus, freeze);
		grid8.Children.Add(actionBar);
		Grid.SetColumnSpan(actionBar, 2);
		status.VerticalAlignment = VerticalAlignment.Center;
		Place(grid8, status, 1);
		utc.VerticalAlignment = VerticalAlignment.Center;
		Place(grid8, Horizontal(BuildWeather(), utc), 1, 1);
		Add(Case(grid8), 3);
		return layout;
		void Add(Control c, int row)
		{
			Grid.SetRow(c, row);
			layout.Children.Add(c);
		}
	}

	private static Control Case(Control content)
	{
		return new Border
		{
			Background = Ink("#131C22"),
			BorderBrush = Slate,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(10.0),
			Child = content
		};
	}

	private static void Place(Grid grid, Control child, int row, int column = 0)
	{
		Grid.SetRow(child, row);
		Grid.SetColumn(child, column);
		grid.Children.Add(child);
	}

	private static TextBlock Legend(string text)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 11.0,
			Foreground = Green,
			VerticalAlignment = VerticalAlignment.Center
		};
	}

	private static StackPanel Horizontal(params Control[] controls)
	{
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 7.0,
			VerticalAlignment = VerticalAlignment.Center
		};
		foreach (Control item in controls)
		{
			stackPanel.Children.Add(item);
		}
		return stackPanel;
	}

	private static Button ButtonFor(string name, bool primary = false)
	{
		return new Button
		{
			Content = name,
			CornerRadius = new CornerRadius(7.0),
			FontSize = 12.0,
			BorderThickness = new Thickness(1.25),
			BorderBrush = new LinearGradientBrush
			{
				StartPoint = new RelativePoint(0.0, 0.0, RelativeUnit.Relative),
				EndPoint = new RelativePoint(0.0, 1.0, RelativeUnit.Relative),
				GradientStops = new GradientStops
				{
					new GradientStop(Color.Parse("#CDD9E1"), 0.0),
					new GradientStop(Color.Parse("#36444E"), 0.55),
					new GradientStop(Color.Parse("#788791"), 1.0)
				}
			},
			Background = Ink(primary ? "#245037" : "#25313A"),
			Foreground = Ink(primary ? "#DFFFE0" : "#EBEFF2"),
			Padding = new Thickness(10.0, 7.0)
		};
	}

	private static Button Click(string name, Action action)
	{
		Button button = ButtonFor(name);
		button.Click += delegate
		{
			action();
		};
		return button;
	}

	private static Button Click(string name, Func<Task> action)
	{
		Button button = ButtonFor(name);
		button.Click += async delegate
		{
			await action();
		};
		return button;
	}

	private void SetWaterfall(bool clear = true)
	{
		double num = 30000000.0 / Math.Pow(2.0, zoom);
		double num2 = hz;
		double? num3 = profileSpan;
		if (num3.HasValue && num3.GetValueOrDefault() > 0.0)
		{
			num3 = profileCenter;
			if (num3.HasValue)
			{
				double valueOrDefault = num3.GetValueOrDefault();
				num = Math.Min(num, profileSpan.Value);
				num2 = Math.Clamp(hz, valueOrDefault - (profileSpan.Value - num) / 2.0, valueOrDefault + (profileSpan.Value - num) / 2.0);
			}
		}
		display.SetDial(hz, zoom, clear, num2, num);
		extra?.SetView(num2, num);
	}

	private void Zoom(int change)
	{
		zoom = Math.Clamp(zoom + change, 4, 14);
		kiwi?.SetWaterfallView(zoom, hz);
		SetWaterfall();
	}

	private bool Tune()
	{
		string text = (frequency.Text ?? "").Trim();
		double num = 1000.0;
		if (text.EndsWith("MHz", StringComparison.OrdinalIgnoreCase))
		{
			num = 1000000.0;
			string text2 = text;
			text = text2.Substring(0, text2.Length - 3).Trim();
		}
		else if (text.EndsWith("kHz", StringComparison.OrdinalIgnoreCase))
		{
			string text2 = text;
			text = text2.Substring(0, text2.Length - 3).Trim();
		}
		if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || !ReceiverCapabilities.Accepts(ProtocolName, result * num / 1000.0))
		{
			(double, double) tuple = ReceiverCapabilities.Range(ProtocolName);
			ShowSession(FormattableString.Invariant($"Enter {tuple.Item1:0}–{tuple.Item2:0} kHz, or use a suffix like 9.395 MHz."));
			frequency.Focus();
			return false;
		}
		if (Mode == "WFM" && ProtocolName != "SDRconnect")
		{
			bool flag = settingDial;
			settingDial = true;
			try
			{
				modes.SelectedItem = "AM";
			}
			finally
			{
				settingDial = flag;
			}
		}
		double num2 = hz;
		string text3 = currentMode;
		hz = result * num;
		currentMode = Mode;
		if (num2 != hz || text3 != currentMode)
		{
			decoderDesk.SourceChanged("Dial changed · start a new live decode.");
		}
		frequency.Text = (hz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
		SetWaterfall(num2 != hz);
		if (active && kiwi != null)
		{
			kiwi.SetMode(Mode);
			kiwi.SetBandwidth(Bandwidth);
			kiwi.SetFrequency(hz);
			kiwi.SetWaterfallView(zoom, hz);
		}
		if (active)
		{
			UberSdrClient uberSdrClient = uber;
			if (uberSdrClient != null)
			{
				ShowSession(FormattableString.Invariant($"Requested {hz / 1000.0:0.###} kHz · {Mode}; tune not confirmed."));
				uberSdrClient.Tune(hz, Mode, Bandwidth);
			}
		}
		if (active)
		{
			IDesktopProfiledReceiver desktopProfiledReceiver = extra;
			if (desktopProfiledReceiver != null)
			{
				desktopProfiledReceiver.Tune(hz, Mode, Bandwidth);
				ShowSession(FormattableString.Invariant($"Requested {hz / 1000.0:0.###} kHz · {Mode}; tune not confirmed."));
			}
		}
		if (num2 != hz)
		{
			audio?.Clear();
		}
		if (active && uber == null && extra == null)
		{
			ShowSession(FormattableString.Invariant($"Tuned to {hz / 1000.0:0.###} kHz · {Mode}"));
		}
		else if (!active)
		{
			ShowSession("Ready · start receiver.");
		}
		return true;
	}

	private async Task RefreshAsync()
	{
		try
		{
			status.Text = "Refreshing the public receiver directory…";
			List<ReceiverEntry> source = Discovery.ParseDirectory(await Discovery.Fetch("https://www.receiverbook.de/map"));
			HashSet<string> starterAddresses = Catalog.Featured.Select((ReceiverEntry x) => x.Address).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (!source.Any((ReceiverEntry x) => !starterAddresses.Contains(x.Address)))
			{
				throw new IOException("The directory returned no additional receivers; kept the current list.");
			}
			if (busy || active || closingRequested)
			{
				status.Text = "Receiver list unchanged while connected.";
				return;
			}
			ReceiverEntry receiverEntry = receivers.SelectedItem as ReceiverEntry;
			string text = address.Text;
			int selectedIndex = protocol.SelectedIndex;
			ReceiverEntry[] array = entries.Concat(source.Where(delegate(ReceiverEntry x)
			{
				switch (x.Protocol)
				{
				case "KiwiSDR":
				case "OpenWebRX":
				case "WebSDR":
					return true;
				default:
					return false;
				}
			})).DistinctBy<ReceiverEntry, string>((ReceiverEntry x) => x.Protocol + " " + x.Address, StringComparer.OrdinalIgnoreCase).ToArray();
			entries.Clear();
			entries.AddRange(array);
			receivers.ItemsSource = entries.ToArray();
			RefreshLibraryReceivers();
			if ((object)receiverEntry != null)
			{
				receivers.SelectedItem = receiverEntry;
			}
			address.Text = text;
			protocol.SelectedIndex = selectedIndex;
			status.Text = $"{array.Length} receivers available to try.";
		}
		catch (Exception ex)
		{
			status.Text = "Directory unavailable. Starter receivers still work. " + ex.Message;
		}
	}

	internal void PollAudioFailure()
	{
		if (active && !busy)
		{
			IAudioPlayer audioPlayer = audio;
			if (audioPlayer != null && audioPlayer.FailureCode != 0)
			{
				transition = StopWithStatusAsync((audioPlayer.FailureReason ?? $"Audio output failed ({audioPlayer.FailureCode}).") + " Try starting again.");
			}
		}
	}

	private void ShowSession(string message)
	{
		message = string.Join(" ", message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (message.Length > 240)
		{
			message = message.Substring(0, 239).TrimEnd() + "…";
		}
		notice = message;
		string text = message;
		if (message == "Ready · start receiver.")
		{
			text = ((!ValidRoute(address.Text, ProtocolName, out Uri _)) ? "Choose a receiver or enter an address." : ((ProtocolName == "WebSDR") ? "Ready · open receiver in browser." : message));
		}
		if (status.Text != text)
		{
			status.Text = text;
		}
		RefreshTicker();
	}

	private static bool ValidRoute(string? address, string protocolName, out Uri root)
	{
		if (ReceiverCapabilities.TryAddress(protocolName, address?.Trim() ?? "", out root) && root.Query.Length == 0 && root.Fragment.Length == 0)
		{
			if (!(protocolName != "KiwiSDR"))
			{
				return root.AbsolutePath == "/";
			}
			return true;
		}
		return false;
	}

	private void TargetChanged()
	{
		if (!busy && !active && !loadingPreferences)
		{
			attemptedRoute = null;
			connect.Content = ((ProtocolName == "WebSDR") ? "Open browser" : "Start receiver");
			ShowSession("Ready · start receiver.");
		}
		else
		{
			RefreshTicker();
		}
	}

	private void RefreshTicker()
	{
		string text = ProtocolName;
		Uri root;
		bool flag = ValidRoute(address.Text, text, out root);
		if (active || pendingStart != null)
		{
			(Uri, string)? tuple = attemptedRoute;
			if (tuple.HasValue)
			{
				(Uri, string) valueOrDefault = tuple.GetValueOrDefault();
				root = valueOrDefault.Item1;
				text = valueOrDefault.Item2;
				flag = true;
			}
		}
		string text2 = (flag ? root.Authority : "");
		ReceiverEntry receiverEntry = receivers.SelectedItem as ReceiverEntry;
		Uri root2 = default(Uri);
		ReceiverEntry receiverEntry2 = (((object)receiverEntry != null && receiverEntry.Protocol == text && ValidRoute(receiverEntry.Address, text, out root2) && flag && root == root2) ? receiverEntry : null);
		string text3 = (active ? "Active" : ((pendingStart != null) ? "Target" : "Selected"));
		string[] source = new string[5]
		{
			(notice == "Ready · start receiver.") ? status.Text : notice,
			((object)receiverEntry2 != null) ? (text3 + ": " + receiverEntry2.Name) : ((text2.Length > 0) ? (text3 + ": manual receiver") : ""),
			receiverEntry2?.Place,
			(text2.Length > 0) ? text : "",
			text2
		};
		if (active)
		{
			display.SetNotice("Waiting for spectrum", "Receiver connected · " + DialSummary());
		}
		else if (pendingStart != null)
		{
			display.SetNotice(pendingStart.IsCancellationRequested ? "Cancelling connection…" : "Connecting…", receiverEntry2?.Name ?? (flag ? text2 : "Selected receiver"));
		}
		else if (notice != "Ready · start receiver.")
		{
			display.SetNotice(notice.Contains("busy", StringComparison.OrdinalIgnoreCase) ? "Receiver busy" : notice, "Choose another receiver in Library, or retry.");
		}
		else
		{
			display.SetNotice(flag ? ("Ready · " + (receiverEntry2?.Name ?? text2)) : "Choose a receiver", (!flag) ? "Pick a station in Library or enter a receiver address." : ((text == "WebSDR") ? "Open the selected receiver in your browser." : ("Start receiver to listen at " + DialSummary() + ".")));
		}
		ticker.SetMessage(string.Join("   •   ", from v in source
			where !string.IsNullOrWhiteSpace(v)
			select string.Join(" ", v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
	}

	private async Task ShowDetailsAsync()
	{
		TextBox details = new TextBox
		{
			Text = ticker.Message,
			IsReadOnly = true,
			TextWrapping = TextWrapping.Wrap,
			AcceptsReturn = true
		};
		AutomationProperties.SetName(details, "Full receiver details");
		Button button = ButtonFor("Close");
		Window dialog = new Window
		{
			Title = "Receiver details",
			Width = 530.0,
			Height = 235.0,
			MinWidth = 330.0,
			MinHeight = 160.0,
			WindowStartupLocation = WindowStartupLocation.CenterOwner,
			Background = base.Background,
			Foreground = base.Foreground
		};
		button.Click += delegate
		{
			dialog.Close();
		};
		dialog.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				e.Handled = true;
				dialog.Close();
			}
		};
		Grid grid = new Grid
		{
			RowDefinitions = new RowDefinitions("*,Auto"),
			RowSpacing = 10.0,
			Margin = new Thickness(14.0)
		};
		grid.Children.Add(details);
		Place(grid, button, 1);
		dialog.Content = grid;
		dialog.Opened += delegate
		{
			details.Focus();
		};
		await dialog.ShowDialog(this);
		ticker.Focus();
	}

	private void SetTargetEnabled(bool enabled)
	{
		ComboBox comboBox = receivers;
		TextBox textBox = address;
		bool flag = (protocol.IsEnabled = enabled);
		bool isEnabled = (textBox.IsEnabled = flag);
		comboBox.IsEnabled = isEnabled;
	}

	private void Toggle()
	{
		if (!closingRequested)
		{
			CancellationTokenSource cancellationTokenSource = pendingStart;
			if (cancellationTokenSource != null && !cancellationTokenSource.IsCancellationRequested)
			{
				cancellationTokenSource.Cancel();
				connect.IsEnabled = false;
				ShowSession("Cancelling connection…");
			}
			else if (!busy)
			{
				transition = (active ? StopWithStatusAsync("Receiver stopped.") : StartAsync());
			}
		}
	}

	private async Task StartAsync()
	{
		int id;
		string error;
		if (!ValidRoute(address.Text, ProtocolName, out Uri root))
		{
			ShowSession("Enter a valid receiver base address without a query or fragment. For KiwiSDR, use host and port only.");
			address.Focus();
		}
		else
		{
			if (!Tune())
			{
				return;
			}
			if (ProtocolName == "WebSDR")
			{
				try
				{
					Process.Start(new ProcessStartInfo(root.AbsoluteUri)
					{
						UseShellExecute = true
					});
					ShowSession("Opened WebSDR in the browser · tune there.");
					SavePreferences();
					return;
				}
				catch (Exception ex) when (((ex is IOException || ex is InvalidOperationException || ex is Win32Exception) ? 1 : 0) != 0)
				{
					ShowSession("Could not open the receiver in your browser.");
					return;
				}
			}
			decoderDesk.SourceChanged("Receiver starting · live decode was stopped.");
			using CancellationTokenSource attempt = new CancellationTokenSource();
			pendingStart = attempt;
			attemptedRoute = (root, ProtocolName);
			busy = true;
			SetTargetEnabled(enabled: false);
			TextBox textBox = frequency;
			bool isEnabled = (modes.IsEnabled = false);
			textBox.IsEnabled = isEnabled;
			id = ++session;
			error = null;
			display.Reset();
			face.State = 1;
			ShowSession("Connecting…");
			connect.Content = "Cancel connection";
			try
			{
				await decoderDesk.StopPlaybackAsync();
				attempt.Token.ThrowIfCancellationRequested();
				extra = ExtraDesktopReceivers.Create(ProtocolName);
				IDesktopProfiledReceiver desktopProfiledReceiver = extra;
				if (desktopProfiledReceiver != null)
				{
					desktopProfiledReceiver.Audio += Pcm;
					desktopProfiledReceiver.Spectrum += delegate(byte[] line)
					{
						lock (sessionGate)
						{
							if (id == session)
							{
								display.Push(line);
							}
						}
					};
					desktopProfiledReceiver.Level += delegate(double val)
					{
						lock (sessionGate)
						{
							if (id == session && active)
							{
								face.PushLevel(val);
							}
						}
					};
					desktopProfiledReceiver.Status += delegate(string message)
					{
						Dispatcher.UIThread.Post(delegate
						{
							if (id == session && !closingRequested)
							{
								ShowSession(message);
							}
						});
					};
					desktopProfiledReceiver.Disconnected += ReceiverLost;
					desktopProfiledReceiver.Profiles += delegate((string Id, string Name)[] options)
					{
						Dispatcher.UIThread.Post(delegate
						{
							if (id == session && !closingRequested)
							{
								profiles.IsVisible = false;
								profiles.ItemsSource = options.Select(((string Id, string Name) x) => new ProfileOption(x.Id, x.Name)).ToArray();
								profiles.IsVisible = options.Length != 0;
							}
						});
					};
					desktopProfiledReceiver.Configuration += delegate(double center, double span, double actual)
					{
						Dispatcher.UIThread.Post(delegate
						{
							if (id == session && !closingRequested)
							{
								if (double.IsFinite(center) && double.IsFinite(span) && span > 0.0)
								{
									profileCenter = center;
									profileSpan = span;
								}
								if (ReceiverCapabilities.Accepts(ProtocolName, actual / 1000.0))
								{
									if (Math.Abs(actual - hz) > 1.0)
									{
										decoderDesk.SourceChanged("Receiver changed frequency · start a new live decode.");
									}
									hz = actual;
									frequency.Text = Number(hz / 1000.0);
									if (active)
									{
										ShowSession("Receiver confirmed " + DialSummary() + ".");
									}
								}
								SetWaterfall();
							}
						});
					};
					await desktopProfiledReceiver.ConnectAsync(root.AbsoluteUri, hz, Mode, Bandwidth, attempt.Token);
				}
				else if (ProtocolName == "UberSDR")
				{
					uber = new UberSdrClient();
					uber.Audio += Pcm;
					uber.Disconnected += ReceiverLost;
					uber.Status += delegate(string message)
					{
						Dispatcher.UIThread.Post(delegate
						{
							if (id == session && active && !closingRequested)
							{
								ShowSession("UberSDR: " + message);
							}
						});
					};
					await uber.ConnectAsync(root.AbsoluteUri, hz, Mode, Bandwidth, attempt.Token);
				}
				else
				{
					kiwi = new KiwiClient(playbackEnabled: false);
					kiwi.DemodulatedAudio += Pcm;
					kiwi.WaterfallLine += delegate(object? _, byte[] line)
					{
						lock (sessionGate)
						{
							if (id == session)
							{
								display.Push(line);
							}
						}
					};
					kiwi.Level += delegate(double value)
					{
						lock (sessionGate)
						{
							if (id == session && active)
							{
								face.PushLevel(value);
								Volatile.Write(ref scanLevel, value);
							}
						}
					};
					kiwi.WaterfallUnavailable += delegate(object? _, string reason)
					{
						lock (sessionGate)
						{
							if (id == session)
							{
								display.LoseSpectrum(reason);
							}
						}
					};
					kiwi.Error += delegate(object? _, string err)
					{
						ReceiverLost(err);
					};
					await kiwi.ConnectAsync(root.AbsoluteUri, hz, Mode.ToLowerInvariant(), Bandwidth, attempt.Token);
				}
				attempt.Token.ThrowIfCancellationRequested();
				if (error != null)
				{
					throw new IOException(error);
				}
				if (!Connected)
				{
					throw new IOException("Receiver disconnected during startup.");
				}
				double startingVolume = EffectiveVolume;
				IAudioPlayer audioPlayer = await Task.Run(() => createAudio(startingVolume), attempt.Token);
				if (attempt.IsCancellationRequested || error != null || !Connected)
				{
					audioPlayer.Dispose();
					attempt.Token.ThrowIfCancellationRequested();
					throw new IOException(error ?? "Receiver disconnected during audio startup.");
				}
				audioPlayer.SetVolume(EffectiveVolume);
				if (uber != null)
				{
					display.LoseSpectrum("This receiver does not supply a waterfall.");
				}
				lock (sessionGate)
				{
					audio = audioPlayer;
					active = true;
				}
				kiwi?.SetWaterfallView(zoom, hz);
				kiwi?.RequestAudio();
				face.State = 2;
				display.Active = true;
				connect.Content = "Stop receiver";
				UpdateRecordButton();
				ShowSession("Receiving");
				SavePreferences();
			}
			catch (Exception ex2)
			{
				await StopAsync();
				if (!closingRequested)
				{
					ShowSession(attempt.IsCancellationRequested ? "Connection cancelled." : ("Could not start: " + (error ?? ex2.Message)));
				}
			}
			finally
			{
				pendingStart = null;
				busy = false;
				connect.IsEnabled = !closingRequested;
				TextBox textBox2 = frequency;
				isEnabled = (modes.IsEnabled = !closingRequested);
				textBox2.IsEnabled = isEnabled;
				if (!active && !closingRequested)
				{
					SetTargetEnabled(enabled: true);
				}
				RefreshTicker();
			}
		}
		void Pcm(byte[] pcm)
		{
			lock (sessionGate)
			{
				if (id == session && active)
				{
					audio?.Add(pcm);
					display.Beat(pcm);
					int num = extra?.AudioSampleRate ?? uber?.AudioSampleRate ?? 12000;
					decoderDesk.Receive(pcm, num);
					if (num == 12000)
					{
						WriteRecording(pcm);
					}
				}
			}
		}
		void ReceiverLost(string message)
		{
			Dispatcher.UIThread.Post(delegate
			{
				if (id == session)
				{
					error = message;
					if (active && !busy && !closingRequested)
					{
						transition = StopWithStatusAsync(message);
					}
				}
			});
		}
	}

	private async Task StopWithStatusAsync(string message)
	{
		busy = true;
		connect.IsEnabled = false;
		StopScan();
		try
		{
			await StopAsync();
			ShowSession(message);
		}
		finally
		{
			busy = false;
			connect.IsEnabled = !closingRequested;
			if (!closingRequested)
			{
				SetTargetEnabled(enabled: true);
			}
			RefreshTicker();
		}
	}

	private async Task StopAsync()
	{
		IAudioPlayer audioPlayer;
		lock (sessionGate)
		{
			session++;
			active = false;
			audioPlayer = audio;
			audio = null;
		}
		FinishRecording();
		decoderDesk.SourceChanged("Receiver stopped · kept current work.");
		face.State = 0;
		face.PushLevel(-120.0);
		display.Reset();
		connect.Content = ((ProtocolName == "WebSDR") ? "Open browser" : "Start receiver");
		UpdateRecordButton();
		KiwiClient kiwiClient = kiwi;
		kiwi = null;
		UberSdrClient oldUber = uber;
		uber = null;
		IDesktopProfiledReceiver oldExtra = extra;
		extra = null;
		profiles.IsVisible = false;
		profiles.ItemsSource = null;
		profileCenter = (profileSpan = null);
		SetWaterfall();
		audioPlayer?.Dispose();
		try
		{
			if (kiwiClient != null)
			{
				await kiwiClient.DisposeAsync();
			}
		}
		catch (Exception ex)
		{
			status.Text = ex.Message;
		}
		try
		{
			if (oldUber != null)
			{
				await oldUber.DisposeAsync();
			}
		}
		catch (Exception ex2)
		{
			status.Text = ex2.Message;
		}
		try
		{
			if (oldExtra != null)
			{
				await oldExtra.DisposeAsync();
			}
		}
		catch (Exception ex3)
		{
			status.Text = ex3.Message;
		}
	}

	private void LoadPreferences()
	{
		try
		{
			if (!File.Exists(configPath))
			{
				return;
			}
			Preferences preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(configPath));
			if ((object)preferences != null)
			{
				bool flag;
				switch (preferences.Protocol)
				{
				case "UberSDR":
				case "OpenWebRX":
				case "SDRconnect":
				case "WebSDR":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				string text = (flag ? preferences.Protocol : "KiwiSDR");
				Uri root;
				bool flag2 = ValidRoute(preferences.Address, text, out root);
				if (flag2)
				{
					savedRoute = (Address: root.AbsoluteUri, Protocol: text);
				}
				receivers.SelectedItem = entries.FirstOrDefault((ReceiverEntry x) => x.Protocol == savedRoute.Protocol && ValidRoute(x.Address, x.Protocol, out Uri root2) && root2.AbsoluteUri == savedRoute.Address);
				address.Text = savedRoute.Address;
				protocol.SelectedItem = savedRoute.Protocol;
				connect.Content = ((ProtocolName == "WebSDR") ? "Open browser" : "Start receiver");
				frequency.Text = preferences.Frequency;
				modes.SelectedItem = preferences.Mode;
				if (modes.SelectedIndex < 0)
				{
					modes.SelectedIndex = 0;
				}
				volume.Value = (double.IsFinite(preferences.Volume) ? Math.Clamp(preferences.Volume, 0.0, 100.0) : 65.0);
				muted = preferences.Muted;
				mute.Content = (muted ? "Unmute" : "Mute");
				bandwidthChoice.SelectedIndex = Math.Clamp(preferences.Width, 0, 2);
				scroll.IsChecked = preferences.ScrollReceiverDetails;
				scrubPreferences = !flag2;
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	private void SavePreferences()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(configPath));
			if (ValidRoute(address.Text, ProtocolName, out Uri root))
			{
				savedRoute = (Address: root.AbsoluteUri, Protocol: ProtocolName);
			}
			File.WriteAllText(configPath + ".tmp", JsonSerializer.Serialize(new Preferences(savedRoute.Address, savedRoute.Protocol, FormattableString.Invariant($"{hz / 1000.0:0.###}"), Mode, volume.Value, scroll.IsChecked == true, bandwidthChoice.SelectedIndex, muted)));
			File.Move(configPath + ".tmp", configPath, overwrite: true);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	private async Task ShowListeningSetupsAsync()
	{
		if (busy || closingRequested)
		{
			return;
		}
		List<DesktopListeningSetup> saved = new List<DesktopListeningSetup>();
		try
		{
			if (File.Exists(SetupsPath) && new FileInfo(SetupsPath).Length <= 256000)
			{
				saved = (JsonSerializer.Deserialize<List<DesktopListeningSetup>>(File.ReadAllText(SetupsPath)) ?? new List<DesktopListeningSetup>()).Where((DesktopListeningSetup s) => s?.Valid() ?? false).Take(80).ToList();
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
		{
		}
		Window dialog = new Window
		{
			Title = "Undercroft Receiver · Listening setups",
			Width = 510.0,
			Height = 350.0,
			MinWidth = 395.0,
			MinHeight = 270.0,
			WindowStartupLocation = WindowStartupLocation.CenterOwner,
			Background = base.Background,
			Foreground = base.Foreground
		};
		ListBox list = new ListBox();
		AutomationProperties.SetName(list, "Saved listening setups");
		TextBox name = new TextBox
		{
			Watermark = "Name this setup",
			MaxLength = 60
		};
		TextBlock hint = new TextBlock
		{
			Foreground = Dim,
			TextWrapping = TextWrapping.Wrap
		};
		Button restore = ButtonFor("Restore");
		Button button = ButtonFor("Save current");
		Button remove = ButtonFor("Remove");
		Button item = Click("Close", delegate
		{
			dialog.Close();
		});
		DesktopListeningSetup chosen = null;
		bool replacing = false;
		bool removing = false;
		restore.Click += delegate
		{
			Restore();
		};
		ActivateByKey(list, Restore);
		list.SelectionChanged += delegate
		{
			replacing = (removing = false);
			Update();
		};
		name.TextChanged += delegate
		{
			replacing = false;
		};
		button.Click += delegate
		{
			string label = name.Text?.Trim() ?? "";
			ReceiverEntry receiverEntry = ActiveTarget();
			if ((object)receiverEntry == null)
			{
				hint.Text = "Choose a receiver first.";
			}
			else
			{
				DesktopListeningSetup desktopListeningSetup = new DesktopListeningSetup(label, receiverEntry, hz / 1000.0, Mode, bandwidthChoice.SelectedIndex);
				if (!desktopListeningSetup.Valid())
				{
					hint.Text = "Enter a name and choose a compatible native receiver and frequency.";
				}
				else
				{
					List<DesktopListeningSetup> list2 = saved.ToList();
					int num = list2.FindIndex((DesktopListeningSetup x) => x.Name.Equals(label, StringComparison.OrdinalIgnoreCase));
					if (num >= 0 && !replacing)
					{
						replacing = true;
						hint.Text = "A setup has that name. Click Save current again to replace it.";
					}
					else if (num < 0 && list2.Count >= 80)
					{
						hint.Text = "Remove a setup first; the limit is 80.";
					}
					else
					{
						if (num < 0)
						{
							list2.Add(desktopListeningSetup);
						}
						else
						{
							list2[num] = desktopListeningSetup;
						}
						if (Save(list2))
						{
							name.Text = "";
							Refresh(desktopListeningSetup);
						}
					}
				}
			}
		};
		remove.Click += delegate
		{
			DesktopListeningSetup current = Selected<DesktopListeningSetup>(list);
			if ((object)current != null)
			{
				if (!removing)
				{
					removing = true;
					hint.Text = "Click Remove again to delete this setup.";
				}
				else if (Save(saved.Where((DesktopListeningSetup x) => !object.Equals(x, current)).ToList()))
				{
					Refresh(null);
				}
			}
		};
		Refresh(null);
		WrapPanel wrapPanel = new WrapPanel
		{
			ItemSpacing = 5.0,
			LineSpacing = 4.0,
			Children =
			{
				(Control)button,
				(Control)restore,
				(Control)remove,
				(Control)item
			}
		};
		dialog.Content = new Border
		{
			Padding = new Thickness(13.0),
			Child = DeskPage(Legend("SAVED LISTENING SETUPS"), list, hint, name, wrapPanel)
		};
		await dialog.ShowDialog(this);
		if ((object)chosen == null)
		{
			return;
		}
		DesktopListeningSetup setup = chosen;
		if (!closingRequested)
		{
			bool flag = settingDial;
			settingDial = true;
			try
			{
				bandwidthChoice.SelectedIndex = setup.Width;
			}
			finally
			{
				settingDial = flag;
			}
			await ListenAt(setup.Receiver, new QuickDial(setup.Khz, setup.Mode));
			if (active && SameRoute(ActiveTarget(), setup.Receiver))
			{
				ShowSession("Restored listening setup: " + setup.Name);
			}
		}
		void Refresh(DesktopListeningSetup? current)
		{
			ListBoxItem[] array = saved.Select((DesktopListeningSetup x) => DeskRow(x.Name, $"{Number(x.Khz)} kHz {x.Mode} · {x.Receiver.Name}", x)).ToArray();
			list.ItemsSource = array;
			if ((object)current != null)
			{
				list.SelectedItem = array.FirstOrDefault((ListBoxItem x) => object.Equals(x.Tag, current));
			}
			Update();
		}
		void Restore()
		{
			DesktopListeningSetup desktopListeningSetup = Selected<DesktopListeningSetup>(list);
			if ((object)desktopListeningSetup != null)
			{
				if (wav != null)
				{
					hint.Text = "Stop recording before restoring a setup.";
				}
				else
				{
					chosen = desktopListeningSetup;
					dialog.Close();
				}
			}
		}
		bool Save(List<DesktopListeningSetup> next)
		{
			try
			{
				Directory.CreateDirectory(ProfileFolder);
				string text = SetupsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
				try
				{
					File.WriteAllText(text, JsonSerializer.Serialize(next));
					File.Move(text, SetupsPath, overwrite: true);
				}
				finally
				{
					if (File.Exists(text))
					{
						File.Delete(text);
					}
				}
				saved = next;
				return true;
			}
			catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
				hint.Text = "Could not save listening setups.";
				return false;
			}
		}
		void Update()
		{
			DesktopListeningSetup desktopListeningSetup = Selected<DesktopListeningSetup>(list);
			Button button2 = restore;
			bool isEnabled = (remove.IsEnabled = (object)desktopListeningSetup != null);
			button2.IsEnabled = isEnabled;
			hint.Text = (((object)desktopListeningSetup == null) ? "Save the receiver, frequency, mode and bandwidth you are using." : $"{desktopListeningSetup.Receiver.Name} · {Number(desktopListeningSetup.Khz)} kHz {desktopListeningSetup.Mode} · {(new string[3] { "Auto", "Narrow", "Wide" })[desktopListeningSetup.Width]} BW");
		}
	}

	private async Task ExportLogbookAsync()
	{
		if (catches.Count == 0)
		{
			ShowSession("No catches to export yet.");
			return;
		}
		try
		{
			IStorageFile storageFile = await base.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = "Export Undercroft Logbook",
				SuggestedFileName = "undercroft-logbook.csv",
				DefaultExtension = "csv",
				FileTypeChoices = new global::_003C_003Ez__ReadOnlySingleElementList<FilePickerFileType>(new FilePickerFileType("CSV")
				{
					Patterns = new global::_003C_003Ez__ReadOnlySingleElementList<string>("*.csv")
				})
			});
			if (storageFile == null)
			{
				return;
			}
			await using Stream stream = await storageFile.OpenWriteAsync();
			if (stream.CanSeek)
			{
				stream.SetLength(0L);
			}
			await using StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			await writer.WriteLineAsync("UTC,Frequency kHz,Mode,Receiver,Note,Aircheck");
			LogEntry[] array = catches.ToArray();
			foreach (LogEntry logEntry in array)
			{
				await writer.WriteLineAsync(string.Join(",", new string[6]
				{
					logEntry.Utc.ToString("O", CultureInfo.InvariantCulture),
					Number(logEntry.Khz),
					logEntry.Mode,
					logEntry.Receiver,
					logEntry.Note,
					logEntry.Wav ?? ""
				}.Select(Cell)));
			}
			await writer.FlushAsync();
			ShowSession("Logbook exported.");
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			ShowSession("Could not export the Logbook.");
		}
		static string Cell(string s)
		{
			bool flag = s.Length > 0;
			if (flag)
			{
				bool flag2;
				switch (s.TrimStart().FirstOrDefault())
				{
				case '+':
				case '-':
				case '=':
				case '@':
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				bool flag3 = flag2;
				if (!flag3)
				{
					bool flag4;
					switch (s[0])
					{
					case '\t':
					case '\n':
					case '\r':
						flag4 = true;
						break;
					default:
						flag4 = false;
						break;
					}
					flag3 = flag4;
				}
				flag = flag3;
			}
			if (flag)
			{
				s = "'" + s;
			}
			return "\"" + s.Replace("\"", "\"\"") + "\"";
		}
	}

	private async Task<bool> RefreshOnAirUberAsync(CancellationToken token)
	{
		ReceiverEntry[] array = await UberSdrDirectory.FetchAsync(token);
		if (closingRequested || shuttingDown || token.IsCancellationRequested)
		{
			return false;
		}
		onAirUber.Clear();
		onAirUber.AddRange(array);
		ReceiverEntry[] array2 = array;
		foreach (ReceiverEntry rx in array2)
		{
			if (!entries.Any((ReceiverEntry existing) => SameRoute(existing, rx)))
			{
				entries.Add(rx);
			}
		}
		RefreshLibraryReceivers();
		return array.Length != 0;
	}

	private Control BuildWeather()
	{
		try
		{
			FileInfo fileInfo = new FileInfo(WeatherFile);
			if (fileInfo != null && fileInfo.Exists)
			{
				long length = fileInfo.Length;
				if (length > 0 && length <= 8192)
				{
					weatherPreferences = JsonSerializer.Deserialize<DesktopWeatherPreferences>(File.ReadAllText(WeatherFile)) ?? new DesktopWeatherPreferences();
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
		{
		}
		WeatherPlace place = weatherPreferences.Place;
		if ((object)place != null)
		{
			double latitude = place.Latitude;
			if (latitude >= -90.0 && latitude <= 90.0)
			{
				double longitude = place.Longitude;
				if (longitude >= -180.0 && longitude <= 180.0)
				{
					string label = place.Label;
					if (label != null)
					{
						int length2 = label.Length;
						if (length2 > 0 && length2 <= 200)
						{
							goto IL_011b;
						}
					}
				}
			}
		}
		weatherPreferences = new DesktopWeatherPreferences(Enabled: false, weatherPreferences.Fahrenheit);
		goto IL_011b;
		IL_011b:
		AutomationProperties.SetName(weatherText, "Local weather");
		Button button = Click("Weather", (Func<Task>)ShowWeatherSettingsAsync);
		AutomationProperties.SetName(button, "Local weather settings");
		ToolTip.SetTip(button, "Optional weather by city or ZIP code. Off until enabled.");
		weatherTimer.Tick += delegate
		{
			RefreshWeatherAsync();
		};
		base.Opened += delegate
		{
			ConfigureWeatherRefresh();
		};
		base.Closed += delegate
		{
			weatherTimer.Stop();
			weatherRequest?.Cancel();
		};
		weatherText.IsVisible = weatherPreferences.Enabled;
		return Horizontal(button, weatherText);
	}

	private void ConfigureWeatherRefresh()
	{
		weatherTimer.Stop();
		weatherRequest?.Cancel();
		weatherRequest = null;
		weatherText.IsVisible = weatherPreferences.Enabled && (object)weatherPreferences.Place != null;
		if (!weatherText.IsVisible)
		{
			weatherText.Text = "";
			return;
		}
		weatherText.Text = "Updating weather…";
		RefreshWeatherAsync();
		weatherTimer.Start();
	}

	private async Task RefreshWeatherAsync()
	{
		if (weatherRequest != null || !weatherPreferences.Enabled)
		{
			return;
		}
		WeatherPlace place = weatherPreferences.Place;
		if ((object)place == null)
		{
			return;
		}
		using CancellationTokenSource request = new CancellationTokenSource();
		weatherRequest = request;
		try
		{
			WeatherReading weatherReading = await LocalWeather.ReadAsync(place, request.Token);
			if (weatherRequest == request && !request.IsCancellationRequested)
			{
				bool fahrenheit = weatherPreferences.Fahrenheit;
				string text = weatherReading.TemperatureText(fahrenheit) + " · " + weatherReading.Conditions;
				weatherText.Text = text;
				ToolTip.SetTip(weatherText, string.Join("\n", new string[5]
				{
					place.Label,
					text,
					weatherReading.FeelsLikeText(fahrenheit),
					weatherReading.WindText(fahrenheit),
					"Weather data by Open-Meteo.com"
				}.Where((string s) => s != null)));
			}
		}
		catch (OperationCanceledException) when (request.IsCancellationRequested)
		{
		}
		catch (Exception ex2) when (((ex2 is HttpRequestException || ex2 is IOException || ex2 is InvalidDataException || ex2 is JsonException || ex2 is TimeoutException || ex2 is ArgumentException) ? 1 : 0) != 0)
		{
			if (weatherRequest == request && !request.IsCancellationRequested)
			{
				weatherText.Text = "Weather unavailable";
				ToolTip.SetTip(weatherText, "Could not retrieve current conditions for " + place.Label + ".");
			}
		}
		finally
		{
			if (weatherRequest == request)
			{
				weatherRequest = null;
			}
		}
	}

	private async Task ShowWeatherSettingsAsync()
	{
		CancellationTokenSource lookup = new CancellationTokenSource();
		ComboBox results;
		TextBox query;
		CheckBox enabled;
		WeatherPlace location;
		TextBlock hint;
		Button apply;
		Button find;
		bool disposed;
		try
		{
			results = new ComboBox
			{
				HorizontalAlignment = HorizontalAlignment.Stretch,
				IsVisible = false
			};
			query = new TextBox
			{
				Watermark = "Enter a US ZIP code or city",
				MaxLength = 100
			};
			enabled = new CheckBox
			{
				Content = "Show local weather",
				IsChecked = weatherPreferences.Enabled
			};
			CheckBox fahrenheit = new CheckBox
			{
				Content = "Use Fahrenheit",
				IsChecked = weatherPreferences.Fahrenheit
			};
			location = weatherPreferences.Place;
			hint = new TextBlock
			{
				Text = (location?.Label ?? "No location selected."),
				Foreground = Dim,
				TextWrapping = TextWrapping.Wrap
			};
			TextBlock item = new TextBlock
			{
				Text = "Forecast: Open-Meteo · US ZIP lookup: Zippopotam.us",
				TextWrapping = TextWrapping.Wrap,
				FontSize = 11.0,
				Foreground = Dim
			};
			TextBlock item2 = new TextBlock
			{
				Text = "Only the ZIP or city you type is used to look up a place. Forecast requests use rounded coordinates. No device location is requested.",
				FontSize = 11.0,
				Foreground = Dim,
				TextWrapping = TextWrapping.Wrap
			};
			AutomationProperties.SetName(query, "US ZIP code or city");
			AutomationProperties.SetName(results, "Matching places");
			AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
			apply = ButtonFor("Apply", primary: true);
			find = ButtonFor("Find place");
			enabled.IsCheckedChanged += delegate
			{
				AllowApply();
			};
			results.SelectionChanged += delegate
			{
				if (results.SelectedItem is WeatherPlace weatherPlace)
				{
					location = weatherPlace;
					enabled.IsChecked = true;
					hint.Text = weatherPlace.Label;
					AllowApply();
				}
			};
			Window dialog = new Window
			{
				Title = "Local weather",
				Width = 475.0,
				SizeToContent = SizeToContent.Height,
				CanResize = false,
				WindowStartupLocation = WindowStartupLocation.CenterOwner,
				Background = Ink("#131C22"),
				Foreground = Ink("#E5EAEE")
			};
			disposed = false;
			dialog.Closed += delegate
			{
				disposed = true;
				lookup.Cancel();
			};
			find.Click += async delegate
			{
				await FindAsync();
			};
			query.KeyDown += async delegate(object? _, KeyEventArgs e)
			{
				if (e.Key == Key.Return)
				{
					e.Handled = true;
					await FindAsync();
				}
			};
			apply.Click += delegate
			{
				DesktopWeatherPreferences value = new DesktopWeatherPreferences(enabled.IsChecked == true, fahrenheit.IsChecked == true, location);
				try
				{
					Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(WeatherFile)));
					File.WriteAllText(WeatherFile + ".tmp", JsonSerializer.Serialize(value));
					File.Move(WeatherFile + ".tmp", WeatherFile, overwrite: true);
					weatherPreferences = value;
					ConfigureWeatherRefresh();
					dialog.Close();
				}
				catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
				{
					hint.Text = "Weather settings could not be saved.";
				}
			};
			Button button = ButtonFor("Clear location");
			button.Click += delegate
			{
				results.ItemsSource = null;
				results.IsVisible = false;
				location = null;
				enabled.IsChecked = false;
				hint.Text = "No location selected.";
				AllowApply();
			};
			Button button2 = ButtonFor("Cancel");
			button2.Click += delegate
			{
				dialog.Close();
			};
			Grid grid = new Grid
			{
				ColumnDefinitions = new ColumnDefinitions("*,Auto"),
				ColumnSpacing = 7.0
			};
			grid.Children.Add(query);
			Place(grid, find, 0, 1);
			dialog.Content = new StackPanel
			{
				Margin = new Thickness(16.0),
				Spacing = 9.0,
				Children =
				{
					(Control)enabled,
					(Control)grid,
					(Control)results,
					(Control)hint,
					(Control)fahrenheit,
					(Control)item2,
					(Control)item,
					(Control)Horizontal(button, button2, apply)
				}
			};
			AllowApply();
			await dialog.ShowDialog(this);
		}
		finally
		{
			if (lookup != null)
			{
				((IDisposable)lookup).Dispose();
			}
		}
		void AllowApply()
		{
			apply.IsEnabled = enabled.IsChecked != true || (object)location != null;
		}
		async Task FindAsync()
		{
			if (!find.IsEnabled || string.IsNullOrWhiteSpace(query.Text))
			{
				return;
			}
			find.IsEnabled = false;
			hint.Text = "Looking up that place…";
			try
			{
				IReadOnlyList<WeatherPlace> readOnlyList = await LocalWeather.ResolveAsync(query.Text, lookup.Token);
				if (!disposed)
				{
					results.ItemsSource = readOnlyList;
					results.IsVisible = readOnlyList.Count > 0;
					results.SelectedIndex = ((readOnlyList.Count != 1) ? (-1) : 0);
					TextBlock textBlock = hint;
					textBlock.Text = readOnlyList.Count switch
					{
						0 => "No matching places.",
						1 => readOnlyList[0].Label,
						_ => "Select the matching place.",
					};
				}
			}
			catch (OperationCanceledException) when (lookup.IsCancellationRequested)
			{
			}
			catch (ArgumentException ex2)
			{
				if (!disposed)
				{
					hint.Text = ex2.Message;
				}
			}
			catch (Exception ex3) when (((ex3 is HttpRequestException || ex3 is IOException || ex3 is InvalidDataException || ex3 is JsonException || ex3 is TimeoutException) ? 1 : 0) != 0)
			{
				if (!disposed)
				{
					hint.Text = "Location lookup was unavailable. Try again.";
				}
			}
			finally
			{
				if (!disposed)
				{
					find.IsEnabled = true;
				}
			}
		}
	}

	private Control BuildWorkbench()
	{
		workbenchGrid = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions($"*,{330.0}"),
			ColumnSpacing = 10.0,
			ClipToBounds = true
		};
		workbenchGrid.Children.Add(display);
		Control control = MakeLibrary();
		deskFaces = new Control[3]
		{
			control,
			WithTitle("04  /  CW DESK", decoderDesk.CwView),
			WithTitle("04  /  WEATHERFAX + SSTV", decoderDesk.ImageView)
		};
		Panel panel = new Panel();
		Control[] array = deskFaces;
		foreach (Control control2 in array)
		{
			control2.IsVisible = control2 == control;
			panel.Children.Add(control2);
		}
		drawer = (Border)Case(panel);
		drawer.RenderTransform = drawerPosition;
		Place(workbenchGrid, drawer, 0, 1);
		(Workbench, Button)[] array2 = new(Workbench, Button)[3]
		{
			(Workbench.Library, libraryButton),
			(Workbench.Cw, cwButton),
			(Workbench.Image, imagesButton)
		};
		for (int i = 0; i < array2.Length; i++)
		{
			var (which, button) = array2[i];
			AutomationProperties.SetName(button, button.Content?.ToString() ?? "Desk");
			button.Click += delegate
			{
				SetDesk((activeDesk == which) ? ((Workbench?)null) : new Workbench?(which));
			};
		}
		SetDeskAppearance();
		drawerTimer.Tick += delegate
		{
			AdvanceDrawer();
		};
		animatePanels.IsCheckedChanged += delegate
		{
			SaveWorkbench();
		};
		recordWav.Click += delegate
		{
			ToggleRecording();
		};
		scanPresets.Click += delegate
		{
			ToggleScan();
		};
		scanClock.Tick += delegate
		{
			AdvanceScan();
		};
		base.Closed += delegate
		{
			drawerTimer.Stop();
			scanClock.Stop();
		};
		UpdateRecordButton();
		return workbenchGrid;
	}

	private Control WithTitle(string title, Control body)
	{
		Grid obj = new Grid
		{
			RowDefinitions = new RowDefinitions("Auto,*"),
			RowSpacing = 7.0,
			Children = { (Control)Legend(title) }
		};
		Place(obj, body, 1);
		return obj;
	}

	private void SetDesk(Workbench? next)
	{
		if (drawer == null || workbenchGrid == null || activeDesk == next)
		{
			return;
		}
		Workbench? workbench = shownDesk;
		activeDesk = next;
		SetDeskAppearance();
		if (next.HasValue)
		{
			Workbench valueOrDefault = next.GetValueOrDefault();
			if (!drawer.IsVisible)
			{
				drawerPosition.X = 342.0;
				drawer.IsVisible = true;
			}
			workbenchGrid.ColumnDefinitions[1].Width = new GridLength(330.0);
			workbenchGrid.ColumnSpacing = 10.0;
			if (workbench != next && workbench.HasValue)
			{
				drawerPosition.X = Math.Max(drawerPosition.X, 330.0);
			}
			foreach (var item3 in deskFaces.Select((Control c, int i) => (c: c, i: i)))
			{
				Control item = item3.c;
				int item2 = item3.i;
				item.IsVisible = item2 == (int)valueOrDefault;
			}
			shownDesk = valueOrDefault;
		}
		drawerFrom = drawerPosition.X;
		drawerTarget = ((!next.HasValue) ? 342.0 : 0.0);
		drawerStart = Environment.TickCount64;
		if (animatePanels.IsChecked != true || Math.Abs(drawerFrom - drawerTarget) < 1.0)
		{
			FinishDrawer();
		}
		else
		{
			drawerTimer.Start();
		}
	}

	private void SetDeskAppearance()
	{
		(Workbench, Button)[] array = new(Workbench, Button)[3]
		{
			(Workbench.Library, libraryButton),
			(Workbench.Cw, cwButton),
			(Workbench.Image, imagesButton)
		};
		for (int i = 0; i < array.Length; i++)
		{
			(Workbench, Button) tuple = array[i];
			Workbench item = tuple.Item1;
			Button item2 = tuple.Item2;
			bool flag = activeDesk == item;
			item2.Background = (flag ? DeskOn : DeskOff);
			item2.Foreground = (flag ? Green : base.Foreground);
			string value = (flag ? "Hide this desk and widen the waterfall" : ("Show " + item2.Content));
			ToolTip.SetTip(item2, value);
			AutomationProperties.SetHelpText(item2, value);
		}
	}

	private void AdvanceDrawer()
	{
		double num = Math.Clamp((double)(Environment.TickCount64 - drawerStart) / 170.0, 0.0, 1.0);
		if (num >= 1.0)
		{
			FinishDrawer();
			return;
		}
		double num2 = num * num * (3.0 - 2.0 * num);
		drawerPosition.X = drawerFrom + (drawerTarget - drawerFrom) * num2;
	}

	internal void CompleteWorkbenchTransitionForTest()
	{
		FinishDrawer();
	}

	private void FinishDrawer()
	{
		drawerTimer.Stop();
		drawerPosition.X = drawerTarget;
		Workbench? workbench = activeDesk;
		if (!workbench.HasValue && drawer != null && workbenchGrid != null)
		{
			drawer.IsVisible = false;
			workbenchGrid.ColumnDefinitions[1].Width = new GridLength(0.0);
			workbenchGrid.ColumnSpacing = 0.0;
			shownDesk = null;
		}
	}

	private void AdvanceWorkbench()
	{
		string text = recordingFailure;
		if (text != null)
		{
			FinishRecording();
			ShowSession(text);
		}
	}

	private Control MakeLibrary()
	{
		TabControl tabControl = new TabControl();
		AutomationProperties.SetName(tabControl, "Station Library");
		tabControl.ItemsSource = new TabItem[4]
		{
			Tab("Presets", MakePresets()),
			Tab("Receivers", MakeReceivers()),
			Tab("On Air", MakeSchedule()),
			Tab("Logbook", MakeLogbook())
		};
		tabControl.SelectedIndex = 0;
		return WithTitle("03  /  STATION LIBRARY", tabControl);
	}

	private static TabItem Tab(string label, Control content)
	{
		TabItem obj = new TabItem
		{
			Header = new TextBlock
			{
				Text = label,
				FontSize = 12.0
			},
			Content = content,
			FontSize = 12.0,
			MinHeight = 28.0,
			MinWidth = 0.0,
			Padding = new Thickness(6.0, 3.0)
		};
		AutomationProperties.SetName(obj, label);
		return obj;
	}

	private static Grid DeskPage(params Control[] children)
	{
		Grid grid = new Grid
		{
			RowSpacing = 5.0
		};
		for (int i = 0; i < children.Length; i++)
		{
			grid.RowDefinitions.Add(new RowDefinition((children[i] is ListBox) ? GridLength.Star : GridLength.Auto));
			Place(grid, children[i], i);
		}
		return grid;
	}

	private static ListBoxItem DeskRow(string title, string metadata, object value)
	{
		ListBoxItem obj = new ListBoxItem
		{
			Tag = value,
			Content = new StackPanel
			{
				Spacing = 2.0,
				Children =
				{
					(Control)new TextBlock
					{
						Text = title,
						TextTrimming = TextTrimming.CharacterEllipsis
					},
					(Control)new TextBlock
					{
						Text = metadata,
						Foreground = Green,
						FontSize = 11.0,
						TextTrimming = TextTrimming.CharacterEllipsis
					}
				}
			}
		};
		AutomationProperties.SetName(obj, title + ", " + metadata);
		ToolTip.SetTip(obj, title + "\n" + metadata);
		return obj;
	}

	private static T? Selected<T>(ListBox list) where T : class
	{
		return (list.SelectedItem as ListBoxItem)?.Tag as T;
	}

	private static bool Matches(string? prompt, params string?[] values)
	{
		string needle = prompt?.Trim() ?? "";
		if (needle.Length != 0)
		{
			return values.Any((string s) => s?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false);
		}
		return true;
	}

	private static void ActivateByKey(ListBox list, Action action)
	{
		list.DoubleTapped += delegate
		{
			action();
		};
		list.KeyDown += delegate(object? _, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				action();
				e.Handled = true;
			}
		};
	}

	private static (long, string) ScheduleKey(double khz, string mode)
	{
		return ((long)Math.Round(khz * 1000.0), mode.ToUpperInvariant());
	}

	private string PresetSchedule(Memory item)
	{
		if (!scheduledPresets.Contains(ScheduleKey(item.Khz, item.Mode)) || scheduleFeeds == null)
		{
			return "Preset · schedule unverified";
		}
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		if (!FeedState.Fresh(scheduleFeeds.ScheduleStamp, Discovery.Season(utcNow.UtcDateTime), TimeSpan.FromHours(36), utcNow) || scheduleFeeds.Offline)
		{
			return "Cached/imported match · signal unchecked";
		}
		return "Schedule match · signal unchecked";
	}

	private Control MakePresets()
	{
		ComboBox banks = new ComboBox
		{
			ItemsSource = new string[2] { "All banks", "Favorites" }.Concat(from x in Catalog.Memories.Select((Memory m) => m.Bank).Distinct()
				where x != "Favorites"
				select x).ToArray(),
			SelectedIndex = 0,
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		AutomationProperties.SetName(banks, "Preset bank");
		AutomationProperties.SetName(presetList, "Station frequency presets; not a live schedule");
		Button recall = Click("Tune", delegate
		{
			TunePreset();
		});
		AutomationProperties.SetName(recall, "Tune selected preset");
		ToolTip.SetTip(recall, "Tune the preset frequency; schedule and reception are not verified.");
		Button star = ButtonFor("Add favorite");
		banks.SelectionChanged += delegate
		{
			Rebuild();
		};
		presetFilter.TextChanged += delegate
		{
			Rebuild();
		};
		presetList.SelectionChanged += delegate
		{
			Update();
		};
		star.Click += delegate
		{
			Memory p = Selected<Memory>(presetList) ?? new Memory("Favorites", "Manual · " + DialSummary(), hz / 1000.0, Mode, "");
			if (stars.RemoveAll((Preset x) => x.Khz == p.Khz && x.Mode == p.Mode) == 0 && stars.Count < 256)
			{
				stars.Add(new Preset(p.Name, p.Khz, p.Mode));
			}
			SaveWorkbench();
			Rebuild();
		};
		ActivateByKey(presetList, TunePreset);
		refreshPresetSchedule = Rebuild;
		Rebuild();
		Grid grid = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("*,*"),
			ColumnSpacing = 6.0
		};
		grid.Children.Add(presetFilter);
		Place(grid, banks, 0, 1);
		return DeskPage(grid, presetList, Horizontal(recall, star, scanPresets));
		void Rebuild()
		{
			string bank = (banks.SelectedItem as string) ?? "All banks";
			Memory current = Selected<Memory>(presetList);
			ListBoxItem[] array = (from m in (bank == "Favorites") ? stars.Select((Preset p) => new Memory("Favorites", p.Name, p.Khz, p.Mode, "Saved favorite")) : Catalog.Memories.Where((Memory m) => bank == "All banks" || m.Bank == bank)
				where Matches(presetFilter.Text, m.Name, m.Bank, Number(m.Khz))
				select DeskRow(m.Name, Number(m.Khz) + " kHz · " + m.Mode + " · " + PresetSchedule(m), m)).ToArray();
			presetList.ItemsSource = array;
			if ((object)current != null)
			{
				presetList.SelectedItem = array.FirstOrDefault((ListBoxItem x) => object.Equals(x.Tag, current));
			}
			Update();
		}
		void TunePreset()
		{
			Memory memory = Selected<Memory>(presetList);
			if ((object)memory != null)
			{
				StopScan();
				SetDial(memory.Khz, memory.Mode);
			}
		}
		void Update()
		{
			Memory selected = Selected<Memory>(presetList);
			recall.IsEnabled = (object)selected != null;
			star.Content = (((object)selected != null && stars.Any((Preset x) => x.Khz == selected.Khz && x.Mode == selected.Mode)) ? "Remove favorite" : "Add favorite");
		}
	}

	private Control MakeReceivers()
	{
		AutomationProperties.SetName(libraryReceivers, "Available and saved receivers");
		Button listen = Click("Listen", async delegate
		{
			ReceiverEntry receiverEntry = Selected<ReceiverEntry>(libraryReceivers);
			if ((object)receiverEntry != null)
			{
				await ListenAt(receiverEntry, null);
			}
		});
		Button pin = Click("★ Favorite", delegate
		{
			ReceiverEntry receiverEntry = Selected<ReceiverEntry>(libraryReceivers);
			if ((object)receiverEntry != null)
			{
				string item = RouteKey(receiverEntry.Address);
				if (!pinnedReceivers.Remove(item) && pinnedReceivers.Count < 256)
				{
					pinnedReceivers.Add(item);
				}
				SaveWorkbench();
				RefreshLibraryReceivers();
			}
		});
		libraryReceivers.SelectionChanged += delegate
		{
			Button button2 = listen;
			bool isEnabled2 = (pin.IsEnabled = libraryReceivers.SelectedItem != null);
			button2.IsEnabled = isEnabled2;
		};
		Button button = listen;
		bool isEnabled = (pin.IsEnabled = false);
		button.IsEnabled = isEnabled;
		receiverFilter.TextChanged += delegate
		{
			RefreshLibraryReceivers();
		};
		ActivateByKey(libraryReceivers, delegate
		{
			listen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		});
		RefreshLibraryReceivers();
		return DeskPage(receiverFilter, libraryReceivers, libraryHint, Horizontal(listen, pin, Click("Refresh", async delegate
		{
			await RefreshAsync();
		})));
	}

	private void RefreshLibraryReceivers()
	{
		ReceiverEntry selection = Selected<ReceiverEntry>(libraryReceivers);
		ListBoxItem[] array = (from r in entries
			where Matches(receiverFilter.Text, r.Name, r.Place, r.Protocol, r.Address)
			orderby pinnedReceivers.Contains(RouteKey(r.Address)) descending
			select DeskRow((pinnedReceivers.Contains(RouteKey(r.Address)) ? "★ " : "") + r.Name, r.Protocol + " · " + r.Place, r)).ToArray();
		libraryReceivers.ItemsSource = array;
		if ((object)selection != null)
		{
			libraryReceivers.SelectedItem = array.FirstOrDefault((ListBoxItem x) => object.Equals(x.Tag, selection));
		}
		libraryHint.Text = $"{array.Length} receivers · favorites first";
	}

	private Control MakeSchedule()
	{
		scheduleFeeds = new DesktopScheduleFeeds(ProfileFolder);
		scheduleFeeds.LoadCached();
		Button update = ButtonFor("Update");
		Button import = ButtonFor("Import");
		Button compare = ButtonFor("Find clearest");
		ComboBox timeFilter = new ComboBox
		{
			ItemsSource = new string[3] { "Scheduled now", "Next 24 hours", "All times" },
			SelectedIndex = 0,
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		ComboBox category = new ComboBox
		{
			ItemsSource = new string[6] { "All listings", "N. America AM", "English", "Spanish", "Aviation USB", "Broadcasts" },
			SelectedIndex = 0,
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		Button listen = ButtonFor("Listen here");
		Button change = ButtonFor("Switch receiver");
		TextBlock evidence = new TextBlock
		{
			Foreground = Dim,
			FontSize = 11.0,
			TextWrapping = TextWrapping.Wrap
		};
		TextBlock programme = new TextBlock
		{
			Foreground = Green,
			FontSize = 12.0,
			TextWrapping = TextWrapping.Wrap
		};
		scheduleFilter.Watermark = "Station, program, language, kHz…";
		AutomationProperties.SetName(onAirList, "Published shortwave schedule; reception not verified");
		AutomationProperties.SetName(timeFilter, "Filter by published airtime");
		AutomationProperties.SetName(category, "Filter by station type or language");
		ReceiverEntry suggested = null;
		ReceiverEntry failed = null;
		Broadcast failedListing = null;
		Broadcast measuredListing = null;
		string measured = "";
		scheduleFilter.TextChanged += delegate
		{
			Rebuild();
		};
		timeFilter.SelectionChanged += delegate
		{
			Rebuild();
		};
		category.SelectionChanged += delegate
		{
			Rebuild();
		};
		onAirList.SelectionChanged += delegate
		{
			UpdateSelection();
		};
		onAirList.GotFocus += delegate
		{
			UpdateSelection();
		};
		listen.Click += async delegate
		{
			await Listen(replace: false);
		};
		change.Click += async delegate
		{
			await Listen(replace: true);
		};
		compare.Click += async delegate
		{
			await Compare();
		};
		ActivateByKey(onAirList, delegate
		{
			listen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		});
		update.Click += async delegate
		{
			if (updatingSchedule)
			{
				return;
			}
			updatingSchedule = true;
			Button button = update;
			bool isEnabled = (import.IsEnabled = false);
			button.IsEnabled = isEnabled;
			onAirStatus.Text = "Updating EiBi, HFCC, WRMI and WBCQ…";
			try
			{
				await scheduleFeeds.RefreshAsync();
				if (!closingRequested && !shuttingDown)
				{
					Rebuild();
				}
			}
			finally
			{
				updatingSchedule = false;
				Button button2 = update;
				isEnabled = (import.IsEnabled = true);
				button2.IsEnabled = isEnabled;
			}
		};
		import.Click += async delegate
		{
			if (updatingSchedule)
			{
				return;
			}
			try
			{
				IReadOnlyList<IStorageFile> readOnlyList = await base.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
				{
					Title = "Import an EiBi schedule",
					AllowMultiple = false,
					FileTypeFilter = new global::_003C_003Ez__ReadOnlySingleElementList<FilePickerFileType>(new FilePickerFileType("EiBi CSV")
					{
						Patterns = new global::_003C_003Ez__ReadOnlyArray<string>(new string[2] { "*.csv", "*.txt" })
					})
				});
				if (readOnlyList.Count == 1 && !updatingSchedule)
				{
					await using Stream source = await readOnlyList[0].OpenReadAsync();
					using (MemoryStream buffer = new MemoryStream())
					{
						byte[] bytes = new byte[16384];
						int num;
						while ((num = await source.ReadAsync(bytes.AsMemory())) > 0)
						{
							if (buffer.Length + num > 3000000)
							{
								throw new IOException("Schedule file is too large.");
							}
							buffer.Write(bytes, 0, num);
						}
						if (updatingSchedule)
						{
							goto end_IL_01ac;
						}
						scheduleFeeds.Import(buffer.ToArray());
						Rebuild();
						goto end_IL_0199;
						end_IL_01ac:;
					}
					return;
					end_IL_0199:;
				}
			}
			catch (Exception ex) when (((ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
			{
				onAirStatus.Text = "Could not import this schedule.";
			}
		};
		Grid grid = new Grid
		{
			RowDefinitions = new RowDefinitions("Auto,Auto"),
			RowSpacing = 5.0
		};
		grid.Children.Add(timeFilter);
		Place(grid, category, 1, 0);
		WrapPanel wrapPanel = new WrapPanel
		{
			ItemSpacing = 5.0,
			LineSpacing = 4.0,
			Children =
			{
				(Control)update,
				(Control)import,
				(Control)compare
			}
		};
		onAirList.MinHeight = 55.0;
		onAirList.MaxHeight = 300.0;
		ScrollViewer scrollViewer = new ScrollViewer();
		scrollViewer.Content = DeskPage(scheduleFilter, grid, wrapPanel, onAirStatus, onAirList, programme, routeSummary, evidence);
		scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
		ScrollViewer item = scrollViewer;
		Grid page = new Grid
		{
			RowDefinitions = new RowDefinitions("*,Auto"),
			RowSpacing = 5.0
		};
		page.Children.Add(item);
		Place(page, new WrapPanel
		{
			ItemSpacing = 5.0,
			LineSpacing = 4.0,
			Children =
			{
				(Control)listen,
				(Control)change
			}
		}, 1);
		DispatcherTimer clock = new DispatcherTimer
		{
			Interval = TimeSpan.FromMinutes(1L)
		};
		clock.Tick += delegate
		{
			if ((page.IsEffectivelyVisible || presetList.IsEffectivelyVisible) && !updatingSchedule)
			{
				Rebuild();
			}
		};
		clock.Start();
		page.AttachedToVisualTree += delegate
		{
			Rebuild();
		};
		base.Closed += delegate
		{
			clock.Stop();
			onAirCompare?.Cancel();
			shuttingDown = true;
		};
		Rebuild();
		return page;
		bool CategoryMatches(Broadcast b)
		{
			return category.SelectedIndex switch
			{
				1 => FeedState.NorthAmerica(b.Target) && ReceiverSuggestions.ListeningBroadcast(b),
				2 => b.Language.Equals("E", StringComparison.OrdinalIgnoreCase) || b.Language.StartsWith("Eng", StringComparison.OrdinalIgnoreCase),
				3 => b.Language.Equals("S", StringComparison.OrdinalIgnoreCase) || b.Language.StartsWith("Spa", StringComparison.OrdinalIgnoreCase),
				4 => ReceiverSuggestions.Mode(b) == "USB",
				5 => ReceiverSuggestions.ListeningBroadcast(b),
				_ => true,
			};
		}
		async Task Compare()
		{
			Broadcast station = Selected<Broadcast>(onAirList);
			if ((object)station != null && !comparingOnAir && !busy && wav == null)
			{
				string mode = ReceiverSuggestions.Mode(station);
				if (UberSdrClient.Supports(mode))
				{
					int beforeSession = session;
					ReceiverEntry beforeTarget = ActiveTarget();
					double beforeDial = hz;
					string beforeMode = Mode;
					using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(23));
					try
					{
						onAirCompare = deadline;
						comparingOnAir = true;
						try
						{
							Report(station, "Looking for available public UberSDR receivers…");
							if (onAirUber.Count == 0)
							{
								await RefreshOnAirUberAsync(deadline.Token);
							}
							if (Current(deadline, station))
							{
								ReceiverEntry reference = ReceiverSuggestions.For(station, entries, pinnedReceivers, scheduleFeeds.Sites)?.Receiver;
								IOrderedEnumerable<ReceiverEntry> orderedEnumerable = onAirUber.OrderBy(delegate(ReceiverEntry r)
								{
									double? num = reference?.Lat;
									if (num.HasValue)
									{
										double valueOrDefault = num.GetValueOrDefault();
										num = reference.Lon;
										if (num.HasValue)
										{
											double valueOrDefault2 = num.GetValueOrDefault();
											num = r.Lat;
											if (num.HasValue)
											{
												double valueOrDefault3 = num.GetValueOrDefault();
												num = r.Lon;
												if (num.HasValue)
												{
													double valueOrDefault4 = num.GetValueOrDefault();
													return Discovery.Distance(valueOrDefault, valueOrDefault2, valueOrDefault3, valueOrDefault4);
												}
											}
										}
									}
									return r.Distance;
								});
								Report(station, "Comparing signal-to-noise on up to three receivers…");
								UberSdrProbeResult[] results = await UberSdrDirectory.ProbeAsync(orderedEnumerable, station.Khz * 1000.0, mode, (mode == "AM") ? 8000 : 2700, deadline.Token);
								if (Current(deadline, station))
								{
									UberSdrProbeResult best = results.FirstOrDefault((UberSdrProbeResult x) => double.IsFinite(x.SnrDb) && x.SnrDb >= 3.0);
									if ((object)best == null)
									{
										Report(station, "No clear signal on the sampled receivers. Audio unchanged.");
									}
									else if (busy || wav != null || session != beforeSession || !object.Equals(beforeTarget, ActiveTarget()) || hz != beforeDial || Mode != beforeMode)
									{
										Report(station, "The desk changed during comparison. Try again.");
									}
									else
									{
										await ListenAt(best.Receiver, new QuickDial(station.Khz, mode));
										if (Current(deadline, station))
										{
											Report(station, (active && SameRoute(ActiveTarget(), best.Receiver)) ? $"{best.SnrDb:0.0} dB SNR · best of {results.Length} sampled · station unverified" : "The clearest receiver could not be opened. Try an alternate.");
										}
									}
								}
							}
						}
						catch (Exception ex) when (((ex is HttpRequestException || ex is IOException || ex is InvalidOperationException || ex is OperationCanceledException || ex is JsonException || ex is FormatException) ? 1 : 0) != 0)
						{
							if (!closingRequested && !shuttingDown && object.Equals(Selected<Broadcast>(onAirList), station))
							{
								Report(station, "Live comparison unavailable. Try a receiver manually.");
							}
						}
						finally
						{
							onAirCompare = null;
							comparingOnAir = false;
							if (!closingRequested && !shuttingDown)
							{
								UpdateSelection();
							}
						}
					}
					finally
					{
						if (deadline != null)
						{
							((IDisposable)deadline).Dispose();
						}
					}
				}
			}
		}
		bool Current(CancellationTokenSource deadline, Broadcast station)
		{
			if (!deadline.IsCancellationRequested && !closingRequested && !shuttingDown)
			{
				return object.Equals(Selected<Broadcast>(onAirList), station);
			}
			return false;
		}
		async Task Listen(bool replace)
		{
			Broadcast entry = Selected<Broadcast>(onAirList);
			if ((object)entry != null)
			{
				ReceiverEntry target = (replace ? suggested : ActiveTarget());
				if ((object)target != null)
				{
					await ListenAt(target, new QuickDial(entry.Khz, ReceiverSuggestions.Mode(entry)));
					if (!active && notice.Contains("busy", StringComparison.OrdinalIgnoreCase))
					{
						failed = target;
						failedListing = entry;
						UpdateSelection();
					}
				}
			}
		}
		void Rebuild()
		{
			Broadcast previous = Selected<Broadcast>(onAirList);
			DateTimeOffset now = DateTimeOffset.UtcNow;
			string query = (scheduleFilter.Text ?? "").Trim();
			double khz;
			bool numeric = SchedulePresentation.TryFrequency(query, out khz);
			ListingState? wanted = timeFilter.SelectedIndex switch
			{
				0 => ListingState.ScheduledNow,
				1 => ListingState.Upcoming,
				_ => null,
			};
			(Broadcast Row, ListingTime Time)[] array = (from x in scheduleFeeds.Rows.Where((Broadcast b) => CategoryMatches(b) && ((!numeric) ? Matches(query, b.Name, b.Target, b.Country, b.Language, Number(b.Khz), (query.Length == 0) ? null : scheduleFeeds.Programme(b, now)?.Title) : (Math.Abs(b.Khz - khz) < 0.001))).Distinct()
				select (Row: x, Time: SchedulePresentation.At(x, now)) into x
				where !wanted.HasValue || wanted == x.Time.State
				orderby x.Time.State, x.Time.Begins, x.Row.Khz
				select x).Take(701).ToArray();
			ListBoxItem[] array2 = (from x in array.Take(700)
				select DeskRow(x.Row.Name, $"{Number(x.Row.Khz)} kHz · {ReceiverSuggestions.Mode(x.Row)} · {x.Time.Label}", x.Row)).ToArray();
			onAirList.ItemsSource = array2;
			if ((object)previous != null)
			{
				onAirList.SelectedItem = array2.FirstOrDefault((ListBoxItem x) => object.Equals(x.Tag, previous));
			}
			UpdateSelection();
			if (scheduleFeeds.Rows.Count == 0)
			{
				onAirStatus.Text = (scheduleFeeds.Offline ? "Schedule unavailable · try again or import." : "Update to load the public EiBi schedule.");
			}
			else
			{
				onAirStatus.Text = $"{array2.Length}{((array.Length > 700) ? "+" : "")} listings · {scheduleFeeds.Source(now)}";
			}
			HashSet<(long, string)> hashSet = (from b in scheduleFeeds.Rows
				where b.IsOn(now)
				select ScheduleKey(b.Khz, ReceiverSuggestions.Mode(b))).ToHashSet();
			if (!scheduledPresets.SetEquals(hashSet))
			{
				scheduledPresets.Clear();
				scheduledPresets.UnionWith(hashSet);
			}
			refreshPresetSchedule?.Invoke();
		}
		void Report(Broadcast station, string text)
		{
			measuredListing = station;
			measured = text;
			UpdateSelection();
		}
		void UpdateSelection()
		{
			Broadcast entry = Selected<Broadcast>(onAirList);
			ReceiverEntry here = ActiveTarget();
			ReceiverSuggestions.Suggestion suggestion = (((object)entry == null) ? null : ReceiverSuggestions.For(entry, entries, pinnedReceivers, scheduleFeeds.Sites));
			(ReceiverEntry, string) tuple = new(ReceiverEntry, string)[2]
			{
				(suggestion?.Receiver, suggestion?.Reason),
				(suggestion?.Alternate, suggestion?.AlternateReason)
			}.FirstOrDefault(((ReceiverEntry, string) x) => (object)x.Item1 != null && !SameRoute(here, x.Item1) && (!object.Equals(entry, failedListing) || !SameRoute(failed, x.Item1)));
			(suggested, _) = tuple;
			change.Content = (object.Equals(entry, failedListing) ? "Try alternate" : "Switch receiver");
			listen.IsEnabled = (object)entry != null && (object)here != null;
			change.IsEnabled = (object)suggested != null;
			compare.IsEnabled = (object)entry != null && !comparingOnAir && UberSdrClient.Supports(((object)entry == null) ? "" : ReceiverSuggestions.Mode(entry));
			(string, string)? tuple3 = entry is null ? null : scheduleFeeds.Programme(entry, DateTimeOffset.UtcNow);
			programme.Text = ((!tuple3.HasValue) ? "" : string.Join(" · ", new string[2]
			{
				tuple3.Value.Item1,
				tuple3.Value.Item2
			}.Where((string s) => !string.IsNullOrWhiteSpace(s))));
			programme.IsVisible = programme.Text.Length != 0;
			routeSummary.Text = (((object)entry == null) ? "Pick a listing to see its receiver options." : string.Join("\n", new string[3]
			{
				((object)here == null) ? "Choose a receiver." : ("Listen here: " + here.Name),
				((object)suggested == null) ? "" : ((object.Equals(entry, failedListing) ? "Alternate: " : "Switch to: ") + suggested.Name),
				tuple.Item2 ?? ""
			}.Where((string x) => x.Length > 0)));
			evidence.Text = (((object)entry == null) ? "" : (object.Equals(entry, measuredListing) ? measured : "Schedule only · signal and station identity not verified."));
		}
	}

	private Control MakeLogbook()
	{
		Button item = Click("Log catch", delegate
		{
			AddCatch(new LogEntry(DateTimeOffset.UtcNow, hz / 1000.0, Mode, ActiveTarget()?.Name ?? ProtocolName, logNote.Text?.Trim() ?? ""));
			logNote.Text = "";
			ShowSession("Catch saved to Logbook.");
		});
		logList.SelectionChanged += delegate
		{
			UpdateLogAction();
		};
		logAction.Click += delegate
		{
			OpenCatch();
		};
		ActivateByKey(logList, OpenCatch);
		RefreshCatches();
		return DeskPage(logNote, logList, new WrapPanel
		{
			ItemSpacing = 5.0,
			LineSpacing = 4.0,
			Children =
			{
				(Control)item,
				(Control)logAction,
				(Control)Click("Export CSV", (Func<Task>)ExportLogbookAsync),
				(Control)animatePanels
			}
		});
	}

	private void UpdateLogAction()
	{
		LogEntry logEntry = Selected<LogEntry>(logList);
		logAction.Content = ((logEntry?.Wav == null) ? "Tune to catch" : "Play WAV");
		logAction.IsEnabled = (object)logEntry != null;
	}

	private void OpenCatch()
	{
		LogEntry logEntry = Selected<LogEntry>(logList);
		if ((object)logEntry == null)
		{
			return;
		}
		if (logEntry.Wav == null)
		{
			SetDial(logEntry.Khz, logEntry.Mode);
		}
		else
		{
			if (Path.GetFileName(logEntry.Wav) != logEntry.Wav || Path.GetExtension(logEntry.Wav) != ".wav")
			{
				return;
			}
			string text = Path.Combine(AirchecksFolder, logEntry.Wav);
			if (File.Exists(text))
			{
				try
				{
					Process.Start(new ProcessStartInfo(text)
					{
						UseShellExecute = true
					});
					return;
				}
				catch (Exception ex) when (((ex is IOException || ex is Win32Exception || ex is InvalidOperationException) ? 1 : 0) != 0)
				{
					ShowSession("Could not open the recording in the system audio player.");
					return;
				}
			}
			ShowSession("The saved Aircheck is not available.");
		}
	}

	private void RefreshCatches()
	{
		logList.ItemsSource = catches.Select((LogEntry x) => DeskRow((x.Note.Length == 0) ? "Reception report" : x.Note, $"{x.Utc:MM-dd HH:mm}Z · {Number(x.Khz)} kHz {x.Mode}" + ((x.Wav == null) ? "" : " · WAV"), x)).ToArray();
		UpdateLogAction();
	}

	private void AddCatch(LogEntry entry)
	{
		catches.Insert(0, entry);
		if (catches.Count > 1000)
		{
			catches.RemoveAt(catches.Count - 1);
		}
		SaveWorkbench();
		RefreshCatches();
	}

	private static string Number(double value)
	{
		return value.ToString("0.###", CultureInfo.InvariantCulture);
	}

	private string DialSummary()
	{
		return Number(hz / 1000.0) + " kHz · " + Mode;
	}

	private void SetDial(double khz, string newMode)
	{
		if (busy)
		{
			return;
		}
		settingDial = true;
		try
		{
			frequency.Text = Number(khz);
			modes.SelectedItem = newMode;
			if (modes.SelectedIndex < 0)
			{
				modes.SelectedIndex = 0;
			}
			Tune();
		}
		finally
		{
			settingDial = false;
		}
	}

	private void ToggleScan()
	{
		if (scanRunning)
		{
			StopScan();
			return;
		}
		if (!active || wav != null)
		{
			ShowSession("Start a receiver and stop any recording before scanning favorites.");
			return;
		}
		activeScan = stars.Where((Preset p) => ReceiverCapabilities.Accepts(ProtocolName, p.Khz) && ReceiverCapabilities.Mode(ProtocolName, p.Mode) == p.Mode).DistinctBy((Preset p) => ScheduleKey(p.Khz, p.Mode)).ToArray();
		if (activeScan.Length < 2)
		{
			ShowSession("Save at least two compatible frequencies to scan.");
			return;
		}
		scanRunning = true;
		scanIndex = 0;
		scanPresets.Content = "Stop scan";
		scanClock.Start();
		ScanNext();
	}

	private void AdvanceScan()
	{
		if (!active || busy || activeScan.Length < 2)
		{
			StopScan();
			return;
		}
		long num = Environment.TickCount64 - scanTuneAt;
		if (kiwi != null && !scanHold && num >= 1400 && num < 2400 && Volatile.Read(in scanLevel) >= scanThreshold)
		{
			scanHold = true;
			ShowSession($"Signal above {scanThreshold:0} dBm · dwelling 8 seconds");
		}
		if (num >= ((kiwi == null) ? 3200 : (scanHold ? 8000 : 2400)))
		{
			ScanNext();
		}
	}

	private void ScanNext()
	{
		Preset preset = activeScan[scanIndex];
		scanIndex = (scanIndex + 1) % activeScan.Length;
		Volatile.Write(ref scanLevel, -127.0);
		scanHold = false;
		scanTuneAt = Environment.TickCount64;
		SetDial(preset.Khz, preset.Mode);
		ShowSession($"{((kiwi == null) ? "Timed scan" : "Scanning")} · {preset.Name} · {Number(preset.Khz)} kHz");
	}

	private void StopScan()
	{
		scanRunning = false;
		activeScan = Array.Empty<Preset>();
		scanHold = false;
		scanClock.Stop();
		scanPresets.Content = "Scan favorites";
	}

	private static string RouteKey(string route)
	{
		return route.TrimEnd('/');
	}

	private static bool SameRoute(ReceiverEntry? a, ReceiverEntry b)
	{
		if ((object)a != null && a.Protocol == b.Protocol)
		{
			return RouteKey(a.Address).Equals(RouteKey(b.Address), StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private ReceiverEntry? SelectedTarget()
	{
		if (!ValidRoute(address.Text, ProtocolName, out Uri root))
		{
			return null;
		}
		if (receivers.SelectedItem is ReceiverEntry receiverEntry && receiverEntry.Protocol == ProtocolName && ValidRoute(receiverEntry.Address, receiverEntry.Protocol, out Uri root2) && root2 == root)
		{
			return receiverEntry;
		}
		return new ReceiverEntry(root.Authority, root.AbsoluteUri, ProtocolName, "Manual receiver");
	}

	private ReceiverEntry? ActiveTarget()
	{
		if (active)
		{
			(Uri, string)? tuple = attemptedRoute;
			if (tuple.HasValue)
			{
				(Uri Address, string Protocol) current = tuple.GetValueOrDefault();
				return entries.FirstOrDefault((ReceiverEntry r) => r.Protocol == current.Protocol && ValidRoute(r.Address, r.Protocol, out Uri root) && root == current.Address) ?? new ReceiverEntry(current.Address.Authority, current.Address.AbsoluteUri, current.Protocol, "Manual receiver");
			}
		}
		return SelectedTarget();
	}

	private async Task ListenAt(ReceiverEntry target, QuickDial? tune)
	{
		if (busy || closingRequested)
		{
			return;
		}
		StopScan();
		if (wav != null)
		{
			ShowSession("Stop recording before tuning or switching receiver.");
			return;
		}
		if (active && SameRoute(ActiveTarget(), target))
		{
			if ((object)tune != null)
			{
				SetDial(tune.Khz, tune.Mode);
			}
			return;
		}
		if (active)
		{
			await StopWithStatusAsync("Switching receiver…");
		}
		if (!closingRequested)
		{
			receivers.SelectedItem = entries.FirstOrDefault((ReceiverEntry r) => SameRoute(r, target));
			protocol.SelectedItem = target.Protocol;
			address.Text = target.Address;
			if ((object)tune != null)
			{
				SetDial(tune.Khz, tune.Mode);
			}
			transition = StartAsync();
			await transition;
		}
	}

	private void ToggleRecording()
	{
		if (wav != null)
		{
			FinishRecording();
		}
		else
		{
			if (!active || busy)
			{
				return;
			}
			StopScan();
			try
			{
				Directory.CreateDirectory(AirchecksFolder);
				string text = "undercroft-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff'Z'", CultureInfo.InvariantCulture) + ".wav";
				WaveFileWriter waveFileWriter = new WaveFileWriter(Path.Combine(AirchecksFolder, text), new WaveFormat(12000, 16, 1));
				lock (sessionGate)
				{
					recordingDetails = new LogEntry(DateTimeOffset.UtcNow, hz / 1000.0, Mode, ActiveTarget()?.Name ?? ProtocolName, logNote.Text?.Trim() ?? "", text);
					wav = waveFileWriter;
				}
				UpdateRecordButton();
				ShowSession("Recording WAV · " + text);
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
				ShowSession("Could not start the WAV recording.");
			}
		}
	}

	private void WriteRecording(byte[] sample)
	{
		if (wav == null || recordingFailure != null)
		{
			return;
		}
		if (wav.Length + sample.Length > 536870912)
		{
			recordingFailure = "Recording stopped at the 512 MiB limit.";
			return;
		}
		try
		{
			wav.Write(sample, 0, sample.Length);
		}
		catch (IOException)
		{
			recordingFailure = "The WAV recording stopped because writing failed.";
		}
	}

	private void FinishRecording()
	{
		WaveFileWriter waveFileWriter;
		LogEntry logEntry;
		lock (sessionGate)
		{
			waveFileWriter = wav;
			wav = null;
			logEntry = recordingDetails;
			recordingDetails = null;
			recordingFailure = null;
		}
		if (waveFileWriter != null)
		{
			try
			{
				waveFileWriter.Dispose();
				if ((object)logEntry != null)
				{
					AddCatch(logEntry);
					ShowSession("Aircheck saved to Logbook.");
				}
			}
			catch (IOException)
			{
				ShowSession("Could not finalize the WAV recording.");
			}
		}
		UpdateRecordButton();
	}

	private void UpdateRecordButton()
	{
		recordWav.IsEnabled = active || wav != null;
		recordWav.Content = ((wav == null) ? "Record WAV" : "Stop recording");
		recordWav.Background = wav is null ? Ink("#26343B") : Ink("#74382F");
	}

	private void LoadWorkbench()
	{
		try
		{
			if (!File.Exists(DeskFile) || new FileInfo(DeskFile).Length > 1000000)
			{
				return;
			}
			WorkbenchPrefs workbenchPrefs = JsonSerializer.Deserialize<WorkbenchPrefs>(File.ReadAllText(DeskFile));
			if ((object)workbenchPrefs == null)
			{
				return;
			}
			stars = workbenchPrefs.Favorites?.Where(delegate(Preset x)
			{
				if ((object)x != null && x.Name != null && x.Mode != null)
				{
					double khz = x.Khz;
					if (khz >= 1.0)
					{
						return khz <= 6000000.0;
					}
					return false;
				}
				return false;
			}).Take(256).ToList() ?? stars;
			if (workbenchPrefs.Pinned != null)
			{
				pinnedReceivers.UnionWith(workbenchPrefs.Pinned.Where((string s) => s != null && s.Length < 1024).Take(256));
			}
			catches = workbenchPrefs.Catches?.Where(delegate(LogEntry x)
			{
				if ((object)x != null && x.Note != null && x.Mode != null)
				{
					double khz = x.Khz;
					if (khz >= 1.0)
					{
						return khz <= 6000000.0;
					}
					return false;
				}
				return false;
			}).Take(1000).ToList() ?? new List<LogEntry>();
			animatePanels.IsChecked = workbenchPrefs.Animate;
		}
		catch (Exception ex) when (((ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	private void SaveWorkbench()
	{
		try
		{
			Directory.CreateDirectory(ProfileFolder);
			File.WriteAllText(DeskFile + ".tmp", JsonSerializer.Serialize(new WorkbenchPrefs(stars, pinnedReceivers.ToList(), catches, animatePanels.IsChecked == true)));
			File.Move(DeskFile + ".tmp", DeskFile, overwrite: true);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			ShowSession("Could not save the Station Library.");
		}
	}
}
