using Avalonia.Media.Imaging;
using Undercroft.Cw;
using Undercroft.Images;

sealed partial class DecoderDesk
{
    internal void VerifyFixture()
    {
        StartCw();
        const string text = "CQ 73";
        CwDecoder.Practice(text, 600, 18, bytes => { Receive(bytes, CwDecoder.Rate); return true; }, default);
        hide.IsChecked = true; RefreshCw();
        if (!string.IsNullOrEmpty(transcript.Text) || transcript.IsVisible)
            throw new InvalidOperationException("CW sample not hidden.");
        SourceChanged("Fixture retune");
        hide.IsChecked = false; RefreshCw();
        if (transcript.Text != text || !cwStatus.Text!.Contains("Fixture retune", StringComparison.Ordinal))
            throw new InvalidOperationException("Desktop live CW copy or retune failed.");
        ArmImage(null);
        double phase = 0;
        byte[] samples = new byte[AudioTones.Rate];
        for (int line = 0; line < 14; line++)
        {
            for (int i = 0; i < samples.Length / 2; i++)
            {
                phase += 2 * Math.PI * (i < 3000 ? 1550 : 2250) / AudioTones.Rate;
                var sample = (short)(10000 * Math.Sin(phase));
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(2 * i), sample);
            }
            Receive(samples, AudioTones.Rate);
        }
        RefreshImages();
        if (lines.Count != 14 || picture.Source is null || !imageSave.IsEnabled)
            throw new InvalidOperationException("Desktop weatherfax did not show decoded lines.");
        SourceChanged("Fixture retune");
        Receive(samples, AudioTones.Rate);
        var saved = Snapshot();
        if (saved.Rows.Length != 14 || saved.Active || !saved.Status.Contains("Fixture retune", StringComparison.Ordinal))
            throw new InvalidOperationException("Desktop weatherfax did not retain stopped output.");
        using var output = new MemoryStream();
        using var export = DrawImage(saved.Rows, saved.Width, saved.Width, saved.Rows.Length, -301);
        export.Save(output);
        byte[] bytes = output.ToArray();
        if (bytes.Length < 80 || !bytes.AsSpan(1, 3).SequenceEqual("PNG"u8))
            throw new InvalidOperationException("Desktop weatherfax did not export a PNG.");
    }
    internal void VerifySstvFixture()
    {
        imageMode.SelectedIndex = 1;
        void Decode(int code, string expected, int width, (double, double)[] line)
        {
            ArmImage(null);
            var tones = new List<(double Hz, double Ms)> { (1900,300), (1200,10), (1900,300), (1200,30) };
            int parity = 0;
            for (int bit = 0; bit < 7; bit++)
            {
                bool one = (code & (1 << bit)) != 0;
                parity ^= one ? 1 : 0; tones.Add((one ? 1100 : 1300, 30));
            }
            tones.Add((parity == 1 ? 1100 : 1300, 30));
            tones.Add((1200, 30)); tones.AddRange(line); tones.Add((1900, 45));
            using var wave = new MemoryStream();
            double phase = 0, edge = 0;
            int sampleNo = 0;
            foreach (var (frequency, duration) in tones)
            {
                edge += duration * AudioTones.Rate / 1000;
                for (int last = (int)Math.Round(edge); sampleNo < last; sampleNo++)
                {
                    phase += 2 * Math.PI * frequency / AudioTones.Rate;
                    short sample = (short)(12500 * Math.Sin(phase));
                    wave.WriteByte((byte)sample); wave.WriteByte((byte)(sample >> 8));
                }
            }
            byte[] pcm = wave.ToArray();
            for (int i = 0; i < pcm.Length; i += 526) Receive(pcm.AsSpan(i, Math.Min(526, pcm.Length - i)).ToArray(), AudioTones.Rate);
            RefreshImages();
            var shot = Snapshot();
            if (shot.Format != expected || shot.Width != width || shot.Rows.Length != 2 || picture.Source is null)
                throw new InvalidOperationException($"Desktop SSTV failed for {expected} ({shot.Format}, {shot.Width}, {shot.Rows.Length}).");
        }
        var martin = new (double,double)[] { (1200,4.862), (1500,.572), (2300,146.432), (1500,.572), (1500,146.432), (1500,.572), (1500,146.432), (1500,.572) };
        Decode(44, "Martin M1", 320, martin.Concat(martin).ToArray());
        Decode(8, "Robot 36", 320, [(1200,9),(1500,3),(1901,88),(1500,4.5),(1900,1.5),(2170,44),
                                  (1200,9),(1500,3),(1901,88),(2300,4.5),(1900,1.5),(1900,44)]);
        Decode(95, "PD120", 640, [(1200,20),(1500,2.08),(1800,121.6),(1900,121.6),(1900,121.6),(2100,121.6)]);
    }
    internal async Task VerifyReplayAsync()
    {
        using var waveform = new MemoryStream();
        var bytes = new List<byte>();
        CwDecoder.Practice("E", 600, 30, pcm => { bytes.AddRange(pcm); return true; }, default);
        using (var write = new BinaryWriter(waveform, System.Text.Encoding.ASCII, true))
        {
            write.Write("RIFF"u8); write.Write(36 + bytes.Count); write.Write("WAVEfmt "u8);
            write.Write(16); write.Write((short)1); write.Write((short)1);
            write.Write(CwDecoder.Rate); write.Write(CwDecoder.Rate * 2); write.Write((short)2); write.Write((short)16);
            write.Write("data"u8); write.Write(bytes.Count); write.Write(bytes.ToArray());
        }
        waveform.Position = 0;
        speed.Value = 30;
        await PlayCwAsync((push, token) => WavReplay.Play(waveform, 0, push, token), "Test WAV", "E");
        if (!transcript.Text!.Contains("Decoded: E", StringComparison.Ordinal))
            throw new InvalidOperationException("Desktop WAV replay did not feed the CW decoder.");
    }
}
