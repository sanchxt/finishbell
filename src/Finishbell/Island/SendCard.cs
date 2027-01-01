using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>A code for the phone's camera, and what it can fetch from here.</summary>
sealed partial class View
{
    const float CodeW = 140; const int MaxOffers = 4;
    static float SendHead(Send.Link l) => l.Phone == null ? 20 + CodeW + 14 : 60;
    static Vector2 SendSize(Send.Link l) => new(416, SendHead(l) + Math.Min(MaxOffers, l.Items.Count) * 34 + (l.Items.Count > 0 ? 6 : 0) + 34 + 46);

    void SendCard(Send.Link l, Rect r)
    {
        float x = r.X + Pad, right = r.X + r.Width - Pad, y = r.Y + SendHead(l); var left = l.Ends - DateTime.UtcNow; string time = l.Busy > 0 ? "Stays open until this is done" : left.TotalSeconds < 60 ? "Closes in less than a minute" : $"Closes in {Math.Ceiling(left.TotalMinutes):0} min";
        if (l.Phone == null)
        {
            var tile = new Rect(x, r.Y + 20, CodeW, CodeW); _ui.Round(tile, 14, Ui.White); if (l.Code is { } code) Code(code, tile); float tx = x + CodeW + 18;
            _ui.Text("Scan with your phone", new Rect(tx, r.Y + 22, right - tx, 22), TitleFont, Ui.White);
            string how = DateTime.UtcNow - l.Started > TimeSpan.FromSeconds(30) ? "Does it not open? Both have to be on the same network, and Windows’ firewall has to let Finishbell through." : $"Its camera is enough. The phone has to be on {(l.Addresses[l.At].Name is "Wi-Fi" ? "the same Wi-Fi" : l.Addresses[l.At].Name)}. Use this only on networks you trust.";
            _ui.Text(how, new Rect(tx, r.Y + 47, right - tx, 72), BodyFont, Ui.Dim, Align.Left, true); _ui.Text(time, new Rect(tx, r.Y + 138, right - tx, 20), SmallFont, Ui.Faint);
        }
        else { _ui.Text("Your phone is connected", new Rect(x + 38, r.Y + 11, right - x - 38, 20), TitleFont, Ui.White); _ui.Text("Choose files or write something on it. " + time, new Rect(x + 38, r.Y + 30, right - x - 38, 18), new Font(Face.Text, 12), Ui.Dim); }

        int shown = l.Items.Count > MaxOffers ? MaxOffers - 1 : l.Items.Count;
        foreach (var i in l.Items.Take(shown))
        {
            _ui.Icon(i.Text.Length > 0 ? "\uE8D2" : "\uE8A5", new(x + 9, y + 17), 14, Ui.Dim); _ui.IconButton("unsend:" + i.Id, "\uE711", new(right - 8, y + 17), 9, () => act.Sender.Remove(i), 12, Ui.Dim); float end = right - 28;
            if (i.Taken) { Check(new(end - 7, y + 17), 7); end -= 22; } string size = i.Text.Length > 0 ? "" : Send.Size(i.Size); if (size.Length > 0) { float w = _ui.Measure(size, SmallFont).X; _ui.Text(size, new Rect(end - w, y, w + 2, 34), SmallFont, Ui.Faint); end -= w + 10; }
            _ui.Text(i.Name, new Rect(x + 28, y, end - x - 28, 34), BodyFont, Ui.White); y += 34;
        }
        if (l.Items.Count > shown) { _ui.Text($"And {l.Items.Count - shown} more", new Rect(x + 28, y, 200, 34), BodyFont, Ui.Dim); y += 34; }
        if (l.Items.Count > 0) y += 6;

        float half = (right - x - 8) / 2; _ui.Button("sendpick", "Choose files", new Rect(x, y, half, 34), false, act.Sender.Pick); _ui.Button("sendclip", "Add the clipboard", new Rect(x + half + 8, y, half, 34), false, act.Sender.AddClipboard); y += 34;
        float bx = x; TextLink("sendend", "Close", ref bx, y + 18, () => { act.Sender.Stop(); }); if (l.Phone == null && l.Addresses.Count > 1) TextLink("sendnext", "Another address", ref bx, y + 18, act.Sender.NextAddress);
        if (l.NoteUntil > DateTime.UtcNow) _ui.Text(l.Note, new Rect(bx, y + 10, right - bx, 26), new Font(Face.Text, 12), Ui.White, Align.Right);
    }

    /// <summary>Squares on whole pixels, or a camera sees thin lines between them.</summary>
    void Code(bool[,] m, Rect tile)
    {
        int n = m.GetLength(0); float s = _ui.G.Scale, px = MathF.Floor(tile.Width * s / (n + 5)) / s, x0 = MathF.Round((tile.X + (tile.Width - px * n) / 2) * s) / s, y0 = MathF.Round((tile.Y + (tile.Height - px * n) / 2) * s) / s;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (m[y, x]) { int k = x; while (k < n && m[y, k]) k++; _ui.Box(new Rect(x0 + x * px, y0 + y * px, (k - x) * px, px), Ui.Ink); x = k; }
    }
}
