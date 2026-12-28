using System;
using System.Collections.Generic;
using System.Linq;

internal static class WidgetLayout
{
    internal static readonly string[] DefaultOrder={"clock","music","gaming","weather","controls","updates"};
    internal const string CompactKey="widgetCompactCards";
    internal const double EditorHeight=354;
    internal const double CalendarHeight=365;
    internal static bool Compact(IReadOnlyDictionary<string,bool> prefs)=>prefs.TryGetValue(CompactKey,out bool value)&&value;
    internal static bool IsEnabled(IReadOnlyDictionary<string,bool> prefs,string id)=>!prefs.TryGetValue(EnabledKey(id),out bool value)||value;
    internal static double CardHeight(bool compact)=>compact?58:76;
    internal static double HubHeight(int count,bool compact)=>Math.Max(145,82+Math.Ceiling(Math.Clamp(count,0,DefaultOrder.Length)/2d)*(CardHeight(compact)+6));
    internal static bool Move(Dictionary<string,bool> prefs,string id,int direction)
    {
        if(direction!=1&&direction!=-1)return false;
        var order=ReadOrder(prefs);int from=Array.IndexOf(order,id),to=from+direction;
        if(from<0||to<0||to>=order.Length)return false;
        (order[from],order[to])=(order[to],order[from]);SetOrder(prefs,order);return true;
    }
    internal static void Reset(Dictionary<string,bool> prefs)
    {
        foreach(var id in DefaultOrder)prefs.Remove(EnabledKey(id));
        prefs.Remove(CompactKey);SetOrder(prefs,DefaultOrder);
    }
    internal static string EnabledKey(string id)=>"widgetEnabled:"+id;
    private static string PositionKey(int rank,string id)=>"widgetRank:"+rank+":"+id;
    internal static string[] ReadOrder(IReadOnlyDictionary<string,bool> prefs)
    {
        var result=new List<string>();
        for(int rank=0;rank<DefaultOrder.Length;rank++)
            foreach(string id in DefaultOrder)
                if(prefs.TryGetValue(PositionKey(rank,id),out bool selected)&&selected&&!result.Contains(id)){result.Add(id);break;}
        foreach(string id in DefaultOrder)if(!result.Contains(id))result.Add(id);
        return result.ToArray();
    }
    internal static void SetOrder(Dictionary<string,bool> prefs,IReadOnlyList<string> order)
    {
        if(order.Count!=DefaultOrder.Length||order.Distinct().Count()!=order.Count||order.Any(id=>!DefaultOrder.Contains(id)))throw new ArgumentException("Invalid widget order.");
        foreach(string key in prefs.Keys.Where(k=>k.StartsWith("widgetRank:",StringComparison.Ordinal)).ToArray())prefs.Remove(key);
        for(int i=0;i<order.Count;i++)prefs[PositionKey(i,order[i])]=true;
    }
    internal static string SelfTest()
    {
        var prefs=new Dictionary<string,bool>();
        if(!ReadOrder(prefs).SequenceEqual(DefaultOrder))throw new InvalidOperationException("Widget defaults");
        var reversed=DefaultOrder.Reverse().ToArray();SetOrder(prefs,reversed);
        if(!ReadOrder(prefs).SequenceEqual(reversed))throw new InvalidOperationException("Widget reorder");
        prefs["widgetRank:1:updates"]=true;prefs["widgetRank:2:unknown"]=true;
        if(ReadOrder(prefs).Length!=DefaultOrder.Length||ReadOrder(prefs).Distinct().Count()!=DefaultOrder.Length)throw new InvalidOperationException("Corrupt widget order");
        return "Widget preferences, reorder and malformed-layout recovery passed.";
    }
}
