using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    // A history item is immutable. Retain a read-only handle, allowing history
    // pruning to remove the file name without invalidating the pinned picture.
    internal sealed class PinnedPage : IDisposable
    {
        internal readonly int Id;
        string originalPath;
        // Only a new, unedited text card may offer the original clipboard text.
        // Keep it separate from the image, its metadata, and the history store.
        string plainText;
        internal string PlainText { get { lock(sync) return source!=null && stamps.Count==0 ? plainText : null; } }
        internal void RemapHistory(IDictionary<string,string> moved){
            string next;
            if(originalPath!=null && moved.TryGetValue(originalPath,out next))originalPath=next;
        }
        internal string HistoryPath { get { return HasStamps ? null : originalPath; } }
        internal bool OnTop=true;
        // Pins placed directly on the desktop have no rack card. Pins opened
        // via the clip keep their linked thumbnail, as in earlier versions.
        internal bool DesktopOnly;
        readonly List<PinStamp> stamps = new List<PinStamp>();
        internal bool HasStamps { get { lock(sync) return stamps.Count!=0; } }
        internal Rectangle? LastBounds;
        internal readonly Size Size;
        readonly object sync = new object();
        Stream source;
        Bitmap thumbnail;
        bool queued;
        static Task queue;
        static readonly object queueLock = new object();
        internal volatile bool Ready;
        internal Bitmap Thumbnail { get { return Ready ? thumbnail : null; } }

        public PinnedPage(int id, string path)
        {
            Id = id; originalPath=path;
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try {
                using (var image = Image.FromStream(source, false, false)) Size = image.Size;
            }
            catch { source.Dispose(); throw; }
        }
        public PinnedPage(int id, Bitmap bitmap, string historyPath=null,string plainText=null)
        {
            Id = id; originalPath=historyPath;
            if(string.IsNullOrEmpty(historyPath) && !string.IsNullOrWhiteSpace(plainText))this.plainText=plainText;
            Size = bitmap.Size;
            source = new MemoryStream();
            try {
                bitmap.Save(source, ImageFormat.Png);
                thumbnail = Resize(bitmap, new Size(336, 228));
                Ready = true;
            }
            catch { source.Dispose(); throw; }
        }
        internal PinnedPage(int id, PinnedPage other)
        {
            // Snapshot compressed bytes, not a full decoded long screenshot.
            // The copy can outlive the original and owns no history pathname.
            lock(other.sync){
                if(other.source==null)throw new ObjectDisposedException("钉图");
                Id=id; Size=other.Size; OnTop=other.OnTop; plainText=other.PlainText;
                LastBounds=other.LastBounds;
                foreach(var s in other.stamps)
                    stamps.Add(new PinStamp{Kind=s.Kind,Text=s.Text,Area=s.Area,Size=s.Size,Color=s.Color});
                source=new MemoryStream(checked((int)other.source.Length));
                try { other.source.Position=0; other.source.CopyTo(source); }
                catch {source.Dispose();throw;}
            }
        }
        public void RequestThumbnail()
        {
            if (Ready || queued) return;
            queued = true;
            // Keep one decoder active even for a batch of large screenshots.
            lock (queueLock) {
                if (queue == null || queue.IsCompleted)
                    queue = Task.Factory.StartNew(LoadThumb, System.Threading.CancellationToken.None,
                        TaskCreationOptions.None, TaskScheduler.Default);
                else queue = queue.ContinueWith(delegate(Task ignored){ LoadThumb(); }, TaskScheduler.Default);
            }
        }
        void LoadThumb()
        {
            lock (sync) {
                if (source == null) return;
                try {
                    long from=PreviewTrace.Now;
                    thumbnail = Read(new Size(336, 228));
                    AppLog.Stage("钉图缩略图","生成成功",PreviewTrace.Now-from,thumbnail.Width,thumbnail.Height);
                }
                catch(Exception ex) { AppLog.Fault("钉图缩略图 · 生成",ex);thumbnail = null; }
                Ready = true;
            }
        }
        public static Size Fit(Size image, Size max)
        {
            double scale = Math.Min(max.Width / (double)image.Width, max.Height / (double)image.Height);
            return new Size(Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
        }
        static Bitmap Resize(Image image, Size max)
        {
            var size = max.IsEmpty || (image.Width <= max.Width && image.Height <= max.Height)
                ? image.Size : Fit(image.Size, max);
            var result = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            try {
                using (var g = Graphics.FromImage(result))
                using (var attr = new ImageAttributes()) {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = size == image.Size ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image, new Rectangle(Point.Empty, size), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attr);
                }
                return result;
            } catch { result.Dispose(); throw; }
        }
        // Keep the source untouched, including the file in history. Redraw
        // lightweight annotations at the requested resolution for every consumer.
        internal void Stamp(PinStamp stamp,bool replaceLast=false)
        {
            lock(sync){
                if(source==null)return;
                if(stamp!=null && replaceLast && stamps.Count!=0)stamps[stamps.Count-1]=stamp;
                else if(stamp!=null)stamps.Add(stamp);
                else if(stamps.Count!=0)stamps.RemoveAt(stamps.Count-1);
                else return;
                plainText=null; // Undo must never reinstate a hidden text payload.
                if(thumbnail!=null){thumbnail.Dispose();thumbnail=null;}
                if(Ready)queued=false;
                Ready=false;
            }
        }
        void PaintStamps(Bitmap bitmap,Rectangle area,bool skipLast=false)
        {
            if(stamps.Count==0)return;
            using(var g=Graphics.FromImage(bitmap)){
                g.ScaleTransform(bitmap.Width/(float)area.Width,bitmap.Height/(float)area.Height);
                g.TranslateTransform(-area.Left,-area.Top);
                for(int i=0;i<stamps.Count-(skipLast?1:0);i++)stamps[i].Draw(g);
            }
        }
        internal Bitmap ReadArea(Rectangle area)
        {
            lock(sync){
                if(source==null)throw new ObjectDisposedException("钉图");
                area.Intersect(new Rectangle(Point.Empty,Size));
                if(area.Width<=0 || area.Height<=0)throw new ArgumentOutOfRangeException("area");
                source.Position=0;
                var result=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppPArgb);
                try {
                    using(var original=Image.FromStream(source,false,false))
                    using(var g=Graphics.FromImage(result)){
                        g.Clear(Color.White);
                        g.DrawImage(original,new Rectangle(Point.Empty,area.Size),area,GraphicsUnit.Pixel);
                    }
                    PaintStamps(result,area);
                    return result;
                } catch {result.Dispose();throw;}
            }
        }
        public Bitmap Read(Size max,bool skipLast=false)
        {
            lock (sync) {
                if (source == null) throw new ObjectDisposedException("钉图");
                source.Position = 0;
                using (var image = Image.FromStream(source, false, false)){
                    var result=Resize(image,max);
                    try{PaintStamps(result,new Rectangle(Point.Empty,Size),skipLast);return result;}
                    catch {result.Dispose();throw;}
                }
            }
        }
        public void Dispose()
        {
            lock (sync) {
                plainText=null;
                if (source != null) { source.Dispose(); source = null; }
                if (thumbnail != null) { thumbnail.Dispose(); thumbnail = null; }
            }
        }
    }

    // Some drop targets request pixels (Word), others require a real file
    // (chat apps). Keep the path valid briefly for asynchronous importers.
    internal sealed class PinDrops : IDisposable
    {
        readonly string folder = Path.Combine(Path.GetTempPath(), "DefuSnapPins-" + Guid.NewGuid().ToString("N"));
        readonly Dictionary<string, DateTime> paths = new Dictionary<string, DateTime>();
        readonly Timer timer = new Timer { Interval = 30000 };
        public PinDrops() { timer.Tick += delegate { Clean(false); }; }

        public void Prepare(Bitmap bitmap, Action<DataObject> consume)
        {
            Program.WithImageData(bitmap, null, delegate(DataObject data) {
                var png = (MemoryStream)data.GetData("PNG", false);
                string path = Path.Combine(folder, "DefuSnap-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                try {
                    Directory.CreateDirectory(folder);
                    using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) {
                        paths.Add(path, DateTime.UtcNow.AddMinutes(10));
                        timer.Start();
                        png.WriteTo(f);
                    }
                    data.SetData(DataFormats.FileDrop, true, new string[]{path});
                }
                catch (IOException) { /* The target can still use bitmap or PNG. */ }
                catch (UnauthorizedAccessException) { }
                using (var effect = new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)))
                using (var dib = Dib(data.GetImage())) {
                    data.SetData("Preferred DropEffect", false, effect);
                    if (dib != null) data.SetData(DataFormats.Dib, false, dib);
                    consume(data);
                }
            });
        }
        static MemoryStream Dib(Image image)
        {
            // Some older Office drop targets ask directly for CF_DIB. A BMP
            // without its 14-byte file header is a packed device-independent bitmap.
            if (image == null || (long)image.Width * image.Height > 12000000) return null;
            using (var raw = new MemoryStream()) {
                image.Save(raw,ImageFormat.Bmp);
                return new MemoryStream(raw.GetBuffer(),14,(int)raw.Length - 14,false);
            }
        }
        void Clean(bool all)
        {
            foreach (string path in new List<string>(paths.Keys)) {
                if (!all && paths[path] > DateTime.UtcNow) continue;
                try { File.Delete(path); paths.Remove(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (paths.Count == 0) {
                timer.Stop();
                try { if (Directory.Exists(folder)) Directory.Delete(folder, false); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        public void Dispose() { Clean(true); timer.Dispose(); }
    }
}
