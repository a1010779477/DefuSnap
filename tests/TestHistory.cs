using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;

namespace DefuSnap
{
    // Compile together with src/*.cs using /main:DefuSnap.TestHistory.
    internal static class TestHistory
    {
        static int count;
        static void Check(bool value,string message)
        {
            if(!value)throw new InvalidOperationException(message);
            count++;
        }
        static void Reject(Action action,string reason)
        {
            try{action();}catch(ArgumentException){count++;return;}
            throw new InvalidOperationException(reason);
        }
        static byte[] Bytes()
        {
            using(var b=new Bitmap(14,20))
            using(var buffer=new MemoryStream()){
                b.SetPixel(4,4,Color.Red);
                b.Save(buffer,ImageFormat.Png);return buffer.ToArray();
            }
        }
        static void IoFailure(Action operation,string reason)
        {
            try{operation();}catch(IOException){count++;return;}
            throw new InvalidOperationException(reason);
        }
        static void CheckPaused(HistoryStore store,byte[] bytes)
        {
            Check(store.Add(bytes,0)==null,"Zero skips new history");
            Check(store.AddInteractive(bytes,0,null,delegate{throw new InvalidOperationException("Unexpected limit change");})==null,
                "Zero skips the capacity dialog");
            Check(store.ConfirmTrim(null,0),"Zero never prompts to clear history");
            store.Trim(0);
        }
        static void CheckCapacity(int count)
        {
            using(var h=new HistoryCapacity(count,count)){
                System.Windows.Forms.NumericUpDown limit=null;
                SnapButton apply=null,cleanup=null;
                foreach(System.Windows.Forms.Control c in h.Controls){
                    if(c is System.Windows.Forms.NumericUpDown)limit=(System.Windows.Forms.NumericUpDown)c;
                    if(c.Text=="更改上限并保存")apply=(SnapButton)c;
                    if(c.Text=="清理最早并保存")cleanup=(SnapButton)c;
                }
                Check(limit!=null && limit.Minimum==0 && limit.Maximum==1000 && limit.Enabled,"Capacity range");
                Check(apply!=null && apply.Enabled==(count<1000) && cleanup!=null && cleanup.Enabled,"Raise or clean up");
                limit.Text="0";
                Check(apply.Enabled && !cleanup.Enabled && h.NewLimit==0,"Typed zero pauses at any capacity");
                limit.Value=count;
                Check(!apply.Enabled && cleanup.Enabled,"No implicit trim while changing the limit");
                limit.Value=0;
                Check(h.NewLimit==0 && apply.Enabled && !cleanup.Enabled,"Zero by spinner");
            }
        }
        static void MoveChecks(string root,byte[] bytes)
        {
            string data=Path.Combine(root,"Move-"+Guid.NewGuid().ToString("N"));
            string a=Path.Combine(data,"A"),b=Path.Combine(data,"B");
            var first=new HistoryStore(a);
            var second=new HistoryStore(b);
            first.Configure("","笔记_{序号}",true,false,false);
            string daily=first.Add(bytes,10);
            first.Configure("空组","",false,false,true);
            first.Configure("化学","{组名}_{数字}",true,false,true);
            string f=first.Add(bytes,10);
            string layer=EditArchive.FileFor(f);
            Directory.CreateDirectory(Path.GetDirectoryName(layer));
            File.WriteAllText(layer,"synthetic layer");
            string ownFile=Path.Combine(Path.GetDirectoryName(f),"notes.png");
            File.WriteAllBytes(ownFile,bytes);
            string v1=Path.Combine(a,"DefuSnap_202011012131011234567_0123456789abcdef0123456789abcdef.png");
            File.WriteAllBytes(v1,bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(EditArchive.FileFor(v1)));
            File.WriteAllText(EditArchive.FileFor(v1),"legacy layer");
            second.Configure("化学","{组名}_{数字}",true,false,false);
            string collision=second.Add(bytes,10);
            second.Configure("数学","",true,false,false);
            string existing=second.Add(bytes,10);
            string unrelated=EditArchive.FileFor(Path.Combine(b,"化学","化学_1 (2).png"));
            Directory.CreateDirectory(Path.GetDirectoryName(unrelated));
            File.WriteAllText(unrelated,"untouched");
            Check(first.PrepareMigration(a+@"\.")==null,"Same directory");
            IoFailure(delegate{first.PrepareMigration(Path.Combine(a,"child"));},"Nested destination");
            IoFailure(delegate{first.PrepareMigration(data);},"Nested source");
            Check(!Directory.Exists(Path.Combine(a,"child")),"No writes during preflight");
            var rollback=first.PrepareMigration(b);
            Check(rollback.CombinedCount==5,"Merged retention count");
            string index=Path.Combine(b,".yide-history-v1"),contents=File.ReadAllText(index);
            bool reached=false;
            IoFailure(delegate{rollback.Execute(delegate{reached=true;throw new IOException("options");});},"Failed settings commit");
            Check(reached&&File.ReadAllText(index)==contents&&new HistoryStore(b).List().Length==2,"Restore existing index");
            Check(File.Exists(f)&&File.Exists(layer)&&File.Exists(v1)&&File.Exists(existing),"Original files survive rollback");
            Check(!File.Exists(Path.Combine(b,"化学","化学_1 (3).png"))&&File.ReadAllText(unrelated)=="untouched","Revert only managed output");
            string fresh=Path.Combine(data,"fresh");
            IoFailure(delegate{first.PrepareMigration(fresh).Execute(delegate{throw new IOException("settings");});},"Rollback to empty");
            Check(!Directory.Exists(fresh),"No debris after rollback");
            using(var held=new FileStream(layer,FileMode.Open,FileAccess.Read,FileShare.None)){
                IoFailure(delegate{first.PrepareMigration(b).Execute(delegate{throw new InvalidOperationException("locked layer was ignored");});},"Locked layer");
                Check(File.ReadAllText(index)==contents&&!File.Exists(Path.Combine(b,"化学","化学_1 (3).png")),"Staging failure rollback");
            }
            var moved=first.PrepareMigration(b);
            using(var pin=new PinnedPage(8,f)){
                moved.Execute(delegate{Check(File.Exists(f)&&File.Exists(moved.Moved[f]),"Source retained until settings commit");});
                pin.RemapHistory(moved.Moved);
                using(var picture=pin.Read(Size.Empty))Check(picture.Width==14&&pin.HistoryPath==moved.Moved[f],"Pinned page and history remapped");
            }
            Check(moved.Warning==null&&!File.Exists(f)&&!File.Exists(layer)&&!File.Exists(v1)&&!File.Exists(daily),"Moved images and sidecars");
            Check(File.Exists(ownFile)&&File.Exists(existing)&&File.Exists(collision)&&File.ReadAllText(unrelated)=="untouched","Unrelated files untouched");
            Check(!File.Exists(Path.Combine(a,".yide-history-v1")),"Moved source index");
            Check(Path.GetFileName(moved.Moved[f])=="化学_1 (3).png"&&File.ReadAllText(EditArchive.FileFor(moved.Moved[f]))=="synthetic layer","Preserve paired annotations on collision");
            Check(File.ReadAllText(EditArchive.FileFor(moved.Moved[v1]))=="legacy layer","Legacy editable annotations");
            var loaded=new HistoryStore(b);
            Check(loaded.List().Length==5&&loaded.List()[4]==moved.Moved[v1],"Chronology after merge");
            Check(loaded.Active=="化学"&&loaded.AutoTrim&&loaded.RuleFor("")=="笔记_{序号}"&&loaded.RuleFor("化学")=="{组名}_{数字}","Group preferences");
            Check(loaded.CustomGroups().Length==3&&loaded.RuleFor("数学")==HistoryStore.DefaultRule,"Preserve target-specific rules and empty groups");
            Check(loaded.Next("化学")==2&&loaded.Add(bytes,10).EndsWith("化学_2.png"),"Next serial");
            loaded.Trim(5);
            Check(loaded.List().Length==5&&!File.Exists(moved.Moved[v1])&&!File.Exists(EditArchive.FileFor(moved.Moved[v1])),"Trim across both stores");
            string bad=Path.Combine(data,"bad");
            Directory.CreateDirectory(bad);
            File.WriteAllText(Path.Combine(bad,".yide-history-v1"),"not history");
            bool invalid=false;
            try{loaded.PrepareMigration(bad);}catch(InvalidDataException){invalid=true;}
            Check(invalid&&loaded.List().Length==5,"Corrupt target rejected");
            var changed=(byte[])bytes.Clone();changed[8]^=1;
            File.WriteAllBytes(collision,changed);
            var back=loaded.PrepareMigration(a);
            back.Execute(delegate{});
            Check(back.Warning!=null&&File.Exists(collision)&&!back.Moved.ContainsKey(collision)&&new HistoryStore(a).List().Length==4,"Externally replaced files preserved");
            var standby=new HistoryStore(Path.Combine(data,"standby"));
            var source=new HistoryStore(Path.Combine(data,"new"));
            string note=source.Add(bytes,5);
            var interrupted=source.PrepareMigration(standby.Folder);
            standby.Configure("临时","{序号}",true,false,false);
            IoFailure(delegate{interrupted.Execute(delegate{throw new InvalidOperationException("target changes ignored");});},"Target index changed");
            Check(new HistoryStore(standby.Folder).Active=="临时"&&File.Exists(note),"Target updates and originals retained");
            var locked=source.PrepareMigration(standby.Folder);
            using(var held=new FileStream(note,FileMode.Open,FileAccess.Read,FileShare.Read)){
                locked.Execute(delegate{});
                Check(locked.Warning!=null&&File.Exists(note)&&File.Exists(locked.Moved[note]),"Busy original reported and retained");
            }
            var third=new HistoryStore(Path.Combine(data,"third"));
            string late=third.Add(bytes,2);
            var guarded=third.PrepareMigration(Path.Combine(data,"later"));
            guarded.Execute(delegate{File.WriteAllText(late,"changed after copy");});
            Check(guarded.Warning!=null&&File.ReadAllText(late)=="changed after copy","Changed source retained after commit");
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try{
                string root=AppDomain.CurrentDomain.BaseDirectory;
                string folder=Path.Combine(root,"History-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                var one=new HistoryStore(folder);
                byte[] bytes=Bytes();
                var unused=new HistoryStore(Path.Combine(folder,"unused"));
                CheckPaused(unused,bytes);
                Check(!Directory.Exists(unused.Folder),"Zero does not create a history directory");
                Check(one.List().Length==0,"Empty store");
                string legacy=Path.Combine(folder,"DefuSnap_202111012131011234567_0123456789abcdef0123456789abcdef.png");
                File.WriteAllBytes(legacy,bytes);
                Check(one.List()[0]==legacy&&one.GroupOf(legacy)==HistoryStore.Day(HistoryStore.Date(legacy)),"Legacy name");
                Check(HistoryStore.ExportName(legacy).StartsWith("截图_2021"),"Legacy export");
                string a=one.Add(bytes,1000);
                Check(Path.GetFileName(a)=="截图_"+one.Timestamp(a).ToString("yyyyMMdd")+"_001.png","Default rule");
                Check(Path.GetFileName(Path.GetDirectoryName(a))==one.GroupOf(a),"Day folder");
                Check(one.List()[0]==a,"Chronological order");
                one.Configure("板书","{组名}_{日期}_复习{数字}",true,false,false);
                string b=one.Add(bytes,1000);
                Check(Path.GetFileName(b)=="板书_"+one.Timestamp(b).ToString("yyyyMMdd")+"_复习1.png","Custom name");
                Check(one.GroupOf(b)=="板书"&&Directory.Exists(Path.Combine(folder,"板书")),"Custom group");
                string bound=EditArchive.FileFor(b);
                Directory.CreateDirectory(Path.GetDirectoryName(bound));File.WriteAllBytes(bound,new byte[4]);
                var two=new HistoryStore(folder);
                string index=Path.Combine(folder,".yide-history-v1");
                string original=File.ReadAllText(index);
                using(var locked=new FileStream(index,FileMode.Open,FileAccess.Read,FileShare.None))
                    CheckPaused(two,bytes);
                Check(File.ReadAllText(index)==original && File.Exists(legacy) && File.Exists(a) && File.Exists(b) &&
                    File.ReadAllBytes(bound).Length==4,"Zero skips index access and keeps legacy, grouped and editable records");
                Check(two.Active=="板书"&&two.Next("板书")==2&&two.List().Length==3,"Persistence");
                Check(HistoryStore.Render("{年}-{月}-{日} {时间}_{序号}","A",new DateTime(2026,1,27,12,3,4),2)=="2026-01-27 120304_002","Tokens");
                two.Configure("","展示 {序号}",false,false,true);
                two.Configure("演示","",true,false,true);
                string c=two.Add(bytes,1000);
                Check(Path.GetFileName(c)=="展示 001.png","Global rule");
                Check(two.AutoTrim,"Retention preference");
                two.MakeCurrent();
                Check(HistoryStore.NextSaveName()=="展示 002","Proposed name");
                var export=new List<BatchFile>{new BatchFile{Source=b},new BatchFile{Source=c}};
                string destination=Path.Combine(root,"out-"+Guid.NewGuid().ToString("N"));
                BatchExport.Save(destination,export);
                Check(export[0].Error==null&&File.Exists(export[0].Output)&&Path.GetFileName(export[0].Output)==Path.GetFileName(b),"Group batch names");
                Check(export[1].Error==null&&File.Exists(export[1].Output)&&Path.GetFileName(export[1].Output)==Path.GetFileName(c),"Global batch names");
                BatchExport.Save(destination,export);
                Check(Path.GetFileName(export[1].Output)=="展示 001 (2).png","Export collision");
                string outside=Path.Combine(Path.GetDirectoryName(c),"展示 002.png");
                File.WriteAllBytes(outside,bytes);
                string d=two.Add(bytes,1000);
                Check(Path.GetFileName(d)=="展示 002 (2).png","Avoid existing");
                two.Delete(new[]{outside});
                Check(File.Exists(outside),"Ignore unmanaged files");
                CheckPaused(two,bytes);
                Check(two.AutoTrim && new HistoryStore(folder).List().Length==5 && File.Exists(bound) &&
                    two.Next("演示")==3,"Paused auto-trim preserves all records, edits and numbering");
                foreach(int invalid in new[]{-1,1001}){
                    Reject(delegate{two.Add(bytes,invalid);},"Invalid add limit "+invalid);
                    Reject(delegate{two.AddInteractive(bytes,invalid,null,null);},"Invalid interactive limit "+invalid);
                    Reject(delegate{two.Trim(invalid);},"Invalid trim limit "+invalid);
                    Reject(delegate{two.ConfirmTrim(null,invalid);},"Invalid confirmation limit "+invalid);
                }
                foreach(string invalid in new[]{"..","../Other","CON","2026-05-01","data."}){
                    string s=invalid;
                    Reject(delegate{two.Configure(s,"{组名}",true,false,false);},"Invalid group");
                }
                foreach(string invalid in new[]{"a/b","..","<{序号}>","NUL","{invalid}","a.txt."}){
                    string s=invalid;
                    Reject(delegate{HistoryStore.Render(s,"测试",DateTime.Now,1);},"Invalid rule");
                }
                if(args.Length>0&&args[0]=="ui"){
                    using(var h=new HistoryForm(two,null,true))Check(h.Controls.Count>0,"Manual cleanup UI");
                    using(var h=new HistoryForm(two,delegate(Bitmap image){return true;}))Check(h.Controls.Count>0,"Grouped history UI");
                    using(var h=new HistoryRules(two,true))Check(h.Controls.Count>0,"New group UI");
                    using(var h=new HistoryRules(two,false))Check(h.Controls.Count>0,"Custom rules UI");
                    using(var h=new HistoryRules(two,false,""))Check(h.Controls.Count>0,"Default rules UI");
                    CheckCapacity(50);
                    CheckCapacity(1000);
                }
                two.Trim(2);
                Check(!File.Exists(a)&&!File.Exists(legacy)&&!File.Exists(b)&&File.Exists(c)&&File.Exists(d),"Oldest first across groups");
                Check(!File.Exists(bound)&&!Directory.Exists(Path.GetDirectoryName(b)),"Prune layer and empty folder");
                Check(File.Exists(outside),"Unmanaged file survives cleanup");
                two.Configure("","A_{序号}",true,false,true);
                Check(two.Active=="","Switch back to daily");
                var changed=(byte[])bytes.Clone();changed[10]^=127;File.WriteAllBytes(d,changed);
                two.Delete(new[]{d,c});
                Check(File.Exists(d)&&!File.Exists(c)&&File.Exists(outside),"Replaced file protected");
                two.Configure("演示","",false,true,true);
                Check(two.CustomGroups().Length==1,"Delete empty group");
                string next=two.Add(bytes,1);
                Check(Path.GetFileName(next)=="A_002.png","Monotonic daily serial");
                Check(new HistoryStore(folder).List().Length==1,"Reopen after trim");
                if(Array.IndexOf(args,"stress")>=0){
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    for(int idx=0;idx<1000;idx++)two.Add(bytes,1000);
                    var all=new HistoryStore(folder).List();
                    Check(all.Length==1000&&!File.Exists(next)&&Path.GetFileName(all[0])=="A_1002.png","Full 1000 quota");
                    Console.WriteLine("1000 adds and re-open: {0} ms",timer.ElapsedMilliseconds);
                }
                MoveChecks(root,bytes);
                Console.WriteLine("PASS {0} history checks {1}",count,Environment.Is64BitProcess?"x64":"x86");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
