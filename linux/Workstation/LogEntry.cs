using System;

internal record LogEntry(DateTimeOffset Utc, double Khz, string Mode, string Receiver, string Note, string? Wav = null);
