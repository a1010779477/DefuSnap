using System;
using System.IO;

namespace DefuSnap
{
    // Capture geometry, workbook coordinates and the current sweep are never
    // preferences. Each session starts with a fresh reference and empty queue.
    internal sealed class LongPreferences
    {
        internal int Speed, Method=ScrollBridge.Automatic, Vertical, Horizontal=1;
        internal bool Pace=true,Large,Excel=true;
        internal static readonly string[] Speeds={"最快","较快","标准","慢速"};
        static readonly int[] intervals={0,140,275,510};
        internal int WaitAfterMatch(bool sheet, bool automatic)
        {
            // Even the fastest setting waits for an unchanged screen sample.
            // Excel has already passed two view checks when a frame commits.
            return Math.Max(sheet?0:32,automatic?intervals[Speed]:0);
        }
        internal static LongPreferences Load(string file)
        {
            var result=new LongPreferences();
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>512)return result;
                foreach(string line in File.ReadAllLines(file)){
                    string[] pair=line.Split('=');
                    int n;
                    if(pair.Length!=2 || !int.TryParse(pair[1],out n))continue;
                    switch(pair[0]){
                        case "speed":if(n>=0 && n<Speeds.Length)result.Speed=n;break;
                        case "method":if(n>=0 && n<=ScrollBridge.Automatic)result.Method=n;break;
                        case "vertical":if(n==0 || n==2)result.Vertical=n;break;
                        case "horizontal":if(n==1 || n==3)result.Horizontal=n;break;
                        case "pace":if(n==0 || n==1)result.Pace=n==1;break;
                        case "large":if(n==0 || n==1)result.Large=n==1;break;
                        case "excel":if(n==0 || n==1)result.Excel=n==1;break;
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return result;
        }
        internal bool Save(string file)
        {
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(temp,new[]{"speed="+Speed,"method="+Method,"vertical="+Vertical,
                    "horizontal="+Horizontal,"pace="+(Pace?1:0),"large="+(Large?1:0),"excel="+(Excel?1:0)});
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                return true;
            }catch(IOException){}catch(UnauthorizedAccessException){}
            finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
            return false;
        }
    }
}
