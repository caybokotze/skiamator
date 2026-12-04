using Skiamator.Rendering;
using SkiaSharp;

namespace Skiamator.Components.Library;

public enum Align { Center, Left }

[SceneComponent("Statement", "Kinetic headline: lines of large text rise in word by word, with chosen lines in the brand accent colour. Optional eyebrow above and body below.",
    Category = "text", Keywords = "headline title statement message slogan quote hero")]
public sealed class Statement : Component
{
    [Prop("Small uppercase label above the headline.", Example = "What is Acme")] public string? Eyebrow { get; set; }
    [Prop("Headline lines, each on its own row.")] public List<string> Lines { get; set; } = ["Say one thing.", "Say it clearly."];
    [Prop("Indexes of lines drawn in the accent colour (0-based). Empty for none.")] public List<int> Highlight { get; set; } = [1];
    [Prop("Optional supporting sentence under the headline.")] public string? Body { get; set; }
    [Prop("Headline size.")] public float Size { get; set; } = 104;
    [Prop("Layout alignment.")] public Align Align { get; set; } = Align.Center;
    [Prop("Use light text for dark backgrounds.")] public bool Dark { get; set; }
    [Prop("Accent colour for highlighted lines.")] public string Accent { get; set; } = "$primary";

    public override double DefaultDuration => 3.8;

    public override void Render(SceneContext ctx)
    {
        var g = ctx.G;
        var ink = Dark ? "#FFFFFF" : "$ink";
        var accent = Dark && Accent == "$primary" ? "#7FA8F0" : Accent;
        var size = ctx.Portrait ? Size * 0.72f : Size;
        var style = TextStyle.Sans(size, 600, ink) with { Tracking = -0.025f, Align = Align == Align.Center ? TextAlign.Center : TextAlign.Left, MaxWidth = ctx.W * 0.86f };
        var lineH = size * 1.08f;

        // Wrap each line so portrait formats still fit.
        var rows = new List<(string Text, bool Hl)>();
        for (int i = 0; i < Lines.Count; i++)
            foreach (var w in g.Wrap(Lines[i], style with { MaxWidth = 0 }, ctx.W * 0.86f)) rows.Add((w, Highlight.Contains(i)));

        var eyebrowH = Eyebrow != null ? 64 : 0;
        var bodyStyle = TextStyle.Sans(ctx.Portrait ? 30 : 32, 400, Dark ? "#C9D6EE" : "$body") with { Align = style.Align, MaxWidth = Math.Min(ctx.W * 0.8f, 1300), LineHeight = 1.45f };
        var bodyLines = Body != null ? g.WrapBalanced(Body, bodyStyle with { MaxWidth = 0 }, bodyStyle.MaxWidth) : [];
        var bodyH = bodyLines.Count > 0 ? 44 + bodyLines.Count * bodyStyle.Size * bodyStyle.LineHeight : 0;
        var total = eyebrowH + rows.Count * lineH + bodyH;
        var y = ctx.H / 2 - total / 2;
        var x = Align == Align.Center ? ctx.W / 2 : ctx.W * 0.09f;

        if (Eyebrow != null)
        {
            var e = ctx.In(0.05, 0.6);
            g.Text(Eyebrow, x, y + (1 - e) * 12, TextStyle.Sans(22, 700, Dark ? "#7FA8F0" : "$primary") with { Upper = true, Tracking = 0.14f, Align = style.Align }, e);
            y += eyebrowH;
        }

        double start = 0.2;
        for (int i = 0; i < rows.Count; i++)
        {
            var (text, hl) = rows[i];
            g.Reveal(text, x, y, style with { MaxWidth = 0, Color = hl ? accent : ink }, ctx.T, start, stagger: 0.07, unitDuration: 0.6, rise: 0.4f);
            start += text.Split(' ').Length * 0.07 + 0.12;
            y += lineH;
        }

        if (bodyLines.Count > 0)
        {
            var b = ctx.In(start + 0.15, 0.7);
            g.Lines(bodyLines, x, y + 30 + (1 - b) * 16, bodyStyle with { MaxWidth = 0 }, b);
        }
    }
}

[SceneComponent("TitleCard", "Simple centred title with an optional subtitle. Fades in and settles.",
    Category = "text", Keywords = "title opening chapter section heading")]
public sealed class TitleCard : Component
{
    [Prop("Main title.")] public string Title { get; set; } = "Title";
    [Prop("Optional subtitle.")] public string? Subtitle { get; set; }
    [Prop("Title size.")] public float Size { get; set; } = 120;
    [Prop("Title colour.")] public string Color { get; set; } = "$ink";
    [Prop("Subtitle colour.")] public string SubtitleColor { get; set; } = "$body";

    public override double DefaultDuration => 3;

    public override void Render(SceneContext ctx)
    {
        var p = ctx.In(0.1, 0.8, Ease.OutQuart);
        var cy = ctx.H / 2 - (Subtitle != null ? 30 : 0);
        using (ctx.G.Transform(0, (1 - p) * 24))
            ctx.G.Text(Title, ctx.W / 2, cy, TextStyle.Sans(Size, 700, Color) with { Align = TextAlign.Center, Anchor = TextAnchor.Middle, Tracking = -0.03f }, p);
        if (Subtitle != null)
        {
            var s = ctx.In(0.5, 0.7);
            ctx.G.Text(Subtitle, ctx.W / 2, cy + Size * 0.62f + (1 - s) * 12, TextStyle.Sans(36, 500, SubtitleColor) with { Align = TextAlign.Center, Anchor = TextAnchor.Top }, s);
        }
    }
}

[SceneComponent("BulletReveal", "A title with a short list revealed item by item, each with a check badge.",
    Category = "text", Keywords = "list bullets points benefits checklist features")]
public sealed class BulletReveal : Component
{
    [Prop("Heading above the list.")] public string Title { get; set; } = "Why it matters";
    [Prop("List items (keep them short).")] public List<string> Items { get; set; } = ["First point", "Second point", "Third point"];
    [Prop("Seconds between items.")] public double Stagger { get; set; } = 0.45;
    [Prop("Use light text for dark backgrounds.")] public bool Dark { get; set; }

    public override double DefaultDuration => 2.2 + Items.Count * Stagger + 1.2;

    public override void Render(SceneContext ctx)
    {
        var g = ctx.G;
        var ink = Dark ? "#FFFFFF" : "$ink";
        var x = ctx.Portrait ? 90f : ctx.W * 0.18f;
        var y = ctx.H / 2 - (Items.Count * 92 + 130) / 2;
        g.Reveal(Title, x, y, TextStyle.Sans(ctx.Portrait ? 64 : 76, 600, ink) with { Tracking = -0.02f, MaxWidth = ctx.W - x * 2 }, ctx.T, 0.1);
        y += 150;
        for (int i = 0; i < Items.Count; i++)
        {
            var p = ctx.Stagger(i, 0.9, Stagger, 0.55);
            g.CheckBadge(x + 22, y + 22, 22, p);
            g.Text(Items[i], x + 66 + (1 - p) * 20, y + 22, TextStyle.Sans(44, 500, ink) with { Anchor = TextAnchor.Middle }, p);
            y += 92;
        }
    }
}

[SceneComponent("LogoReveal", "Brand opener: the logo mark pops in, the wordmark letters rise one by one, then the tagline appears word by word.",
    Category = "brand", Keywords = "logo intro opener brand reveal tagline")]
public sealed class LogoReveal : Component
{
    [Prop("Tagline under the logo. Full stops are drawn in the accent colour.")] public string? Tagline { get; set; } = "Write. Render. Share.";
    [Prop("Small uppercase line under the tagline.")] public string? Subtitle { get; set; } = "Document-first motion graphics";
    [Prop("Light logo for dark backgrounds.")] public bool Dark { get; set; } = true;
    [Prop("Logo height.")] public float LogoHeight { get; set; } = 230;

    public override double DefaultDuration => 4.6;

    public override void Render(SceneContext ctx)
    {
        var g = ctx.G;
        var color = Dark ? "#FFFFFF" : "$navy";
        var h = ctx.Portrait ? LogoHeight * 0.75f : LogoHeight;
        var w = g.LogoWidth(h);
        var lift = ctx.In(1.55, 0.8, Ease.InOutCubic) * (Tagline != null ? 70 : 0);
        var x = ctx.W / 2 - w / 2;
        var y = ctx.H / 2 - h / 2 - lift;

        // Ring pulse behind the mark
        if (g.Logo != null)
        {
            var mb = g.Logo.MarkBounds; var bb = g.Logo.Bounds;
            var s = h / bb.Height;
            var mcx = x + (mb.MidX - bb.Left) * s; var mcy = y + (mb.MidY - bb.Top) * s;
            var ring = M.Clamp01((float)((ctx.T - 0.35) / 1.1));
            if (ring is > 0 and < 1)
            {
                using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = ctx.C(Dark ? "#7FA8F0" : "$primary", (1 - ring) * 0.8f) };
                ctx.Canvas.DrawCircle(mcx, mcy, mb.Height * s * (0.5f + 0.9f * Ease.OutCubic(ring)), p);
            }
        }

        var mark = ctx.In(0.15, 0.85, Ease.Linear);
        g.DrawLogo(x, y, h, color, Gfx.LogoPart.Full, 1, i => ctx.In(0.75 + i * 0.07, 0.6, Ease.OutQuart), mark);

        if (Tagline != null)
        {
            var words = Tagline.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var st = TextStyle.Sans(ctx.Portrait ? 54 : 64, 600, color) with { Tracking = -0.02f };
            var widths = words.Select(wd => g.Measure(wd, st)).ToArray();
            var gap = st.Size * 0.32f;
            var total = widths.Sum() + gap * (words.Length - 1);
            var tx = ctx.W / 2 - total / 2;
            var ty = y + h + 70;
            for (int i = 0; i < words.Length; i++)
            {
                var p = ctx.In(1.9 + i * 0.22, 0.55, Ease.OutQuart);
                var word = words[i];
                var dot = word.EndsWith('.') ? 1 : 0;
                var core = word[..^dot];
                var r = g.Text(core, tx, ty + (1 - p) * 26, st, p);
                if (dot == 1) g.Text(".", r.Right, ty + (1 - p) * 26, st with { Color = Dark ? "#5B8DEF" : "$primary" }, p);
                tx += widths[i] + gap;
            }
            if (Subtitle != null)
            {
                var sp = ctx.In(2.75, 0.7);
                g.Text(Subtitle, ctx.W / 2, ty + st.Size + 36, TextStyle.Mono(20, 500, Dark ? "#9DB4DD" : "$muted") with { Upper = true, Tracking = 0.18f, Align = TextAlign.Center }, sp);
            }
        }
    }
}

[SceneComponent("CallToAction", "Closing scene: logo, headline, a call-to-action button that a cursor clicks, and the website address.",
    Category = "brand", Keywords = "outro ending cta call to action contact website button")]
public sealed class CallToAction : Component
{
    [Prop("Headline lines.")] public List<string> Lines { get; set; } = ["Make something.", "Make it move."];
    [Prop("Indexes of lines in the accent colour.")] public List<int> Highlight { get; set; } = [1];
    [Prop("Button label.")] public string Button { get; set; } = "Get started";
    [Prop("Website shown under the button.")] public string? Url { get; set; } = "example.com";
    [Prop("Show the logo above the headline.")] public bool ShowLogo { get; set; } = true;
    [Prop("Animate a cursor clicking the button.")] public bool Cursor { get; set; } = true;
    [Prop("Light text for dark backgrounds.")] public bool Dark { get; set; }

    public override double DefaultDuration => 5.5;

    public override void Render(SceneContext ctx)
    {
        var g = ctx.G;
        var ink = Dark ? "#FFFFFF" : "$ink";
        var cx = ctx.W / 2;
        var size = ctx.Portrait ? 76f : 92f;
        var y = ctx.H / 2 - 250;
        if (ShowLogo)
        {
            var lh = 96f;
            var lw = g.LogoWidth(lh);
            var lp = ctx.In(0.05, 0.7);
            g.DrawLogo(cx - lw / 2, y - 40 + (1 - lp) * 20, lh, Dark ? "#FFFFFF" : "$navy", Gfx.LogoPart.Full, lp);
            y += 110;
        }
        double start = 0.35;
        for (int i = 0; i < Lines.Count; i++)
        {
            var hl = Highlight.Contains(i);
            g.Reveal(Lines[i], cx, y, TextStyle.Sans(size, 600, hl ? (Dark ? "#7FA8F0" : "$primary") : ink) with { Align = TextAlign.Center, Tracking = -0.025f }, ctx.T, start, 0.07, 0.6);
            start += 0.3;
            y += size * 1.1f;
        }

        // Button
        var bp = ctx.In(1.2, 0.6, Ease.OutBack);
        var track = new CursorTrack().Start(1.6, cx + 380, y + 260).ClickAt(2.7, cx + 40, y + 98, 0.9).Hide(4.6);
        var pressed = Cursor ? track.Press(ctx.T) : 0;
        var clicked = Cursor && track.ClickedBy(ctx.T);
        var btnStyle = TextStyle.Sans(34, 600, "#FFFFFF");
        var tw = g.Measure(Button, btnStyle);
        var bw = tw + 120; var bh = 84f;
        using (g.Transform(0, 0, (0.8f + 0.2f * bp) * (1 - 0.04f * pressed), 0, cx, y + 98))
        {
            var rect = new SKRect(cx - bw / 2, y + 98 - bh / 2, cx + bw / 2, y + 98 + bh / 2);
            g.Shadow(rect, 12, 30, 12, ctx.C("$navy", 0.25f * bp));
            var fill = clicked ? Gfx.Mix(ctx.C(Dark ? "$primary" : "$navy"), ctx.C(Dark ? "$primaryDeep" : "$primary"), M.Pulse(ctx.T, track.ClickTime(0), 0.8)) : ctx.C(Dark ? "$primary" : "$navy");
            g.RoundRect(rect, 12, fill.WithAlpha((byte)(255 * M.Clamp01(bp))));
            g.Text(Button, rect.Left + 44, rect.MidY, btnStyle with { Anchor = TextAnchor.Middle }, M.Clamp01(bp));
            g.Icon(IconKind.ArrowRight, rect.Right - 46, rect.MidY, 30, "#FFFFFF", 2.4f, M.Clamp01(bp));
        }
        if (Url != null)
        {
            var up = ctx.In(1.6, 0.6);
            g.Text(Url, cx, y + 190 + (1 - up) * 10, TextStyle.Mono(30, 500, Dark ? "#9DB4DD" : "$slate") with { Align = TextAlign.Center }, up);
        }
        if (Cursor) track.Draw(g, ctx.T, 1.4f);
    }
}

[SceneComponent("Watermark", "Small logo in a corner for the whole video.", Kind = "overlay", Category = "overlay")]
public sealed class Watermark : Component
{
    [Prop("Corner: topLeft, topRight, bottomLeft, bottomRight.")] public string Corner { get; set; } = "bottomRight";
    [Prop("Logo colour.")] public string Color { get; set; } = "$navy/55";
    [Prop("Logo height.")] public float Height { get; set; } = 34;

    public override void Render(SceneContext ctx)
    {
        var w = ctx.G.LogoWidth(Height);
        var m = 48f;
        var x = Corner.Contains("Left", StringComparison.OrdinalIgnoreCase) ? m : ctx.W - m - w;
        var y = Corner.StartsWith("top", StringComparison.OrdinalIgnoreCase) ? m : ctx.H - m - Height;
        ctx.G.DrawLogo(x, y, Height, Color);
    }
}

[SceneComponent("ProgressLine", "Thin progress bar along the bottom edge for the whole video.", Kind = "overlay", Category = "overlay")]
public sealed class ProgressLine : Component
{
    [Prop("Bar colour.")] public string Color { get; set; } = "$primary";
    [Prop("Bar thickness.")] public float Thickness { get; set; } = 5;

    public override void Render(SceneContext ctx)
    {
        using var p = new SKPaint { Color = ctx.C(Color) };
        ctx.Canvas.DrawRect(0, ctx.H - Thickness, ctx.W * ctx.Progress, Thickness, p);
    }
}
