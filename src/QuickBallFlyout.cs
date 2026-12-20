using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class QuickBall
    {
        enum Page { Off, Bar, Menu, Picker }

        // Prefer a side with room for the complete card. In a narrow work
        // area (e.g. a portrait monitor), use the space above or below.
        internal static Rectangle Place(Rectangle anchor,Rectangle work,Size units,float desired,out float scale)
        {
            int left=Math.Max(0,anchor.Left-work.Left),right=Math.Max(0,work.Right-anchor.Right);
            int top=Math.Max(0,anchor.Top-work.Top),bottom=Math.Max(0,work.Bottom-anchor.Bottom);
            // Keep a subpixel reserve before Canvas rounds up to physical pixels.
            float across=Math.Min((Math.Max(left,right)-.01f)/units.Width,(work.Height-.01f)/units.Height);
            float along=Math.Min((Math.Max(top,bottom)-.01f)/units.Height,(work.Width-.01f)/units.Width);
            bool beside=across>=desired || across>=along;
            scale=Math.Max(.1f,Math.Min(desired,beside?across:along));
            var size=new Size((int)Math.Ceiling(units.Width*scale),(int)Math.Ceiling(units.Height*scale));
            var pos=new Point(anchor.Left+(anchor.Width-size.Width)/2,anchor.Top+(anchor.Height-size.Height)/2);
            if(beside)pos.X=left>=right?anchor.Left-size.Width:anchor.Right;
            else pos.Y=top>=bottom?anchor.Top-size.Height:anchor.Bottom;
            return new Rectangle(Constrain(pos,size,work),size);
        }

        sealed class Flyout : PinGlass
        {
            static readonly int[] menuItems={0,1,2,7,-1};
            static readonly Size[] sizes={Size.Empty,new Size(278,84),new Size(172,222),new Size(392,362)};
            readonly QuickBall ball;
            readonly Timer poll=new Timer{Interval=42};
            readonly Font title=new Font("Microsoft YaHei UI",16,FontStyle.Bold,GraphicsUnit.Pixel);
            readonly Font strong=new Font("Microsoft YaHei UI",13,FontStyle.Bold,GraphicsUnit.Pixel);
            static readonly Color ink=C(0x1b2c3c),muted=C(0x617486),accent=C(0x008466),
                                  mint=C(0xe2f8f1),edge=C(0xdfe6eb),ice=C(0xf3f7fa);
            Page page;
            RectangleF[] hit;
            Point at;
            int hover=-1,down=-1,outside,selected;
            string[] draft;
            bool failed;
            internal Flyout(QuickBall owner):base(null)
            {
                ball=owner;
                Text="德芙截图工具 · 快捷功能";
                poll.Tick+=delegate{CheckPointer();};
            }
            internal void ShowBar(){if(page==Page.Off)Open(Page.Bar);}
            internal void ShowMenu(){Open(Page.Menu);}
            internal void Dismiss()
            {
                if(IsDisposed || Disposing)return;
                page=Page.Off;poll.Stop();draft=null;down=hover=-1;
                if(IsHandleCreated && Capture)Capture=false;
                Hide();
            }
            void Open(Page next)
            {
                if(!ball.Visible || ball.Disposing || IsDisposed || Disposing)return;
                Setup(next,ball.Bounds,Screen.FromRectangle(ball.Bounds).WorkingArea,ball.S);
                Draw();
                poll.Start();
            }
            void Setup(Page next,Rectangle anchor,Rectangle work,float scale)
            {
                page=next;down=hover=-1;outside=0;failed=false;selected=0;
                draft=page==Page.Picker?(string[])ball.shortcuts.Clone():null;
                AccessibleName=page==Page.Picker?"选择悬浮球快捷功能":"悬浮球快捷功能";
                at=Place(anchor,work,sizes[(int)page],scale,out S).Location;
                if(page==Page.Bar){
                    hit=new RectangleF[4];
                    for(int i=0;i<3;i++)hit[i]=Rect(11+i*68,10,66,58);
                    hit[3]=Rect(221,10,46,58);
                }else if(page==Page.Menu){
                    hit=new RectangleF[5];
                    for(int i=0;i<5;i++)hit[i]=Rect(12,11+i*40,148,38);
                }else{
                    hit=new RectangleF[16];
                    for(int i=0;i<3;i++)hit[i]=Rect(23+118*i,76,110,46);
                    for(int i=0;i<9;i++)hit[3+i]=Rect(23+118*(i%3),161+42*(i/3),110,36);
                    hit[12]=Rect(22,303,96,35);hit[13]=Rect(193,303,76,35);
                    hit[14]=Rect(277,303,92,35);hit[15]=Rect(336,14,34,32);
                }
                Cursor=Cursors.Default;
            }
            void CheckPointer()
            {
                if(!ball.Visible || page==Page.Off){Dismiss();return;}
                Point p=Cursor.Position;
                if(Bounds.Contains(p) || ball.Bounds.Contains(p) || Capture){outside=0;return;}
                // Allow travel across the small transparent gap between both
                // windows. Never hook or consume the next click outside.
                int delay=page==Page.Bar?180:page==Page.Menu?1600:15000;
                outside+=poll.Interval;
                if(outside>=delay || Control.MouseButtons!=MouseButtons.None)Dismiss();
            }
            int Hit(Point p)
            {
                if(page!=Page.Off)for(int i=0;i<hit.Length;i++)if(hit[i].Contains(Local(p)))return i;
                return -1;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);outside=0;
                int n=Hit(e.Location);
                if(n==hover)return;
                hover=n;Cursor=n>=0?Cursors.Hand:Cursors.Default;Draw();
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if(hover!=-1){hover=-1;Draw();}
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(e.Button==MouseButtons.Right){Dismiss();return;}
                if(e.Button!=MouseButtons.Left)return;
                hover=down=Hit(e.Location);
                if(down>=0){Capture=true;Draw();}
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if(down>=0 && !Capture){down=-1;Draw();}
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if(e.Button!=MouseButtons.Left || down<0)return;
                int n=down;down=-1;Capture=false;
                if(n==Hit(e.Location))Apply(n);
                else Draw();
            }
            void Apply(int n)
            {
                if(page==Page.Bar || page==Page.Menu){
                    if(n==hit.Length-1)Open(Page.Picker);
                    else ball.Run(page==Page.Bar?ball.shortcuts[n]:keys[menuItems[n]]);
                    return;
                }
                if(page!=Page.Picker)return;
                failed=false;
                if(n<3)selected=n;
                else if(n<12){
                    string id=keys[n-3];
                    int other=Array.IndexOf(draft,id);
                    if(other>=0)draft[other]=draft[selected];
                    draft[selected]=id;
                }else if(n==12)draft=Normalize(null);
                else if(n==14){
                    if(ball.Commit(draft)){Dismiss();return;}
                    failed=true;
                }else{Dismiss();return;}
                Draw();
            }
            void Draw()
            {
                if(page==Page.Off || IsDisposed || Disposing || !ball.Visible)return;
                using(var image=Render())Display(image,at);
            }
            Bitmap Render()
            {
                Size size=sizes[(int)page];
                Bitmap b=Canvas(size.Width,size.Height);
                using(var g=BeginPaint(b)){
                    var body=Rect(6,5,size.Width-12,size.Height-16);
                    Shadow(g,body,15);
                    Pill(g,body,15,Color.White,edge);
                    if(page==Page.Bar)PaintBar(g);
                    else if(page==Page.Menu)PaintMenu(g);
                    else PaintPicker(g);
                }
                return b;
            }
            void Common(Graphics g,int i)
            {
                if(hover==i)Pill(g,hit[i],8,down==i?C(0xc8f0e5):mint,Color.Empty);
            }
            void PaintBar(Graphics g)
            {
                for(int i=0;i<4;i++){
                    Common(g,i);
                    float cx=hit[i].Left+hit[i].Width/2;
                    int key=i==3?-1:Array.IndexOf(keys,ball.shortcuts[i]);
                    IconAt(g,key,cx,27,key<0?muted:accent);
                    TextAt(g,Rect(hit[i].Left,41,hit[i].Width,21),key<0?"自定义":labels[key],LabelFont,
                        i==hover?accent:key<0?muted:ink);
                }
                using(var p=new Pen(edge))g.DrawLine(p,217,20,217,58);
            }
            void PaintMenu(Graphics g)
            {
                for(int i=0;i<hit.Length;i++){
                    Common(g,i);
                    float y=hit[i].Top+19;
                    int key=menuItems[i];
                    IconAt(g,key,33,y,accent);
                    LabelAt(g,54,y-12,100,24,key<0?"自定义快捷功能":labels[key],LabelFont,i==hover?accent:ink);
                }
            }
            void PaintPicker(Graphics g)
            {
                LabelAt(g,23,16,299,28,"悬浮球快捷功能",title,ink);
                LabelAt(g,23,46,347,21,"选择要更换的位置，再从下方选择一个功能。",LabelFont,muted);
                for(int i=0;i<3;i++){
                    RectangleF r=hit[i];
                    bool chosen=i==selected;
                    Pill(g,r,9,chosen?mint:hover==i?ice:Color.White,chosen?accent:edge);
                    Dot(g,chosen?accent:C(0xe9eef2),r.Left+19,r.Top+23,10);
                    TextAt(g,Rect(r.Left+8,r.Top+11,22,23),(i+1).ToString(),NumberFont,chosen?Color.White:muted);
                    TextAt(g,Rect(r.Left+29,r.Top+9,77,28),labels[Array.IndexOf(keys,draft[i])],strong,chosen?accent:ink);
                }
                LabelAt(g,23,131,122,22,"可选功能",strong,ink);
                LabelAt(g,140,131,229,22,failed?"保存失败，请重试":"已选的功能会交换位置",LabelFont,failed?SnapUi.Danger:muted,true);
                for(int j=0;j<9;j++){
                    int i=j+3;
                    var r=hit[i];
                    bool used=Array.IndexOf(draft,keys[j])>=0;
                    bool chosen=draft[selected]==keys[j];
                    Pill(g,r,7,hover==i || chosen?mint:ice,chosen?accent:Color.Empty);
                    Color tint=used || hover==i?accent:ink;
                    IconAt(g,j,r.Left+19,r.Top+18,tint,.8f);
                    TextAt(g,Rect(r.Left+29,r.Top+3,76,30),labels[j],LabelFont,tint);
                }
                using(var p=new Pen(edge))g.DrawLine(p,22,291,369,291);
                Common(g,12);Common(g,15);
                Pill(g,hit[13],7,hover==13?ice:Color.White,edge);
                Pill(g,hit[14],7,down==14?C(0x016854):hover==14?accent:C(0x0ba982),Color.Empty);
                TextAt(g,hit[12],"恢复默认",LabelFont,accent);
                TextAt(g,hit[13],"取消",strong,ink);
                TextAt(g,hit[14],"保存",strong,Color.White);
                XMark(g,353,30,ink);
            }
            static void LabelAt(Graphics g,float x,float y,float w,float h,string s,Font font,Color color,bool right=false)
            {
                using(var b=new SolidBrush(color))
                using(var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,
                    LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                    g.DrawString(s,font,b,Rect(x,y,w,h),fmt);
            }
            static void IconAt(Graphics g,int index,float x,float y,Color color,float scale=1)
            {
                var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
                using(var p=new Pen(color,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                    switch(index<0?"more":keys[index]){
                    case "snap":
                        foreach(int h in new[]{-1,1})foreach(int v in new[]{-1,1})
                            g.DrawLines(p,new[]{new Point(h*4,v*9),new Point(h*9,v*9),new Point(h*9,v*4)});
                        g.DrawEllipse(p,-4,-4,8,8);break;
                    case "delay":
                        g.DrawEllipse(p,-8,-7,16,16);g.DrawLine(p,-3,-10,3,-10);g.DrawLine(p,7,-5,9,-7);
                        g.DrawLine(p,0,1,3,-3);Dot(g,color,0,1,1.4f);break;
                    case "history":
                        g.DrawArc(p,-9,-9,18,18,195,304);
                        g.DrawLines(p,new[]{new Point(-10,-7),new Point(-9,-2),new Point(-4,-3)});
                        g.DrawLines(p,new[]{new Point(0,-5),new Point(0,0),new Point(4,2)});break;
                    case "images":
                        g.DrawRectangle(p,-9,-8,18,16);g.DrawEllipse(p,-5,-5,3,3);
                        g.DrawLines(p,new[]{new Point(-9,6),new Point(-3,0),new Point(0,3),new Point(5,-2),new Point(9,2)});break;
                    case "stickers":
                        g.DrawPolygon(p,new[]{new Point(-8,-8),new Point(8,-8),new Point(8,2),new Point(2,8),new Point(-8,8)});
                        g.DrawLines(p,new[]{new Point(2,8),new Point(2,2),new Point(8,2)});
                        Dot(g,color,-3,-3,1);Dot(g,color,3,-3,1);g.DrawArc(p,-3.5f,-4,7,6,65,97);break;
                    case "pins":
                        g.RotateTransform(42);
                        g.DrawPolygon(p,new[]{new Point(-5,-8),new Point(5,-8),new Point(4,-6),new Point(4,0),
                            new Point(7,3),new Point(-7,3),new Point(-4,0),new Point(-4,-6)});
                        g.DrawLine(p,0,3,0,10);break;
                    case "logs":
                        g.DrawRectangle(p,-7,-9,14,18);g.DrawLine(p,-3,-4,3,-4);g.DrawLine(p,-3,0,3,0);g.DrawLine(p,-3,4,1,4);break;
                    case "settings":
                        g.DrawEllipse(p,-7,-7,14,14);g.DrawEllipse(p,-2.5f,-2.5f,5,5);
                        for(int n=0;n<8;n++){g.DrawLine(p,7,0,9,0);g.RotateTransform(45);}
                        break;
                    case "help":
                        g.DrawEllipse(p,-9,-9,18,18);
                        g.DrawArc(p,-2.6f,-5,5.2f,5,195,255);g.DrawLine(p,0,0,0,1.3f);Dot(g,color,0,5,1);break;
                    default:
                        for(int n=-1;n<=1;n++)Dot(g,color,n*6,0,1.8f);
                        break;
                    }
                }
                g.Restore(state);
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing){poll.Dispose();title.Dispose();strong.Dispose();}
                base.Dispose(disposing);
            }
        }
    }
}
