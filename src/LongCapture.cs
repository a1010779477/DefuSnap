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
        ScrollBridge.NativeView nativeView;
        Sweep sweep;
        bool alignRequested,repairing,unavailable,finishAfterRepair;
        string incomplete;
        int blockedDirection=-1;
        long lastPoll, tickStart;
        bool pendingWarning,limited,resumePace,covered,processingQueue,holdCanvas,mapWaiting;
        bool LeftPressed {get{
#if TEST_LAYOUT
            if(testGrab!=null)return false;
#endif
            return Control.MouseButtons==MouseButtons.Left;
        }}
        long traceNext,grabTraceNext;
        int joined,missed;
        Point lastPreview;
        int lastAxis=-1;
        ScrollBridge CreateBridge(){
            return new ScrollBridge(rect,Handle,axis,popupTarget==null?IntPtr.Zero:popupTarget.window){
                Method=preferences.Method,Horizontal=direction%2==1,Pace=preferences.Pace
            };
        }
        void ResumeIfBack(){
            if(!limited)return;
            limited=false;
            if(resumePace && bridge!=null)bridge.Pace=true;
            resumePace=false;incomplete=null;
            if(!finishing)Say(IdleMessage());
        }
        bool PopupAvailable(long now){
            if(popupTarget==null)return true;
            if(popupMissing && now<retryPopupAt)return false;
            bool gone=!popupTarget.Present();
            if(gone && !popupTarget.TryRestore()){
                if(!popupMissing){
                    if(automation==0)Halt();else {attempts=0;wordOffset=0;}
                    if(bridge!=null)bridge.Pace=false;
                    while(frames.Count>0)frames.Dequeue().Dispose();
                    incomplete="原下拉栏已关闭或移位";
                    AppLog.Write("长截图：下拉栏已关闭，暂停接图");
                }
                popupMissing=true;retryPopupAt=now+200;
                Say("请原位重开下拉栏后继续");return false;
            }
            if(popupMissing || gone){
                popupMissing=false;incomplete=null;
                if(bridge!=null)bridge.Dispose();
                bridge=null;
                if(relay!=null)relay.Dispose();
                relay=new PopupMouseRelay(this,popupSnapshot,OnMouseDown,OnMouseMove,OnMouseUp,OnMouseWheel);
                if(started)bridge=CreateBridge();
                nativeView=new ScrollBridge.NativeView();
                readyAt=now+150;Say(started?IdleMessage():"正在准备第一帧…");
                return false;
            }
            return true;
        }
        int minCol,maxCol,minRow,maxRow,across,down;
        int attempts,lastDir=-1,repairCount;
        int wordOffset,fineSteps;
        bool retracing,wordHorizontal;
        bool fillOnly;
        int expansion=-1;
        readonly int?[] limits=new int?[4];
        long retryAt;
        long nextStep,stableSince,missSince,lastMoved;

        void ReleaseCapture(){
            if(axis==2 && engine!=null)AppLog.Runtime("全向结束 · 选区 "+rect.Width+"×"+rect.Height+
                "  接入 "+joined+"  未对齐采样 "+missed+"  最后定位 "+lastPreview.X+","+lastPreview.Y+
                "  画布 "+total.Width+"×"+total.Height);
            if(engine!=null){engine.Dispose();engine=null;}
            if(previous!=null){previous.Dispose();previous=null;}
            if(spare!=null){spare.Dispose();spare=null;}
            while(frames.Count>0)frames.Dequeue().Dispose();
        }
        void BeginCapture(){
            bridge=CreateBridge();
            if(popupTarget==null && preferences.Excel)sheet=ExcelViewport.TryAttach(rect,Handle);
            AppLog.Write("长截图开始 "+names[axis]+" "+rect.Width+"×"+rect.Height+(popupTarget==null?"":" 下拉栏"));
            if(sheet!=null && !sheet.Read(out accepted)){sheet.Dispose();sheet=null;}
            if(sheet!=null){
                observed=accepted;minCol=maxCol=accepted.Column;minRow=maxRow=accepted.Row;
                across=sheet.Across;down=sheet.Down;
            }
            ScrollBridge.DwmFlush();
            if(sheet==null)nativeView=bridge.ReadView();
            long start=clock.ElapsedMilliseconds;
            previous=Grab();
            AppLog.Stage("长截图","首帧采集成功",clock.ElapsedMilliseconds-start,previous.Width,previous.Height);
            engine=new Stitcher(previous,axis);
            started=true;
            UpdatePreview();Say(IdleMessage());
        }
        void Halt(){
            // A Word scroll is synchronous but its pixels arrive on the next
            // frame. A stop or a phase switch must still accept that last step.
            automation=attempts=fineSteps=0;lastDir=-1;sweep=null;
            expansion=-1;fillOnly=false;
            retracing=false;retryAt=0;
            if(repairing && !accepted.SameCell(repairTarget))incomplete="跳过的表格未全部补齐";
            repairing=false;repairCount=0;missSince=0;finishAfterRepair=false;
            if(bridge!=null){bridge.ClearQueue();bridge.ResetEdge();}
            Invalidate();
        }
        void Stop(string text){
            bool advance=axis==2 && phase>=0 && phase<2 && automation==1;
            AppLog.Runtime("长截图 · 自动结束 · "+text);
            Halt();if(advance)CompletePhase();Say(text);
        }
        void Record(Bitmap image,SheetView current,Bitmap ready=null){
            Recycle(previous);
            previous=image;
            ResumeIfBack();
            incomplete=null;blockedDirection=-1;holdCanvas=false;
            if(current.Valid){
                accepted=current;
                minCol=Math.Min(minCol,current.Column);maxCol=Math.Max(maxCol,current.Column);
                minRow=Math.Min(minRow,current.Row);maxRow=Math.Max(maxRow,current.Row);
            }
            lastMoved=clock.ElapsedMilliseconds;
            if(bridge!=null)bridge.ResetEdge();
            if(attempts>0 && lastDir%2==1 && engine.Position.X!=lastPreview.X)bridge.Matched();
            if(axis==2){
                joined++;
                var p=engine.Position;
                int moving=p.X==lastPreview.X?0:p.Y==lastPreview.Y?1:2;
                // Sample geometry only. Turns and large jumps are more useful
                // for diagnosis than the average render time of a thumbnail.
                if(moving!=lastAxis || lastMoved>=traceNext ||
                   Math.Abs(p.X-lastPreview.X)>rect.Width/2 || Math.Abs(p.Y-lastPreview.Y)>rect.Height/2){
                    AppLog.Runtime("全向预览 · 浮窗 "+Left+","+Top+"  定位 "+p.X+","+p.Y+
                        "  画布 "+engine.Size.Width+"×"+engine.Size.Height+"  缺口 "+(engine.HasHoles?"有":"无"));
                    traceNext=lastMoved+2000;
                }
                lastAxis=moving;
            }
            lastPreview=engine.Position;
            if(finishing)finalAt=lastMoved+125;
            attempts=wordOffset=0;missSince=retryAt=0;retracing=false;
            nextStep=lastMoved+preferences.WaitAfterMatch(sheet!=null,automation!=0 || repairing);
            UpdatePreview(ready);
            if(repairing && accepted.SameCell(repairTarget) && finishAfterRepair){
                repairing=false;finishAfterRepair=false;Finish();return;
            }
            if(automation==2 && !holes && fillOnly){Stop("已补齐，点完成截图检查长图");return;}
            if(!finishing && automation==0 && !repairing)Say(IdleMessage());
        }
        void LimitReached(string reason,Size requested){
            bool first=incomplete!=reason;
            Halt();wordOffset=0;limited=true;
            // Stop swallowing wheel input while the view is outside the
            // accepted canvas. Otherwise Halt clears even reverse wheel steps.
            if(bridge!=null && bridge.Pace){resumePace=true;bridge.Pace=false;}
            if(!finishing)readyAt=clock.ElapsedMilliseconds+145;
            while(frames.Count>0)frames.Dequeue().Dispose();
            if(first)AppLog.Write("长截图 · "+reason+"，已有 "+engine.Size.Width+"×"+engine.Size.Height+
                                  "，请求 "+requested.Width+"×"+requested.Height);
            incomplete=reason;Say(reason);
        }
        void Adjust(Bitmap candidate=null,Point? estimate=null){
            alignRequested=false;Halt();wordOffset=0;
            while(frames.Count>0)frames.Dequeue().Dispose();
            bool pace=bridge.Pace;bridge.Pace=false;notice=true;Hotkeys(false);
            Bitmap image=candidate;
            try{
                SheetView current=new SheetView();
                if(sheet!=null && !sheet.Read(out current)){Say("请返回原来的表格视图");return;}
                if(image==null)image=Grab();
                using(var dlg=new AlignDialog(previous,image,axis,direction,estimate)){
                    if(dlg.ShowDialog(this)!=DialogResult.OK || disposed){
                        if(!disposed && estimate.HasValue)Say("未补接，请回到上次位置");
                        return;
                    }
                    engine.LockBounds=false;
                    if(engine.AddAt(image,dlg.Offset)){
                        nativeView=new ScrollBridge.NativeView();
                        Record(image,current);image=null;
                    }
                    else if(engine.AtLimit)LimitReached(engine.Status,engine.RequestedSize);
                    else Say("保留已有画面，可继续滚动");
                }
            }finally{
                if(image!=null)image.Dispose();
                notice=false;
                if(!disposed){bridge.Pace=pace;Hotkeys(true);readyAt=clock.ElapsedMilliseconds+150;}
            }
        }
        void WaitForGrid(string reason){
            if(automation==0)Halt();
            else{
                bridge.ClearQueue();
                attempts=0;
                readyAt=clock.ElapsedMilliseconds+350;
            }
            incomplete=reason;Say(reason);
        }
        // If a thumb drag skips entire viewports, retrace just the missing
        // interval in short row/column steps once the user releases the thumb.
        bool PrepareSheet(long now,out SheetView current,out Point delta){
            delta=Point.Empty;
            if(!sheet.Read(out current)){
                if(!unavailable || bridge.Pending>0){
                    if(automation==0 && !repairing)Halt();else{bridge.ClearQueue();attempts=0;}
                    unavailable=true;incomplete="原表格不可见或缩放已改变";Say("请回到原表格，保持原缩放");
                }
                return false;
            }
            if(unavailable){unavailable=false;incomplete=null;Say(IdleMessage());}
            if(current.Same(accepted)){
                ResumeIfBack();
                if(!observed.Same(accepted) && !finishing && automation==0 && !repairing)Say(IdleMessage());
                observed=current;
                return false;
            }
            if(!observed.Same(current)){
                observed=current;stableSince=now;return false;
            }
            if(now-stableSince<SheetSettle)return false;
            delta=sheet.Displacement(accepted,current);
            if((axis==0 && delta.X!=0) || (axis==1 && delta.Y!=0)){
                WaitForGrid("另一方向也有移动，请移回原位");return false;
            }
            if(delta.IsEmpty){
                // Never advance the reference cell without a saved frame.
                WaitForGrid("未能定位新行，请回滚或切换画面识别");return false;
            }
            bool farX=Math.Abs(delta.X)>.74*rect.Width,farY=Math.Abs(delta.Y)>.74*rect.Height;
            if(!farX && !farY)return true;
            if(LeftPressed)return false;
            if((farX && Math.Abs(current.Column-accepted.Column)<=1) ||
               (farY && Math.Abs(current.Row-accepted.Row)<=1)){
                WaitForGrid("单格跨度较大，请扩大选区");return false;
            }
            Rectangle span=Rectangle.Union(engine.Bounds,new Rectangle(engine.Position.X+delta.X,engine.Position.Y+delta.Y,rect.Width,rect.Height));
            if(!Stitcher.FitsCanvas(span.Size)){
                LimitReached("已达长图上限，可完成已截部分",span.Size);return false;
            }
            if(Math.Abs(current.Row-accepted.Row)>down*500 || Math.Abs(current.Column-accepted.Column)>across*500){
                WaitForGrid("跨度过大，请缩短范围或分段截");return false;
            }
            if(automation!=0 || repairing){
                if(farX)across=Math.Max(1,Math.Min(across/2,Math.Abs(current.Column-accepted.Column)/2));
                if(farY)down=Math.Max(1,Math.Min(down/2,Math.Abs(current.Row-accepted.Row)/2));
            }
            if(!repairing){
                repairTarget=current;repairing=true;repairCount=0;bridge.ClearQueue();
                AppLog.Write("长截图：Excel 跳跃，分步补接 "+Math.Abs(current.Row-accepted.Row)+" 行 "+Math.Abs(current.Column-accepted.Column)+" 列");
            }
            if(finishing){finishAfterRepair=true;finishing=false;}
            if((automation==0 && ++repairCount>600) || !sheet.Go(accepted)){WaitForGrid("未能补接，请回到上一段表格");return false;}
            observed=accepted;attempts=0;nextStep=now+170;
            Say("跨度较大，正在分段补接…");Invalidate();
            return false;
        }
        int SheetSettle {get{return LeftPressed?85:36;}}
        // Keep the last accepted reference until overlap is restored.
        // A queued burst must not advance again across an unjoined span.
        void RecoverWheel(long now){
            if(bridge.Pending==0 || now<nextStep || LeftPressed)return;
            int d=bridge.Dequeue();
            if(d<0)return;
            bool fine=sheet==null && bridge.WordUnits>0;
            if(d==blockedDirection && !fine){Say("请先反向滚动，找回重叠区域");return;}
            if(bridge.Step(d%2==1,d<2?1:-1,false,fine)){
                // The direction of a correction need not be the direction
                // relative to the last *accepted* frame.
                wordOffset=0;retracing=true;
                lastDir=d;attempts=1;nextStep=clock.ElapsedMilliseconds+190;
                if(fine)bridge.ClearQueue();
            }
        }
        void RetryAlignment(long now){
            if(now<retryAt || LeftPressed || paused || pauseMenu || notice || drag)return;
            if(bridge.Pending>0){RecoverWheel(now);return;}
            if(automation==0)return;
            if(!retracing && attempts>0 && lastDir>=0 && sheet==null && !bridge.TargetCovered()){
                if(bridge.WordAttempted && bridge.UndoWordStep(lastDir<2?1:-1)){
                    wordOffset=bridge.WordMeasured?bridge.WordPixels:0;
                    fineSteps=4;retracing=true;attempts=1;
                    missSince=0;retryAt=nextStep=clock.ElapsedMilliseconds+180;
                    Say("正在缩小步长，重新接图…");return;
                }
                // Revisit the accepted view before trying a smaller step.
                // Do not send a second reversal while waiting for this one.
                if(!bridge.WordAttempted && bridge.Step(lastDir%2==1,lastDir<2?-1:1)){
                    retracing=true;wordOffset=0;fineSteps=4;
                    retryAt=nextStep=clock.ElapsedMilliseconds+400;
                    Say("正在回到上一段，自动重接…");return;
                }
            }
            retryAt=now+350;
            Say("自动重接中，可往回移一点");
        }
        async void OnTick(object sender,EventArgs e){
            long now=clock.ElapsedMilliseconds;
            if(disposed || notice || pauseMenu || now<readyAt)return;
            // A keyboard pan does not wait for the capture queue. Sample it
            // more frequently while moving, return to idle cadence at rest.
            if(axis==2 && timer.Enabled){
                int cadence=automation==0 && sheet==null && !paused && !finishing &&
                    lastMoved>0 && now-lastMoved<260 && !Bounds.IntersectsWith(rect)?16:34;
                if(timer.Interval!=cadence)timer.Interval=cadence;
            }
            if(drag && !LeftPressed){drag=false;Capture=false;}
            if(drag)return;
            if(paused){
                bool hidden=bridge.TargetCovered();
                if(covered!=hidden){covered=hidden;Hotkeys(!covered);}
                if(!refreshPreview)return;
            }
            if(working){
                // The UI can keep responding while the stitching worker stalls.
                if(now-tickStart>=5000 && !pendingWarning && Visible && Enabled && WindowState!=FormWindowState.Minimized){
                    pendingWarning=true;
                    AppLog.Stage("长截图预览","等待后台拼接或生成",now-tickStart,total.Width,total.Height);
                    AppLog.Fault("长截图预览 · 后台处理已超过 5 秒",null);
                }
                // A bounded queue captures intermediate positions while dragging.
                // Leave room for a fresh sample when a wheel step is pending;
                // otherwise slow screens can refill faster than they drain.
                long queuedBytes=(long)rect.Width*rect.Height*4*(frames.Count+1);
                // A large manual pan keeps moving independently of the wheel
                // queue. Avoid blocking the UI with stale speculative copies.
                bool largePan=axis==2 && (long)rect.Width*rect.Height>=1000000;
                if(sheet==null && !finishing && started && !paused && !assistMap && !processingQueue && frames.Count<(largePan?1:2) && queuedBytes<=56*1024*1024 &&
                   (!largePan || (missSince==0 && now-tickStart>=32 && !Bounds.IntersectsWith(rect))) &&
                   bridge.Pending==0 && automation==0 && !repairing &&
                   (LeftPressed || !bridge.Pace || (attempts==0 && now-lastMoved<250)) &&
                   !bridge.TargetCovered() &&
                   (popupTarget==null || popupTarget.Present())){
                    try{frames.Enqueue(Grab());}
                    catch(OutOfMemoryException){
                        // This is only a speculative queue. Free it and let
                        // the normal capture path keep the committed image.
                        while(frames.Count>0)frames.Dequeue().Dispose();
                    }
                    catch(ExternalException ex){
                        if(now>=grabIssueNext){
                            grabIssueNext=now+10000;
                            AppLog.Fault("长截图 · 缓冲帧采集失败",ex);
                        }
                    }
                }
                return;
            }
            tickStart=now;pendingWarning=false;working=true;
            Bitmap image=null,ready=null;
            try{
                // The last complete canvas is already available. Do not
                // allocate yet another full screen just to confirm a limit.
                if(finishing && limited){await FinishFrame();return;}
                if(paused && refreshPreview){
                    refreshPreview=false;
                    var size=PreviewSize();
                    ready=await Task.Run(()=>BuildPreview(size));
                    if(!disposed){PreviewReady(ready);ready=null;}
                    return;
                }
                if(!PopupAvailable(now)){
                    if(finishing && now>=finalAt)await FinishFrame();
                    return;
                }
                if(!started){BeginCapture();return;}
                // Another screenshot app may cover the target with a frozen
                // desktop. Do not join that overlay or scroll the app behind it.
                if(bridge.TargetCovered()){
                    if(!covered){
                        covered=true;Hotkeys(false);
                        if(automation==0)Halt();else {bridge.ClearQueue();wordOffset=0;}
                        while(frames.Count>0)frames.Dequeue().Dispose();
                        Say("选区被遮挡，请回到原窗口");
                    }
                    if(finishing && now>=finalAt)await FinishFrame();
                    return;
                }
                if(covered){covered=false;Hotkeys(true);readyAt=now+110;Say(IdleMessage());return;}
                if(refreshPreview){
                    refreshPreview=false;
                    var px=PreviewSize();
                    ready=await Task.Run(()=>BuildPreview(px));
                    if(disposed)return;
                    PreviewReady(ready);ready=null;
                }
                if(alignRequested){Adjust();return;}
                Point estimate=Point.Empty;
                bool watchMap=assistMap && automation==0 && !finishing && !limited && sheet==null;
                if(bridge.MapDrag!=watchMap)bridge.MapDrag=watchMap;
                if(watchMap && bridge.WaitForMap(out estimate)){
                    mapWaiting=true;Say("拖动定位中，停稳后松手");return;
                }
                if(mapWaiting){mapWaiting=false;Say(IdleMessage());}
                SheetView current=new SheetView();
                Point delta=Point.Empty;
                if(sheet!=null){
                    // Avoid hammering Excel's UI thread via COM while idle.
                    if(!finishing && now-lastPoll<70 && bridge.Pending==0 && automation==0 && !repairing)return;
                    lastPoll=now;
                    if(!PrepareSheet(now,out current,out delta)){
                        // A changed, unsettled view is not a completed last frame.
                        if(finishing && now>=finalAt && (unavailable || current.Same(accepted) ||
                           (incomplete!=null && now-stableSince>=SheetSettle)))await FinishFrame();
                        else if(!finishing && !unavailable && current.Same(accepted))Advance();
                        return;
                    }
                }
                bool queued=processingQueue=frames.Count>0;
                bool useNative=!queued && sheet==null && !LeftPressed;
                var currentView=useNative?bridge.ReadView():new ScrollBridge.NativeView();
                long grabStart=clock.ElapsedMilliseconds;
                image=queued?frames.Dequeue():Grab();
                long grabTime=clock.ElapsedMilliseconds-grabStart;
                if(!queued && grabTime>=100 && now>=grabTraceNext){
                    AppLog.Stage("长截图",Bounds.IntersectsWith(rect)?"预览重叠采集较慢":"采集较慢",grabTime,rect.Width,rect.Height);
                    grabTraceNext=now+2500;
                }
                if(useNative && !bridge.ReadView().Since(currentView).IsEmpty)currentView=new ScrollBridge.NativeView();
                var nativeDelta=currentView.Since(nativeView);
                if(popupTarget!=null && !popupTarget.Present())return;
                if(sheet!=null){
                    // A scrollbar drag can move the grid between the COM sample
                    // and the screen copy. Do not pin these pixels to stale rows.
                    SheetView check;
                    if(!sheet.Read(out check) || !current.Same(check)){stableSince=now;return;}
                }
                engine.LockBounds=holdCanvas || (automation==2 && (fillOnly || sweep!=null));
                engine.DirectionHint=LeftPressed || (retracing && wordOffset==0)?-1:
                    attempts>0?lastDir:holdCanvas?blockedDirection:-1;
                engine.ExpectedOffset=sheet!=null?(Point?)delta:null;
                engine.NativeHint=nativeDelta;
                engine.WordPixels=useNative?wordOffset:0;
                engine.WordHorizontal=wordHorizontal;
                var previewSize=PreviewSize();
                bool good=await Task.Run(delegate{
                    long begin=clock.ElapsedMilliseconds;
                    bool ok=engine.Add(image);
                    if(!ok && !engine.AtLimit && current.Valid && !delta.IsEmpty)ok=engine.AddAt(image,delta);
                    long elapsed=clock.ElapsedMilliseconds-begin;
                    if((ok || elapsed>=150) && clock.ElapsedMilliseconds>=stitchNext){
                        AppLog.Stage("长截图",ok?"拼接成功":"拼接等待",elapsed,engine.Size.Width,engine.Size.Height);
                        stitchNext=clock.ElapsedMilliseconds+5000;
                    }
                    if(ok)ready=BuildPreview(previewSize);
                    return ok;
                });
                if(disposed)return;
                now=clock.ElapsedMilliseconds;
                if(good){nativeView=currentView; Record(image,current,ready);image=null;ready=null;}
                else if(engine.AtLimit){
                    LimitReached(engine.Status,engine.RequestedSize);
                }else if(!estimate.IsEmpty && assistMap && !finishing && automation==0 &&
                         !pauseMenu && !notice && !bridge.TargetCovered()){
                    // The mouse displacement is a suggestion, not proof of
                    // a scroll. Never append featureless water without consent.
                    Bitmap sample=image;image=null;
                    Adjust(sample,estimate);
                }else if(!engine.Unchanged || !nativeDelta.IsEmpty || wordOffset!=0){
                    missed++;
                    if(missSince==0)missSince=now;
                    if(axis==2 && !finishing && automation==0 && incomplete==null && now-missSince>=95)
                        Say("请暂停移动，正在对齐");
                    if((!queued && now-missSince>=(wordOffset!=0?280:automation!=0?550:450)) || (finishing && now>=finalAt && !queued)){
                        if(incomplete==null){
                            holdCanvas=engine.LockBounds;
                            blockedDirection=attempts>0?lastDir:-1;
                            if(bridge.WordUnits==0)bridge.ClearQueue();
                            AppLog.Stage("长截图","未接入 · "+engine.Status,now-missSince,rect.Width,rect.Height);
                        }
                        incomplete="当前画面未与上一段可靠重叠";
                        if(automation==0){
                            bool canAssist=axis==2 && sheet==null && popupTarget==null && bridge.Hooked;
                            Say(!canAssist?"未接入，请回滚一点或手动微调":
                                assistMap?"未接入，请回移后用左键短拖":"未接入，回移或点方向选地图辅助");
                        }
                        if(!finishing && frames.Count==0)RetryAlignment(now);
                    }
                }else if(missSince!=0 || limited || holdCanvas || incomplete=="当前画面未与上一段可靠重叠"){
                    ResumeIfBack();
                    if(retracing){attempts=0;retracing=false;retryAt=0;nextStep=now+120;}
                    missSince=0;blockedDirection=-1;holdCanvas=false;
                    if(incomplete=="当前画面未与上一段可靠重叠")incomplete=null;
                    if(!finishing && automation==0)Say(IdleMessage());
                }
                if(finishing){
                    if(!queued && now>=finalAt && frames.Count==0)await FinishFrame();
                }else if(!notice && !pauseMenu && !paused && frames.Count==0 && !queued){
                    if((good && sheet!=null) || (!good && engine.Unchanged && wordOffset==0 && nativeDelta.IsEmpty && !engine.AtLimit))Advance();
                }
            }catch(Exception ex){
#if TEST_LAYOUT
                if(testGrab!=null)throw;
#endif
                if(!disposed){
                    AppLog.Fault("长截图 · 采集或拼接处理",ex);
                    if(started && engine!=null && ex is OutOfMemoryException){
                        LimitReached("可用内存不足，可完成已截部分",engine.Size);
                        readyAt=clock.ElapsedMilliseconds+800;
                    }else{timer.Stop();Close();Program.Error("无法继续长截图。\n"+ex.Message);}
                }
            }finally{
                Recycle(image);
                if(ready!=null)ready.Dispose();
                if(!disposed && pendingWarning)AppLog.Stage("长截图预览","后台任务已返回",clock.ElapsedMilliseconds-tickStart,total.Width,total.Height);
                working=processingQueue=false;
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

        int Edge(int d){
            var bounds=engine.Bounds;
            return d==0?bounds.Bottom-rect.Height:d==1?bounds.Right-rect.Width:d==2?bounds.Top:bounds.Left;
        }
        // A complete rectangle is not necessarily the edge of the document.
        // Extend one axis at a time, then sweep any new strips. The separate
        // confirmation on Finish only fills gaps inside the requested area.
        int FullDirection(){
            if(expansion>=0)return expansion;
            if(!holes){
                sweep=null;
                if(!fillOnly){
                    int y=preferences.Vertical,x=preferences.Horizontal;
                    if(limits[y]!=Edge(y))return expansion=y;
                    if(limits[x]!=Edge(x))return expansion=x;
                }
                Stop(fillOnly?"区域已完整，可完成截图":"已到边界并补齐，可完成截图");
                return -1;
            }
            if(sweep==null)BeginSweep();
            int d=sweep.Next(engine.Position,accepted);
            if(d<0)d=FillDirection();
            if(d<0){
                // The remaining gap can be smaller than a single wheel
                // step. Re-approach it from a different strip.
                sweep=null;fineSteps=4;
                nextStep=clock.ElapsedMilliseconds+320;
                Say("正在小步补接剩余区域…");
            }
            return d;
        }
        int NextDirection(){
            if(repairing){
                if(repairTarget.Row!=accepted.Row)return repairTarget.Row>accepted.Row?0:2;
                if(repairTarget.Column!=accepted.Column)return repairTarget.Column>accepted.Column?1:3;
                repairing=false;repairCount=0;Say(IdleMessage());Invalidate();
            }
            if(bridge.Pending>0)return bridge.Dequeue();
            if(automation==0)return -1;
            if(automation==1)return direction;
            return FullDirection();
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
            if(automation==2 && sweep!=null){
                to.Column=Math.Min(maxCol,Math.Max(minCol,to.Column));
                to.Row=Math.Min(maxRow,Math.Max(minRow,to.Row));
            }
            if(to.SameCell(accepted))return false;
            return sheet.Go(to);
        }
        void Reached(int d){
            int at=d%2==0?engine.Position.Y:engine.Position.X;
            if(at==Edge(d))limits[d]=at;
            AppLog.Runtime("长截图 · 到达边界 "+arrows[d]+"  定位 "+engine.Position.X+","+engine.Position.Y);
            if(automation==2 && !repairing){
                attempts=wordOffset=0;lastDir=-1;
                if(sweep!=null)sweep.Boundary(d,engine.Position);
                expansion=-1;
                nextStep=clock.ElapsedMilliseconds+60;
                Say(holes?"已到边界，正在换向补齐":"正在检查另一方向…");
                return;
            }
            Stop(axis==2 && phase==0?"已到边界，可点横向自动":
                 axis==2 && phase==1?"已到边界，可点全向自动":"已到滚动边界");
        }
        bool ConfirmedEnd(int d){
            // Reaching the last row/column can be clamped before the last
            // cell is at the top left. Check the actual pane after Go.
            if(sheet!=null)return attempts>=3;
            if(bridge.WordAttempted)return bridge.WordAtBoundary(d%2==1,d<2?1:-1);
            bool? end=bridge.ReadView().AtEnd(d);
            if(end.HasValue)return end.Value;
            return bridge.AccessibleEdge(d);
        }
        void Advance(){
            long now=clock.ElapsedMilliseconds;
            if(now<nextStep || finishing || LeftPressed || drag)return;
            // A native control may accept a posted WM_MOUSEHWHEEL without
            // actually scrolling. Try its horizontal scrollbar once (or the
            // converse) even for a single manual wheel detent.
            if(sheet==null && attempts==1 && lastDir%2==1 && bridge.CanRetry && bridge.Pending==0){
                if(bridge.Step(true,lastDir==1?1:-1,true)){attempts++;nextStep=now+355;return;}
            }
            int d=NextDirection();
            if(d<0){
                if(automation==0 && !repairing && attempts>0 && now>=nextStep && missSince==0){
                    attempts=0;Say(lastDir%2==1?"无横移，请换方式或拖横滚动条":IdleMessage());
                }
                return;
            }
            if(lastDir!=d)attempts=0;
            // Identical pixels alone cannot prove an edge on blank paper,
            // water or an unloaded web page. Ask the target for evidence.
            if(attempts>=2 && automation!=0 && !repairing && ConfirmedEnd(d)){
                Reached(d);return;
            }
            if(repairing && automation==0 && ++repairCount>600){
                Stop("已暂停，检查预览后可继续");return;
            }
            bool moved=sheet!=null?MoveGrid(d):bridge.Step(d%2==1,d<2?1:-1,attempts==1 && d%2==1,fineSteps>0);
            if(!moved){
                if(automation!=0){
                    if(sheet!=null && !repairing && (d==0 && accepted.Row==1048576 || d==1 && accepted.Column==16384 ||
                       d==2 && accepted.Row==sheet.MinRow || d==3 && accepted.Column==sheet.MinColumn)){
                        Reached(d);return;
                    }
                    nextStep=clock.ElapsedMilliseconds+500;
                    Say(bridge.LastFailure??"等待原窗口恢复滚动…");return;
                }
                Stop(sheet!=null?"已到边界或表格被遮挡":bridge.LastFailure??"窗口被遮挡或不支持滚动");return;
            }
            if(fineSteps>0)fineSteps--;
            wordHorizontal=d%2==1;
            Point measured=sheet==null?bridge.WordDelta:Point.Empty;
            wordOffset=wordHorizontal?measured.X:measured.Y;
            lastDir=d;attempts++;nextStep=clock.ElapsedMilliseconds+(automation==0 && !repairing?280:425);
            if(repairing)Say("正在补接跳过的表格…");
            else if(automation!=0 && attempts>=3 && wordOffset==0){
                Say("等待页面移动，正在重试…");
                nextStep=clock.ElapsedMilliseconds+700;
            }
            else if(automation!=0)Say((automation==2 && expansion<0?"正在补齐  ":"自动滚动  ")+arrows[d]+"  ·  再点停止");
            else if(bridge.Pending>0)Say("分步滚动中  ·  剩余 "+bridge.Pending+" 步");
        }
    }
}
