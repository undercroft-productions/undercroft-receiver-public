using System;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

internal sealed class ReceiverTicker : Control
{
	private sealed class TickerPeer : ControlAutomationPeer
	{
		public TickerPeer(ReceiverTicker owner)
			: base(owner)
		{
		}

		protected override AutomationControlType GetAutomationControlTypeCore()
		{
			return AutomationControlType.Text;
		}

		protected override string GetClassNameCore()
		{
			return "ReceiverTicker";
		}

		protected override bool IsControlElementCore()
		{
			return true;
		}

		protected override bool IsContentElementCore()
		{
			return true;
		}
	}

	private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#B8C8CE"));

	private static readonly IBrush FocusInk = new SolidColorBrush(Color.Parse("#A3F5A8"));

	private static readonly Typeface Face = new Typeface(new FontFamily("Inter, DejaVu Sans, Arial"));

	private const double Gap = 45.0;

	private const double Speed = 27.0;

	private string message = "";

	private FormattedText? natural;

	private FormattedText? clipped;

	private double offset;

	private double clipWidth;

	private long startAt;

	private long lastFrame;

	internal string Message => message;

	internal double Offset => offset;

	internal bool Overflows => (natural?.WidthIncludingTrailingWhitespace ?? 0.0) > base.Bounds.Width - 10.0;

	internal bool Motion { get; private set; } = true;

	internal event Action? DetailsRequested;

	public ReceiverTicker()
	{
		base.Focusable = true;
		base.ClipToBounds = true;
		base.Height = 23.0;
		AutomationProperties.SetName(this, "Receiver details");
		ToolTip.SetShowDelay(this, 750);
	}

	protected override AutomationPeer OnCreateAutomationPeer()
	{
		return new TickerPeer(this);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		Key key = e.Key;
		if ((key == Key.Return || key == Key.Space) ? true : false)
		{
			e.Handled = true;
			this.DetailsRequested?.Invoke();
		}
	}

	internal void SetMotion(bool enabled)
	{
		if (Motion != enabled)
		{
			Motion = enabled;
			Restart(Environment.TickCount64);
			InvalidateVisual();
		}
	}

	internal void SetMessage(string value)
	{
		if (!(value == message))
		{
			message = value;
			natural = (clipped = null);
			Restart(Environment.TickCount64);
			ToolTip.SetTip(this, message);
			AutomationProperties.SetHelpText(this, message + " Press Enter for complete details.");
			InvalidateVisual();
		}
	}

	private void Restart(long now)
	{
		offset = 0.0;
		startAt = now + 1450;
		lastFrame = now;
	}

	internal void Advance(long now, bool windowActive)
	{
		if (!Motion || !Overflows || !base.IsVisible || base.Bounds.Width < 10.0)
		{
			if (offset != 0.0)
			{
				Restart(now);
				InvalidateVisual();
			}
			return;
		}
		if (!windowActive || base.IsPointerOver || base.IsFocused)
		{
			lastFrame = now;
			return;
		}
		if (now < startAt)
		{
			lastFrame = now;
			return;
		}
		offset += (double)Math.Clamp(now - lastFrame, 0L, 100L) * 27.0 / 1000.0;
		lastFrame = now;
		if (offset >= (natural?.WidthIncludingTrailingWhitespace ?? 0.0) + 45.0)
		{
			Restart(now);
		}
		InvalidateVisual();
	}

	protected override void OnGotFocus(GotFocusEventArgs e)
	{
		base.OnGotFocus(e);
		InvalidateVisual();
	}

	protected override void OnLostFocus(RoutedEventArgs e)
	{
		base.OnLostFocus(e);
		InvalidateVisual();
	}

	private FormattedText Format()
	{
		return new FormattedText(message, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12.0, Ink)
		{
			MaxLineCount = 1
		};
	}

	public override void Render(DrawingContext context)
	{
		base.Render(context);
		context.DrawRectangle(Brushes.Transparent, null, new Rect(base.Bounds.Size));
		double num = base.Bounds.Width - 10.0;
		if (num <= 0.0 || message.Length == 0)
		{
			return;
		}
		if (natural == null)
		{
			natural = Format();
		}
		if (clipWidth != num || clipped == null)
		{
			bool num2 = clipWidth != num;
			clipWidth = num;
			clipped = Format();
			clipped.MaxTextWidth = num;
			clipped.Trimming = TextTrimming.CharacterEllipsis;
			if (num2)
			{
				Restart(Environment.TickCount64);
			}
		}
		double y = Math.Max(0.0, (base.Bounds.Height - natural.Height) / 2.0);
		using (context.PushClip(new Rect(5.0, 0.0, num, base.Bounds.Height)))
		{
			if (!Motion || !Overflows || offset <= 0.0)
			{
				context.DrawText(clipped, new Point(5.0, y));
			}
			else
			{
				context.DrawText(natural, new Point(5.0 - offset, y));
				double num3 = 5.0 - offset + natural.WidthIncludingTrailingWhitespace + 45.0;
				if (num3 < num + 5.0)
				{
					context.DrawText(natural, new Point(num3, y));
				}
			}
		}
		if (base.IsFocused)
		{
			context.DrawRectangle(new Pen(FocusInk), new Rect(0.5, 0.5, base.Bounds.Width - 1.0, base.Bounds.Height - 1.0));
		}
	}
}
