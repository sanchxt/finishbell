using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Finishbell.Render;
using Finishbell.Services;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace Finishbell.Island;

/// <summary>
/// The approval card. Rules it keeps: the whole command is reachable and must have been scrolled through
/// before Allow works, Allow stays inert for a moment after the card settles, and nothing here ever
/// answers without a click or the dedicated shortcut.
/// </summary>
sealed partial class View
{
    const float ReqW = 452, MaxBody = 208;
    public static readonly TimeSpan ArmDelay = TimeSpan.FromMilliseconds(700), RiskDelay = TimeSpan.FromMilliseconds(1600); // longer when it cannot be undone

    Vector2 RequestSize(Request q)
    {
        if (q.Questions != null) return QuestionSize(q);
        float body = BodyHeight(q, out _);
        return new(ReqW, 62 + body + 10 + (q.Reason.Length > 0 ? 22 : 0) + (q.Risk != null ? RiskH(q) : 0) + 36 + 18);
    }

    static readonly Font RiskFont = new(Face.Text, 12.5f, FontWeight.SemiBold);
    float RiskH(Request q) => _ui.Measure(q.Risk!.Value.Line, RiskFont, ReqW - Pad * 2 - 24, true).Y + 10;

    float BodyHeight(Request q, out float full)
    {
        full = _ui.Measure(q.Body, CodeFont, ReqW - Pad * 2 - 24, true).Y;
        return Math.Clamp(full, 18, MaxBody) + 20;
    }

    /// <summary>1 when Allow may be pressed; between 0 and 1 while it is arming.</summary>
    public float Armed(Request q)
    {
        if (q.Settled is not { } t || !q.ReadToEnd) return 0;
        return (float)Math.Clamp((DateTime.UtcNow - t) / (q.Risk?.Level == 2 ? RiskDelay : ArmDelay), 0, 1);
    }

    /// <summary>Starts the arming clock only once the card is really on screen and still.</summary>
    public void Guard()
    {
        if (!Open || _slots.Count == 0 || _slots[0].Ref is not Request q) return;
        if (q.Settled is null && _panes.TryGetValue("card:request", out var p) && p.Current && p.P.X > 0.97) { q.Settled = DateTime.UtcNow; }
    }

    public bool ScrollRequest(float d)
    {
        if (!Open || _slots.Count == 0 || _slots[0].Ref is not Request q || q.ScrollMax <= 0) return false;
        q.Scroll = Math.Clamp(q.Scroll + d, 0, q.ScrollMax); if (q.Scroll >= q.ScrollMax - 2) q.ReadToEnd = true;
        _dirty = true; return true;
    }

    void RequestCard(Request q, Rect r)
    {
        if (q.Questions != null) { QuestionCard(q, r); return; }
        float right = r.X + r.Width - Pad;
        _ui.Text($"{q.Session.AgentName} wants to {q.Verb}", new Rect(r.X + Pad + 38, r.Y + 14, right - r.X - Pad - 80, 20), TitleFont, Ui.White);
        _ui.Text(q.Cwd, new Rect(r.X + Pad + 38, r.Y + 33, right - r.X - Pad - 80, 18), new Font(Face.Text, 12), Ui.Dim);
        if (hub.Requests.Count > 1) _ui.Text($"1 of {hub.Requests.Count}", new Rect(right - 60, r.Y + 14, 60, 20), SmallFont, Ui.Faint, Align.Right);

        float bh = BodyHeight(q, out float full);
        var box = new Rect(r.X + Pad, r.Y + 62, r.Width - Pad * 2, bh);
        _ui.Round(box, 14, Ui.A(Ui.White, 0.08f));
        q.ScrollMax = MathF.Max(0, full - (bh - 20)); if (q.ScrollMax <= 1) q.ReadToEnd = true;
        _ui.ScrollText(q.Body, new Rect(box.X + 12, box.Y + 10, box.Width - 24, bh - 20), CodeFont, Ui.White, q.Scroll);
        if (q.ScrollMax > 1)
        {
            float track = bh - 16, th = MathF.Max(24, track * (bh - 20) / full);
            _ui.Round(new Rect(box.X + box.Width - 7, box.Y + 8 + (track - th) * q.Scroll / q.ScrollMax, 3, th), 1.5f, Ui.A(Ui.White, 0.35f));
        }
        float y = box.Y + bh + 10;
        if (q.Reason.Length > 0) { _ui.Text(q.Reason, new Rect(r.X + Pad + 2, y - 4, r.Width - Pad * 2, 20), new Font(Face.Text, 12), Ui.Dim); y += 22; }

        // What cannot be undone is said in full strength; the rest is only good to know.
        if (q.Risk is { } k) { float h = RiskH(q); var col = k.Level == 2 ? Ui.White : Ui.Dim; _ui.Icon(k.Level == 2 ? "\uE7BA" : "\uE946", new(r.X + Pad + 9, y + 8), 13, col); _ui.Text(k.Line, new Rect(r.X + Pad + 24, y - 1, r.Width - Pad * 2 - 24, h), k.Level == 2 ? RiskFont : new Font(Face.Text, 12.5f), col, Align.Left, true); y += h; }

        float half = (r.Width - Pad * 2 - 10) / 2;
        _ui.Button("deny", "Deny", new Rect(r.X + Pad, y, half, 36), false, () => act.Answer(q, false));
        float arm = Armed(q);
        string label = q.ReadToEnd ? "Allow once" : "Scroll to read it all";
        _ui.Button("allow", label, new Rect(r.X + Pad + half + 10, y, half, 36), true, () => { if (Armed(q) >= 1) act.Answer(q, true); }, q.ReadToEnd ? arm : 0);
        _ui.IconButton("later", "\uE8A7", new(right - 10, r.Y + 27), 13, () => { act.Release(q); act.JumpSession(q.Session); }, 14, Ui.Dim);
    }

    // ---- questions ----

    static JsonObject? Question(Request q) => q.Questions?["questions"] is JsonArray a && q.Step < a.Count ? a[q.Step] as JsonObject : null;
    static List<(string Label, string Desc)> Options(JsonObject o) => o["options"] is JsonArray a ? [.. a.Select(x => (Hub.Str(x, "label") ?? "", Hub.Str(x, "description") ?? "")).Take(5)] : [];
    static bool Multi(JsonObject o) => o["multiSelect"] is JsonValue v && v.TryGetValue(out bool b) && b || o["multiple"] is JsonValue m && m.TryGetValue(out bool c) && c;
    static bool Own(JsonObject o) => !(o["custom"] is JsonValue v && v.TryGetValue(out bool b) && !b); // some questions only take what is offered
    const float TypeH = 66;

    Vector2 QuestionSize(Request q)
    {
        if (Question(q) is not { } o) return new(ReqW, 120);
        float h = _ui.Measure(Hub.Str(o, "question") ?? "", BodyFont, ReqW - Pad * 2, true).Y;
        return new(ReqW, 58 + h + 12 + Options(o).Count * 50 + (q.Typing ? TypeH + 52 : (Own(o) ? 50 : 0) + (Multi(o) ? 46 : 0)) + 34);
    }

    void QuestionCard(Request q, Rect r)
    {
        if (Question(q) is not { } o) return;
        float right = r.X + r.Width - Pad; var opts = Options(o); bool multi = Multi(o); string text = Hub.Str(o, "question") ?? "";
        int total = (q.Questions!["questions"] as JsonArray)!.Count;
        _ui.Text($"{q.Session.AgentName} has a question", new Rect(r.X + Pad + 38, r.Y + 14, 300, 20), TitleFont, Ui.White);
        _ui.Text(q.Session.Project + (total > 1 ? $"  ·  {q.Step + 1} of {total}" : ""), new Rect(r.X + Pad + 38, r.Y + 33, 300, 18), new Font(Face.Text, 12), Ui.Dim);
        float h = _ui.Measure(text, BodyFont, r.Width - Pad * 2, true).Y;
        _ui.Text(text, new Rect(r.X + Pad, r.Y + 62, r.Width - Pad * 2, h + 4), BodyFont, Ui.White, Align.Left, true);
        float y = r.Y + 62 + h + 10; bool ready = q.Settled is { } t && DateTime.UtcNow - t > ArmDelay;
        for (int i = 0; i < opts.Count; i++)
        {
            var (label, desc) = opts[i]; var a = new Rect(r.X + Pad, y, r.Width - Pad * 2, 44); bool on = q.Picked.Contains(label);
            float hv = _ui.Area($"opt{q.Step}:{i}", a, () =>
            {
                if (q.Settled is not { } s || DateTime.UtcNow - s < ArmDelay) return;
                if (multi) { if (!q.Picked.Remove(label)) q.Picked.Add(label); _dirty = true; }
                else Next(q, text, [label]);
            });
            _ui.Round(a, 13, on ? Ui.A(Ui.White, 0.26f) : Ui.A(Ui.White, 0.08f + 0.07f * MathF.Min(1, hv)));
            bool d = desc.Length > 0; float k = ready ? 1 : 0.6f;
            _ui.Text(label, new Rect(a.X + 14, a.Y + (d ? 4 : 0), a.Width - 28, d ? 19 : 44), CompactFont, Ui.A(Ui.White, k));
            if (d) _ui.Text(desc, new Rect(a.X + 14, a.Y + 22, a.Width - 28, 17), SmallFont, Ui.A(Ui.White, 0.6f * k));
            y += 50;
        }
        if (q.Typing)
        {
            var box = new Rect(r.X + Pad, y, r.Width - Pad * 2, TypeH); _ui.Round(box, 8, Ui.A(Ui.White, 0.15f)); _ui.Area("typebox", box, () => act.Type(q, true)); y += TypeH + 8; // the text field itself lies on top of this
            float half = (r.Width - Pad * 2 - 10) / 2; _ui.Button("typeback", "Back", new Rect(r.X + Pad, y, half, 36), false, () => act.Type(q, false)); _ui.Button("typesend", "Send", new Rect(r.X + Pad + half + 10, y, half, 36), true, () => Typed(q)); y += 44;
        }
        else if (Own(o))
        {
            var a = new Rect(r.X + Pad, y, r.Width - Pad * 2, 44); float hv = _ui.Area("type", a, () => act.Type(q, true)); _ui.Round(a, 13, Ui.A(Ui.White, 0.08f + 0.07f * MathF.Min(1, hv)));
            _ui.Icon("\uE70F", new(a.X + 22, a.Y + 22), 13, Ui.Dim); _ui.Text(q.Draft.Length > 0 ? q.Draft.Replace('\n', ' ') : "Type your own answer", new Rect(a.X + 40, a.Y, a.Width - 54, 44), CompactFont, Ui.A(Ui.White, q.Draft.Length > 0 ? 1 : 0.72f)); y += 50;
        }
        if (multi && !q.Typing) { _ui.Button("qdone", "Done", new Rect(r.X + Pad, y, r.Width - Pad * 2, 36), true, () => Next(q, text, q.Picked), q.Picked.Count > 0 ? 1 : 0); y += 46; }
        float x = r.X + Pad + 2;
        TextLink("other", "Answer in " + (q.Session.Desktop ? "the app" : "the terminal"), ref x, y + 6, () => { act.Release(q); act.JumpSession(q.Session); });
    }

    /// <summary>What was typed is the answer. Where several may be chosen, it joins the ones that are.</summary>
    public void Typed(Request q)
    {
        string own = q.Draft.Trim(); if (Question(q) is not { } o || !q.Typing || own.Length == 0) return;
        Next(q, Hub.Str(o, "question") ?? "", Multi(o) ? [.. Options(o).Select(x => x.Label).Where(q.Picked.Contains), own] : [own]);
    }

    void Next(Request q, string question, IEnumerable<string> answer)
    {
        q.Answers[question] = [.. answer]; q.Picked.Clear(); q.Step++; q.Typing = false; q.Draft = "";
        if (Question(q) is null) act.AnswerQuestion(q);
        else { q.Settled = DateTime.UtcNow; _dirty = true; }
    }

    /// <summary>
    /// Makes invisible or direction-changing characters visible, so what is shown is what would run.
    /// </summary>
    public static string Reveal(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var r in s.Replace("\r\n", "\n").EnumerateRunes())
        {
            int v = r.Value;
            if (v == '\n') b.Append('\n');
            else if (v == '\t') b.Append("    ");
            else if (v < 32 || v is >= 0x7F and < 0xA0 or 0xAD or 0x061C or 0x180E or (>= 0x200B and <= 0x200F) or (>= 0x2028 and <= 0x202E) or (>= 0x2060 and <= 0x206F) or 0xFEFF or (>= 0xE0000 and <= 0xE0FFF))
                b.Append($"⟨U+{v:X4}⟩");
            else b.Append(r.ToString());
        }
        return b.ToString();
    }
}
