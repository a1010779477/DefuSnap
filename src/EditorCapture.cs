using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap {
    internal sealed partial class EditorForm {
        WindowTargets targets;
        ScrollPopup popupSnapshot;
        PopupMouseRelay relay;
        List<Rectangle> candidates=new List<Rectangle>();
        Point lastSample=new Point(int.MinValue/2,int.MinValue/2);
        int currentTarget;
        Rectangle candidate,downTarget;
        bool protecting,ratios;
        bool captureGuides=true;
        internal bool CaptureGuides {
            get{return captureGuides;}
            set{
                if(captureGuides==value)return;
                captureGuides=value;
                if(IsHandleCreated)Invalidate();
            }
        }
        Point CapturePoint(Point desktop){
            return new Point(desktop.X-area.Left,desktop.Y-area.Top);
        }
        void SyncCapturePointer(Point desktop){
            if(panoramic || drag!=Drag.None || !selection.IsEmpty)return;
            Point current=CapturePoint(desktop);
            if(mouse==current)return;
            mouse=current;
            if(!monitor.Contains(mouse))PickMonitor(mouse);
            UpdateTarget(true);
        }
        // The full desktop is already in client coordinates, including negative-origin monitors.
        // Draw on the overlay only, never into the source or the export surface.
        void PaintCaptureGuides(Graphics g){
            if(!CaptureGuides || panoramic || consumed || disposing || !whole.Contains(mouse))return;
            bool waiting=selection.IsEmpty && drag==Drag.None;
            if(!waiting && drag!=Drag.New && drag!=Drag.Resize && drag!=Drag.Move &&
                drag!=Drag.Trace && drag!=Drag.Vertex && drag!=Drag.Radius && drag!=Drag.Crop)return;
            var saved=g.Save();
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.None;
            using(var contrast=new Pen(Color.FromArgb(130,8,27,48)))
            using(var line=new Pen(Color.FromArgb(240,76,215,255))){
                g.DrawLine(contrast,0,mouse.Y+1,whole.Right-1,mouse.Y+1);
                g.DrawLine(contrast,mouse.X+1,0,mouse.X+1,whole.Bottom-1);
                g.DrawLine(line,0,mouse.Y,whole.Right-1,mouse.Y);
                g.DrawLine(line,mouse.X,0,mouse.X,whole.Bottom-1);
            }
            g.Restore(saved);
        }
        int ratio;
        static readonly string[] ratioLabels={"自由","1:1","4:3","3:4","16:9","9:16"};
        static readonly int[] rx={1,1,4,3,16,9},ry={1,1,3,4,9,16};
        List<Keys> captureKeys=new List<Keys>();
        static readonly Keys[] defaultCaptureKeys={
            Keys.Escape,Keys.Enter,Keys.Tab,Keys.Shift|Keys.Tab,Keys.Control|Keys.A,Keys.Control|Keys.C,Keys.Control|Keys.S,
            Keys.Control|Keys.Z,Keys.Control|Keys.Y,Keys.O,Keys.I,Keys.R,Keys.E,Keys.A,Keys.L,Keys.D,Keys.T,Keys.P,Keys.M,
            Keys.C,Keys.G,Keys.J,Keys.B,Keys.X
        };
        const int FirstShortcut=13200;
        // Ratios and free-form outlines are mutually exclusive. Keep their
        // selection together. Never save desktop coordinates to preferences.
        void RestoreProfile(){
            int profile=Preference("Capture.Profile",0,ratioLabels.Length-1,1-profiles.Length);
            outline=profile<0?(Outline)(-profile):Outline.Rect;
            ratio=outline==Outline.Circle?1:Math.Max(0,profile);
        }
        internal void PrepareCapture(ScrollPopup popup,string action=null,bool autoDetect=true){
            if(string.IsNullOrEmpty(action) || action=="quick")RestoreProfile();
            // Native menus still need input forwarding during manual selection.
            popupSnapshot=popup;protecting=true;
            candidates.Clear();currentTarget=0;candidate=downTarget=Rectangle.Empty;
            targets=autoDetect?new WindowTargets(area,source,fastPixels,fastStride):null;
            if(targets!=null)UpdateTarget(true);
        }
        protected override bool ShowWithoutActivation {get{return protecting;}}
        // WinForms TopMost activates early during CreateHandle, closing native menus.
        // Apply the native style directly until the user starts editing.
        protected override CreateParams CreateParams{
            get{var cp=base.CreateParams;if(protecting)cp.ExStyle|=0x08000008;return cp;}
        }
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        Timer escapeWatch;
        bool escapeDown,escapeFromWatch;
        bool CaptureAcceptsKeys {
            get{return protecting && Visible && Enabled && IsHandleCreated && IsWindowEnabled(Handle);}
        }
        bool EscapePressed(bool down,bool hotkey){
            if(!down){escapeDown=escapeFromWatch=false;return false;}
            if(hotkey && escapeFromWatch){escapeFromWatch=false;return false;}
            if(!hotkey && escapeDown)return false;
            escapeDown=true;escapeFromWatch=!hotkey;
            return true;
        }
        internal void CaptureEscape(bool down){
            if(!CaptureAcceptsKeys || !EscapePressed(down,false))return;
            var message=new Message();
            ProcessCmdKey(ref message,Keys.Escape);
        }
        void WatchEscape(object sender,EventArgs e){
            if(!Shortcuts.BoundIn(false,ModifierKeys|Keys.Escape))CaptureEscape(Program.EscapeDown);
        }
        void StartCaptureKeys(){
            if(!protecting)return;
            relay=new PopupMouseRelay(this,popupSnapshot,delegate(MouseEventArgs e){
                if(!RelayGesture(e))OnMouseDown(e);
            },delegate(MouseEventArgs e){
                if(e.Location!=mouse)OnMouseMove(e);
            },OnMouseUp,OnMouseWheel,true);
            // Only the tool shortcuts are bound, and only until selection ends.
            captureKeys=ScopedCaptureKeys(defaultCaptureKeys);
            if(GestureWindow!=null)GestureWindow.WatchEditor(this);
            // As with existing editor letters, reserve an assigned tap key
            // until focus transfers, so it cannot type into the window below.
            if(GestureWindow!=null)foreach(var binding in Shortcuts.All)if(!binding.Pin){
                var value=Shortcuts.Actual(binding.Original);
                var key=value&Keys.KeyCode;
                if(HotGesture.Double(value) && !Shortcuts.IsModifier(key) &&
                    GestureWindow.Delays(this,key) && !captureKeys.Contains(key))captureKeys.Add(key);
            }
            for(int i=0;i<captureKeys.Count;i++){
                Keys k=captureKeys[i];
                if(HotGesture.Special(k))continue;
                bool bound=ScrollBridge.RegisterHotKey(Handle,FirstShortcut+i,KeyWindow.Modifiers(k),(uint)(k&Keys.KeyCode));
                if(!bound && k==Keys.Escape)AppLog.Write("截图 Esc 热键已被占用，启用备用检测");
            }
            // The overlay deliberately leaves focus with the original window.
            // A registered plain Esc can also miss a press while the modifiers
            // of the launch shortcut are still down. Check only this key, only
            // until focus transfers to the editor. One press backs out once.
            escapeWatch=new Timer{Interval=20};
            escapeWatch.Tick+=WatchEscape;escapeWatch.Start();
        }
        void StopCaptureKeys(){
            if(!protecting)return;
            protecting=false;
            if(GestureWindow!=null)GestureWindow.StopWatching(this);
            if(escapeWatch!=null){escapeWatch.Dispose();escapeWatch=null;}
            if(relay!=null){relay.Dispose();relay=null;}
            if(IsHandleCreated)for(int i=0;i<captureKeys.Count;i++)ScrollBridge.UnregisterHotKey(Handle,FirstShortcut+i);
        }
        void EnableEditing(){
            if(!protecting)return;
            StopCaptureKeys();UpdateStyles();TopMost=true;Activate();Focus();
        }
        void PrepareAction(string key){
            if(!(AutoText && key=="ocr") && key!="Long" && key!="ratio" && key!="grip" && key!="cancel" && key!="confirm" && key!="pin" && !key.StartsWith("axis"))
                EnableEditing();
            AppLog.Write("工具 "+key);
        }
        protected override void WndProc(ref Message m){
            if(protecting && m.Msg==0x21){m.Result=(IntPtr)3;return;}
            if(protecting && m.Msg==0x312){
                int i=m.WParam.ToInt32()-FirstShortcut;
                if(i>=0&&i<captureKeys.Count&&CaptureAcceptsKeys){
                    var key=captureKeys[i];
                    if(key==Keys.Escape && !EscapePressed(true,true))return;
                    if(key!=Keys.Escape && GestureWindow!=null && GestureWindow.Delays(this,key))return;
                    if((key&Keys.KeyCode)!=Keys.Tab && key!=Keys.Escape && key!=Keys.Enter &&
                        !(AutoText && key==Shortcuts.Actual(Keys.O)) && key!=(Keys.Control|Keys.A) && key!=(Keys.Control|Keys.C) && !selection.IsEmpty)EnableEditing();
                    ProcessCmdKey(ref m,key);return;
                }
            }
            base.WndProc(ref m);
        }
        void UpdateTarget(bool force){
            if(targets==null||panoramic||drag!=Drag.None||!selection.IsEmpty||NeedsTrace||OverProfiles(mouse))return;
            if(!force && Math.Abs(mouse.X-lastSample.X)<12 && Math.Abs(mouse.Y-lastSample.Y)<12 && candidate.Contains(mouse))return;
            lastSample=mouse;
            // Tab selects a candidate at the current point. Moving to another
            // control must resume hit testing, even inside a full-monitor choice.
            candidates=targets.At(mouse,monitor);
            if(popupSnapshot!=null){
                var rect=popupSnapshot.At(new Point(area.X+mouse.X,area.Y+mouse.Y));
                rect=Rectangle.Intersect(rect,area);
                if(rect.Width>0 && rect.Height>0){
                    rect.Offset(-area.X,-area.Y);
                    candidates.Remove(rect);candidates.Insert(0,rect);
                    currentTarget=0;QueueCandidate(rect,force);return;
                }
            }
            if(candidates.Count==0)return;
            var first=candidates[0];
            var panel=targets.PanelAt(mouse,first);
            if(!panel.IsEmpty && !candidates.Contains(panel)){
                int inner=(panel.Left>first.Left+2?1:0)+(panel.Top>first.Top+2?1:0)+(panel.Right<first.Right-2?1:0)+(panel.Bottom<first.Bottom-2?1:0);
                candidates.Insert(inner>=3 && panel.Width>=110 && panel.Height>=65?0:1,panel);
            }
            currentTarget=0;QueueCandidate(candidates[0],force);
        }
        bool CycleTarget(Keys key){
            if(targets==null||(key&Keys.KeyCode)!=Keys.Tab||!selection.IsEmpty||drag!=Drag.None||candidates.Count<1)return false;
            lastSample=mouse;
            currentTarget=(currentTarget+((key&Keys.Shift)!=0?-1:1)+candidates.Count)%candidates.Count;
            QueueCandidate(candidates[currentTarget],true);Invalidate();return true;
        }
        void PaintCandidate(Graphics g,Rectangle clip){
            if(panoramic)return;
            Rectangle shown=DisplayCandidateBox();
            if(targets!=null && !NeedsTrace && shown.Width>0 && shown.Height>0 && !OverProfiles(mouse)){
                var c=InsideRatio(shown,ratio);
                if(c.Width>0 && c.Height>0){
                    if(fastReady && !IsShaped){
                        DrawFastRect(g,fastSource,Rectangle.Intersect(c,clip));
                        using(var p=new Pen(accent,Math.Max(2,U(2))))g.DrawRectangle(p,c);
                    }else using(var path=OutlineAt(c)){
                        var previous=g.Save();
                        g.SetClip(path,System.Drawing.Drawing2D.CombineMode.Intersect);
                        g.DrawImage(source,c,c,GraphicsUnit.Pixel);g.Restore(previous);
                        using(var p=new Pen(accent,Math.Max(2,U(2))))g.DrawPath(p,path);
                    }
                }
                var visible=Rectangle.Intersect(c,monitor);
                var real=InsideRatio(candidate.IsEmpty?shown:candidate,ratio);
                lastCandBadgeBox=Badge(g,real.Width+" × "+real.Height+(candidates.Count>1?"   ·   "+(currentTarget+1)+"/"+candidates.Count:""),
                    new Point(visible.Left+U(8),visible.Top+U(8)));
            }
            if(clip.IntersectsWith(Expanded(RatioBox(),U(12))) || profileMenu)PaintRatios(g);
        }
        Rectangle RatioBox(){
            int w=U(734),h=U(42);
            int x=monitor.Left+(monitor.Width-w)/2,y=monitor.Bottom-h-U(50);
            if(!selection.IsEmpty){
                x=bar.Left+(bar.Width-w)/2;
                foreach(var b in buttons)if(b.Key=="ratio"){x=b.R.Left+b.R.Width/2-w/2;break;}
                y=bar.Bottom+U(8);if(y+h*2+U(9)>monitor.Bottom-U(6))y=bar.Top-h-U(8);
            }
            return new Rectangle(Bound(x,monitor.Left+U(6),monitor.Right-w-U(6)),Bound(y,monitor.Top+U(4),monitor.Bottom-h-U(4)),w,h);
        }
        Rectangle RatioButton(Rectangle panel,int i){return new Rectangle(panel.Left+U(75+55*i),panel.Top+U(5),U(52),panel.Height-U(10));}
        void PaintRatios(Graphics g){
            Rectangle panel=RatioBox();
            if(!profileMenu && !OverProfiles(mouse)){
                int margin=U(14);
                string key=panel.Width+"|"+panel.Height+"|"+ratio+"|"+(int)outline+"|"+AppTheme.Dark;
                if(ratioCache==null || ratioCacheKey!=key){
                    if(ratioCache!=null)ratioCache.Dispose();
                    ratioCache=new Bitmap(panel.Width+margin*2,panel.Height+margin*2,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    ratioCacheKey=key;
                    using(var cg=Graphics.FromImage(ratioCache)){
                        cg.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        cg.TranslateTransform(-panel.X+margin,-panel.Y+margin);
                        PanelFace(cg,panel);
                        Label(cg,"比例",new Rectangle(panel.Left+U(10),panel.Top,U(58),panel.Height),dim,14,true);
                        for(int i=0;i<ratioLabels.Length;i++){
                            Rectangle r=RatioButton(panel,i);
                            Color text=ChoiceFace(cg,r,i==ratio,0);
                            Label(cg,ratioLabels[i],r,text,14,i==ratio);
                        }
                        DrawProfileOptions(cg,panel);
                    }
                }
                pointerObstacles.Add(panel);
                g.DrawImageUnscaled(ratioCache,panel.X-margin,panel.Y-margin);
                return;
            }
            PanelFace(g,panel);
            Label(g,"比例",new Rectangle(panel.Left+U(10),panel.Top,U(58),panel.Height),dim,14,true);
            for(int i=0;i<ratioLabels.Length;i++){
                Rectangle r=RatioButton(panel,i);
                Color text=ChoiceFace(g,r,i==ratio,r.Contains(mouse)?1:0);
                Label(g,ratioLabels[i],r,text,14,i==ratio);
            }
            DrawProfileOptions(g,panel);
        }
        void ShowRatios(){
            bool open=!ratios;profileMenu=false;Choose(Mode.Select);ratios=open;
            tip=hovered=null;tipTimer.Stop();Invalidate();
        }
        bool RatioPointer(MouseEventArgs e){
            if(panoramic||drag!=Drag.None||input!=null||PickingColor)return false;
            if(trace.Count>0)return false;
            if(e.Button==MouseButtons.Right && !OverTool(mouse) && !(ratios&&OverProfiles(mouse))){
                int corner=CoordinateCorner(mouse);
                if(corner!=0){EditCoordinates(corner);return true;}
            }
            if(e.Button==MouseButtons.Right&&(ratios||profileMenu)){ratios=profileMenu=false;Invalidate();return true;}
            if(e.Button!=MouseButtons.Left)return false;
            var rect=RatioBox();
            if((selection.IsEmpty||ratios)&&OverProfiles(mouse)){
                if(CoordinateButton(rect).Contains(mouse)){EditCoordinates(0);return true;}
                if(RepeatButton(rect).Contains(mouse)){RepeatCapture();return true;}
                if(ProfilePress(rect))return true;
                for(int i=0;i<ratioLabels.Length;i++)if(RatioButton(rect,i).Contains(mouse)){
                    if(!selection.IsEmpty){
                        Rectangle next=InsideRatio(selection,i);
                        if(i>0&&(next.Width<rx[i]||next.Height<ry[i])){BadgeNote("选区太小，请先拉大选区");return true;}
                        if(next!=selection || ratio!=i || IsShaped){RememberSelection();selection=next;}
                    }
                    outline=Outline.Rect;contour=null;pendingShape=null;ratio=i;ratios=profileMenu=false;
                    SavePreference("Capture.Profile",i);
                    AppLog.Write("固定比例 "+ratioLabels[i]);LayoutTools();RefreshHover();Invalidate();break;
                }
                return true;
            }
            if(profileMenu){profileMenu=false;Invalidate();}
            if(ratios){ratios=false;Invalidate();if(!bar.Contains(mouse))return true;}
            if(selection.IsEmpty && targets!=null){UpdateTarget(false);downTarget=candidate;}
            return false;
        }
        internal static Rectangle InsideRatio(Rectangle box,int index){
            if(index==0)return box;
            int x=rx[index],y=ry[index],n=Math.Min(box.Width/x,box.Height/y);
            return new Rectangle(box.X+(box.Width-n*x)/2,box.Y+(box.Height-n*y)/2,n*x,n*y);
        }
        internal static Rectangle ResizeFixed(Rectangle bounds,Rectangle old,int edgeId,Point anchor,Point pointer,int index){
            int x=rx[index],y=ry[index];
            bool hx=(edgeId&3)!=0,hy=(edgeId&12)!=0;
            if(edgeId==0){hx=hy=true;}
            else anchor=new Point((edgeId&1)!=0?old.Right:old.Left,(edgeId&4)!=0?old.Bottom:old.Top);
            int maxX=hx?(pointer.X>=anchor.X?bounds.Right-anchor.X:anchor.X-bounds.Left):bounds.Width;
            int maxY=hy?(pointer.Y>=anchor.Y?bounds.Bottom-anchor.Y:anchor.Y-bounds.Top):bounds.Height;
            double dx=hx?Math.Abs(pointer.X-anchor.X)/(double)x:0,dy=hy?Math.Abs(pointer.Y-anchor.Y)/(double)y:0;
            int count=Math.Min(Math.Min(maxX/x,maxY/y),Math.Max(1,(int)Math.Round(Math.Max(dx,dy))));
            int w=count*x,h=count*y;
            int l=hx?anchor.X-(pointer.X>=anchor.X?0:w):Bound(old.Left+(old.Width-w)/2,bounds.Left,bounds.Right-w);
            int t=hy?anchor.Y-(pointer.Y>=anchor.Y?0:h):Bound(old.Top+(old.Height-h)/2,bounds.Top,bounds.Bottom-h);
            return new Rectangle(l,t,w,h);
        }
        void EnforceRatio(){
            if(ratio==0 || (drag!=Drag.New&&drag!=Drag.Resize))return;
            selection=ResizeFixed(whole,before,drag==Drag.New?0:handle,start,end,ratio);
            if(drag==Drag.New || (handle&3)!=0)end.X=end.X<=(drag==Drag.New?start.X:((handle&1)!=0?before.Right:before.Left))?selection.Left:selection.Right;
            if(drag==Drag.New || (handle&12)!=0)end.Y=end.Y<=(drag==Drag.New?start.Y:((handle&4)!=0?before.Bottom:before.Top))?selection.Top:selection.Bottom;
        }
        string status;
        readonly Timer statusTimer=new Timer{Interval=2200};
        void BadgeNote(string message){
            status=message;statusTimer.Stop();statusTimer.Start();Invalidate();
        }
        void PaintEditorExtras(Graphics g){
            if(ratios&&!selection.IsEmpty&&drag==Drag.None)PaintRatios(g);
            if(!string.IsNullOrEmpty(status)){
                var r=new Rectangle(monitor.Left+(monitor.Width-U(308))/2,monitor.Top+U(64),U(308),U(40));
                pointerObstacles.Add(r);
                FillRound(g,r,U(9),badgeInk);
                Label(g,status,r,Color.White,14,true);
            }
        }
    }
}
