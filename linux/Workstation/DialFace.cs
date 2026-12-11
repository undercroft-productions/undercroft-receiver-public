using System;
using System.Globalization;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

internal sealed class DialFace : Control
{
	private sealed record Sample(double Db, long Tick, bool Relative);

	private Sample? latest;

	private double indicated = double.NaN;

	private bool relative;

	private long lastFrame = Environment.TickCount64;

	private int state;

	private double shown = -120.0;

	private static readonly IBrush BlackGlass = Glass.Gradient(("#172128", 0.0), ("#10191E", 0.18), ("#0A1012", 0.33), ("#080D10", 1.0));

	private static readonly IBrush Chrome = Glass.Gradient(("#CFD8DC", 0.0), ("#5D6C73", 0.18), ("#2F3E45", 0.46), ("#899CA2", 0.78), ("#29363E", 1.0));

	private static readonly IBrush MeterOn = Glass.Gradient(("#207DBA", 0.0), ("#66D2FF", 0.11), ("#23A0E9", 0.52), ("#115895", 0.85), ("#092743", 1.0));

	private static readonly IBrush MeterOff = Glass.Gradient(("#204F74", 0.0), ("#4B9ECC", 0.11), ("#337FB2", 0.52), ("#1D5380", 0.85), ("#102A42", 1.0));

	private static readonly IBrush Glare = Glass.Fade("#67D4F4FF", "#00D4F4FF");

	private static readonly IBrush TubeOn = Glass.Gradient(("#1D3A2E", 0.0), ("#0C231B", 0.28), ("#16432A", 0.58), ("#47A050", 0.89), ("#132A20", 1.0));

	private static readonly IBrush TubeOff = Glass.Fade("#152921", "#102017");

	private static readonly IBrush TubeRack = Glass.Fade("#182720", "#080F0C");

	private static readonly IBrush SignOn = Glass.Gradient(("#FFAC76", 0.0), ("#CF582F", 0.17), ("#8C281C", 0.52), ("#4D130E", 1.0));

	private static readonly IBrush SignOff = Glass.Fade("#44302D", "#241516");

	private static readonly IBrush Green = Glass.Ink("#A4FBA9");

	private static readonly IBrush Dim = Glass.Ink("#9AAFB4");

	private static readonly IBrush RailDark = Glass.Ink("#0C1D29");

	private static readonly IBrush MeterLabel = Glass.Ink("#D1EDF9");

	private static readonly IBrush SignInk = Glass.Ink("#FFF1D8");

	private static readonly IBrush SignMuted = Glass.Ink("#BC8D83");

	private static readonly IBrush Hub = Glass.Ink("#A3C4D3");

	private static readonly Pen FaceRim = Glass.Pen("#35444B");

	private static readonly Pen ChromeEdge = Glass.Pen("#668089");

	private static readonly Pen BlueLip = Glass.Pen("#9CDFFF");

	private static readonly Pen MeterArc = Glass.Pen("#0E3857", 1.25);

	private static readonly Pen MeterFine = Glass.Pen("#225376");

	private static readonly Pen GlassTop = Glass.Pen("#46575F");

	private static readonly Pen TubeEdge = Glass.Pen("#567E68");

	private static readonly Pen GridOn = Glass.Pen("#B6FFAD", 0.8);

	private static readonly Pen GridOff = Glass.Pen("#638A75", 0.65);

	private static readonly Pen Pointer = Glass.Pen("#FFF0D6", 1.45);

	private static readonly Pen PointerShadow = Glass.Pen("#091D30", 2.8);

	private static readonly Pen RedLip = Glass.Pen("#FF925F");

	private static readonly Pen BrownLip = Glass.Pen("#785250");

	private static readonly BoxShadows BlueGlow = new BoxShadows(new BoxShadow
	{
		Blur = 12.0,
		Color = Color.Parse("#66248DD0")
	});

	private static readonly BoxShadows GreenGlow = new BoxShadows(new BoxShadow
	{
		Blur = 9.0,
		Color = Color.Parse("#6556F274")
	});

	private static readonly BoxShadows RedGlow = new BoxShadows(new BoxShadow
	{
		Blur = 17.0,
		Color = Color.Parse("#A8D44A27")
	});

	private const string Nameplate = "Undercroft Receiver";

	internal static Bitmap ReceiverMark { get; } = LoadMark();
	private static Bitmap LoadMark()
	{
		using var stream = typeof(DialFace).Assembly.GetManifestResourceStream("Undercroft.Linux.ReceiverMark.png") ?? throw new InvalidOperationException("Receiver icon resource missing.");
		return new Bitmap(stream);
	}

	public int State
	{
		get
		{
			return state;
		}
		set
		{
			if (value != state)
			{
				state = value;
				if (value != 2)
				{
					Volatile.Write(ref latest, null);
					shown = -120.0;
					indicated = double.NaN;
				}
				lastFrame = Environment.TickCount64;
				InvalidateVisual();
			}
		}
	}

	public void PushLevel(double value, bool relative = false)
	{
		if (double.IsFinite(value))
		{
			Volatile.Write(ref latest, new Sample(value, Environment.TickCount64, relative));
		}
	}

	public void Advance()
	{
		if (state == 2)
		{
			long tickCount = Environment.TickCount64;
			Sample sample = Volatile.Read(in latest);
			double num = (((object)sample != null && tickCount - sample.Tick <= 2000) ? sample.Db : double.NaN);
			double num2 = (double.IsFinite(num) ? Math.Clamp(num, -120.0, -40.0) : (-120.0));
			double num3 = ((Math.Abs(num2 - shown) < 0.1) ? num2 : (num2 + (shown - num2) * Math.Exp((double)(-Math.Clamp(tickCount - lastFrame, 0L, 150L)) / ((num2 > shown) ? 43.0 : 150.0))));
			bool flag = sample?.Relative ?? false;
			bool num4 = !Math.Round(indicated).Equals(Math.Round(num)) || relative != flag || Math.Abs(num3 - shown) > 0.01;
			shown = num3;
			indicated = num;
			relative = flag;
			lastFrame = tickCount;
			if (num4)
			{
				InvalidateVisual();
			}
		}
	}

	public override void Render(DrawingContext c)
	{
		double width = base.Bounds.Width;
		double height = base.Bounds.Height;
		if (width < 16.0 || height < 16.0)
		{
			return;
		}
		bool flag = State == 2;
		c.DrawRectangle(rect: new Rect(1.0, 1.0, width - 2.0, height - 2.0), brush: BlackGlass, pen: FaceRim, radiusX: 10.0, radiusY: 10.0);
		c.DrawLine(GlassTop, new Point(16.0, 6.0), new Point(width - 16.0, 6.0));
		Rect rect = new Rect(width - 20.0 - 114.0, (height - 61.0) / 2.0, 114.0, 30.0);
		Rect rect2 = new Rect(rect.Left - 14.0 - 120.0, (height - 70.0) / 2.0, 120.0, 70.0);
		double num = Math.Clamp(width * 0.34, 185.0, 408.0);
		Rect r = new Rect(rect2.Left - 14.0 - num, (height - 72.0) / 2.0, num, 72.0);
		const double titleX = 64.0;
		c.DrawImage(ReceiverMark, new Rect(18, height / 2 - 19, 38, 38));
		double num2 = r.Left - 14.0 - titleX;
		FormattedText formattedText = Glass.Label("Undercroft Receiver", 32.0, Green, "serif", bold: true);
		if (formattedText.Width > num2 && num2 > 0.0)
		{
			formattedText = Glass.Label("Undercroft Receiver", 32.0 * num2 / formattedText.Width, Green, "serif", bold: true);
		}
		FormattedText formattedText2 = Glass.Label("U R - 0 1   /   S H O R T W A V E   T U N E R", 10.0, Green);
		if (formattedText2.Width > num2)
		{
			formattedText2 = Glass.Label("UR-01   /   SHORTWAVE TUNER", 10.0, Green);
		}
		if (num2 > 0.0)
		{
			using (c.PushClip(new Rect(titleX, 8.0, num2, height - 16.0)))
			{
				c.DrawText(formattedText, new Point(titleX, height / 2.0 - formattedText.Height / 2.0 - 8.0));
				c.DrawText(formattedText2, new Point(titleX, height / 2.0 + 18.0));
			}
		}
		DrawLinuxMeter(c, r, flag);
		c.DrawRectangle(Chrome, ChromeEdge, rect2, 7.0, 7.0);
		c.DrawRectangle(TubeRack, FaceRim, rect2.Deflate(3.0), 4.0, 4.0);
		for (int i = 0; i < 4; i++)
		{
			Rect rect3 = new Rect(rect2.X + 7.0 + (double)(i * 27), rect2.Top + 7.0, 24.0, rect2.Height - 14.0);
			c.DrawRectangle(flag ? TubeOn : TubeOff, TubeEdge, rect3, 6.0, 6.0, flag ? GreenGlow : default(BoxShadows));
			Rect rect4 = new Rect(rect3.X + 7.0, rect3.Y + 8.0, 10.0, rect3.Height - 18.0);
			Pen pen = (flag ? GridOn : GridOff);
			c.DrawRectangle(null, pen, rect4, 3.0, 3.0);
			for (int j = 1; j <= 5; j++)
			{
				double y = rect4.Y + rect4.Height * (double)j / 6.0;
				c.DrawLine(pen, new Point(rect4.Left + 2.0, y), new Point(rect4.Right - 2.0, y));
			}
			c.DrawLine(pen, new Point(rect4.Center.X, rect4.Top + 2.0), new Point(rect4.Center.X, rect4.Bottom - 2.0));
			c.DrawRectangle(Glare, null, new Rect(rect3.Left + 2.0, rect3.Top + 2.0, 20.0, 12.0), 3.0, 3.0);
		}
		c.DrawRectangle(flag ? SignOn : SignOff, flag ? RedLip : BrownLip, rect, 6.0, 6.0, flag ? RedGlow : default(BoxShadows));
		FormattedText formattedText3 = Glass.Label("O N   A I R", 13.0, flag ? SignInk : SignMuted, "Inter, DejaVu Sans, Arial", bold: true);
		c.DrawText(formattedText3, new Point(rect.Center.X - formattedText3.Width / 2.0, rect.Center.Y - formattedText3.Height / 2.0));
		FormattedText formattedText4 = Glass.Label((State == 2) ? "RECEIVING" : ((State == 1) ? "CONNECTING" : "STANDBY"), 10.0, flag ? Green : Dim, "Inter, DejaVu Sans, Arial", bold: true);
		double num3 = rect.Center.X - formattedText4.Width / 2.0 + 5.0;
		double num4 = rect.Bottom + 13.0;
		c.DrawEllipse(flag ? Green : Dim, null, new Point(num3 - 9.0, num4 + formattedText4.Height / 2.0), 2.5, 2.5);
		c.DrawText(formattedText4, new Point(num3, num4));
	}

	private void DrawLinuxMeter(DrawingContext c, Rect r, bool live)
	{
		c.DrawRectangle(Chrome, ChromeEdge, r, 7.0, 7.0, BlueGlow);
		r = r.Deflate(4.0);
		c.DrawRectangle(live ? MeterOn : MeterOff, BlueLip, r, 4.0, 4.0);
		double cx;
		double cy;
		using (c.PushClip(r))
		{
			cx = r.Center.X;
			cy = r.Bottom - 9.0;
			Point p = Arc(0.0);
			Point p2 = Arc(0.0, -3.0);
			for (int i = 0; i <= 40; i++)
			{
				double fraction = (double)i / 40.0;
				Point point = Arc(fraction);
				Point point2 = Arc(fraction, -3.0);
				if (i > 0)
				{
					c.DrawLine(MeterArc, p, point);
					c.DrawLine(MeterFine, p2, point2);
				}
				double radial = ((i % 10 == 0) ? 8.0 : ((i % 5 == 0) ? 6.0 : 3.5));
				Point p3 = Arc(fraction, radial);
				c.DrawLine((i % 10 == 0) ? MeterArc : MeterFine, point, p3);
				if (i % 10 == 0)
				{
					FormattedText formattedText = Glass.Label((-120 + i * 2).ToString(CultureInfo.InvariantCulture), 10.0, RailDark, "monospace");
					c.DrawText(formattedText, new Point(Math.Clamp(p3.X - formattedText.Width / 2.0, r.Left + 4.0, r.Right - formattedText.Width - 4.0), p3.Y - 12.0));
				}
				p = point;
				p2 = point2;
			}
			Point p4 = Arc(Math.Clamp((shown + 120.0) / 80.0, 0.0, 1.0), -1.0);
			c.DrawLine(PointerShadow, new Point(cx + 1.0, cy + 1.0), new Point(p4.X + 1.0, p4.Y + 1.0));
			c.DrawLine(Pointer, new Point(cx, cy), p4);
			c.DrawEllipse(RailDark, null, new Point(cx, cy), 5.5, 5.5);
			c.DrawEllipse(Hub, null, new Point(cx, cy), 1.5, 1.5);
			c.DrawRectangle(Glare, null, new Rect(r.Left + 1.0, r.Top + 1.0, r.Width - 2.0, 11.0), 3.0, 3.0);
			Glass.Text(c, "R F   S I G N A L", r.Left + 8.0, r.Bottom - 16.0, 10.0, MeterLabel);
			FormattedText formattedText2 = Glass.Label((live && double.IsFinite(indicated)) ? (indicated.ToString("0", CultureInfo.InvariantCulture) + (relative ? " dB REL" : " dBm")) : "—", 10.0, MeterLabel, "monospace");
			c.DrawText(formattedText2, new Point(r.Right - formattedText2.Width - 8.0, r.Bottom - 16.0));
		}
		Point Arc(double num2, double num4 = 0.0)
		{
			double num = (num2 - 0.5) * 1.96;
			double num3 = 1.0 + num4 / r.Height;
			return new Point(cx + Math.Sin(num) * r.Width * 0.48 * num3, cy - Math.Cos(num) * r.Height * 0.59 * num3);
		}
	}
}
