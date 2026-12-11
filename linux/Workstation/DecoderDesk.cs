using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Undercroft.Cw;
using Undercroft.Images;

internal sealed class DecoderDesk : IDisposable
{
	private sealed class PitchWell : Control
	{
		public readonly double[] Levels = new double[CwDecoder.Pitches.Length];

		public int Target = 600;

		public event Action<int>? ToneSelected;

		public override void Render(DrawingContext context)
		{
			base.Render(context);
			Rect rect = new Rect(base.Bounds.Size);
			context.FillRectangle(Ink, rect);
			if (rect.Width < 30.0 || rect.Height < 5.0)
			{
				return;
			}
			double num = (rect.Width - 10.0) / (double)Levels.Length;
			for (int i = 0; i < Levels.Length; i++)
			{
				bool flag = Math.Abs(CwDecoder.Pitches[i] - Target) <= 25;
				double num2 = 5.0 + (double)i * num;
				double num3 = Math.Clamp(Levels[i], 0.0, 1.0) * (rect.Height - 7.0);
				if (flag)
				{
					context.DrawRectangle(null, new Pen(Green), new Rect(num2, 2.0, Math.Max(1.0, num - 1.0), rect.Height - 4.0));
				}
				if (num3 > 1.0)
				{
					context.FillRectangle(flag ? Green : Blue, new Rect(num2 + 2.0, rect.Height - 4.0 - num3, Math.Max(1.0, num - 4.0), num3));
				}
			}
		}

		protected override void OnPointerPressed(PointerPressedEventArgs e)
		{
			base.OnPointerPressed(e);
			if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && !(base.Bounds.Width < 30.0))
			{
				int num = Math.Clamp((int)((e.GetPosition(this).X - 5.0) * (double)Levels.Length / (base.Bounds.Width - 10.0)), 0, Levels.Length - 1);
				this.ToneSelected?.Invoke(CwDecoder.Pitches[num]);
			}
		}
	}

	private static readonly IBrush Dim = Brush.Parse("#A2B1B9");

	private static readonly IBrush Ink = Brush.Parse("#10191C");

	private static readonly IBrush Green = Brush.Parse("#A3F5A8");

	private static readonly IBrush Blue = Brush.Parse("#75DBFF");

	private static readonly FilePickerFileType WaveFiles = new FilePickerFileType("WAV audio")
	{
		Patterns = new string[1] { "*.wav" }
	};

	private static readonly FilePickerFileType PngFiles = new FilePickerFileType("PNG image")
	{
		Patterns = new string[1] { "*.png" }
	};

	private static readonly string[] Phrases = new string[5] { "CQ CQ DE RAVEN", "VVV TEST 123", "HELLO BALTIMORE", "CQ DE UNDERCROFT", "GOOD EVENING 73" };

	private readonly object cwGate = new object();

	private readonly object imageGate = new object();

	private readonly Func<double, IAudioPlayer> createAudio;

	private readonly Action<double> tuneUsb;

	private readonly Func<bool> liveAvailable;

	private readonly Func<bool> audioInUse;

	private readonly DispatcherTimer pulse = new DispatcherTimer
	{
		Interval = TimeSpan.FromMilliseconds(190L)
	};

	private readonly ComboBox tone = new ComboBox
	{
		ItemsSource = CwDecoder.Pitches,
		SelectedItem = 600
	};

	private readonly NumericUpDown speed = new NumericUpDown
	{
		Minimum = 8m,
		Maximum = 32m,
		Value = 18,
		FormatString = "0"
	};

	private readonly Button cwStart = new Button
	{
		Content = "Decode live"
	};

	private readonly Button cwPlay = new Button
	{
		Content = "Practice sample"
	};

	private readonly Button cwWav = new Button
	{
		Content = "Open WAV…"
	};

	private readonly Button cwStop = new Button
	{
		Content = "Stop"
	};

	private readonly CheckBox hide = new CheckBox
	{
		Content = "Hide decoded text"
	};

	private readonly TextBox transcript = new TextBox
	{
		IsReadOnly = true,
		TextWrapping = TextWrapping.Wrap,
		AcceptsReturn = true,
		MinHeight = 50.0,
		FontFamily = FontFamily.Parse(OperatingSystem.IsMacOS() ? "Menlo" : "monospace")
	};

	private readonly TextBlock cwStatus = Notice();

	private readonly TextBlock cwEmpty = Notice();

	private readonly PitchWell pitches = new PitchWell();

	private CwDecoder? cw;

	private bool cwArmed;

	private bool cwChoosing;

	private int shownVersion = -1;

	private string? practiceAnswer;

	private string cwText = "Ready. Start a live decode, open a local WAV, or try a practice sample.";

	private CancellationTokenSource? playing;

	private Task? playback;

	private readonly ComboBox imageMode = new ComboBox
	{
		ItemsSource = new string[2] { "Weatherfax · 120 LPM / IOC 576", "SSTV · auto detect" },
		SelectedIndex = 0
	};

	private readonly ComboBox imageFrequency = new ComboBox
	{
		ItemsSource = new string[3] { "Boston 6338.6 USB", "Boston 9108.1 USB", "SSTV 14230 USB" },
		SelectedIndex = 0
	};

	private readonly Button imageStart = new Button
	{
		Content = "Start chart"
	};

	private readonly Button imageStop = new Button
	{
		Content = "Stop"
	};

	private readonly Button imageWav = new Button
	{
		Content = "Open WAV…"
	};

	private readonly Button imageSave = new Button
	{
		Content = "Save PNG…"
	};

	private readonly Button dial = new Button
	{
		Content = "Set dial"
	};

	private readonly NumericUpDown wavOffset = new NumericUpDown
	{
		Minimum = 0m,
		Maximum = 1200m,
		Increment = 0.5m,
		Value = default(decimal),
		FormatString = "0.0"
	};

	private readonly Slider seam = new Slider
	{
		Minimum = -900.0,
		Maximum = 900.0,
		Value = 0.0
	};

	private readonly Image picture = new Image
	{
		Stretch = Stretch.Uniform,
		VerticalAlignment = VerticalAlignment.Top
	};

	private readonly TextBlock imageStatus = Notice();

	private readonly TextBlock imageEmpty = Notice();

	private readonly TextBlock imageGuide = Notice();

	private readonly ScrollViewer pictureScroll = new ScrollViewer
	{
		HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
	};

	private readonly List<int[]> lines = new List<int[]>();

	private volatile bool imageArmed;

	private bool fax = true;

	private bool imageDone;

	private bool choosingImage;

	private bool savingImage;

	private bool disposed;

	private int rawWidth;

	private int expectedHeight;

	private int imageVersion;

	private int paintedVersion = -1;

	private int paintedShift;

	private string imageText = "Ready. Start a live capture or open a WAV.";

	private string format = "image";

	private AudioTones? imageTones;

	private CancellationTokenSource? imageReplay;

	private WriteableBitmap? preview;

	public Control CwView { get; }

	public Control ImageView { get; }

	public DecoderDesk(Func<double, IAudioPlayer> createAudio, Action<double> tuneUsb, Func<bool> liveAvailable, Func<bool>? audioInUse = null)
	{
		DecoderDesk decoderDesk = this;
		this.createAudio = createAudio;
		this.tuneUsb = tuneUsb;
		this.liveAvailable = liveAvailable;
		this.audioInUse = audioInUse ?? liveAvailable;
		Name(tone, "Target audio pitch in hertz");
		Name(speed, "Starting Morse speed in words per minute");
		Name(transcript, "Decoded Morse text");
		Name(wavOffset, "WAV start offset in seconds");
		Name(imageMode, "Image decoder format");
		Name(imageFrequency, "Receive frequency shortcut");
		Name(seam, "Weatherfax horizontal seam");
		Name(picture, "Decoded weatherfax or SSTV image");
		Name(pitches, "CW pitch levels. Choose the pitch with the tone selector.");
		CwView = MakeCw();
		ImageView = MakeImages();
		tone.SelectionChanged += delegate
		{
			decoderDesk.ChangeDetector();
		};
		speed.ValueChanged += delegate
		{
			decoderDesk.ChangeDetector();
		};
		hide.IsCheckedChanged += delegate
		{
			decoderDesk.shownVersion = -1;
			decoderDesk.RefreshCw();
		};
		pitches.ToneSelected += delegate(int hz)
		{
			if (decoderDesk.tone.IsEnabled)
			{
				decoderDesk.tone.SelectedItem = hz;
			}
		};
		cwStart.Click += delegate
		{
			decoderDesk.StartCw();
		};
		cwStop.Click += delegate
		{
			decoderDesk.StopCw("Stopped.", cancelReplay: true);
			decoderDesk.RefreshCw();
		};
		cwPlay.Click += async delegate
		{
			await decoderDesk.PlayPracticeAsync();
		};
		cwWav.Click += async delegate
		{
			await decoderDesk.OpenCwAsync();
		};
		imageMode.SelectionChanged += delegate
		{
			decoderDesk.ConfigureImage();
		};
		dial.Click += delegate
		{
			decoderDesk.SourceChanged("Dial shortcut selected");
			Action<double> action = tuneUsb;
			action(decoderDesk.imageFrequency.SelectedIndex switch
			{
				0 => 6338.6,
				1 => 9108.1,
				_ => 14230.0,
			});
		};
		imageStart.Click += delegate
		{
			if (liveAvailable())
			{
				decoderDesk.ArmImage(null);
			}
			else
			{
				decoderDesk.SetImageStatus("Start a receiver supplying 12 kHz audio, then arm the decoder.");
			}
		};
		imageStop.Click += delegate
		{
			decoderDesk.StopImages();
		};
		imageWav.Click += async delegate
		{
			await decoderDesk.OpenImageAsync();
		};
		imageSave.Click += async delegate
		{
			await decoderDesk.SaveImageAsync();
		};
		seam.PropertyChanged += delegate(object? _, AvaloniaPropertyChangedEventArgs e)
		{
			if (e.Property == RangeBase.ValueProperty)
			{
				decoderDesk.RefreshImages();
			}
		};
		ConfigureImage();
		RefreshCw();
		RefreshImages();
		pulse.Tick += delegate
		{
			if (decoderDesk.CwView.IsEffectivelyVisible && TopLevel.GetTopLevel(decoderDesk.CwView) != null)
			{
				decoderDesk.RefreshCw();
			}
			if (decoderDesk.ImageView.IsEffectivelyVisible && TopLevel.GetTopLevel(decoderDesk.ImageView) != null)
			{
				decoderDesk.RefreshImages();
			}
		};
		pulse.Start();
	}

	private static void Name(Control c, string label)
	{
		AutomationProperties.SetName(c, label);
	}

	private static TextBlock Notice()
	{
		return new TextBlock
		{
			Foreground = Dim,
			FontSize = 11.0,
			TextWrapping = TextWrapping.Wrap
		};
	}

	private static TextBlock Label(string text)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 11.0,
			Foreground = Green,
			VerticalAlignment = VerticalAlignment.Center
		};
	}

	private static WrapPanel Buttons(params Control[] children)
	{
		WrapPanel wrapPanel = new WrapPanel();
		foreach (Control control in children)
		{
			control.Margin = new Thickness(0.0, 0.0, 5.0, 4.0);
			wrapPanel.Children.Add(control);
		}
		return wrapPanel;
	}

	private static Grid GridRows(string rows, params Control[] children)
	{
		Grid grid = new Grid
		{
			RowDefinitions = new RowDefinitions(rows),
			RowSpacing = 5.0
		};
		for (int i = 0; i < children.Length; i++)
		{
			Grid.SetRow(children[i], i);
			grid.Children.Add(children[i]);
		}
		return grid;
	}

	private Control MakeCw()
	{
		tone.Width = 77.0;
		speed.Width = 82.0;
		Grid controls = GridRows("Auto,Auto,Auto", Buttons(cwStart, cwStop, cwPlay, cwWav), Buttons(Label("Tone Hz"), tone, Label("Start WPM"), speed), hide);
		Grid grid = new Grid
		{
			Children =
			{
				(Control)transcript,
				(Control)cwEmpty
			}
		};
		cwEmpty.Margin = new Thickness(10.0);
		Name(grid, "Morse transcript");
		return FitDesk(controls, 147.0, 56, pitches, grid, cwStatus);
	}

	private Control MakeImages()
	{
		wavOffset.Width = 84.0;
		ComboBox comboBox = imageMode;
		HorizontalAlignment horizontalAlignment = (imageFrequency.HorizontalAlignment = HorizontalAlignment.Stretch);
		comboBox.HorizontalAlignment = horizontalAlignment;
		Grid controls = GridRows("Auto,Auto,Auto,Auto,Auto", imageMode, Buttons(imageStart, imageStop, imageWav, imageSave), GridRows("Auto,Auto", imageFrequency, Buttons(dial, Label("WAV start s"), wavOffset)), GridRows("Auto,Auto", Label("FAX seam"), seam), imageGuide);
		Grid grid = new Grid();
		pictureScroll.Content = picture;
		grid.Children.Add(pictureScroll);
		grid.Children.Add(imageEmpty);
		imageEmpty.Margin = new Thickness(10.0);
		return FitDesk(controls, 98.0, 0, null, new Border
		{
			Background = Ink,
			MinHeight = 48.0,
			Child = grid
		}, imageStatus);
	}

	private static Control FitDesk(Control controls, double reserve, int stripHeight, Control? strip, Control output, Control status)
	{
		ScrollViewer options = new ScrollViewer
		{
			Content = controls,
			MaxHeight = 245.0,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		Grid obj = ((strip == null) ? GridRows("Auto,*,Auto", options, output, status) : GridRows($"Auto,{stripHeight},*,Auto", options, strip, output, status));
		obj.SizeChanged += delegate(object? _, SizeChangedEventArgs e)
		{
			double num = Math.Max(68.0, e.NewSize.Height - reserve);
			if (Math.Abs(options.MaxHeight - num) > 0.5)
			{
				options.MaxHeight = num;
			}
		};
		return obj;
	}

	private CwDecoder Detector()
	{
		return new CwDecoder((int)(tone.SelectedItem ?? ((object)600)), (int)(speed.Value ?? 18m));
	}

	private void ChangeDetector()
	{
		lock (cwGate)
		{
			if (!cwArmed)
			{
				return;
			}
			cw = Detector();
			shownVersion = -1;
			cwText = "Live · decoder restarted at the new pitch or speed.";
		}
		RefreshCw();
	}

	private void StartCw()
	{
		if (!liveAvailable())
		{
			lock (cwGate)
			{
				cwText = "Start a receiver supplying 12 kHz audio, then select Decode live.";
			}
		}
		else
		{
			lock (cwGate)
			{
				cw = Detector();
				practiceAnswer = null;
				shownVersion = -1;
				cwArmed = true;
				cwText = "Live · center a CW tone in the highlighted pitch.";
			}
		}
		RefreshCw();
	}

	private void StopCw(string reason, bool cancelReplay)
	{
		if (cancelReplay)
		{
			playing?.Cancel();
		}
		lock (cwGate)
		{
			if (cwArmed || cancelReplay)
			{
				if (cwArmed)
				{
					cw?.Finish();
				}
				cwArmed = false;
				cwText = reason;
			}
		}
	}

	public async Task StopPlaybackAsync()
	{
		playing?.Cancel();
		Task task = playback;
		if (task != null)
		{
			try
			{
				await task;
			}
			catch (Exception) when (task.IsCompleted)
			{
			}
		}
	}

	private async Task PlayPracticeAsync()
	{
		if (disposed || playing != null || cwChoosing)
		{
			return;
		}
		if (audioInUse())
		{
			SetCwStatus("Stop the live receiver before playing a practice sample.");
			return;
		}
		hide.IsChecked = true;
		string phrase = Phrases[Random.Shared.Next(Phrases.Length)];
		int hz = (int)(tone.SelectedItem ?? ((object)600));
		int wpm = (int)(speed.Value ?? 18m);
		await PlayCwAsync(delegate(Func<byte[], bool> push, CancellationToken token)
		{
			CwDecoder.Practice(phrase, hz, wpm, push, token);
		}, "Playing practice sample", phrase);
	}

	private async Task OpenCwAsync()
	{
		if (disposed || playing != null || cwChoosing)
		{
			return;
		}
		if (audioInUse())
		{
			SetCwStatus("Stop the live receiver before playing a WAV.");
			return;
		}
		cwChoosing = true;
		RefreshCw();
		try
		{
			IStorageFile storageFile = await PickWave(CwView);
			if (storageFile == null || disposed)
			{
				return;
			}
			using (storageFile)
			{
				Stream input = await storageFile.OpenReadAsync();
				try
				{
					if (disposed || audioInUse())
					{
						return;
					}
					await PlayCwAsync(delegate(Func<byte[], bool> push, CancellationToken token)
					{
						WavReplay.Play(input, 0.0, push, token);
					}, "Playing Aircheck WAV", null);
				}
				finally
				{
					if (input != null)
					{
						await input.DisposeAsync();
					}
				}
			}
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is NotSupportedException) ? 1 : 0) != 0)
		{
			if (!disposed)
			{
				SetCwStatus("Could not open WAV: " + ex.Message);
			}
		}
		finally
		{
			cwChoosing = false;
			if (!disposed)
			{
				RefreshCw();
			}
		}
	}

	private async Task PlayCwAsync(Action<Func<byte[], bool>, CancellationToken> read, string label, string? answer)
	{
		if (disposed || playing != null)
		{
			return;
		}
		StopCw("", cancelReplay: false);
		CancellationTokenSource token = new CancellationTokenSource();
		try
		{
			playing = token;
			CwDecoder local = Detector();
			lock (cwGate)
			{
				cw = local;
				practiceAnswer = null;
				shownVersion = -1;
				cwText = label + " · pitch and speed are fixed for this replay.";
			}
			RefreshCw();
			string result = "Finished.";
			try
			{
				playback = Task.Run(delegate
				{
					token.Token.ThrowIfCancellationRequested();
					IAudioPlayer output = createAudio(0.38);
					Stopwatch elapsed;
					try
					{
						elapsed = Stopwatch.StartNew();
						double fedMs = 0.0;
						read(delegate(byte[] pcm)
						{
							Until(fedMs - 80.0);
							lock (cwGate)
							{
								local.Push(pcm);
							}
							output.Add(pcm);
							fedMs += (double)pcm.Length * 500.0 / 12000.0;
							return true;
						}, token.Token);
						Until(fedMs + 210.0);
					}
					finally
					{
						if (output != null)
						{
							output.Dispose();
						}
					}
					void Until(double target)
					{
						while (elapsed.Elapsed.TotalMilliseconds < target)
						{
							token.Token.ThrowIfCancellationRequested();
							if (output.FailureCode != 0)
							{
								throw new IOException(output.FailureReason ?? "Audio output stopped.");
							}
							token.Token.WaitHandle.WaitOne(12);
						}
						token.Token.ThrowIfCancellationRequested();
					}
				}, token.Token);
				await playback;
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				result = "Stopped.";
				answer = null;
			}
			catch (Exception ex2)
			{
				result = "Could not play audio: " + ex2.Message;
				answer = null;
			}
			finally
			{
				playback = null;
				playing = null;
				lock (cwGate)
				{
					local.Finish();
					cwText = result;
					practiceAnswer = answer;
				}
				if (!disposed)
				{
					RefreshCw();
				}
			}
		}
		finally
		{
			if (token != null)
			{
				((IDisposable)token).Dispose();
			}
		}
	}

	private void SetCwStatus(string text)
	{
		lock (cwGate)
		{
			cwText = text;
		}
		RefreshCw();
	}

	private void RefreshCw()
	{
		if (disposed)
		{
			return;
		}
		bool valueOrDefault = hide.IsChecked == true;
		bool flag = playing != null;
		lock (cwGate)
		{
			int num = cw?.Version ?? 0;
			if (valueOrDefault)
			{
				transcript.Text = "";
				shownVersion = -1;
			}
			else if (shownVersion != num || practiceAnswer != null)
			{
				string text = cw?.Transcript ?? "";
				if (practiceAnswer != null)
				{
					text = "Sent: " + practiceAnswer + "\nDecoded: " + text;
				}
				if (transcript.Text != text)
				{
					transcript.Text = text;
					transcript.CaretIndex = text.Length;
				}
				shownVersion = num;
			}
			if (cw != null)
			{
				cw.Levels.CopyTo(pitches.Levels, 0);
			}
			cwStart.IsEnabled = !flag && !cwArmed && !cwChoosing;
			Button button = cwStop;
			int isEnabled;
			if (!cwArmed)
			{
				CancellationTokenSource cancellationTokenSource = playing;
				isEnabled = ((cancellationTokenSource != null && !cancellationTokenSource.IsCancellationRequested) ? 1 : 0);
			}
			else
			{
				isEnabled = 1;
			}
			button.IsEnabled = (byte)isEnabled != 0;
			TextBlock textBlock = cwStatus;
			object obj;
			if (!flag && !cwArmed)
			{
				obj = "";
			}
			else
			{
				DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(12, 2);
				defaultInterpolatedStringHandler.AppendLiteral("≈ ");
				defaultInterpolatedStringHandler.AppendFormatted(cw?.Wpm ?? 18);
				defaultInterpolatedStringHandler.AppendLiteral(" WPM · ");
				CwDecoder? cwDecoder = cw;
				defaultInterpolatedStringHandler.AppendFormatted((cwDecoder != null && cwDecoder.KeyDown) ? "TONE" : "QUIET");
				defaultInterpolatedStringHandler.AppendLiteral(" · ");
				obj = defaultInterpolatedStringHandler.ToStringAndClear();
			}
			textBlock.Text = (string?)obj + cwText;
		}
		transcript.IsVisible = !valueOrDefault;
		cwEmpty.IsVisible = valueOrDefault;
		cwEmpty.Text = "Text hidden. Listen for the rhythm, then uncheck Hide decoded text to compare.";
		Button button2 = cwPlay;
		bool isEnabled2 = (cwWav.IsEnabled = !flag && !cwChoosing);
		button2.IsEnabled = isEnabled2;
		ComboBox comboBox = tone;
		isEnabled2 = (speed.IsEnabled = !flag && !cwChoosing);
		comboBox.IsEnabled = isEnabled2;
		pitches.Target = (int)(tone.SelectedItem ?? ((object)600));
		pitches.InvalidateVisual();
	}

	private void ConfigureImage()
	{
		bool flag = imageMode.SelectedIndex != 1;
		lock (imageGate)
		{
			if (!imageArmed && imageReplay == null && lines.Count == 0)
			{
				fax = flag;
			}
		}
		imageStart.Content = (flag ? "Start chart" : "Arm SSTV");
		imageGuide.Text = (flag ? "Start at the chart’s first line, then use the seam slider." : "Wait for the header. Supports Robot 36, Martin M1 and PD120.");
		RefreshImages();
	}

	private void ArmImage(CancellationTokenSource? replay)
	{
		lock (imageGate)
		{
			imageReplay = replay;
			imageDone = false;
			lines.Clear();
			rawWidth = (expectedHeight = 0);
			fax = imageMode.SelectedIndex != 1;
			format = "image";
			imageVersion++;
			if (fax)
			{
				SetImage(1810, 1900, "Weatherfax");
				FaxImage faxImage = new FaxImage(AddLine, CompleteImage);
				imageTones = new AudioTones(faxImage.Push);
				imageText = "Capturing weatherfax · 120 lines/min.";
			}
			else
			{
				SstvImage sstvImage = new SstvImage(delegate(string text)
				{
					imageText = text;
				}, SetImage, AddLine, CompleteImage);
				imageTones = new AudioTones(sstvImage.Push);
				imageText = "Waiting for the SSTV header…";
			}
			if (replay != null)
			{
				imageText = "Decoding WAV · " + imageText;
			}
			imageArmed = true;
		}
		pictureScroll.Offset = default(Vector);
		RefreshImages();
	}

	private void SetImage(int width, int height, string kind)
	{
		rawWidth = width;
		expectedHeight = height;
		format = kind;
		imageVersion++;
		lines.Clear();
		imageText = "Receiving " + kind + "…";
	}

	private void AddLine(int index, int[] data)
	{
		if (data.Length == rawWidth && index == lines.Count && lines.Count < expectedHeight)
		{
			lines.Add(data);
			imageVersion++;
		}
	}

	private void CompleteImage()
	{
		imageArmed = false;
		imageDone = true;
		imageText = format + " complete · save as PNG";
	}

	private void SetImageStatus(string text)
	{
		lock (imageGate)
		{
			imageText = text;
		}
		RefreshImages();
	}

	private void StopImages()
	{
		lock (imageGate)
		{
			imageReplay?.Cancel();
			imageArmed = false;
			imageTones = null;
			imageText = "Stopped · decoded lines retained.";
		}
		RefreshImages();
	}

	private async Task OpenImageAsync()
	{
		if (disposed || choosingImage || imageArmed || imageReplay != null)
		{
			return;
		}
		choosingImage = true;
		RefreshImages();
		try
		{
			IStorageFile storageFile = await PickWave(ImageView);
			if (storageFile == null || disposed)
			{
				return;
			}
			using (storageFile)
			{
				Stream input = await storageFile.OpenReadAsync();
				try
				{
					if (disposed)
					{
						return;
					}
					CancellationTokenSource job = new CancellationTokenSource();
					try
					{
						double skip = (double)wavOffset.Value.GetValueOrDefault();
						ArmImage(job);
						string failure = null;
						try
						{
							await Task.Run(delegate
							{
								WavReplay.Play(input, skip, delegate(byte[] pcm)
								{
									lock (imageGate)
									{
										if (job.IsCancellationRequested || !imageArmed || imageReplay != job)
										{
											return false;
										}
										imageTones?.Push(pcm);
										return imageArmed;
									}
								}, job.Token);
							}, job.Token);
						}
						catch (OperationCanceledException) when (job.IsCancellationRequested)
						{
						}
						catch (Exception ex2) when (((ex2 is IOException || ex2 is InvalidDataException || ex2 is UnauthorizedAccessException || ex2 is ArgumentException || ex2 is NotSupportedException) ? 1 : 0) != 0)
						{
							failure = ex2.Message;
						}
						finally
						{
							lock (imageGate)
							{
								if (imageReplay == job)
								{
									imageArmed = false;
									imageTones = null;
									imageReplay = null;
									if (!job.IsCancellationRequested)
									{
										if (failure != null)
										{
											imageText = "Could not decode WAV: " + failure;
										}
										else if (lines.Count == 0)
										{
											imageText = "No image decoded. Check the format and start offset.";
										}
										else if (!imageDone)
										{
											imageText = "End of WAV · decoded lines retained.";
										}
									}
								}
							}
						}
					}
					finally
					{
						if (job != null)
						{
							((IDisposable)job).Dispose();
						}
					}
				}
				finally
				{
					if (input != null)
					{
						await input.DisposeAsync();
					}
				}
			}
		}
		catch (Exception ex3) when (((ex3 is IOException || ex3 is UnauthorizedAccessException || ex3 is InvalidOperationException || ex3 is NotSupportedException) ? 1 : 0) != 0)
		{
			if (!disposed)
			{
				SetImageStatus("Could not open WAV: " + ex3.Message);
			}
		}
		finally
		{
			choosingImage = false;
			if (!disposed)
			{
				RefreshImages();
			}
		}
	}

	private (int[][] Rows, int Width, int Height, int Version, bool Fax, bool Active, string Format, string Status) Snapshot()
	{
		lock (imageGate)
		{
			return (Rows: lines.ToArray(), Width: rawWidth, Height: expectedHeight, Version: imageVersion, Fax: fax, Active: imageArmed || imageReplay != null, Format: format, Status: imageText);
		}
	}

	private void RefreshImages()
	{
		if (disposed)
		{
			return;
		}
		(int[][], int, int, int, bool, bool, string, string) tuple = Snapshot();
		ComboBox comboBox = imageMode;
		Button button = imageStart;
		Button button2 = imageWav;
		NumericUpDown numericUpDown = wavOffset;
		bool flag = (dial.IsEnabled = !tuple.Item6 && !choosingImage);
		bool flag3 = (numericUpDown.IsEnabled = flag);
		bool flag5 = (button2.IsEnabled = flag3);
		bool isEnabled = (button.IsEnabled = flag5);
		comboBox.IsEnabled = isEnabled;
		imageStop.IsEnabled = tuple.Item6;
		imageSave.IsEnabled = tuple.Item1.Length != 0 && !savingImage;
		seam.IsEnabled = tuple.Item5 && (imageMode.SelectedIndex == 0 || tuple.Item1.Length != 0);
		imageEmpty.IsVisible = tuple.Item1.Length == 0;
		imageEmpty.Text = (tuple.Item6 ? "Waiting for image data…" : "No image yet. Start a live capture or open a WAV.");
		imageStatus.Text = ((tuple.Item1.Length == 0) ? tuple.Rest.Item1 : (tuple.Rest.Item1 + (tuple.Item5 ? $" · {tuple.Item1.Length} lines" : $" · {tuple.Item1.Length}/{tuple.Item3} lines")));
		int num = (tuple.Item5 ? ((int)seam.Value) : 0);
		if (paintedVersion != tuple.Item4 || paintedShift != num)
		{
			paintedVersion = tuple.Item4;
			paintedShift = num;
			WriteableBitmap source = null;
			if (tuple.Item1.Length != 0)
			{
				int num2 = Math.Min(tuple.Item2, 400);
				int height = Math.Max(1, (int)Math.Round((double)tuple.Item1.Length * (double)num2 / (double)tuple.Item2));
				source = DrawImage(tuple.Item1, tuple.Item2, num2, height, num);
			}
			WriteableBitmap? writeableBitmap = preview;
			preview = source;
			picture.Source = source;
			writeableBitmap?.Dispose();
		}
	}

	internal static WriteableBitmap DrawImage(int[][] rows, int rawWidth, int width, int height, int shift)
	{
		WriteableBitmap writeableBitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96.0, 96.0), PixelFormat.Bgra8888, AlphaFormat.Opaque);
		try
		{
			using ILockedFramebuffer lockedFramebuffer = writeableBitmap.Lock();
			int[] array = new int[width];
			int[] array2 = new int[width];
			int num = (shift % rawWidth + rawWidth) % rawWidth;
			for (int i = 0; i < width; i++)
			{
				array2[i] = (i * rawWidth / width + num) % rawWidth;
			}
			for (int j = 0; j < height; j++)
			{
				int[] array3 = rows[j * rows.Length / height];
				for (int k = 0; k < width; k++)
				{
					array[k] = array3[array2[k]];
				}
				Marshal.Copy(array, 0, IntPtr.Add(lockedFramebuffer.Address, j * lockedFramebuffer.RowBytes), width);
			}
			return writeableBitmap;
		}
		catch
		{
			writeableBitmap.Dispose();
			throw;
		}
	}

	private async Task SaveImageAsync()
	{
		if (disposed || savingImage)
		{
			return;
		}
		(int[][] Rows, int Width, int Height, int Version, bool Fax, bool Active, string Format, string Status) s = Snapshot();
		if (s.Rows.Length == 0)
		{
			return;
		}
		IStorageProvider storageProvider = TopLevel.GetTopLevel(ImageView)?.StorageProvider;
		if (storageProvider == null || !storageProvider.CanSave)
		{
			return;
		}
		int shift = (s.Fax ? ((int)seam.Value) : 0);
		savingImage = true;
		RefreshImages();
		try
		{
			string text = "undercroft-" + s.Format.ToLowerInvariant().Replace(' ', '-') + "-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + "Z";
			using IStorageFile file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = "Save decoded image",
				SuggestedFileName = text + ".png",
				DefaultExtension = "png",
				FileTypeChoices = new FilePickerFileType[1] { PngFiles },
				ShowOverwritePrompt = true
			});
			if (file == null || disposed)
			{
				return;
			}
			await using Stream stream = await file.OpenWriteAsync();
			if (stream.CanSeek)
			{
				stream.SetLength(0L);
			}
			using WriteableBitmap writeableBitmap = DrawImage(s.Rows, s.Width, s.Width, s.Rows.Length, shift);
			writeableBitmap.Save(stream);
			SetImageStatus("Saved " + file.Name);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is NotSupportedException) ? 1 : 0) != 0)
		{
			if (!disposed)
			{
				SetImageStatus("Could not save image: " + ex.Message);
			}
		}
		finally
		{
			savingImage = false;
			if (!disposed)
			{
				RefreshImages();
			}
		}
	}

	private static async Task<IStorageFile?> PickWave(Control owner)
	{
		IStorageProvider storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
		if (storageProvider == null || !storageProvider.CanOpen)
		{
			throw new InvalidOperationException("This desktop does not provide a file picker.");
		}
		return (await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Open WAV audio",
			AllowMultiple = false,
			FileTypeFilter = new FilePickerFileType[1] { WaveFiles }
		})).FirstOrDefault();
	}

	public void Receive(byte[] pcm, int rate)
	{
		if (rate != 12000)
		{
			return;
		}
		lock (cwGate)
		{
			if (cwArmed)
			{
				cw?.Push(pcm);
			}
		}
		if (!imageArmed)
		{
			return;
		}
		lock (imageGate)
		{
			if (imageArmed && imageReplay == null)
			{
				imageTones?.Push(pcm);
			}
		}
	}

	public void SourceChanged(string reason)
	{
		StopCw(reason, cancelReplay: false);
		lock (imageGate)
		{
			if (imageArmed && imageReplay == null)
			{
				imageArmed = false;
				imageTones = null;
				imageText = reason;
			}
		}
	}

	public void Dispose()
	{
		if (!disposed)
		{
			disposed = true;
			pulse.Stop();
			StopCw("Closed.", cancelReplay: true);
			lock (imageGate)
			{
				imageArmed = false;
				imageTones = null;
				imageReplay?.Cancel();
			}
			picture.Source = null;
			preview?.Dispose();
			preview = null;
		}
	}
}
