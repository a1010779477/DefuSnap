using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal static int TestDistanceArrow250()
        {
            int checks=0;
            RequireEditor(arrowNames[8]=="圆角折线" && arrowNames[9]=="尺寸线" && arrowNames[10]=="距离箭头",
                "dimension styles append without renumbering presets",ref checks);
            foreach(int style in new[]{DimensionLine,DistanceArrow}) {
                using(var form=new EditorForm(new Bitmap(900,660)))
                using(var image=new Bitmap(900,660))
                using(var g=Graphics.FromImage(image)) {
                    form.selection=form.whole;form.mode=Mode.Arrow;form.arrowStyle=style;
                    form.stroke=6;form.ink=Color.Red;
                    var straight=form.NewVector(new[]{new Point(240,310),new Point(660,310)});
                    var line=ArrowCenterline(straight);
                    RequireEditor(line.Length==2 && line.SequenceEqual(straight.Nodes) &&
                        EditableArrowNodes(straight).Length==2 && String.IsNullOrEmpty(straight.ArrowLabel),
                        "ticks outside the centreline and no automatic measurement "+style,ref checks);
                    RenderLayer(g,straight);
                    foreach(int x in new[]{240,660}) {
                        RequireEditor(image.GetPixel(x,296).A>0 && image.GetPixel(x,324).A>0,
                            "transverse tick at "+x,ref checks);
                        RequireEditor((image.GetPixel(x==240?258:642,315).A>0)==(style==DistanceArrow),
                            "outward cap present only on distance arrows "+x,ref checks);
                    }
                    using(var shape=ArrowArea(straight,0))
                        RequireEditor(shape.IsVisible(-210,14) && shape.IsVisible(210,-14) &&
                            shape.IsVisible(-209,0) && shape.IsVisible(209,0) &&
                            shape.IsVisible(0,0) && !shape.IsVisible(0,-14),"dimension hit shape "+style,ref checks);
                    RequireEditor(form.ArrowHandleAt(straight,new PointF(-210*form.scale,14*form.scale))==0 &&
                        form.ArrowHandleAt(straight,new PointF(210*form.scale,-14*form.scale))==1,
                        "drag transverse marks as endpoints "+style,ref checks);

                    var bent=form.NewVector(new[]{new Point(240,310),new Point(360,250),new Point(660,310)});
                    bent.ArrowLabel="12.5 cm";bent.Angle=26;bent.Mirrored=true;bent.Size*=1.17f;
                    bent.Look=new TextLook{Family="Segoe UI",Pixels=24,Style=FontStyle.Bold};
                    var curve=ArrowCenterline(bent);
                    using(var stem=new GraphicsPath())
                    using(var heads=new GraphicsPath()){
                        ArrowParts(bent,stem,heads);
                        var marks=stem.PathPoints;
                        RequireEditor(marks.Length>5 && (heads.PointCount>0)==(style==DistanceArrow),
                            "bend preserves measurement style "+style,ref checks);
                        for(int i=0;i<2;i++){
                            int k=i==0?0:curve.Length-1;
                            var end=curve[k];var next=curve[i==0?1:k-1];
                            var a=marks[2*i];var b=marks[2*i+1];
                            float dot=(b.X-a.X)*(end.X-next.X)+(b.Y-a.Y)*(end.Y-next.Y);
                            RequireEditor(Distance(Towards(a,b,.5f),end)<.01f && Math.Abs(dot)<.01f,
                                "bent tick normal at end "+i,ref checks);
                        }
                    }
                    float angle;
                    var middle=ArrowMidpoint(bent,out angle);
                    using(var text=ArrowLabelArea(bent))
                    using(var shape=ArrowArea(bent,0))
                        RequireEditor(text.IsVisible(middle) && shape.IsVisible(middle),
                            "manual text at arc midpoint "+style,ref checks);
                    g.Clear(Color.Transparent);
                    RenderLayer(g,bent);
                    form.historyLayers.Add(bent);
                    using(var data=new MemoryStream()){
                        using(var writer=new BinaryWriter(data,System.Text.Encoding.UTF8,true))form.WriteLayers(writer,form.selection);
                        data.Position=0;
                        using(var reader=new BinaryReader(data))form.ReadLayers(reader);
                    }
                    var restored=form.decals.Single();
                    RequireEditor(ArrowStyle(restored)==style && restored.ArrowLabel==bent.ArrowLabel &&
                        restored.Nodes.SequenceEqual(bent.Nodes) && restored.Angle==bent.Angle && restored.Mirrored &&
                        Math.Abs(restored.Size-bent.Size)<.01f,"round-trip annotated dimension "+style,ref checks);
                    form.active=0;
                    int other=style==DimensionLine?DistanceArrow:DimensionLine;
                    form.PickArrowStyle(other,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dimension-style.ini"));
                    var changed=form.decals[0];
                    RequireEditor(ArrowStyle(changed)==other && changed.Nodes.SequenceEqual(bent.Nodes) &&
                        changed.ArrowLabel==bent.ArrowLabel,"changing tips keeps the measured curve and label",ref checks);
                    form.Undo(false);
                    RequireEditor(ArrowStyle(form.decals[0])==style,"undo dimension style change",ref checks);
                }
            }
            return checks;
        }
    }
}
