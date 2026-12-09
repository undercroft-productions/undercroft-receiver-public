partial class ConsoleWindow {
 // Managed navigation, with no native tab strip or tab scroll buttons.
 sealed class NavigationDeck : Panel {
  readonly TableLayoutPanel nav=new(){Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=new Padding(12,6,12,0)};
  readonly Panel body=new(){Dock=DockStyle.Fill,Margin=Padding.Empty};
  readonly Label heading=new(){Text="03  /  STATION LIBRARY",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=HeaderCaps,ForeColor=Active,Margin=new Padding(16,0,0,0)};
  readonly List<Panel> pages=new();
  readonly List<ConsoleButton> buttons=new();
  int selected=-1;
  public NavigationDeck(){
   Dock=DockStyle.Fill;BackColor=PanelInk;
   var frame=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty,BackColor=PanelInk};
   frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
   frame.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
   frame.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
   frame.RowStyles.Add(new RowStyle(SizeType.Percent,100));
   frame.Controls.Add(heading,0,0);frame.Controls.Add(nav,0,1);frame.Controls.Add(body,0,2);
   for(int i=0;i<4;i++)nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
   Controls.Add(frame);
  }
  public Panel? SelectedTab=>selected>=0&&selected<pages.Count?pages[selected]:null;
  [System.ComponentModel.DesignerSerializationVisibilityAttribute(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public int SelectedIndex{
   get=>selected;
   set{
    if(value==selected||value<0||value>=pages.Count)return;
    if(selected>=0){pages[selected].Visible=false;buttons[selected].Selected=false;}
    selected=value;pages[value].Visible=true;pages[value].BringToFront();buttons[value].Selected=true;
   }
  }
  public void AddPages(params Panel[] items){
   for(int i=0;i<items.Length;i++){
    int number=i;var page=items[i];
    var b=new ConsoleButton{Text=page.Text,Dock=DockStyle.Fill,Margin=new Padding(2,0,2,3),Font=BoldUi,ForeColor=Dim,AccessibleName=page.Text};
    b.Click+=(_,_)=>SelectedIndex=number;
    nav.Controls.Add(b,i,0);buttons.Add(b);
    page.Visible=false;body.Controls.Add(page);pages.Add(page);
   }
   SelectedIndex=0;
  }
 }
}
