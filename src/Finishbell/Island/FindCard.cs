using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>The search: a line to type in, what kind of thing to look for, and what was found below it. Pictures are shown as pictures.</summary>
sealed partial class View
{
    public const float FindW = 584, FieldH = 50, KindH = 34, FoundH = 46, FootH = 30, TileH = 116; const int Across = 5, MaxFound = 7; public const float FieldText = 17;
    static readonly Font FieldFont = new(Face.Text, FieldText), FoundFont = new(Face.Text, 13.5f, FontWeight.SemiBold), KindFont = new(Face.Text, 12.5f, FontWeight.SemiBold);
    public Find? Finder; bool Finding => Finder is { On: true };
    static readonly (Only Kind, string Name)[] Kinds = [(Only.All, "All"), (Only.Apps, "Apps"), (Only.Files, "Files"), (Only.Folders, "Folders"), (Only.Images, "Images")];
    /// <summary>Where the text is typed, on the canvas. It stays put while the card below it grows and shrinks.</summary>
    public Rect Field => new(Goal.X + 52, Goal.Y + 8, FindW - 52 - 20, FieldH - 10);

    static bool Head(Find f, int i) => f.Rows[i].Sort == Sort.Inside && (i == 0 || f.Rows[i - 1].Sort != Sort.Inside) || f.Rows[i].Near && (i == 0 || !f.Rows[i - 1].Near);
    /// <summary>Which rows fit, so that the selected one is among them.</summary>
    (int From, int To, float H) Visible(Find f)
    {
        if (f.Grid) { int rows = (f.Rows.Count + Across - 1) / Across, at = f.At / Across; if (f.Top > at) f.Top = at; if (f.Top < at - 2) f.Top = at - 2; f.Top = Math.Clamp(f.Top, 0, Math.Max(0, rows - 3)); return (f.Top * Across, Math.Min(f.Rows.Count, (f.Top + 3) * Across), Math.Min(3, rows - f.Top) * TileH); }
        f.Top = Math.Clamp(f.Top, 0, Math.Max(0, f.Rows.Count - MaxFound)); if (f.At < f.Top) f.Top = f.At; if (f.At >= f.Top + MaxFound) f.Top = f.At - MaxFound + 1;
        int to = Math.Min(f.Rows.Count, f.Top + MaxFound); float h = 0; for (int i = f.Top; i < to; i++) h += FoundH + (Head(f, i) ? 24 : 0); return (f.Top, to, h);
    }
    Vector2 FindSize(Find f) => new(FindW, FieldH + KindH + (Low ? MaxFound * FoundH + 48 : f.Rows.Count == 0 ? f.Text.Trim().Length > 0 || f.Grid ? 54 : 0 : Visible(f).H) + 4 + FootH);

    /// <summary>The wheel moves the list, not the selection, unless that would leave the screen.</summary>
    public bool FindScroll(float d)
    {
        if (!Open || !Finding || Finder is not { } f) return false; int step = f.Grid ? 1 : 2, n = f.Grid ? (f.Rows.Count + Across - 1) / Across - 3 : f.Rows.Count - MaxFound; f.Top = Math.Clamp(f.Top + (d < 0 ? step : -step), 0, Math.Max(0, n));
        int k = f.Grid ? Across : 1, room = f.Grid ? 3 : MaxFound; f.At = Math.Clamp(f.At, f.Top * k, Math.Max(f.Top * k, Math.Min(f.Rows.Count, (f.Top + room) * k) - 1)); _dirty = true; return true;
    }
    public void FindMove(int x, int y)
    {
        if (Finder is not { } f || f.Rows.Count == 0) return; int at = f.At + (f.Grid ? x + y * Across : y); if (!f.Grid && Math.Abs(y) == 1) at = (at + f.Rows.Count) % f.Rows.Count; else if (f.Grid && y > 0 && at >= f.Rows.Count && f.At / Across < (f.Rows.Count - 1) / Across) at = f.Rows.Count - 1; else if (f.Grid && (at < 0 || at >= f.Rows.Count)) return; f.At = Math.Clamp(at, 0, f.Rows.Count - 1); _dirty = true;
    }
    public void FindKind(int by) { if (Finder is { } f) { int i = Array.FindIndex(Kinds, k => k.Kind == f.Filter); f.Only_(Kinds[(i + by + Kinds.Length) % Kinds.Length].Kind); _dirty = true; } }

    void FindCard(Rect r)
    {
        if (Finder is not { } f) return; float x = r.X + 16, right = r.X + FindW - 16, y = r.Y + FieldH;
        _ui.Icon("\uE721", new(r.X + 30, r.Y + 28), 16, Ui.Dim); var field = new Rect(r.X + 52, r.Y + 8, FindW - 72, FieldH - 10); _ui.Text(f.Text.Length > 0 ? f.Text : "Search this PC", field, FieldFont, f.Text.Length > 0 ? Ui.White : Ui.Faint);
        float kx = x + 2; foreach (var (kind, name) in Kinds)
        {
            float w = _ui.Measure(name, KindFont).X + 24; var a = new Rect(kx, y, w, 26); bool on = f.Filter == kind; float h = MathF.Min(1, _ui.Area("only:" + kind, a, () => f.Only_(kind))); _ui.Round(a, 13, Ui.A(Ui.White, on ? 0.94f : 0.05f + 0.08f * h)); _ui.Text(name, a, KindFont, on ? Ui.Ink : Ui.A(Ui.White, 0.72f), Align.Center); kx += w + 6;
        }
        y += KindH; var (from, to, _) = Visible(f);
        if (f.Rows.Count == 0) { if (f.Text.Trim().Length > 0 || f.Grid) _ui.Text(f.Note.Length > 0 ? "Nothing yet" : "Nothing found", new Rect(x, y, FindW - 32, 54), BodyFont, Ui.Dim, Align.Center); }
        else if (f.Grid) for (int i = from; i < to; i++) Tile(f, i, new Rect(x + (i - from) % Across * ((FindW - 32 + 6) / Across), y + (i - from) / Across * TileH, (FindW - 32 + 6) / Across - 6, TileH - 6));
        else for (int i = from; i < to; i++) { if (Head(f, i)) { _ui.Text(f.Rows[i].Near ? "Similar names" : "Inside documents", new Rect(x + 6, y, 300, 24), SmallFont, Ui.Dim); y += 24; } FoundRow(f, i, new Rect(r.X + 8, y, FindW - 16, FoundH)); y += FoundH; }
        if (!f.Grid && f.Rows.Count > MaxFound) { float all = to - from, len = MathF.Max(24, (to - from) * FoundH * all / f.Rows.Count), top = r.Y + FieldH + KindH, span = MaxFound * FoundH - len; _ui.Round(new Rect(r.X + FindW - 6, top + span * f.Top / Math.Max(1, f.Rows.Count - MaxFound), 2.5f, len), 1.25f, Ui.A(Ui.White, 0.22f)); }

        var foot = new Rect(x + 6, r.Y + FindSize(f).Y - FootH - 2, FindW - 44, FootH); string left = f.Note.Length > 0 ? f.Note : f.Grid && f.Now is { } g ? $"{g.Title}  ·  {g.Detail}" : "";
        string keys = f.Now switch { null => "Tab changes what to look for", { IsFile: true } => f.Now.Sort == Sort.Folder ? "Enter opens  ·  Right arrow looks inside" : "Enter opens  ·  Ctrl Enter shows the folder", { Sort: Sort.Sum } => "Enter copies", { Sort: Sort.App } => "Enter opens  ·  Ctrl Shift Enter as administrator", { Sort: Sort.Window } => "Enter opens  ·  Ctrl Enter tells you when it is done", _ => "Enter opens" };
        float kw = left.Length > 60 ? 0 : _ui.Measure(keys, SmallFont).X; if (kw > 0) _ui.Text(keys, new Rect(foot.X + foot.Width - kw - 2, foot.Y, kw + 4, FootH), SmallFont, Ui.Faint); _ui.Text(left.Length > 0 ? left : f.Text.Length == 0 && f.Rows.Count > 0 && !f.Grid && f.Filter != Only.Apps ? "Used lately" : "", new Rect(foot.X, foot.Y, foot.Width - kw - 14, FootH), SmallFont, Ui.Dim);
    }

    void FoundRow(Find f, int i, Rect a)
    {
        var x = f.Rows[i]; bool on = i == f.At; _ui.Area("find:" + i, a, () => act.Choose(x, How.Open)); if (on) _ui.Round(a, 14, Ui.A(Ui.White, 0.11f));
        var box = new Rect(a.X + 12, a.Y + 8, 30, 30); Mark(x, box); float tx = a.X + 54, end = a.X + a.Width - 14;
        if (on && x.IsFile)
        {
            // What can be done with a file, next to the one that is selected.
            void B(string id, string glyph, How how) { _ui.IconButton(id, glyph, new(end - 10, a.Y + FoundH / 2), 14, () => act.Choose(x, how), 14, Ui.A(Ui.White, 0.8f)); end -= 32; }
            B("find-copy", "\uE8C8", How.Copy); if (set.Shelf) B("find-shelf", "\uE8B7", How.Shelf); if (set.Send && x.Sort != Sort.Folder) B("find-phone", "\uE8EA", How.Phone); B("find-show", "\uE838", How.Show); end -= 2;
        }
        else if (on && x.Window != 0) { _ui.IconButton("find-watch", "\uEA8F", new(end - 10, a.Y + FoundH / 2), 14, () => act.Watch(x.Window), 14, Ui.A(Ui.White, 0.8f)); end -= 34; }
        else if (x.Side.Length > 0) { float w = _ui.Measure(x.Side, SmallFont).X; _ui.Text(x.Side, new Rect(end - w, a.Y, w + 2, FoundH), SmallFont, Ui.Faint); end -= w + 12; }
        if (x.Detail.Length == 0) { _ui.Text(x.Title, new Rect(tx, a.Y, end - tx, FoundH), FoundFont, Ui.White); return; }
        if (x.Sort == Sort.Sum) { _ui.Text(x.Title, new Rect(tx, a.Y + 17, end - tx, 24), new Font(Face.Display, 17, FontWeight.SemiBold), Ui.White); _ui.Text(x.Detail, new Rect(tx, a.Y + 2, end - tx, 16), SmallFont, Ui.Dim); return; }
        _ui.Text(x.Title, new Rect(tx, a.Y + 4, end - tx, 20), FoundFont, Ui.White); _ui.Text(x.Detail, new Rect(tx, a.Y + 23, end - tx, 17), new Font(Face.Text, 12), Ui.Dim);
    }
    void Mark(Found x, Rect box)
    {
        var (b, none) = x.Glyph.Length == 0 ? act.Icon(x, 32) : default; if (b != null) { var s = b.Size; if (FileList.IsPicture(x.Title) && x.Sort != Sort.App && MathF.Abs(s.Width - s.Height) > 1) { _ui.Image(b, box, 6); return; } _ui.Image(b, box, 0); return; }
        string g = none ? "\uE7C3" : x.Glyph; if (g.Length == 0) return; _ui.Circle(new(box.X + 15, box.Y + 15), 15, Ui.A(Ui.White, 0.1f)); _ui.Icon(g, new(box.X + 15, box.Y + 15), 14, Ui.White);
    }
    void Tile(Find f, int i, Rect a)
    {
        var x = f.Rows[i]; bool on = i == f.At; _ui.Area("find:" + i, a, () => act.Choose(x, How.Open)); var p = new Rect(a.X, a.Y, a.Width, a.Height - 18);
        if (act.Icon(x, 160).Picture is { } b) { var s = b.Size; if (s.Width < 90 && s.Height < 90) _ui.Image(b, new Rect(p.X + (p.Width - 40) / 2, p.Y + (p.Height - 40) / 2, 40, 40), 0); else _ui.Image(b, p, 10); } else _ui.Round(p, 10, Ui.A(Ui.White, 0.05f));
        if (on) _ui.RoundLine(new Rect(p.X + 1, p.Y + 1, p.Width - 2, p.Height - 2), 9, Ui.White, 2); _ui.Text(x.Title, new Rect(a.X + 2, a.Y + a.Height - 17, a.Width - 4, 16), SmallFont, on ? Ui.White : Ui.Dim, Align.Center);
    }
}
enum How { Open, Show, Copy, CopyPath, Admin, Phone, Shelf }
