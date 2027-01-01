using System.Numerics;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>A short list with something to do about each line. Rows without a button are only told.</summary>
sealed partial class View
{
    const int MaxLines = 6;
    static Vector2 NoticeSize(Notice n) => new(416, 52 + Math.Min(MaxLines, n.Rows.Count) * 46 + 38);

    void NoticeCard(Notice n, Rect r)
    {
        float right = r.X + r.Width - Pad, x = r.X + Pad + 38, y = r.Y + 50; _ui.Text(n.Title, new Rect(x, r.Y + 17, right - x, 22), TitleFont, Ui.White);
        foreach (var l in n.Rows.Take(MaxLines))
        {
            float end = right;
            if (l.Do is { } go)
            {
                float h = _ui.Area($"note:{n.Key}:{l.Id}", new Rect(r.X + 8, y, r.Width - 16, 46), () => { go(); _dirty = true; }); if (h > 0.01f) _ui.Round(new Rect(r.X + 8, y, r.Width - 16, 46), 16, Ui.A(Ui.White, 0.07f * MathF.Min(1, h)));
                float w = _ui.Measure(l.Button, ButtonFont).X; _ui.Text(l.Button, new Rect(right - w - 2, y, w + 4, 46), ButtonFont, Ui.A(Ui.White, 0.72f + 0.28f * MathF.Min(1, h)), Align.Right); end -= w + 14;
            }
            _ui.Text(l.Title, new Rect(x, l.Detail.Length > 0 ? y + 4 : y + 13, end - x, 20), CompactFont, Ui.White); if (l.Detail.Length > 0) _ui.Text(l.Detail, new Rect(x, y + 22, end - x, 18), new Font(Face.Text, 12), Ui.Dim);
            y += 46;
        }
        float bx = r.X + Pad; TextLink("noteoff:" + n.Key, n.Dismiss, ref bx, y + 14, () => hub.Untell(n.Key, true)); if (n.Also is { } also) TextLink("notealso:" + n.Key, also.Label, ref bx, y + 14, also.Do);
    }
}
