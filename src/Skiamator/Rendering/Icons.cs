using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>Built-in line icons, drawn on a 24×24 grid. Original drawings, no third-party icon sets.</summary>
public enum IconKind
{
    Box, Flow, Factory, Truck, Chart, Clipboard, Insights, Sparkle, Check, Bag, Cart, Store,
    Bell, Clock, Thermometer, Warehouse, Database, User, Search, Plus, Play, ArrowRight, Doc,
    Globe, Bolt, Send, Mail, Grid, Alert, Link, Calendar, Layers, Pin, Shield, Refresh, Dollar,
}

public static class Icons
{
    private static readonly Dictionary<IconKind, (SKPath Path, bool Filled)> Cache = new();
    private static readonly object Gate = new();

    public static (SKPath Path, bool Filled) Get(IconKind kind)
    {
        lock (Gate)
        {
            if (!Cache.TryGetValue(kind, out var entry))
            {
                entry = Build(kind);
                Cache[kind] = entry;
            }
            return entry;
        }
    }

    public static bool TryParse(string? name, out IconKind kind) => Enum.TryParse(name, true, out kind);

    private static SKPath P(string svg) => SKPath.ParseSvgPathData(svg);

    private static (SKPath, bool) Build(IconKind kind)
    {
        var p = new SKPath();
        bool filled = false;
        switch (kind)
        {
            case IconKind.Box:
                p.AddPath(P("M12 3 L20 7.5 L20 16.5 L12 21 L4 16.5 L4 7.5 Z M4 7.5 L12 12 L20 7.5 M12 12 L12 21"));
                break;
            case IconKind.Flow:
                p.AddCircle(6, 6, 2.6f); p.AddCircle(18, 6, 2.6f); p.AddCircle(12, 18, 2.6f);
                p.AddPath(P("M8.6 6 L15.4 6 M7.3 8.3 L10.7 15.7 M16.7 8.3 L13.3 15.7"));
                break;
            case IconKind.Factory:
                p.AddPath(P("M3 20 L3 11 L8 14 L8 11 L13 14 L13 6 L16 6 L16 3 L19 3 L19 20 Z M7 17 L9 17 M12 17 L14 17"));
                break;
            case IconKind.Truck:
                p.AddRoundRect(new SKRect(2, 6.5f, 14, 16), 1.2f, 1.2f);
                p.AddPath(P("M14 9.5 L18 9.5 L21.5 13 L21.5 16 L14 16 Z"));
                p.AddCircle(7, 17.6f, 1.9f); p.AddCircle(17.5f, 17.6f, 1.9f);
                break;
            case IconKind.Chart:
                p.AddPath(P("M4 4 L4 20 L20 20 M7.5 15 L11 11 L14 13.5 L19.5 7.5"));
                break;
            case IconKind.Clipboard:
                p.AddRoundRect(new SKRect(5.5f, 5, 18.5f, 21), 2, 2);
                p.AddRoundRect(new SKRect(9, 3, 15, 6.5f), 1, 1);
                p.AddPath(P("M9 11 L15 11 M9 14.5 L15 14.5 M9 18 L12.5 18"));
                break;
            case IconKind.Insights:
                p.AddRoundRect(new SKRect(4.5f, 12, 8, 20), 0.8f, 0.8f);
                p.AddRoundRect(new SKRect(10.25f, 7.5f, 13.75f, 20), 0.8f, 0.8f);
                p.AddRoundRect(new SKRect(16, 4, 19.5f, 20), 0.8f, 0.8f);
                break;
            case IconKind.Sparkle:
                p.AddPath(P("M11 3 L12.8 9.2 L19 11 L12.8 12.8 L11 19 L9.2 12.8 L3 11 L9.2 9.2 Z M18.5 15.5 L19.3 17.7 L21.5 18.5 L19.3 19.3 L18.5 21.5 L17.7 19.3 L15.5 18.5 L17.7 17.7 Z"));
                break;
            case IconKind.Check:
                p.AddPath(P("M5 12.5 L10 17 L19 7.5"));
                break;
            case IconKind.Bag:
                p.AddPath(P("M4.5 8 L19.5 8 L18.4 20.5 L5.6 20.5 Z M9 8 L9 6.5 C9 4.6 10.3 3.3 12 3.3 C13.7 3.3 15 4.6 15 6.5 L15 8"));
                break;
            case IconKind.Cart:
                p.AddPath(P("M2.5 3.5 L5.5 3.5 L8 15 L18 15 L20.5 7 L6.5 7"));
                p.AddCircle(9, 19, 1.6f); p.AddCircle(17, 19, 1.6f);
                break;
            case IconKind.Store:
                p.AddPath(P("M3.5 9 L5 4 L19 4 L20.5 9 Z M5 9 L5 20 L19 20 L19 9 M10 20 L10 14.5 L14 14.5 L14 20"));
                break;
            case IconKind.Bell:
                p.AddPath(P("M6 16.5 L6 11 C6 7.5 8.6 5 12 5 C15.4 5 18 7.5 18 11 L18 16.5 L19.5 18 L4.5 18 Z M10 20.5 L14 20.5 M12 3 L12 5"));
                break;
            case IconKind.Clock:
                p.AddCircle(12, 12, 8.5f);
                p.AddPath(P("M12 7 L12 12 L15.5 14"));
                break;
            case IconKind.Thermometer:
                p.AddPath(P("M10 14.5 L10 5 C10 3.9 10.9 3 12 3 C13.1 3 14 3.9 14 5 L14 14.5"));
                p.AddCircle(12, 17.5f, 3.6f);
                p.AddPath(P("M12 9 L12 15"));
                break;
            case IconKind.Warehouse:
                p.AddPath(P("M3 20 L3 9 L12 4 L21 9 L21 20 Z M7 20 L7 12 L17 12 L17 20 M7 16 L17 16"));
                break;
            case IconKind.Database:
                p.AddOval(new SKRect(5, 3.5f, 19, 8.5f));
                p.AddPath(P("M5 6 L5 18 C5 19.5 8.1 20.5 12 20.5 C15.9 20.5 19 19.5 19 18 L19 6 M5 12 C5 13.5 8.1 14.5 12 14.5 C15.9 14.5 19 13.5 19 12"));
                break;
            case IconKind.User:
                p.AddCircle(12, 8, 3.8f);
                p.AddPath(P("M4.5 20.5 C5.5 16.5 8.4 14.5 12 14.5 C15.6 14.5 18.5 16.5 19.5 20.5"));
                break;
            case IconKind.Search:
                p.AddCircle(10.5f, 10.5f, 6.5f);
                p.AddPath(P("M15.3 15.3 L20.5 20.5"));
                break;
            case IconKind.Plus:
                p.AddPath(P("M12 5 L12 19 M5 12 L19 12"));
                break;
            case IconKind.Play:
                p.AddPath(P("M7 4.5 L19 12 L7 19.5 Z"));
                filled = true;
                break;
            case IconKind.ArrowRight:
                p.AddPath(P("M4.5 12 L19 12 M13.5 6.5 L19 12 L13.5 17.5"));
                break;
            case IconKind.Doc:
                p.AddPath(P("M6 3 L14 3 L19 8 L19 21 L6 21 Z M14 3 L14 8 L19 8 M9 12.5 L16 12.5 M9 16 L16 16"));
                break;
            case IconKind.Globe:
                p.AddCircle(12, 12, 8.5f);
                p.AddOval(new SKRect(8.2f, 3.5f, 15.8f, 20.5f));
                p.AddPath(P("M3.5 12 L20.5 12"));
                break;
            case IconKind.Bolt:
                p.AddPath(P("M13.5 2.5 L5 13.5 L11.5 13.5 L10.5 21.5 L19 10.5 L12.5 10.5 Z"));
                break;
            case IconKind.Send:
                p.AddPath(P("M21 3 L3 10.5 L10 13.5 L13 20.5 Z M10 13.5 L21 3"));
                break;
            case IconKind.Mail:
                p.AddRoundRect(new SKRect(3, 5.5f, 21, 18.5f), 2, 2);
                p.AddPath(P("M3.5 6.5 L12 13 L20.5 6.5"));
                break;
            case IconKind.Grid:
                p.AddRoundRect(new SKRect(3.5f, 4, 20.5f, 20), 1.5f, 1.5f);
                p.AddPath(P("M3.5 9.5 L20.5 9.5 M3.5 15 L20.5 15 M9.5 4 L9.5 20 M15 4 L15 20"));
                break;
            case IconKind.Alert:
                p.AddPath(P("M12 3.5 L21.5 20 L2.5 20 Z M12 9.5 L12 14 M12 16.8 L12 17.2"));
                break;
            case IconKind.Link:
                p.AddPath(P("M10 14 L14 10 M8.5 11.5 L6.5 13.5 C5 15 5 17.5 6.5 19 C8 20.5 10.5 20.5 12 19 L14 17 M15.5 12.5 L17.5 10.5 C19 9 19 6.5 17.5 5 C16 3.5 13.5 3.5 12 5 L10 7"));
                break;
            case IconKind.Calendar:
                p.AddRoundRect(new SKRect(3.5f, 5, 20.5f, 20.5f), 2, 2);
                p.AddPath(P("M3.5 10 L20.5 10 M8 3 L8 7 M16 3 L16 7"));
                break;
            case IconKind.Layers:
                p.AddPath(P("M12 3.5 L21 8.5 L12 13.5 L3 8.5 Z M3 12.5 L12 17.5 L21 12.5 M3 16.5 L12 21.5 L21 16.5"));
                break;
            case IconKind.Pin:
                p.AddPath(P("M12 21 C12 21 5.5 14.6 5.5 9.5 C5.5 5.9 8.4 3 12 3 C15.6 3 18.5 5.9 18.5 9.5 C18.5 14.6 12 21 12 21 Z"));
                p.AddCircle(12, 9.5f, 2.5f);
                break;
            case IconKind.Shield:
                p.AddPath(P("M12 3 L19.5 6 L19.5 11.5 C19.5 16 16.3 19.5 12 21 C7.7 19.5 4.5 16 4.5 11.5 L4.5 6 Z M8.8 12 L11.2 14.3 L15.5 9.8"));
                break;
            case IconKind.Refresh:
                p.AddPath(P("M19.5 8.5 C18.2 5.5 15.3 3.5 12 3.5 C7.3 3.5 3.5 7.3 3.5 12 M4.5 15.5 C5.8 18.5 8.7 20.5 12 20.5 C16.7 20.5 20.5 16.7 20.5 12 M19.5 3.5 L19.5 8.5 L14.5 8.5 M4.5 20.5 L4.5 15.5 L9.5 15.5"));
                break;
            case IconKind.Dollar:
                p.AddPath(P("M16.5 7.5 C15.8 6 14.1 5 12 5 C9.5 5 7.5 6.3 7.5 8.3 C7.5 12.8 16.5 10.7 16.5 15.5 C16.5 17.5 14.5 19 12 19 C9.8 19 8 17.9 7.3 16.3 M12 3 L12 21"));
                break;
        }
        return (p, filled);
    }
}
