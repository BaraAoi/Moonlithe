using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Moonlithe;

// Shapes and motion of the Ice icon set (led-ui): Lucide on a 24x24 grid, drawn with a round 2px stroke. The motion comes
// from Animate UI and Lucide Animated through its icon-set.js. See vendor/SOURCES.md and vendor/led-ui.LICENSE.
internal static class IconData
{
    // Icons that stand still.
    internal static readonly Dictionary<string,string> Shapes=new()
    {
        ["check"]="M4 12L9 17L20 6",
        ["minus"]="M5 12L19 12",
        ["expand"]="M15 3h6v6M9 21H3v-6M21 3l-7 7M3 21l7 -7",
        ["square"]="M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3Z",
        ["chevron"]="M6 9L12 15L18 9"
    };
    internal static readonly Dictionary<string,Line[]> Moving=[];

    // One line of a drawing with its motions, from the inner group to the outer one.
    internal sealed record Line(Geometry Shape,double Length,Move[] Moves);
    // Lists of values go through once. Single values are held while the pointer stays.
    internal sealed class Move
    {
        internal double Time=.3,Wait;
        internal bool Held=true;
        internal int Group;
        internal Point Origin;
        internal string Anchor="center";
        readonly Dictionary<string,double[]> values=[];
        internal Move(string text)
        {
            foreach(string word in text.Split(' '))
            {
                int at=word.IndexOf(':');string key=word[..at],value=word[(at+1)..];
                double[] Numbers()=>value.Split(',').Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
                if(key=="t")Time=Numbers()[0];else if(key=="w")Wait=Numbers()[0];else if(key=="g")Group=(int)Numbers()[0];
                else if(key=="c")Anchor=value;else if(key!="spring"){values[key]=Numbers();if(key!="at" && values[key].Length>1)Held=false;}
            }
        }
        // clock: seconds from the start, negative at rest. held: how far a held motion has come.
        double At(string key,double rest,double clock,double held)
        {
            if(!values.TryGetValue(key,out var v))return rest;
            if(Held)return rest+(v[0]-rest)*held;
            if(clock<0)return v[^1];
            double part=Math.Clamp((clock-Wait)/Time,0,1);
            values.TryGetValue("at",out var marks);
            int steps=(marks??v).Length-1,i=0;
            double Mark(int n)=>marks!=null?marks[n]:n/(double)steps;
            while(i<steps-1 && part>=Mark(i+1))i++;
            double from=v[Math.Min(i,v.Length-1)],to=v[Math.Min(i+1,v.Length-1)],width=Mark(i+1)-Mark(i);
            double t=width<=0?1:Math.Clamp((part-Mark(i))/width,0,1);
            return from+(to-from)*t*t*(3-2*t);
        }
        internal double Opacity(double clock,double held)=>Math.Clamp(At("o",1,clock,held),0,1);
        internal double Drawn(double clock,double held)=>Math.Clamp(At("d",1,clock,held),0,1);
        internal Transform Place(double clock,double held)
        {
            var m=Matrix.Identity;double s=At("s",1,clock,held);
            m.ScaleAt(s*At("sx",1,clock,held),s*At("sy",1,clock,held),Origin.X,Origin.Y);
            m.RotateAt(At("r",0,clock,held),Origin.X,Origin.Y);
            m.Translate(At("x",0,clock,held),At("y",0,clock,held));
            return new MatrixTransform(m);
        }
    }

    static IconData()
    {
        foreach(string icon in Table.Split('=',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var rows=icon.Split('\n',StringSplitOptions.TrimEntries);
            var lines=rows.Skip(1).Select(row=>{
                var parts=row.Split('|');
                var shape=Geometry.Parse(parts[0]);shape.Freeze();
                return new Line(shape,Measure(shape),parts.Skip(1).Select(m=>new Move(m)).ToArray());
            }).ToArray();
            // A group turns around the middle of all its lines.
            foreach(var line in lines)
                foreach(var move in line.Moves)
                {
                    var box=line.Shape.Bounds;
                    if(move.Group>0)foreach(var other in lines)if(other.Moves.Any(m=>m.Group==move.Group))box.Union(other.Shape.Bounds);
                    move.Origin=move.Anchor switch{
                        "bottom_right"=>box.BottomRight,"bottom_left"=>box.BottomLeft,"top_left"=>box.TopLeft,"bottom_center"=>new(box.X+box.Width/2,box.Bottom),
                        "75%_30%"=>new(box.X+box.Width*.75,box.Y+box.Height*.3),_=>new(box.X+box.Width/2,box.Y+box.Height/2)};
                }
            Moving[rows[0]]=lines;
            Shapes[rows[0]]=string.Join("",rows.Skip(1).Select(row=>row.Split('|')[0]));
        }
    }
    static double Measure(Geometry shape)
    {
        double length=0;
        foreach(var figure in shape.GetFlattenedPathGeometry(.01,ToleranceType.Absolute).Figures)
        {
            var last=figure.StartPoint;
            void To(Point p){length+=(p-last).Length;last=p;}
            foreach(var part in figure.Segments)
                if(part is LineSegment one)To(one.Point);
                else if(part is PolyLineSegment many)foreach(var p in many.Points)To(p);
            if(figure.IsClosed)To(figure.StartPoint);
        }
        return length;
    }

    // Name, then every line: shape|motion|motion of the group. x, y, r, s, sx, sy: movement; o: opacity; d: drawn part;
    // at: moments; t: seconds; w: delay; c: centre; g: number of the group.
    const string Table="""
        =arrow-left-right
        M8 3 4 7l4 4|x:0,-2,0 t:.5 g:1
        M4 7h16|x:0,-2,0 t:.5 g:1
        M16 21l4 -4 -4 -4|x:0,2,0 t:.5 g:2
        M20 17H4|x:0,2,0 t:.5 g:2
        =server
        M4 2H20A2 2 0 0 1 22 4V8A2 2 0 0 1 20 10H4A2 2 0 0 1 2 8V4A2 2 0 0 1 4 2Z|y:0,12,12,0 at:0,.4,.6,1 t:1.2 g:3
        M6 6h0.01|y:0,12,12,0 at:0,.4,.6,1 t:1.2 g:3
        M4 14H20A2 2 0 0 1 22 16V20A2 2 0 0 1 20 22H4A2 2 0 0 1 2 20V16A2 2 0 0 1 4 14Z|y:0,-12,-12,0 at:0,.4,.6,1 t:1.2 g:4
        M6 18h0.01|y:0,-12,-12,0 at:0,.4,.6,1 t:1.2 g:4
        =activity
        M22 12h-2.48a2 2 0 0 0 -1.93 1.46l-2.35 8.36a0.25 0.25 0 0 1 -0.48 0L9.24 2.18a0.25 0.25 0 0 0 -0.48 0l-2.35 8.36A2 2 0 0 1 4.49 12H2|d:0,1 o:.2,1 t:.9
        =settings
        M10.325 4.317c0.426 -1.756 2.924 -1.756 3.35 0a1.724 1.724 0 0 0 2.573 1.066c1.543 -0.94 3.31 0.826 2.37 2.37a1.724 1.724 0 0 0 1.065 2.572c1.756 0.426 1.756 2.924 0 3.35a1.724 1.724 0 0 0 -1.066 2.573c0.94 1.543 -0.826 3.31 -2.37 2.37a1.724 1.724 0 0 0 -2.572 1.065c-0.426 1.756 -2.924 1.756 -3.35 0a1.724 1.724 0 0 0 -2.573 -1.066c-1.543 0.94 -3.31 -0.826 -2.37 -2.37a1.724 1.724 0 0 0 -1.065 -2.572c-1.756 -0.426 -1.756 -2.924 0 -3.35a1.724 1.724 0 0 0 1.066 -2.573c-0.94 -1.543 0.826 -3.31 2.37 -2.37c1 0.608 2.296 0.07 2.572 -1.065|r:90 spring:1 g:5
        M9 12A3 3 0 1 1 15 12A3 3 0 1 1 9 12Z
        =zap
        M15.914 4a1.5 1.5 0 0 0 -2.474 -1.561l-9 9A1.5 1.5 0 0 0 5.5 14h4.002a0.5 0.5 0 0 1 0.471 0.666L8.086 20a1.5 1.5 0 0 0 2.475 1.56l9 -9A1.5 1.5 0 0 0 18.5 10h-3.997a0.5 0.5 0 0 1 -0.472 -0.667z|d:0,1 o:.3,1 t:.7|s:1,.92,1.06,1 t:.6 g:6
        =send
        M14.5 21.7c0.1 0.3 0.4 0.4 0.7 0.3 0.1 0 0.2 -0.2 0.3 -0.3L22 2.7c0 -0.3 0 -0.5 -0.3 -0.6 -0.1 0 -0.2 0 -0.3 0L2.3 8.5c-0.3 0 -0.4 0.4 -0.3 0.6 0 0.1 0.2 0.2 0.3 0.3l7.9 3.2c0.5 0.2 0.9 0.6 1.1 1.1l3.2 7.9Z|s:1,.8,1,1,1 x:0,-2.4,24,-30,0 y:0,2.4,-24,30,0 at:0,.25,.5,.5,1 t:1.2 g:7
        M21.9 2.1l-10.9 10.9|s:1,.8,1,1,1 x:0,-2.4,24,-30,0 y:0,2.4,-24,30,0 at:0,.25,.5,.5,1 t:1.2 g:7
        =refresh
        M3 12a9 9 0 0 1 9 -9 9.75 9.75 0 0 1 6.74 2.74L21 8|r:45 spring:1 g:8
        M21 3v5h-5|r:45 spring:1 g:8
        M21 12a9 9 0 0 1 -9 9 9.75 9.75 0 0 1 -6.74 -2.74L3 16|r:45 spring:1 g:8
        M8 16H3v5|r:45 spring:1 g:8
        =download
        M21 15v4a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2v-4
        M7 10 12 15 17 10|y:2 t:.3 g:9
        M12 3 12 15|y:2 t:.3 g:9
        =upload
        M21 15v4a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2v-4
        M7 8 12 3 17 8|y:-2 t:.3 g:10
        M12 3 12 15|y:-2 t:.3 g:10
        =link
        M10 13a5 5 0 0 0 7.54 0.54l3 -3a5 5 0 0 0 -7.07 -7.07l-1.72 1.71|x:0,1.6,0 y:0,-1.6,0 r:0,-5,0 t:.6
        M14 11a5 5 0 0 0 -7.54 -0.54l-3 3a5 5 0 0 0 7.07 7.07l1.71 -1.71|x:0,-1.6,0 y:0,1.6,0 r:0,-5,0 t:.6
        =search
        M16.66 16.66 21 21|r:0,17,-10,5,-1,0 c:bottom_right t:.8 g:11
        M3 11A8 8 0 1 1 19 11A8 8 0 1 1 3 11Z|r:0,17,-10,5,-1,0 c:bottom_right t:.8 g:11
        =edit
        M21.174 6.812a1 1 0 0 0 -3.986 -3.987L3.842 16.174a2 2 0 0 0 -0.5 0.83l-1.321 4.352a0.5 0.5 0 0 0 0.623 0.622l4.353 -1.32a2 2 0 0 0 0.83 -0.497z|x:0,-1.2,1.6,0 y:0,1.4,-1,0 r:0,-5,4,0 c:bottom_left t:.8 g:12
        M15 5l4 4|x:0,-1.2,1.6,0 y:0,1.4,-1,0 r:0,-5,4,0 c:bottom_left t:.8 g:12
        =power
        M18.4 6.6a9 9 0 1 1 -12.77 0.04|d:0,1 t:.7
        M12 2v10|y:0,-1.5,0 t:.5
        =trash
        M8 6V4c0 -1 1 -2 2 -2h4c1 0 2 1 2 2v2|y:-1 t:.3 g:13
        M3 6h18|y:-1 t:.3 g:13
        M19 6v14c0 1 -1 2 -2 2H7c-1 0 -2 -1 -2 -2V6|y:1 t:.3
        M10 11L10 17|y:1 t:.3
        M14 11L14 17|y:1 t:.3
        =external
        M18 13v6a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2V8a2 2 0 0 1 2 -2h6
        M15 3h6v6|x:1.6 y:-1.6 spring:1 g:14
        M10 14 21 3|x:1.6 y:-1.6 spring:1 g:14
        =shield-check
        M20 13c0 5 -3.5 7.5 -7.66 8.95a1 1 0 0 1 -0.67 -0.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1 -1c2 0 4.5 -1.2 6.24 -2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z|s:1,.92,1.06,1 t:.6 g:15
        M9 12 11 14 15 10|d:0,1 o:0,1 t:.5|s:1,.92,1.06,1 t:.6 g:15
        =globe
        M2 12A10 10 0 1 1 22 12A10 10 0 1 1 2 12Z
        M2 12h20
        M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0 -20|sx:1,-1 sy:1,1 t:.9
        =copy
        M10 8H20A2 2 0 0 1 22 10V20A2 2 0 0 1 20 22H10A2 2 0 0 1 8 20V10A2 2 0 0 1 10 8Z|y:-1.5 x:-1.5 t:.3
        M4 16c-1.1 0 -2 -0.9 -2 -2V4c0 -1.1 0.9 -2 2 -2h10c1.1 0 2 0.9 2 2|y:1.5 x:1.5 t:.3
        =package
        M11 21.73a2 2 0 0 0 2 0l7 -4A2 2 0 0 0 21 16V8a2 2 0 0 0 -1 -1.73l-7 -4a2 2 0 0 0 -2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z|y:0,-1.5,0 t:.6 g:16
        M12 22V12|d:0,1 t:.6|y:0,-1.5,0 t:.6 g:16
        M3.29 7 12 12 20.71 7|d:0,1 t:.6|y:0,-1.5,0 t:.6 g:16
        =circle-check
        M2 12A10 10 0 1 1 22 12A10 10 0 1 1 2 12Z
        M8 12 10.5 14.5 16 9|d:0,1 o:0,1 t:.5
        =circle-alert
        M2 12A10 10 0 1 1 22 12A10 10 0 1 1 2 12Z
        M12 7.5 12 12.5|y:0,-1.5,0,-.8,0 t:.7
        M12 16.3 12 16.31|s:1,1.5,1 t:.7
        =monitor
        M4 3H20A2 2 0 0 1 22 5V15A2 2 0 0 1 20 17H4A2 2 0 0 1 2 15V5A2 2 0 0 1 4 3Z
        M8 21h8|sx:1,1.5,1 sy:1,1,1 t:.6
        M12 17v4
        =undo
        M9 14 4 9l5 -5|r:0,-24,5,0 t:.7 g:17
        M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5 5.5 5.5 0 0 1 -5.5 5.5H11|r:0,-24,5,0 t:.7 g:17
        =cpu
        M12 20v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M12 2v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M17 20v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M17 2v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M7 20v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M7 2v2|sx:1,1,1 sy:1,1.6,1 t:.6
        M2 12h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M2 17h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M2 7h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M20 12h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M20 17h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M20 7h2|sx:1,1.6,1 sy:1,1,1 t:.6
        M6 4H18A2 2 0 0 1 20 6V18A2 2 0 0 1 18 20H6A2 2 0 0 1 4 18V6A2 2 0 0 1 6 4Z
        M9 8H15A1 1 0 0 1 16 9V15A1 1 0 0 1 15 16H9A1 1 0 0 1 8 15V9A1 1 0 0 1 9 8Z|s:1,.86,1 t:.6
        =qr
        M4 3H7A1 1 0 0 1 8 4V7A1 1 0 0 1 7 8H4A1 1 0 0 1 3 7V4A1 1 0 0 1 4 3Z|s:1,.82,1 t:.5
        M17 3H20A1 1 0 0 1 21 4V7A1 1 0 0 1 20 8H17A1 1 0 0 1 16 7V4A1 1 0 0 1 17 3Z|s:1,.82,1 t:.5 w:.08
        M4 16H7A1 1 0 0 1 8 17V20A1 1 0 0 1 7 21H4A1 1 0 0 1 3 20V17A1 1 0 0 1 4 16Z|s:1,.82,1 t:.5 w:.16
        M21 16h-3a2 2 0 0 0 -2 2v3M21 21v.01M12 7v3a2 2 0 0 1 -2 2H7M3 12h.01M12 3h.01M12 16v.01M16 12h1M21 12v.01M12 21v-1
        =folder
        M20 20a2 2 0 0 0 2 -2V8a2 2 0 0 0 -2 -2h-7.9a2 2 0 0 1 -1.69 -0.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0 -2 2v13a2 2 0 0 0 2 2Z|r:0,-6,4,-2,0 c:bottom_center t:.6 g:18
        =plus
        M12 5 12 19|r:90 t:.4 w:.1
        M5 12 19 12|r:90 t:.4
        =x
        M18 6 6 18|r:90 t:.4
        M6 6 18 18|r:90 t:.4 w:.1
        =mic
        M12 19v3
        M19 10v2a7 7 0 0 1 -14 0v-2
        M12 2H12A3 3 0 0 1 15 5V12A3 3 0 0 1 12 15H12A3 3 0 0 1 9 12V5A3 3 0 0 1 12 2Z|y:0,-3,0,-2,0 t:.6
        =radio
        M10 12A2 2 0 1 1 14 12A2 2 0 1 1 10 12Z
        M16.247 7.761a6 6 0 0 1 0 8.478|o:1,.15,1 t:.9 g:19
        M7.753 16.239a6 6 0 0 1 0 -8.478|o:1,.15,1 t:.9 g:19
        M19.075 4.933a10 10 0 0 1 0 14.134|o:1,.15,1 t:.9 w:.18 g:20
        M4.925 19.067a10 10 0 0 1 0 -14.134|o:1,.15,1 t:.9 w:.18 g:20
        =key
        M2.586 17.414A2 2 0 0 0 2 18.828V21a1 1 0 0 0 1 1h3a1 1 0 0 0 1 -1v-1a1 1 0 0 1 1 -1h1a1 1 0 0 0 1 -1v-1a1 1 0 0 1 1 -1h0.172a2 2 0 0 0 1.414 -0.586l0.814 -0.814a6.5 6.5 0 1 0 -4 -4z|r:0,-30,-20,-24,0 c:75%_30% t:.9 g:21
        M16 7.5A0.5 0.5 0 1 1 17 7.5A0.5 0.5 0 1 1 16 7.5Z|r:0,-30,-20,-24,0 c:75%_30% t:.9 g:21
        =sliders
        M14 17H5|x:5 spring:1
        M19 7h-9|x:-5 spring:1
        M14 17A3 3 0 1 1 20 17A3 3 0 1 1 14 17Z|x:-10 spring:1
        M4 7A3 3 0 1 1 10 7A3 3 0 1 1 4 7Z|x:10 spring:1
        =layers
        M2 17a1 1 0 0 0 0.58 0.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58 -3.9A1 1 0 0 0 22 17|y:0,-9,1,0 t:.9
        M2 12a1 1 0 0 0 0.58 0.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58 -3.9A1 1 0 0 0 22 12|y:0,-4.5,.5,0 t:.9
        M12.83 2.18a2 2 0 0 0 -1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58 -3.9a1 1 0 0 0 0 -1.83z
        =lock
        M5 11H19A2 2 0 0 1 21 13V20A2 2 0 0 1 19 22H5A2 2 0 0 1 3 20V13A2 2 0 0 1 5 11Z|r:0,-5,7,0 s:1,.9,1,1 t:1.2 g:22
        M7 11V7a5 5 0 0 1 10 0v4|d:1,.8,1,1 t:1.2|r:0,-5,7,0 s:1,.9,1,1 t:1.2 g:22
        =moon
        M20.985 12.486a9 9 0 1 1 -9.473 -9.472c0.405 -0.022 0.617 0.46 0.402 0.803a6 6 0 0 0 8.268 8.268c0.344 -0.215 0.825 -0.004 0.803 0.401|r:0,-30,400,360 at:0,.25,.75,1 t:1.2
        =compass
        M2 12A10 10 0 1 1 22 12A10 10 0 1 1 2 12Z
        M16.24 7.76l-1.804 5.411a2 2 0 0 1 -1.265 1.265L7.76 16.24l1.804 -5.411a2 2 0 0 1 1.265 -1.265z|r:0,150,110,200,180 t:.95
        =history
        M3 12a9 9 0 1 0 9 -9 9.75 9.75 0 0 0 -6.74 2.74L3 8|r:-45 spring:1 g:23
        M3 3v5h5|r:-45 spring:1 g:23
        M12 7v5l4 2|r:0,-30,0 c:top_left t:.7
        =terminal
        M4 17 10 11 4 5
        M12 19 20 19|o:1,0,1 t:.9
        =heart
        M19 14c1.49 -1.46 3 -3.21 3 -5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0 -3 0.5 -4.5 2 -1.5 -1.5 -2.74 -2 -4.5 -2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z|s:1,.9,1.2,1 t:.6 g:24
        =eye
        M2.062 12.348a1 1 0 0 1 0 -0.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 0.696 10.75 10.75 0 0 1 -19.876 0|sx:1,1,1 sy:1,.1,1 t:.45 g:25
        M9 12A3 3 0 1 1 15 12A3 3 0 1 1 9 12Z|sx:1,1,1 sy:1,.1,1 t:.45 g:25
        =sparkles
        M11.017 2.814a1 1 0 0 1 1.966 0l1.051 5.558a2 2 0 0 0 1.594 1.594l5.558 1.051a1 1 0 0 1 0 1.966l-5.558 1.051a2 2 0 0 0 -1.594 1.594l-1.051 5.558a1 1 0 0 1 -1.966 0l-1.051 -5.558a2 2 0 0 0 -1.594 -1.594l-5.558 -1.051a1 1 0 0 1 0 -1.966l5.558 -1.051a2 2 0 0 0 1.594 -1.594z|s:1,.85,1.06,1 r:0,12,0,0 t:.9
        M20 2v4|s:1,0,1.2,1 r:0,90,90,90 t:.9 g:26
        M22 4h-4|s:1,0,1.2,1 r:0,90,90,90 t:.9 g:26
        M2 20A2 2 0 1 1 6 20A2 2 0 1 1 2 20Z|s:1,0,1.2,1 t:.9 w:.15
        """;
}
