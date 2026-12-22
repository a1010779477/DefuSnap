using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class HistoryForm
    {
        HistoryRules rules;
        Form disabledForCapture;
        bool suspended;
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        internal event Action<string,string> Renamed;
        internal void ShowFront(){
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Form window=(Form)rules??this;
            foreach(Form owned in window.OwnedForms)if(owned.Visible && owned.Modal){window=owned;break;}
            if(window.WindowState==FormWindowState.Minimized)window.WindowState=FormWindowState.Normal;
            window.TopMost=true;
            if(!window.Visible)window.Show();
            window.BringToFront();window.Activate();
        }
        internal void SuspendForCapture(bool suspend){
            if(suspended==suspend)return;
            suspended=suspend;
            if(rules!=null)rules.TopMost=!suspend;
            TopMost=!suspend;
            // A nested WinForms dialog may have disabled its owner at the HWND
            // level only. Never re-enable an owner on behalf of that dialog.
            if(suspend){
                Form target=(Form)rules??this;
                if(target.Enabled && (!target.IsHandleCreated || IsWindowEnabled(target.Handle))){
                    disabledForCapture=target;
                    target.Enabled=false;
                }
            }else if(disabledForCapture!=null){
                var target=disabledForCapture;
                disabledForCapture=null;
                if(!target.IsDisposed)target.Enabled=true;
            }
        }
        internal void RefreshStore(HistoryStore current,bool allowPins){
            store=current;PinsEnabled=allowPins;
            if(rules!=null)rules.SetStore(store);
            Reload(0);
        }
        void OpenRules(bool create,string group){
            if(rules!=null){ShowFront();return;}
            var child=new HistoryRules(store,create,group){TopMost=TopMost,StartPosition=FormStartPosition.CenterScreen};
            child.FormClosed+=delegate{
                rules=null;
                if(!Disposing && !IsDisposed){
                    Enabled=true;
                    if(child.DialogResult==DialogResult.OK)Reload(0);
                }
            };
            try{child.Show(this);rules=child;Enabled=false;}
            catch{child.Dispose();throw;}
        }
        void RenameSelected(){
            if(managing || Selected==null)return;
            string from=Selected.File;
            using(var prompt=new HistoryRename(store,from)){
                if(prompt.ShowDialog(this)!=DialogResult.OK || prompt.Result==from)return;
                string to=prompt.Result;
                if(list.Checked.Remove(from)){
                    list.Checked.Add(to);
                    int index=list.Order.IndexOf(from);
                    if(index>=0)list.Order[index]=to;
                }
                if(Renamed!=null)Renamed(from,to);
                Reload(list.Index);
                int next=list.Items.FindIndex(r=>r.File==to);
                if(next>=0)list.SelectIndex(next);
            }
        }
    }

    internal sealed class HistoryRename : Form
    {
        readonly SnapUi u=new SnapUi(432,192);
        internal string Result {get;private set;}
        internal HistoryRename(HistoryStore store,string file){
            Text="重命名历史截图";
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            BackColor=Color.White;
            ClientSize=u.R(0,0,432,192).Size;
            Controls.Add(new Label{Text="图片名称",Bounds=u.R(21,15,390,28),Font=u.Strong,ForeColor=SnapUi.Ink});
            var name=new TextBox{Font=u.Normal,Text=HistoryStore.ExportName(file),MaxLength=150,
                AccessibleName="图片名称，不含扩展名",Bounds=u.R(25,56,373,30),BorderStyle=BorderStyle.FixedSingle};
            Controls.Add(name);
            u.FrameInput(name,u.R(20,49,390,36));
            Controls.Add(new Label{Text="保留 "+Path.GetExtension(file)+" 格式和可编辑标注，分组命名规则不变。",
                Bounds=u.R(21,94,390,27),Font=u.Small,ForeColor=SnapUi.Muted});
            CancelButton=u.Button(this,"取消","","normal",u.R(194,132,98,39),delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=u.Button(this,"保存","check","primary",u.R(302,132,108,39),delegate{
                try{Result=store.Rename(file,name.Text.Trim());DialogResult=DialogResult.OK;}
                catch(Exception ex){
                    MessageBox.Show(this,ex.Message,"未能改名",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    name.Focus();name.SelectAll();
                }
            });
            Shown+=delegate{name.Focus();name.SelectAll();};
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }
}
