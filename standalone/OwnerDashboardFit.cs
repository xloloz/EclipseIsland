using System;

// Browser zoom is applied to the dashboard inside its own viewport, never to
// the rest of Eclipse. Use actual measured page geometry rather than guessing
// how many licenses/cards the owner currently has.
internal static class OwnerDashboardFit
{
    internal const double MinZoom=0.25, MaxZoom=1.0;
    internal readonly record struct Geometry(double Width,double Height,double ScrollWidth,double ScrollHeight);
    internal static bool Valid(Geometry g)=>double.IsFinite(g.Width)&&double.IsFinite(g.Height)&&double.IsFinite(g.ScrollWidth)&&double.IsFinite(g.ScrollHeight)&&g.Width>0&&g.Height>0&&g.ScrollWidth>0&&g.ScrollHeight>0;
    internal static bool Overflows(Geometry g)=>Valid(g)&&(g.ScrollWidth>g.Width+2||g.ScrollHeight>g.Height+2);
    internal static double Next(double current,Geometry g)
    {
        if(!double.IsFinite(current)||current<=0)current=MaxZoom;
        current=Math.Clamp(current,MinZoom,MaxZoom);
        if(!Overflows(g))return current;
        double ratio=Math.Min(g.Width/g.ScrollWidth,g.Height/g.ScrollHeight);
        // Round down and leave a small margin for DPI/scrollbar rounding.
        // Re-measure after the browser reflows its responsive layout.
        double next=Math.Floor(current*Math.Min(0.99,ratio*0.985)*100)/100;
        return Math.Clamp(next,MinZoom,current);
    }
    internal static double Resized(double current,double oldWidth,double oldHeight,double width,double height)
    {
        if(!double.IsFinite(current)||current<=0)current=MaxZoom;
        if(!double.IsFinite(oldWidth)||!double.IsFinite(oldHeight)||!double.IsFinite(width)||!double.IsFinite(height)||oldWidth<=0||oldHeight<=0||width<=0||height<=0)
            return Math.Clamp(current,MinZoom,MaxZoom);
        // Preserve the old fit when the window shrinks; a growing viewport
        // can try a larger zoom, followed immediately by normal measurement.
        double ratio=Math.Max(width/oldWidth,height/oldHeight);
        return Math.Clamp(current*Math.Max(1,ratio),MinZoom,MaxZoom);
    }
    internal static string SelfTest()
    {
        static void Check(bool ok){if(!ok)throw new InvalidOperationException("Owner dashboard fit calculation regression");}
        Check(Next(1,new Geometry(900,600,900,1200)) is >=0.48 and <=0.50);
        Check(Next(1,new Geometry(900,600,1800,600)) is >=0.48 and <=0.50);
        Check(Next(.65,new Geometry(900,600,900,600))==.65);
        Check(Next(.30,new Geometry(200,100,900,3000))==MinZoom);
        Check(Next(.75,new Geometry(0,0,0,0))==.75);
        Check(!Overflows(new Geometry(900,600,901,601)));
        Check(Overflows(new Geometry(900,600,901,610)));
        Check(Resized(.5,800,500,800,750)==.75);
        Check(Resized(.5,800,500,600,400)==.5);
        Check(Resized(.8,800,500,1600,1000)==1);
        return "PASS: adaptive Owner dashboard vertical/horizontal fitting, zoom bounds, resize recovery and invalid geometry.";
    }
}
