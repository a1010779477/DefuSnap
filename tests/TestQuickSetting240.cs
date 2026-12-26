using System;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestQuickSetting240
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException("Quick capture settings: "+name);
            checks++;
        }
        static object Field(SettingsForm form,string name){
            return typeof(SettingsForm).GetField(name,Local).GetValue(form);
        }
        internal static int Run(){
            checks=0;
            float previous=SnapUi.TestScale;
            try{
                foreach(float scale in new[]{.85f,1f,1.25f,1.5f,1.75f,2f,2.5f}){
                    SnapUi.TestScale=scale;
                    int writes=0;
                    bool allow=true;
                    using(var form=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,delegate{
                        writes++;return allow?null:"写入失败";
                    },delegate{},delegate{},delegate{},true,0)){
                        var quick=(CheckBox)Field(form,"quickToggle");
                        var screen=((Panel[])Field(form,"pages"))[1];
                        Check(quick.Parent==screen && quick.AccessibleName=="快速截图" && screen.ClientRectangle.Contains(quick.Bounds),
                            "toggle on capture page "+scale);
                        int labels=0;
                        foreach(Control c in screen.Controls){
                            if(!(c is Label) || (c.Text!=quick.AccessibleName && c.Text!=quick.AccessibleDescription))continue;
                            Check(screen.ClientRectangle.Contains(c.Bounds) && !c.Bounds.IntersectsWith(quick.Bounds) &&
                                TextRenderer.MeasureText(c.Text,c.Font).Width<=c.Width,"label fits "+scale);
                            labels++;
                        }
                        Check(labels==2 && quick.AccessibleDescription.Contains("截图快捷键"),"title and shortcut help "+scale);
                        if(scale!=1f)continue;
                        form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false);
                        form.ConfigureAccess(new AccessKeys());
                        Check(!form.QuickCapture,"off on first install");
                        form.ConfigureDisplay(false,true);
                        Check(!form.QuickCapture,"legacy settings default to off");
                        form.ConfigureDisplay(false,true,true);
                        typeof(SettingsForm).GetMethod("OnShown",Local).Invoke(form,new object[]{EventArgs.Empty});
                        Check(writes==0 && quick.Checked && form.QuickCapture,"load saved value without writing");
                        quick.Checked=false;
                        Check(writes==1 && !form.QuickCapture,"disable immediately");
                        allow=false;
                        quick.Checked=true;
                        Check(writes==2 && !quick.Checked && !form.QuickCapture,"failed enable restores off");
                        allow=true;
                        quick.Checked=true;
                        Check(writes==3 && form.QuickCapture,"enable immediately");
                        allow=false;
                        quick.Checked=false;
                        Check(writes==4 && quick.Checked && form.QuickCapture,"failed disable restores on");
                        Check(!form.Guides && form.Night,"other display options unchanged");
                    }
                }
            }finally{SnapUi.TestScale=previous;}
            return checks;
        }
    }
}
