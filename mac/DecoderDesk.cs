using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Undercroft.Cw;
using Undercroft.Images;

// Both desks consume demodulated PCM only. No receiver is opened or tuned except
// on the explicit Set dial action; decoder state survives hiding the workbench.
sealed partial class DecoderDesk : IDisposable
{
    static readonly IBrush Dim = Brush.Parse("#A2B1B9"), Ink = Brush.Parse("#10191C"),
        Green = Brush.Parse("#A3F5A8"), Blue = Brush.Parse("#75DBFF");
    static readonly FilePickerFileType WaveFiles = new("WAV audio") { Patterns = new[] { "*.wav" } };
    static readonly FilePickerFileType PngFiles = new("PNG image") { Patterns = new[] { "*.png" } };
    static readonly string[] Phrases = ["CQ CQ DE RAVEN", "VVV TEST 123", "HELLO BALTIMORE", "CQ DE UNDERCROFT", "GOOD EVENING 73"];
    readonly object cwGate = new(), imageGate = new();
    readonly Func<double, IAudioPlayer> createAudio;
    readonly Action<double> tuneUsb;
    readonly Func<bool> liveAvailable, audioInUse;
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(190) };
    readonly ComboBox tone = new() { ItemsSource = CwDecoder.Pitches, SelectedItem = 600 };
    readonly NumericUpDown speed = new() { Minimum = 8, Maximum = 32, Value = 18, FormatString = "0" };
    readonly Button cwStart = new() { Content = "Decode live" }, cwPlay = new() { Content = "Practice sample" },
        cwWav = new() { Content = "Open WAV…" }, cwStop = new() { Content = "Stop" };
    readonly CheckBox hide = new() { Content = "Hide decoded text" };
    readonly TextBox transcript = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 50, FontFamily = FontFamily.Parse(OperatingSystem.IsMacOS() ? "Menlo" : "monospace") };
    readonly TextBlock cwStatus = Notice(), cwEmpty = Notice();
    readonly PitchWell pitches = new();
    CwDecoder? cw;
    bool cwArmed, cwChoosing;
    int shownVersion = -1;
    string? practiceAnswer;
    string cwText = "Ready. Start a live decode, open a local WAV, or try a practice sample.";
    CancellationTokenSource? playing;
    Task? playback;

    readonly ComboBox imageMode = new() { ItemsSource = new[] { "Weatherfax · 120 LPM / IOC 576", "SSTV · auto detect" }, SelectedIndex = 0 },
        imageFrequency = new() { ItemsSource = new[] { "Boston 6338.6 USB", "Boston 9108.1 USB", "SSTV 14230 USB" }, SelectedIndex = 0 };
    readonly Button imageStart = new() { Content = "Start chart" }, imageStop = new() { Content = "Stop" },
        imageWav = new() { Content = "Open WAV…" }, imageSave = new() { Content = "Save PNG…" }, dial = new() { Content = "Set dial" };
    readonly NumericUpDown wavOffset = new() { Minimum = 0, Maximum = 1200, Increment = .5m, Value = 0, FormatString = "0.0" };
    readonly Slider seam = new() { Minimum = -900, Maximum = 900, Value = 0 };
    readonly Image picture = new() { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top };
    readonly TextBlock imageStatus = Notice(), imageEmpty = Notice(), imageGuide = Notice();
    readonly ScrollViewer pictureScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    readonly List<int[]> lines = new();
    volatile bool imageArmed;
    bool fax = true, imageDone, choosingImage, savingImage, disposed;
    int rawWidth, expectedHeight, imageVersion, paintedVersion = -1, paintedShift;
    string imageText = "Ready. Start a live capture or open a WAV.", format = "image";
    AudioTones? imageTones;
    CancellationTokenSource? imageReplay;
    WriteableBitmap? preview;

    public Control CwView { get; }
    public Control ImageView { get; }

    public DecoderDesk(Func<double, IAudioPlayer> createAudio, Action<double> tuneUsb, Func<bool> liveAvailable, Func<bool>? audioInUse = null)
    {
        this.createAudio = createAudio; this.tuneUsb = tuneUsb; this.liveAvailable = liveAvailable; this.audioInUse = audioInUse ?? liveAvailable;
        Name(tone, "Target audio pitch in hertz"); Name(speed, "Starting Morse speed in words per minute");
        Name(transcript, "Decoded Morse text"); Name(wavOffset, "WAV start offset in seconds");
        Name(imageMode, "Image decoder format"); Name(imageFrequency, "Receive frequency shortcut");
        Name(seam, "Weatherfax horizontal seam"); Name(picture, "Decoded weatherfax or SSTV image");
        Name(pitches, "CW pitch levels. Choose the pitch with the tone selector.");
        CwView = MakeCw(); ImageView = MakeImages();
        tone.SelectionChanged += (_, _) => ChangeDetector();
        speed.ValueChanged += (_, _) => ChangeDetector();
        hide.IsCheckedChanged += (_, _) => { shownVersion = -1; RefreshCw(); };
        pitches.ToneSelected += hz => { if (tone.IsEnabled) tone.SelectedItem = hz; };
        cwStart.Click += (_, _) => StartCw();
        cwStop.Click += (_, _) => { StopCw("Stopped.", true); RefreshCw(); };
        cwPlay.Click += async (_, _) => await PlayPracticeAsync();
        cwWav.Click += async (_, _) => await OpenCwAsync();
        imageMode.SelectionChanged += (_, _) => ConfigureImage();
        dial.Click += (_, _) => { SourceChanged("Dial shortcut selected"); tuneUsb(imageFrequency.SelectedIndex switch { 0 => 6338.6, 1 => 9108.1, _ => 14230 }); };
        imageStart.Click += (_, _) => { if (liveAvailable()) ArmImage(null); else SetImageStatus("Start a receiver supplying 12 kHz audio, then arm the decoder."); };
        imageStop.Click += (_, _) => StopImages();
        imageWav.Click += async (_, _) => await OpenImageAsync();
        imageSave.Click += async (_, _) => await SaveImageAsync();
        seam.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) RefreshImages(); };
        ConfigureImage(); RefreshCw(); RefreshImages();
        pulse.Tick += (_, _) =>
        {
            if (CwView.IsEffectivelyVisible && TopLevel.GetTopLevel(CwView) is not null) RefreshCw();
            if (ImageView.IsEffectivelyVisible && TopLevel.GetTopLevel(ImageView) is not null) RefreshImages();
        };
        pulse.Start();
    }

    static void Name(Control c, string label) => AutomationProperties.SetName(c, label);
    static TextBlock Notice() => new() { Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    static TextBlock Label(string text) => new() { Text = text, FontSize = 11, Foreground = Green, VerticalAlignment = VerticalAlignment.Center };
    static WrapPanel Buttons(params Control[] children)
    {
        var p = new WrapPanel();
        foreach (var c in children) { c.Margin = new Thickness(0, 0, 5, 4); p.Children.Add(c); }
        return p;
    }
    static Grid GridRows(string rows, params Control[] children)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions(rows), RowSpacing = 5 };
        for (int i = 0; i < children.Length; i++) { Grid.SetRow(children[i], i); grid.Children.Add(children[i]); }
        return grid;
    }
    Control MakeCw()
    {
        tone.Width = 77; speed.Width = 82;
        var controls = GridRows("Auto,Auto,Auto",
            Buttons(cwStart, cwStop, cwPlay, cwWav),
            Buttons(Label("Tone Hz"), tone, Label("Start WPM"), speed),
            hide);
        var text = new Grid();
        text.Children.Add(transcript); text.Children.Add(cwEmpty);
        cwEmpty.Margin = new Thickness(10);
        Name(text, "Morse transcript");
        return FitDesk(controls, 147, 56, pitches, text, cwStatus);
    }
    Control MakeImages()
    {
        wavOffset.Width = 84;
        imageMode.HorizontalAlignment = imageFrequency.HorizontalAlignment = HorizontalAlignment.Stretch;
        var controls = GridRows("Auto,Auto,Auto,Auto,Auto", imageMode,
            Buttons(imageStart, imageStop, imageWav, imageSave),
            GridRows("Auto,Auto", imageFrequency, Buttons(dial, Label("WAV start s"), wavOffset)),
            GridRows("Auto,Auto", Label("FAX seam"), seam), imageGuide);
        var viewport = new Grid();
        pictureScroll.Content = picture;
        viewport.Children.Add(pictureScroll); viewport.Children.Add(imageEmpty);
        imageEmpty.Margin = new Thickness(10);
        return FitDesk(controls, 98, 0, null, new Border { Background = Ink, MinHeight = 48, Child = viewport }, imageStatus);
    }
    static Control FitDesk(Control controls, double reserve, int stripHeight, Control? strip, Control output, Control status)
    {
        var options = new ScrollViewer { Content = controls, MaxHeight = 245,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var grid = strip is null ? GridRows("Auto,*,Auto", options, output, status) :
            GridRows($"Auto,{stripHeight},*,Auto", options, strip, output, status);
        grid.SizeChanged += (_, e) =>
        {
            double limit = Math.Max(68, e.NewSize.Height - reserve);
            if (Math.Abs(options.MaxHeight - limit) > .5) options.MaxHeight = limit;
        };
        return grid;
    }
    CwDecoder Detector() => new((int)(tone.SelectedItem ?? 600), (int)(speed.Value ?? 18));
    void ChangeDetector()
    {
        lock (cwGate)
        {
            if (!cwArmed) return;
            cw = Detector(); shownVersion = -1;
            cwText = "Live · decoder restarted at the new pitch or speed.";
        }
        RefreshCw();
    }
    void StartCw()
    {
        if (!liveAvailable())
        {
            lock (cwGate) cwText = "Start a receiver supplying 12 kHz audio, then select Decode live.";
        }
        else
        {
            lock (cwGate)
            {
                cw = Detector(); practiceAnswer = null; shownVersion = -1;
                cwArmed = true; cwText = "Live · center a CW tone in the highlighted pitch.";
            }
        }
        RefreshCw();
    }
    void StopCw(string reason, bool cancelReplay)
    {
        if (cancelReplay) playing?.Cancel();
        lock (cwGate)
        {
            if (!cwArmed && !cancelReplay) return;
            if (cwArmed) cw?.Finish();
            cwArmed = false; cwText = reason;
        }
    }
    public async Task StopPlaybackAsync()
    {
        playing?.Cancel();
        if (playback is { } task)
        {
            // The playback action owns reporting its failure; do not block live admission.
            try { await task; } catch (Exception) when (task.IsCompleted) { }
        }
    }
    async Task PlayPracticeAsync()
    {
        if (disposed || playing is not null || cwChoosing) return;
        if (audioInUse()) { SetCwStatus("Stop the live receiver before playing a practice sample."); return; }
        hide.IsChecked = true;
        string phrase = Phrases[Random.Shared.Next(Phrases.Length)];
        int hz = (int)(tone.SelectedItem ?? 600), wpm = (int)(speed.Value ?? 18);
        await PlayCwAsync((push, token) => CwDecoder.Practice(phrase, hz, wpm, push, token), "Playing practice sample", phrase);
    }
    async Task OpenCwAsync()
    {
        if (disposed || playing is not null || cwChoosing) return;
        if (audioInUse()) { SetCwStatus("Stop the live receiver before playing a WAV."); return; }
        cwChoosing = true; RefreshCw();
        try
        {
            var file = await PickWave(CwView);
            if (file is null || disposed) return;
            using (file)
            await using (var input = await file.OpenReadAsync())
            {
                if (disposed || audioInUse()) return;
                await PlayCwAsync((push, token) => WavReplay.Play(input, 0, push, token), "Playing Aircheck WAV", null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        { if (!disposed) SetCwStatus("Could not open WAV: " + ex.Message); }
        finally { cwChoosing = false; if (!disposed) RefreshCw(); }
    }
    async Task PlayCwAsync(Action<Func<byte[], bool>, CancellationToken> read, string label, string? answer)
    {
        if (disposed || playing is not null) return;
        StopCw("", false);
        using var token = new CancellationTokenSource();
        playing = token;
        CwDecoder local = Detector();
        lock (cwGate) { cw = local; practiceAnswer = null; shownVersion = -1; cwText = label + " · pitch and speed are fixed for this replay."; }
        RefreshCw();
        string result = "Finished.";
        try
        {
            playback = Task.Run(() =>
            {
                token.Token.ThrowIfCancellationRequested();
                using var output = createAudio(.38);
                var elapsed = Stopwatch.StartNew();
                double fedMs = 0;
                void Until(double target)
                {
                    while (elapsed.Elapsed.TotalMilliseconds < target)
                    {
                        token.Token.ThrowIfCancellationRequested();
                        if (output.FailureCode != 0) throw new IOException(output.FailureReason ?? "Audio output stopped.");
                        token.Token.WaitHandle.WaitOne(12);
                    }
                    token.Token.ThrowIfCancellationRequested();
                }
                read(pcm =>
                {
                    Until(fedMs - 80);
                    lock (cwGate) local.Push(pcm);
                    output.Add(pcm);
                    fedMs += pcm.Length * 500d / CwDecoder.Rate;
                    return true;
                }, token.Token);
                Until(fedMs + 210);
            }, token.Token);
            await playback;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { result = "Stopped."; answer = null; }
        catch (Exception ex) { result = "Could not play audio: " + ex.Message; answer = null; }
        finally
        {
            playback = null; playing = null;
            lock (cwGate) { local.Finish(); cwText = result; practiceAnswer = answer; }
            if (!disposed) RefreshCw();
        }
    }
    void SetCwStatus(string text) { lock (cwGate) cwText = text; RefreshCw(); }
    void RefreshCw()
    {
        if (disposed) return;
        bool hidden = hide.IsChecked == true;
        bool replay = playing is not null;
        lock (cwGate)
        {
            int version = cw?.Version ?? 0;
            if (hidden) { transcript.Text = ""; shownVersion = -1; }
            else if (shownVersion != version || practiceAnswer is not null)
            {
                string text = cw?.Transcript ?? "";
                if (practiceAnswer is not null) text = "Sent: " + practiceAnswer + "\nDecoded: " + text;
                if (transcript.Text != text) { transcript.Text = text; transcript.CaretIndex = text.Length; }
                shownVersion = version;
            }
            if (cw is not null) cw.Levels.CopyTo(pitches.Levels, 0);
            cwStart.IsEnabled = !replay && !cwArmed && !cwChoosing;
            cwStop.IsEnabled = cwArmed || playing is { IsCancellationRequested: false };
            cwStatus.Text = (replay || cwArmed ? $"≈ {cw?.Wpm ?? 18} WPM · {(cw?.KeyDown == true ? "TONE" : "QUIET")} · " : "") + cwText;
        }
        transcript.IsVisible = !hidden; cwEmpty.IsVisible = hidden;
        cwEmpty.Text = "Text hidden. Listen for the rhythm, then uncheck Hide decoded text to compare.";
        cwPlay.IsEnabled = cwWav.IsEnabled = !replay && !cwChoosing;
        tone.IsEnabled = speed.IsEnabled = !replay && !cwChoosing;
        pitches.Target = (int)(tone.SelectedItem ?? 600); pitches.InvalidateVisual();
    }
    void ConfigureImage()
    {
        bool wefax = imageMode.SelectedIndex != 1;
        lock (imageGate) { if (!imageArmed && imageReplay is null && lines.Count == 0) fax = wefax; }
        imageStart.Content = wefax ? "Start chart" : "Arm SSTV";
        imageGuide.Text = wefax
            ? "Start at the chart’s first line, then use the seam slider."
            : "Wait for the header. Supports Robot 36, Martin M1 and PD120.";
        RefreshImages();
    }
    void ArmImage(CancellationTokenSource? replay)
    {
        lock (imageGate)
        {
            imageReplay = replay;
            imageDone = false; lines.Clear(); rawWidth = expectedHeight = 0;
            fax = imageMode.SelectedIndex != 1; format = "image"; imageVersion++;
            if (fax)
            {
                SetImage(FaxImage.Width, FaxImage.MaxHeight, "Weatherfax");
                var decoder = new FaxImage(AddLine, CompleteImage);
                imageTones = new AudioTones(decoder.Push);
                imageText = "Capturing weatherfax · 120 lines/min.";
            }
            else
            {
                var decoder = new SstvImage(text => imageText = text, SetImage, AddLine, CompleteImage);
                imageTones = new AudioTones(decoder.Push);
                imageText = "Waiting for the SSTV header…";
            }
            if (replay is not null) imageText = "Decoding WAV · " + imageText;
            imageArmed = true;
        }
        pictureScroll.Offset = new Vector();
        RefreshImages();
    }
    void SetImage(int width, int height, string kind)
    {
        rawWidth = width; expectedHeight = height; format = kind; imageVersion++;
        lines.Clear(); imageText = "Receiving " + kind + "…";
    }
    void AddLine(int index, int[] data)
    {
        if (data.Length != rawWidth || index != lines.Count || lines.Count >= expectedHeight) return;
        lines.Add(data); imageVersion++;
    }
    void CompleteImage() { imageArmed = false; imageDone = true; imageText = format + " complete · save as PNG"; }
    void SetImageStatus(string text) { lock (imageGate) imageText = text; RefreshImages(); }
    void StopImages()
    {
        lock (imageGate)
        {
            imageReplay?.Cancel();
            imageArmed = false; imageTones = null; imageText = "Stopped · decoded lines retained.";
        }
        RefreshImages();
    }
    async Task OpenImageAsync()
    {
        if (disposed || choosingImage || imageArmed || imageReplay is not null) return;
        choosingImage = true; RefreshImages();
        try
        {
            var file = await PickWave(ImageView);
            if (file is null || disposed) return;
            using (file)
            await using (var input = await file.OpenReadAsync())
            {
                if (disposed) return;
                using var job = new CancellationTokenSource();
                double skip = (double)(wavOffset.Value ?? 0);
                ArmImage(job);
                string? failure = null;
                try
                {
                    await Task.Run(() => WavReplay.Play(input, skip, pcm =>
                    {
                        lock (imageGate)
                        {
                            if (job.IsCancellationRequested || !imageArmed || imageReplay != job) return false;
                            imageTones?.Push(pcm); return imageArmed;
                        }
                    }, job.Token), job.Token);
                }
                catch (OperationCanceledException) when (job.IsCancellationRequested) { }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { failure = ex.Message; }
                finally
                {
                    lock (imageGate)
                    {
                        if (imageReplay == job)
                        {
                            imageArmed = false; imageTones = null; imageReplay = null;
                            if (!job.IsCancellationRequested)
                            {
                                if (failure is not null) imageText = "Could not decode WAV: " + failure;
                                else if (lines.Count == 0) imageText = "No image decoded. Check the format and start offset.";
                                else if (!imageDone) imageText = "End of WAV · decoded lines retained.";
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        { if (!disposed) SetImageStatus("Could not open WAV: " + ex.Message); }
        finally { choosingImage = false; if (!disposed) RefreshImages(); }
    }
    (int[][] Rows, int Width, int Height, int Version, bool Fax, bool Active, string Format, string Status) Snapshot()
    {
        lock (imageGate) return (lines.ToArray(), rawWidth, expectedHeight, imageVersion, fax,
            imageArmed || imageReplay is not null, format, imageText);
    }
    void RefreshImages()
    {
        if (disposed) return;
        var s = Snapshot();
        imageMode.IsEnabled = imageStart.IsEnabled = imageWav.IsEnabled = wavOffset.IsEnabled = dial.IsEnabled = !s.Active && !choosingImage;
        imageStop.IsEnabled = s.Active; imageSave.IsEnabled = s.Rows.Length > 0 && !savingImage;
        seam.IsEnabled = s.Fax && (imageMode.SelectedIndex == 0 || s.Rows.Length > 0);
        imageEmpty.IsVisible = s.Rows.Length == 0;
        imageEmpty.Text = s.Active ? "Waiting for image data…" : "No image yet. Start a live capture or open a WAV.";
        imageStatus.Text = s.Rows.Length == 0 ? s.Status
            : s.Status + (s.Fax ? $" · {s.Rows.Length} lines" : $" · {s.Rows.Length}/{s.Height} lines");
        int shift = s.Fax ? (int)seam.Value : 0;
        if (paintedVersion == s.Version && paintedShift == shift) return;
        paintedVersion = s.Version; paintedShift = shift;
        WriteableBitmap? next = null;
        if (s.Rows.Length > 0)
        {
            int width = Math.Min(s.Width, 400);
            int height = Math.Max(1, (int)Math.Round(s.Rows.Length * (double)width / s.Width));
            next = DrawImage(s.Rows, s.Width, width, height, shift);
        }
        var old = preview; preview = next; picture.Source = next; old?.Dispose();
    }
    internal static WriteableBitmap DrawImage(int[][] rows, int rawWidth, int width, int height, int shift)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        try
        {
            using var target = bitmap.Lock();
            int[] scan = new int[width], map = new int[width];
            int offset = (shift % rawWidth + rawWidth) % rawWidth;
            for (int x = 0; x < width; x++) map[x] = (x * rawWidth / width + offset) % rawWidth;
            for (int y = 0; y < height; y++)
            {
                var src = rows[y * rows.Length / height];
                for (int x = 0; x < width; x++) scan[x] = src[map[x]];
                Marshal.Copy(scan, 0, IntPtr.Add(target.Address, y * target.RowBytes), width);
            }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
    async Task SaveImageAsync()
    {
        if (disposed || savingImage) return;
        var s = Snapshot();
        if (s.Rows.Length == 0 || TopLevel.GetTopLevel(ImageView)?.StorageProvider is not { CanSave: true } storage) return;
        int shift = s.Fax ? (int)seam.Value : 0;
        savingImage = true; RefreshImages();
        try
        {
            string name = "undercroft-" + s.Format.ToLowerInvariant().Replace(' ', '-') + "-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + "Z";
            using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save decoded image", SuggestedFileName = name + ".png", DefaultExtension = "png", FileTypeChoices = new[] { PngFiles }, ShowOverwritePrompt = true
            });
            if (file is null || disposed) return;
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            using var bitmap = DrawImage(s.Rows, s.Width, s.Width, s.Rows.Length, shift);
            bitmap.Save(stream);
            SetImageStatus("Saved " + file.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        { if (!disposed) SetImageStatus("Could not save image: " + ex.Message); }
        finally { savingImage = false; if (!disposed) RefreshImages(); }
    }
    static async Task<IStorageFile?> PickWave(Control owner)
    {
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is not { CanOpen: true } storage)
            throw new InvalidOperationException("This desktop does not provide a file picker.");
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open WAV audio", AllowMultiple = false, FileTypeFilter = new[] { WaveFiles }
        });
        return files.FirstOrDefault();
    }
    public void Receive(byte[] pcm, int rate)
    {
        if (rate != CwDecoder.Rate) return;
        lock (cwGate) { if (cwArmed) cw?.Push(pcm); }
        if (imageArmed) lock (imageGate)
        {
            if (imageArmed && imageReplay is null) imageTones?.Push(pcm);
        }
    }
    public void SourceChanged(string reason)
    {
        StopCw(reason, false);
        lock (imageGate)
        {
            if (imageArmed && imageReplay is null)
            {
                imageArmed = false; imageTones = null; imageText = reason;
            }
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; pulse.Stop();
        StopCw("Closed.", true);
        lock (imageGate) { imageArmed = false; imageTones = null; imageReplay?.Cancel(); }
        picture.Source = null; preview?.Dispose(); preview = null;
    }
    sealed class PitchWell : Control
    {
        public readonly double[] Levels = new double[CwDecoder.Pitches.Length];
        public int Target = 600;
        public event Action<int>? ToneSelected;
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var r = new Rect(Bounds.Size);
            context.FillRectangle(Ink, r);
            if (r.Width < 30 || r.Height < 5) return;
            double col = (r.Width - 10) / Levels.Length;
            for (int i = 0; i < Levels.Length; i++)
            {
                bool selected = Math.Abs(CwDecoder.Pitches[i] - Target) <= 25;
                double x = 5 + i * col, h = Math.Clamp(Levels[i], 0, 1) * (r.Height - 7);
                if (selected) context.DrawRectangle(null, new Pen(Green, 1), new Rect(x, 2, Math.Max(1, col - 1), r.Height - 4));
                if (h > 1) context.FillRectangle(selected ? Green : Blue, new Rect(x + 2, r.Height - 4 - h, Math.Max(1, col - 4), h));
            }
        }
        protected override void OnPointerPressed(Avalonia.Input.PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Bounds.Width < 30) return;
            int i = Math.Clamp((int)((e.GetPosition(this).X - 5) * Levels.Length / (Bounds.Width - 10)), 0, Levels.Length - 1);
            ToneSelected?.Invoke(CwDecoder.Pitches[i]);
        }
    }
}
