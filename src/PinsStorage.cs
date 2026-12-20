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
        internal readonly string HistoryPath;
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
            Id = id; HistoryPath=path;
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try {
                using (var image = Image.FromStream(source, false, false)) Size = image.Size;
            }
            catch { source.Dispose(); throw; }
        }
        public PinnedPage(int id, Bitmap bitmap, string historyPath=null)
        {
            Id = id; HistoryPath=historyPath;
            Size = bitmap.Size;
            source = new MemoryStream();
            try {
                bitmap.Save(source, ImageFormat.Png);
                thumbnail = Resize(bitmap, new Size(336, 228));
                Ready = true;
            }
            catch { source.Dispose(); throw; }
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
                    AppLog.Stage("页面钉缩略图","生成成功",PreviewTrace.Now-from,thumbnail.Width,thumbnail.Height);
                }
                catch(Exception ex) { AppLog.Fault("页面钉缩略图 · 生成",ex);thumbnail = null; }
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
        public Bitmap Read(Size max)
        {
            lock (sync) {
                if (source == null) throw new ObjectDisposedException("页面钉");
                source.Position = 0;
                using (var image = Image.FromStream(source, false, false))
                    return Resize(image, max);
            }
        }
        public void Dispose()
        {
            lock (sync) {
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
