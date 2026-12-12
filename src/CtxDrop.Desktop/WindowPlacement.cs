namespace CtxDrop.Desktop;
public sealed record WindowPlacement(int X,int Y,double Width,double Height,double Scaling,bool Maximized);
public readonly record struct WorkingArea(int X,int Y,int Width,int Height,double Scaling);
/// <summary>Restores logical dimensions against physical work areas, retaining negative monitor coordinates.</summary>
public static class WindowPlacementRules
{
    public static WindowPlacement? Restore(WindowPlacement saved,IReadOnlyList<WorkingArea> areas)
    {
        if(areas.Count==0||!double.IsFinite(saved.Width)||!double.IsFinite(saved.Height)||saved.Width<=0||saved.Height<=0)return null;
        var area=areas.FirstOrDefault(a=>saved.X>=a.X&&saved.X<(long)a.X+a.Width&&saved.Y>=a.Y&&saved.Y<(long)a.Y+a.Height);
        if(area.Width<=0)area=areas[0];
        double scale=double.IsFinite(area.Scaling)&&area.Scaling>0?area.Scaling:1;
        double width=Math.Clamp(saved.Width,Math.Min(600,area.Width/scale),area.Width/scale),height=Math.Clamp(saved.Height,Math.Min(480,area.Height/scale),area.Height/scale);
        int x=Math.Clamp(saved.X,area.X,area.X+Math.Max(0,area.Width-(int)Math.Ceiling(width*scale)));
        int y=Math.Clamp(saved.Y,area.Y,area.Y+Math.Max(0,area.Height-(int)Math.Ceiling(height*scale)));
        return new(x,y,width,height,scale,saved.Maximized);
    }
}
