using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class LongForm
    {
        readonly Queue<Bitmap> frames=new Queue<Bitmap>();
        Bitmap previous;
        ExcelViewport sheet;
        SheetView accepted,observed,repairTarget;
        Sweep sweep;
        bool alignRequested,repairing,unavailable;
        int minCol,maxCol,minRow,maxRow,across,down;
        int attempts,ticks,lastDir=-1,repairCount;
        long nextStep,stableSince,missSince,lastMoved;

        void ReleaseCapture(){
            if(engine!=null){engine.Dispose();engine=null;}
            if(previous!=null){previous.Dispose();previous=null;}
            while(frames.Count>0)frames.Dequeue().Dispose();
        }
        void BeginCapture(){
            bridge=new ScrollBridge(rect,Handle,axis);
            sheet=ExcelViewport.TryAttach(rect,Handle);
            if(sheet!=null && !sheet.Read(out accepted)){sheet.Dispose();sheet=null;}
            if(sheet!=null){
                observed=accepted;minCol=maxCol=accepted.Column;minRow=maxRow=accepted.Row;
                across=sheet.Across;down=sheet.Down;
            }
            ScrollBridge.DwmFlush();
            previous=Grab();engine=new Stitcher(previous,axis);
            started=true;
            UpdatePreview();Say(IdleMessage());
        }
        void Halt(){
            automation=attempts=ticks=0;lastDir=-1;sweep=null;
            repairing=false;repairCount=0;missSince=0;
            if(bridge!=null)bridge.ClearQueue();
            Invalidate();
        }
        void Stop(string text){
            bool advance=axis==2 && phase==1 && automation==1;
            Halt();if(advance)CompletePhase();Say(text);
        }
        void Record(Bitmap image,SheetView current){
            if(previous!=null)previous.Dispose();
            previous=image;
            if(current.Valid){
                accepted=current;
                minCol=Math.Min(minCol,current.Column);maxCol=Math.Max(maxCol,current.Column);
                minRow=Math.Min(minRow,current.Row);maxRow=Math.Max(maxRow,current.Row);
            }
            lastMoved=clock.ElapsedMilliseconds;
            if(finishing)finalAt=lastMoved+125;
            attempts=0;missSince=0;
            nextStep=lastMoved+(sheet!=null?30:100);
            UpdatePreview();
            if(automation==2 && sweep!=null && !holes){Stop("已补齐，点完成截图检查长图");return;}
            if(!finishing && automation==0 && !repairing)Say(IdleMessage());
        }
        void Adjust(){
            alignRequested=false;Halt();
            while(frames.Count>0)frames.Dequeue().Dispose();
            bool pace=bridge.Pace;bridge.Pace=false;notice=true;Hotkeys(false);
            Bitmap image=null;
            try{
                SheetView current=new SheetView();
                if(sheet!=null && !sheet.Read(out current)){Say("请返回原来的表格视图");return;}
                image=Grab();
                using(var dlg=new AlignDialog(previous,image,axis,direction)){
                    if(dlg.ShowDialog(this)!=DialogResult.OK || disposed)return;
                    engine.LockBounds=false;
                    if(engine.AddAt(image,dlg.Offset)){Record(image,current);image=null;}
                    else Say("保留已有画面，可继续滚动");
                }
            }finally{
                if(image!=null)image.Dispose();
                notice=false;
                if(!disposed){bridge.Pace=pace;Hotkeys(true);readyAt=clock.ElapsedMilliseconds+150;}
            }
        }
        // If a thumb drag skips entire viewports, retrace just the missing
        // interval in short row/column steps once the user releases the thumb.
        bool PrepareSheet(long now,out SheetView current,out Point delta){
            delta=Point.Empty;
            if(!sheet.Read(out current)){
                if(!unavailable || bridge.Pending>0 || automation!=0 || repairing){
                    Halt();unavailable=true;Say("请回到原表格，保持原缩放");
                }
                return false;
            }
            if(unavailable){unavailable=false;Say(IdleMessage());}
            if(current.Same(accepted)){
                if(!observed.Same(accepted) && !finishing && automation==0 && !repairing)Say(IdleMessage());
                observed=current;
                return false;
            }
            if(!observed.Same(current)){
                observed=current;stableSince=now;return false;
            }
            if(now-stableSince<100)return false;
            delta=current.Since(accepted);
            if((axis==0 && delta.X!=0) || (axis==1 && delta.Y!=0)){
                Halt();Say("另一方向也有移动，可改用全向");return false;
            }
            if(delta.IsEmpty){
                accepted=current;return false;
            }
            bool farX=Math.Abs(delta.X)>.74*rect.Width,farY=Math.Abs(delta.Y)>.74*rect.Height;
            if(!farX && !farY)return true;
            if(Control.MouseButtons==MouseButtons.Left || finishing)return false;
            if((farX && Math.Abs(current.Column-accepted.Column)<=1) ||
               (farY && Math.Abs(current.Row-accepted.Row)<=1)){
                Halt();Say("单格跨度较大，请扩大选区");return false;
            }
            Rectangle span=Rectangle.Union(engine.Bounds,new Rectangle(engine.Position.X+delta.X,engine.Position.Y+delta.Y,rect.Width,rect.Height));
            if(span.Width>60000 || span.Height>60000 || (long)span.Width*span.Height>64000000 ||
               Math.Abs(current.Row-accepted.Row)>down*500 || Math.Abs(current.Column-accepted.Column)>across*500){
                Halt();Say("跨度过大，请缩短范围或分段截");return false;
            }
            if(automation!=0 || repairing){
                if(farX)across=Math.Max(1,Math.Min(across/2,Math.Abs(current.Column-accepted.Column)/2));
                if(farY)down=Math.Max(1,Math.Min(down/2,Math.Abs(current.Row-accepted.Row)/2));
            }
            if(!repairing){repairTarget=current;repairing=true;repairCount=0;bridge.ClearQueue();}
            if(++repairCount>600 || !sheet.Go(accepted)){Halt();Say("请返回上一段表格继续滚动");return false;}
            observed=accepted;attempts=0;nextStep=now+170;
            Say("跨度较大，正在分段补接…");Invalidate();
            return false;
        }
        async void OnTick(object sender,EventArgs e){
            long now=clock.ElapsedMilliseconds;
            if(disposed || notice || pauseMenu || now<readyAt)return;
            if(working){
                // Stay bounded, but keep intermediate frames during a fast
                // scrollbar drag even when the previous comparison is busy.
                if(sheet==null && !finishing && started && frames.Count<2 &&
                   (Control.MouseButtons==MouseButtons.Left || !bridge.Pace)){
                    try{frames.Enqueue(Grab());}catch(ExternalException){}
                }
                return;
            }
            working=true;
            Bitmap image=null;
            try{
                if(!started){BeginCapture();return;}
                if(refreshPreview)UpdatePreview();
                if(alignRequested){Adjust();return;}
                SheetView current=new SheetView();
                Point delta=Point.Empty;
                if(sheet!=null && !PrepareSheet(now,out current,out delta)){
                    if(finishing && now>=finalAt)FinishFrame();
                    else if(!finishing && !unavailable && current.Same(accepted))Advance();
                    return;
                }
                image=frames.Count>0?frames.Dequeue():Grab();
                // The last movement may still be painting when the user clicks
                // 全向自动. Finish it before freezing the mosaic bounds.
                engine.LockBounds=automation==2 && sweep!=null;
                engine.DirectionHint=lastDir;
                engine.ExpectedOffset=sheet!=null?(Point?)delta:null;
                bool good=await Task.Run(delegate{
                    // Excel can report a real scroll across visually identical
                    // cells. A stable, bounded grid offset resolves that case.
                    if(engine.Add(image))return true;
                    return current.Valid && !delta.IsEmpty && engine.AddAt(image,delta);
                });
                if(disposed)return;
                now=clock.ElapsedMilliseconds;
                if(good){Record(image,current);image=null;}
                else if(engine.Status.Contains("上限")){
                    Halt();Say(engine.Status);
                }else if(!engine.Unchanged){
                    if(missSince==0)missSince=now;
                    if(now-missSince>550){
                        if(automation!=0 && bridge.Pending==0)Stop("已暂停，保留上一段");
                        Say("已保留上一段，继续滚动可接图");
                    }
                }else if(missSince!=0){
                    missSince=0;
                    if(!finishing && automation==0)Say(IdleMessage());
                }
                if(finishing){
                    if(now>=finalAt && frames.Count==0)FinishFrame();
                }else if(!notice && !pauseMenu && frames.Count==0){
                    // Rejecting a frame must never swallow the next manual
                    // wheel event, especially the step back into overlap.
                    if(good || engine.Unchanged || bridge.Pending>0 ||
                       (automation!=0 && lastDir<0))Advance();
                }
            }catch(Exception ex){
                if(!disposed){timer.Stop();Close();Program.Error("无法继续长截图。\n"+ex.Message);}
            }finally{
                if(image!=null)image.Dispose();
                working=false;
                if(disposed)ReleaseCapture();
            }
        }

        void BeginSweep(){
            var b=engine.Bounds;
            Point p=engine.Position;
            bool goLeft=p.X-b.Left>=b.Right-rect.Width-p.X;
            bool goUp=p.Y-b.Top>=b.Bottom-rect.Height-p.Y;
            Point goal=new Point(goLeft?b.Left:b.Right-rect.Width,goUp?b.Top:b.Bottom-rect.Height);
            SheetView end=new SheetView();
            if(sheet!=null){end.Column=goLeft?minCol:maxCol;end.Row=goUp?minRow:maxRow;}
            sweep=new Sweep(rect.Size,p,goal,accepted,end);
        }
        int FillDirection(){
            Point? gap=engine.Gap;if(!gap.HasValue)return -1;
            int x=gap.Value.X-engine.Position.X,y=gap.Value.Y-engine.Position.Y;
            // Move one axis at a time so there is always a recognizable overlap.
            if(x>=0 && x<rect.Width){
                if(y<0)return 2;if(y>=rect.Height)return 0;
            }
            if(y>=0 && y<rect.Height){
                if(x<0)return 3;if(x>=rect.Width)return 1;
            }
            if(lastDir==0 && y>=rect.Height)return 0;
            if(lastDir==2 && y<0)return 2;
            if(x<0)return 3;if(x>=rect.Width)return 1;
            return -1;
        }

        int NextDirection(){
            if(repairing){
                if(repairTarget.Row!=accepted.Row)return repairTarget.Row>accepted.Row?0:2;
                if(repairTarget.Column!=accepted.Column)return repairTarget.Column>accepted.Column?1:3;
                repairing=false;repairCount=0;Say(IdleMessage());Invalidate();
            }
            if(bridge.Pending>0){
                if(automation!=0){
                    automation=attempts=ticks=0;sweep=null;Say("已改为手动滚动");Invalidate();
                }
                return bridge.Dequeue();
            }
            if(automation==0)return -1;
            if(automation==1)return direction;
            if(!holes){Stop("区域已完整，可完成截图");return -1;}
            if(sweep==null)BeginSweep();
            int d=sweep.Next(engine.Position,accepted);
            if(d<0)d=FillDirection();
            if(d<0)Stop("请检查预览，可手动继续滚动");
            return d;
        }
        bool MoveGrid(int d){
            var to=accepted;
            bool side=d%2==1;
            int step=automation!=0 || repairing?(side?across:down):(side?1:Math.Min(down,3));
            if(repairing)step=Math.Min(step,Math.Abs(side?repairTarget.Column-to.Column:repairTarget.Row-to.Row));
            else if(automation==2 && sweep!=null)step=sweep.Limit(to,d,step);
            int amount=d<2?step:-step;
            if(side)to.Column=Math.Max(sheet.MinColumn,Math.Min(16384,to.Column+amount));
            else to.Row=Math.Max(sheet.MinRow,Math.Min(1048576,to.Row+amount));
            if(automation==2){
                to.Column=Math.Min(maxCol,Math.Max(minCol,to.Column));
                to.Row=Math.Min(maxRow,Math.Max(minRow,to.Row));
            }
            return !to.SameCell(accepted) && sheet.Go(to);
        }
        void Advance(){
            long now=clock.ElapsedMilliseconds;
            if(now<nextStep || finishing || Control.MouseButtons==MouseButtons.Left || drag)return;
            int d=NextDirection();
            if(d<0){
                if(automation==0 && !repairing && attempts>0 && now>=nextStep && missSince==0){
                    attempts=0;Say(IdleMessage());
                }
                return;
            }
            if(lastDir!=d)attempts=0;
            if(attempts>=2 && (automation!=0 || repairing)){
                if(automation==2 && sheet==null && sweep!=null && attempts==2){
                    sweep.Boundary(d,engine.Position);attempts++;
                    return;
                }
                Stop(d%2==1?"已到边界或未继续横移":"已到边界或页面未继续滚动");return;
            }
            if((automation!=0 && ++ticks>600) || (repairing && ++repairCount>600)){
                Stop("已暂停，检查预览后可继续");return;
            }
            bool moved=sheet!=null?MoveGrid(d):bridge.Step(d%2==1,d<2?1:-1);
            if(!moved){Stop(sheet!=null?"已到边界或表格被遮挡":"窗口被遮挡或不支持滚动");return;}
            lastDir=d;attempts++;nextStep=now+(automation==0 && !repairing?215:355);
            if(repairing)Say("正在补接跳过的表格…");
            else if(automation!=0)Say((automation==2?"正在补齐  ":"自动滚动  ")+arrows[d]+"  ·  再点停止");
            else if(bridge.Pending>0)Say("分步滚动中  ·  剩余 "+bridge.Pending+" 步");
        }
    }
}
