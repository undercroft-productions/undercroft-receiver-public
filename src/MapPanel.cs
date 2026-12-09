using System.Drawing.Drawing2D;

partial class ConsoleWindow {
 async Task ShowMap(){
  if(visibleReceivers.All(x=>!x.Lat.HasValue)){lookupStatus.Text="No mapped receivers match this search.";return;}
  using var form=new Form{Text="Undercroft · receiver map",Size=new Size(930,595),MinimumSize=new Size(580,410),BackColor=Ink,ForeColor=Paper,Font=Font,StartPosition=FormStartPosition.CenterParent};
  var selection=new Label{Dock=DockStyle.Bottom,Height=33,ForeColor=Brass,Text="Click a receiver. Double-click to listen.",Padding=new Padding(12,7,0,0)};
  var map=new ReceiverMap(visibleReceivers){Dock=DockStyle.Fill};
  map.Selection+=entry=>selection.Text=entry.Name+"   ·   "+entry.Protocol;
  ReceiverEntry? target=null;map.Open+=entry=>{target=entry;form.DialogResult=DialogResult.OK;};
  form.Controls.Add(map);form.Controls.Add(selection);
  if(form.ShowDialog(this)!=DialogResult.OK||target is null)return;
  if(target.Protocol=="WebSDR"){
   if(Discovery.Validate(target.Address,out var u))
    try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.ToString()){UseShellExecute=true});}catch(Exception ex){PaintState(ex.Message);}
  }else await ListenAt(target);
 }
}

sealed class ReceiverMap : Control{
 readonly List<ReceiverEntry> entries;
 readonly List<(PointF Point,ReceiverEntry Receiver)> points=new();
 ReceiverEntry? selected;
 readonly List<RectangleF> windows=new(){new(-180,-85,360,170)};
 readonly ToolTip tip=new(){InitialDelay=100};
 public event Action<ReceiverEntry>? Selection,Open;
 public ReceiverMap(IEnumerable<ReceiverEntry> input){
  entries=input.Where(x=>x.Lat.HasValue&&x.Lon.HasValue).ToList();DoubleBuffered=true;Cursor=Cursors.Cross;
  BackColor=Color.FromArgb(21,26,26); ForeColor=ConsoleWindow.Paper;
  AccessibleName="Geographic receiver plot. Click a point, double click to listen. Mouse wheel zooms.";
 }
 RectangleF View=>windows[^1];
 PointF Coord(double lon,double lat){
  var v=View;return new PointF((float)((lon-v.Left)/v.Width*Width),(float)((v.Bottom-lat)/v.Height*Height));
 }
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
  var v=View;int step=v.Width>200?30:v.Width>95?15:v.Width>45?10:5;
  using var grid=new Pen(Color.FromArgb(56,62,57));using var copy=new SolidBrush(ConsoleWindow.Dim);
  for(int i=-180;i<=180;i+=step){
   if(i<v.Left||i>=v.Right)continue;
   float x=Coord(i,0).X;g.DrawLine(grid,x,0,x,Height);g.DrawString(i.ToString(),Font,copy,x+2,8);
  }
  for(int i=-90;i<=90;i+=step){
   if(i<=v.Top||i>=v.Bottom)continue;
   float y=Coord(0,i).Y;g.DrawLine(grid,0,y,Width,y);g.DrawString(i.ToString(),Font,copy,8,y+2);
  }
  points.Clear();
  using var kiwi=new SolidBrush(Color.FromArgb(231,180,92));
  using var web=new SolidBrush(Color.FromArgb(103,192,176));
  using var classic=new SolidBrush(Color.FromArgb(170,158,180));
  foreach(var entry in entries){
   var xy=Coord(entry.Lon!.Value,entry.Lat!.Value);
   if(xy.X<0||xy.X>Width||xy.Y<0||xy.Y>Height)continue;
   points.Add((xy,entry));g.FillEllipse(entry.Protocol switch{"KiwiSDR"=>kiwi,"OpenWebRX"=>web,_=>classic},xy.X-2.5f,xy.Y-2.5f,5,5);
  }
  if(selected?.Lon is double lon&&selected.Lat is double lat){
   var xy=Coord(lon,lat);using var pen=new Pen(ConsoleWindow.Paper,1.5f);
   g.DrawEllipse(pen,xy.X-7,xy.Y-7,14,14);
  }
  using var legend=new SolidBrush(BackColor);g.FillRectangle(legend,14,Height-40,383,29);
  g.DrawString("● KiwiSDR",Font,kiwi,20,Height-34);g.DrawString("● OpenWebRX",Font,web,111,Height-34);
  g.DrawString("● Classic WebSDR",Font,classic,234,Height-34);
 }
 ReceiverEntry? At(Point p)=>points.Select(x=>(x.Receiver,D:Math.Pow(x.Point.X-p.X,2)+Math.Pow(x.Point.Y-p.Y,2))).Where(x=>x.D<144).OrderBy(x=>x.D).Select(x=>x.Receiver).FirstOrDefault();
 protected override void OnMouseDown(MouseEventArgs e){
  base.OnMouseDown(e);Focus();
  if(e.Button==MouseButtons.Right){if(windows.Count>1)windows.RemoveAt(windows.Count-1);Invalidate();return;}
  var rx=At(e.Location);if(rx is null)return;selected=rx;Selection?.Invoke(rx);Invalidate();
  if(e.Clicks>=2)Open?.Invoke(rx);
 }
 protected override void OnMouseWheel(MouseEventArgs e){
  base.OnMouseWheel(e);if(e.Delta<0){if(windows.Count>1)windows.RemoveAt(windows.Count-1);Invalidate();return;}
  if(windows.Count>=7)return;
  var v=View;float rw=v.Width*.60f,rh=v.Height*.60f;
  float x=v.Left+e.X/(float)Math.Max(1,Width)*v.Width,y=v.Bottom-e.Y/(float)Math.Max(1,Height)*v.Height;
  windows.Add(new RectangleF(Math.Clamp(x-rw/2,-180,180-rw),Math.Clamp(y-rh/2,-85,85-rh),rw,rh));Invalidate();
 }
 protected override void Dispose(bool disposing){if(disposing)tip.Dispose();base.Dispose(disposing);}
}
