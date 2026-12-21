using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace DefuSnap
{
    // Coordinates refer to the pixels of the image, not its shadow or toolbar.
    // Store an offset from the monitor corner so moving a monitor in Windows
    // keeps a stack attached to the same edge. Never store a pin's size.
    internal sealed class PinPosition
    {
        internal static readonly PinPosition Default=new PinPosition("",0,0);
        internal readonly string Device;
        readonly int right,top;
        internal bool IsSet {get{return Device.Length!=0;}}

        PinPosition(string device,int rightOffset,int topOffset)
        {
            Device=device;right=rightOffset;top=topOffset;
        }
        internal static PinPosition Remember(Rectangle image,Rectangle screen,string device)
        {
            if(image.Width<1 || image.Height<1 || screen.Width<1 || screen.Height<1 ||
                String.IsNullOrWhiteSpace(device))return Default;
            return new PinPosition(device,Math.Max(0,screen.Right-image.Right),Math.Max(0,image.Top-screen.Top));
        }
        internal Rectangle Place(Size size,Rectangle screen)
        {
            // If the resolution shrank, keep a draggable corner accessible.
            int r=screen.Right-Math.Min(right,Math.Max(0,screen.Width-32));
            int t=screen.Top+Math.Min(top,Math.Max(0,screen.Height-32));
            return new Rectangle(r-size.Width,t,size.Width,size.Height);
        }
        internal string Encode()
        {
            return IsSet ? Device+"|"+right.ToString(CultureInfo.InvariantCulture)+"|"+top.ToString(CultureInfo.InvariantCulture) : "";
        }
        internal static PinPosition Decode(string value)
        {
            if(String.IsNullOrEmpty(value) || value.Length>160)return Default;
            string[] parts=value.Split('|');int r,t;
            if(parts.Length!=3 || String.IsNullOrWhiteSpace(parts[0]) || parts[0].IndexOfAny(new[]{'\n','\r','\0'})>=0 ||
                !Int32.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out r) ||
                !Int32.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out t) ||
                r>1000000 || t>1000000)return Default;
            return new PinPosition(parts[0],r,t);
        }
        internal Rectangle OnDesktop(Size size)
        {
            if(IsSet)foreach(var screen in Screen.AllScreens)
                if(String.Equals(screen.DeviceName,Device,StringComparison.OrdinalIgnoreCase))
                    return Place(size,screen.Bounds);
            // A disconnected display may return. Keep its remembered location.
            return Default.Place(size,Screen.PrimaryScreen.WorkingArea);
        }
    }

    internal sealed partial class PinShelf
    {
        internal bool StackPins;
        internal PinPosition Landing=PinPosition.Default;
        internal event Action<PinPosition> PlacementRequested;
        int pendingFront;
        internal void RememberDrop(Rectangle image,bool explicitChange)
        {
            if(!StackPins || PreviewOnly || disposed || capturing || (!explicitChange && Landing.IsSet))return;
            var screen=Screen.FromPoint(new Point(image.Right-1,image.Top));
            var position=PinPosition.Remember(image,screen.Bounds,screen.DeviceName);
            if(!position.IsSet)return;
            var handler=PlacementRequested;
            if(handler!=null)handler(position);
            else Landing=position;
        }
    }
}
