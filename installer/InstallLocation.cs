using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class InstallLocation : Form
{
    internal const string Product="一得截图工具"+SetupChannel.Label;
    internal const string MainMutex=@"Local\DefuSnap"+SetupChannel.Suffix+".Main.12CADBB3";
    const string RunKey="DefuSnap"+SetupChannel.Suffix;
    static string ArchSuffix{get{return Environment.Is64BitProcess?"":"-x86";}}
    static string FolderName{get{return RunKey+ArchSuffix;}}
    internal static string Default{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",FolderName);}}
    static string Key{get{return @"Software\DefuSnap\Installer"+SetupChannel.Suffix+ArchSuffix;}}
    static string Registered(string key)
    {
        using(var item=Registry.CurrentUser.OpenSubKey(key)){
            string path=item==null?null:item.GetValue("InstallPath") as string;
            return String.IsNullOrEmpty(path)?null:Path.GetFullPath(path).TrimEnd('\\');
        }
    }
    internal static string Existing{get{return Registered(Key);}}
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}

    internal static string ValidateDirectory(string value)
    {
        string raw=(value??"").Trim();
        if(raw.Length<4||raw[1]!=':'||raw[2]!='\\'||raw.IndexOfAny(new[]{'"','*','?','<','>','|','\n','\r','/'})>=0)
            throw new ArgumentException(@"请输入本地完整路径，例如 D:\应用\一得截图工具。");
        string folder=Path.GetFullPath(raw).TrimEnd('\\');
        if(folder.Length<4 || folder.Length>150 || folder.IndexOf(':',2)>=0)
            throw new ArgumentException("请选择一个不超过 150 个字符的独立文件夹。");
        if(new DriveInfo(Path.GetPathRoot(folder)).DriveType!=DriveType.Fixed)
            throw new ArgumentException("请选择本机固定磁盘中的文件夹。");
        foreach(string branch in new[]{"","Preview140","Preview210","Preview230","Preview250","Preview260","Preview270","Preview280"}){
            foreach(string suffix in new[]{"","-x86"}){
                string other=@"Software\DefuSnap\Installer"+branch+suffix;
                if(!Same(other,Key)&&Same(Registered(other),folder))
                    throw new IOException("该位置已安装其他版本，请为此版本选择独立文件夹。");
            }
        }
        if(File.Exists(Path.Combine(folder,"DefuSnap.portable")) ||
           (!Same(folder,Existing)&&File.Exists(Path.Combine(folder,"DefuSnap.exe"))))
            throw new IOException("此处已有同名程序，请为当前版本选择独立文件夹。");
        var parent=new DirectoryInfo(folder);
        bool probed=false;
        for(;parent!=null;parent=parent.Parent){
            if(File.Exists(parent.FullName))throw new IOException("路径中已有同名文件，请更换文件夹。");
            if(!parent.Exists)continue;
            if((parent.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new IOException("请使用实际目录，不要选择符号链接或重定向目录。");
            if(!probed){
                string probe=Path.Combine(parent.FullName,".yidesnap-"+Guid.NewGuid().ToString("N")+".tmp");
                using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
                probed=true;
            }
        }
        if(!probed)throw new IOException("无法访问该磁盘，请选择其他位置。");
        return folder;
    }

    // Preserve the exact previously registered startup command when upgrading
    // to a different directory. Don't change third-party or custom commands.
    internal static void FollowMove(string before,string after)
    {
        if(String.IsNullOrEmpty(before)||Same(before,after))return;
        try{
            if(!Same(Existing,after)||!File.Exists(Path.Combine(after,"DefuSnap.exe")))return;
            using(var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
                if(run==null)return;
                string cmd=run.GetValue(RunKey,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if(Same(cmd,"\""+Path.Combine(before,"DefuSnap.exe")+"\" --tray"))
                    run.SetValue(RunKey,"\""+Path.Combine(after,"DefuSnap.exe")+"\" --tray",RegistryValueKind.String);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
    }

    readonly TextBox field;
    readonly Label feedback;
    readonly Font headline,body,caption;
    readonly float scale;
    readonly Icon logo;
    readonly Color ink=Color.FromArgb(16,23,36),primaryBlue=Color.FromArgb(6,106,217),dim=Color.FromArgb(91,104,123);
    internal string Selected { get;private set; }
    Rectangle Rect(int x,int y,int w,int h){return new Rectangle((int)(scale*x),(int)(scale*y),(int)(scale*w),(int)(scale*h));}
    Label Caption(string text,Font font,Color color,int x,int y,int w,int h)
    {
        var label=new Label{Bounds=Rect(x,y,w,h),Font=font,Text=text,UseMnemonic=false,ForeColor=color,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft};
        Controls.Add(label);return label;
    }
    Button ActionButton(string text,int x,int y,int w,bool primary,Action click)
    {
        var button=new Button{Bounds=Rect(x,y,w,38),Text=text,Font=body,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
            BackColor=primary?primaryBlue:Color.White,ForeColor=primary?Color.White:ink};
        button.FlatAppearance.BorderSize=primary?0:1;button.FlatAppearance.BorderColor=Color.FromArgb(215,224,237);
        button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(0,90,186):Color.FromArgb(238,245,255);
        button.FlatAppearance.MouseDownBackColor=primary?Color.FromArgb(0,76,160):Color.FromArgb(220,236,255);
        button.Click+=delegate{click();};Controls.Add(button);return button;
    }
    internal InstallLocation(string path,string version,string platform,bool upgrade)
    {
        AutoScaleMode=AutoScaleMode.None;
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        using(var g=Graphics.FromHwnd(IntPtr.Zero))
            scale=Math.Max(.75f,Math.Min(g.DpiX/96f,Math.Min((work.Width-24)/566f,(work.Height-54)/350f)));
        headline=new Font("Microsoft YaHei UI",21*scale,FontStyle.Bold,GraphicsUnit.Pixel);
        body=new Font("Microsoft YaHei UI",14*scale,GraphicsUnit.Pixel);
        caption=new Font("Microsoft YaHei UI",13*scale,GraphicsUnit.Pixel);
        logo=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon=logo;Text=Product+" · 安装程序";ClientSize=Rect(0,0,566,350).Size;
        BackColor=Color.White;MaximizeBox=MinimizeBox=false;FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterScreen;
        Controls.Add(new PictureBox{Image=DefuSnap.Brand.DrawIcon(128),SizeMode=PictureBoxSizeMode.Zoom,Bounds=Rect(23,28,46,46)});
        Caption(Product,headline,ink,86,15,458,40);
        Caption("Windows "+platform+"    ·    "+version+"    ·    仅为当前用户安装",caption,dim,87,54,455,27);
        Caption("安装位置",body,ink,25,106,267,28);
        field=new TextBox{Font=body,ForeColor=ink,Text=path,Bounds=Rect(26,145,409,31),AccessibleName="安装文件夹"};
        Controls.Add(field);
        ActionButton("浏览…",447,139,92,false,Browse);
        Caption("首次使用时，截图将保存在安装位置下的「历史截图」文件夹。",caption,dim,25,187,518,28);
        Caption("已有的历史目录和自定义保存位置会保留。可在设置中更改。",caption,dim,25,214,518,26);
        feedback=Caption("",caption,Color.FromArgb(186,55,55),25,243,517,39);
        field.TextChanged+=delegate{feedback.Text="";};
        ActionButton("恢复默认",26,290,104,false,delegate{field.Text=Default;});
        CancelButton=ActionButton("取消",310,290,96,false,delegate{DialogResult=DialogResult.Cancel;});
        AcceptButton=ActionButton(upgrade?"更新安装":"立即安装",417,290,122,true,Confirm);
    }
    void Browse()
    {
        using(var d=new FolderBrowserDialog{Description="选择安装文件夹。安装路径可在返回后继续编辑。",ShowNewFolderButton=true}){
            string initial=field.Text;
            if(!Directory.Exists(initial))initial=Path.GetDirectoryName(Default);
            d.SelectedPath=initial;
            if(d.ShowDialog(this)==DialogResult.OK){
                field.Text=Path.GetPathRoot(d.SelectedPath)==d.SelectedPath?Path.Combine(d.SelectedPath,FolderName):d.SelectedPath;
                field.SelectionStart=field.TextLength;field.ScrollToCaret();
            }
        }
    }
    void Confirm()
    {
        try{Selected=ValidateDirectory(field.Text);DialogResult=DialogResult.OK;}
        catch(UnauthorizedAccessException){feedback.Text="当前账户没有写入权限，请更换文件夹。";}
        catch(Exception ex){feedback.Text=ex.Message;}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)foreach(Control c in Controls){var picture=c as PictureBox;if(picture!=null&&picture.Image!=null){picture.Image.Dispose();picture.Image=null;}}
        base.Dispose(disposing);
        if(disposing){if(logo!=null)logo.Dispose();headline.Dispose();body.Dispose();caption.Dispose();}
    }
}
