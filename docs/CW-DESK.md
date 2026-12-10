# CW Desk

Undercroft Receiver includes a receive-only Morse workstation. It does not key a transmitter.

## Hear what a dot sounds like

Open **CW Desk** in the volume row. Pick **Practice sample** to hear a short generated message through your normal Windows audio output. The transcript is hidden automatically. Write down what you hear, then uncheck **Hide decoded text** to compare what was sent with what the decoder heard. Use **Starting WPM** to slow down the next sample.

CW Desk opens in the Signal Desk on the right. Return to the library and reopen the desk without losing the transcript.

## Copy a real signal

1. Connect a native receiver that provides 12 kHz demodulated audio. Start in **USB** about 0.6 kHz below the signal so it produces a tone near 600 Hz. **LSB** (dial above the signal) or the receiver’s **CW** mode can also work when they place the tone inside the desk’s range.
2. Open **CW Desk** and choose **Decode live**. Click a peak in the audio spectrum or enter its pitch in **Tone (Hz)**. This is the pitch in your headphones, not the radio frequency on the main dial.
3. Set **Starting WPM** near the sending speed if the default 18 isn't working. The decoder adjusts as it receives plausible marks. Changing pitch or speed starts a fresh live transcript.
4. Keep the tone away from other strong signals and adjust the receiver as needed. A retune, mode change, or disconnect ends the current live decode so separate signals don't get mixed.

Try **Open WAV…** to listen to a saved local Aircheck and decode it in real time. Set pitch and speed before opening; stop and reopen to change your settings. The text is best-effort, not a reliable copy of traffic. `?` can mean an unknown sequence or a correctly received question mark. Hand-keyed code, fading, very slow spacing, and weak or overlapping signals can produce mistakes or no copy. Browser-only receivers do not supply audio to the desk.

No network services are used by WAV replay or the practice generator. The CW Desk does not save its transcript automatically.
