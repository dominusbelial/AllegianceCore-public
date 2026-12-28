using System;
using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Screens;

/// <summary>
/// MA-013 — the joystick page as a panel frame, so every skin draws it. Devices and their live
/// values stay at the top, the rows to bind scroll below, the keys are at the bottom. Text is
/// cut to its column, so nothing overlaps in a small window.
/// </summary>
public static partial class PanelScreenFrames
{
    private static readonly HudInk JoyTrack = new(0.10f, 0.20f, 0.21f, 0.90f);
    private static readonly HudInk JoyFill = new(0.24f, 0.70f, 0.62f, 0.95f);

    public static ScreenPanelFrame JoystickFrame(JoystickBindingPage page, Viewport viewport, SpriteFont small)
    {
        const float padding = 18f, line = 20f;
        float w = viewport.Width, h = viewport.Height;
        float panelW = MathF.Min(w * 0.94f, 1240f), panelH = h * 0.92f;
        float panelX = (w - panelW) / 2f, panelY = (h - panelH) / 2f;
        float x = panelX + padding, inner = panelW - 2f * padding;
        float scale = inner < 900f ? 0.82f : 1f;   // so a small window shows whole lines

        var fills = new List<ScreenFill>();
        AddPanel(fills, panelX, panelY, panelW, panelH, BindPanel, BindBorder, 1f, 2f);
        var rows = new List<PanelTextRow>();

        void Put(string text, float left, float y, float width, Color ink, ScreenInkRole role,
            bool selected = false, string id = "")
        {
            string fitted = TeamPaneRenderer.Fit(ScoreboardLayout.AsciiSafe(text),
                value => Measure(small, value).X * scale, width);
            var size = Measure(small, fitted) * scale;
            rows.Add(new(id, fitted, new Vector2(left, y), new RectangleF(left, y, size.X, size.Y),
                false, scale, ink, role, selected, false, width));
        }
        void Select(float y) => fills.Add(new(new RectangleF(x - 4f, y, inner + 8f, line - 2f), BindSel, "selection"));

        float y = panelY + 8f;
        Put(page.Phase switch
        {
            JoystickPagePhase.Capture => "JOYSTICK - waiting for " + JoystickBindingPage.RowLabel(page.Selected),
            JoystickPagePhase.Conflict => "JOYSTICK - already in use",
            _ => "JOYSTICK" + (page.Changed ? " - unsaved changes" : ""),
        }, x, y, inner, BindHeader, ScreenInkRole.Title);
        y += line + 4f;
        if (page.FileError is { } error)
        {
            Put($"{JoystickBindingFile.FileName} cannot be used, and was not changed: {error}", x, y, inner,
                BindWarn, ScreenInkRole.Warning);
            y += line;
        }

        // ── devices, with what moves ─────────────────────────────────────────
        float bottom = panelY + panelH - 3f * line - 8f;
        var devices = page.Devices;
        if (devices.Count == 0)
        {
            Put(JoystickBindingPage.NoDevices, x, y, inner, BindDesc, ScreenInkRole.Body);
            y += line;
        }
        int shown = Math.Clamp((int)((bottom - y) * 0.45f / (2f * line + 6f)), 1, Math.Max(1, devices.Count));
        int selectedDevice = page.Selected.IsDevice
            ? Math.Max(0, devices.ToList().FindIndex(d => d.Index == page.Selected.DeviceIndex)) : 0;
        int firstDevice = Math.Clamp(selectedDevice - shown + 1, 0, Math.Max(0, devices.Count - shown));
        float half = inner * 0.5f;
        for (int i = firstDevice; i < Math.Min(devices.Count, firstDevice + shown); i++)
        {
            var d = devices[i];
            bool selected = page.Selected.IsDevice && i == selectedDevice;
            if (selected) Select(y);
            Put($"[{i + 1}] {(string.IsNullOrWhiteSpace(d.Name) ? "(no name)" : d.Name)}", x, y, half - 12f,
                BindDesc, ScreenInkRole.Body, selected, "joystick.device");
            Put(page.ProfileLabel(d.Name), x + half, y, half, BindKey, ScreenInkRole.Highlight);
            y += line;

            float axisW = d.Axes.Count == 0 ? 0f : MathF.Min(76f, inner * 0.62f / d.Axes.Count);
            for (int a = 0; a < d.Axes.Count; a++)
            {
                float left = x + a * axisW, value = JoystickBindingResolver.Normalize(d.Axes, a, false);
                float track = axisW - 8f, middle = left + track / 2f;
                fills.Add(new(new RectangleF(left, y + 21f, track, 3f), JoyTrack, "axis"));
                float length = MathF.Abs(value) * track / 2f;
                if (length >= 0.5f)
                    fills.Add(new(new RectangleF(value < 0f ? middle - length : middle, y + 21f, MathF.Max(1f, length), 3f),
                        JoyFill, "axis.value"));
                Put($"{a}:{MathF.Round(value * 100f):0}", left, y, track, BindNote, ScreenInkRole.Dim);
            }
            float after = d.Axes.Count * axisW + 8f;
            Put(JoystickBindingPage.PressedLabel(d), x + after, y, inner - after, BindKey, ScreenInkRole.Highlight);
            y += line + 6f;
        }
        if (devices.Count > shown)
        {
            Put($"{devices.Count - shown} more: move the cursor up to them", x, y, inner, BindNote, ScreenInkRole.Dim);
            y += line;
        }
        y += 4f;

        // ── the rows to bind ─────────────────────────────────────────────────
        var list = new List<(string? Header, JoystickPageRow Row)>();
        foreach (var row in page.Rows)
        {
            if (row.IsDevice) continue;
            if (list.Count == 0) list.Add(("AXES", default));
            else if (row.Command is not null && list[^1].Row.Role is not null) list.Add(("BUTTONS AND HATS", default));
            list.Add((null, row));
        }
        int visible = Math.Max(1, (int)((bottom - y) / line));
        int at = Math.Max(0, list.FindIndex(r => r.Header is null && r.Row == page.Selected));
        int first = Math.Clamp(at - visible / 2, 0, Math.Max(0, list.Count - visible));
        float bindX = x + inner * 0.29f, liveX = x + inner * 0.78f;
        for (int i = first; i < Math.Min(list.Count, first + visible); i++, y += line)
        {
            var (header, row) = list[i];
            if (header is not null)
            {
                Put(header, x, y, inner, BindGroup, ScreenInkRole.Title);
                continue;
            }
            bool selected = row == page.Selected;
            if (selected) Select(y);
            Put(JoystickBindingPage.RowLabel(row), x, y, bindX - x - 12f, BindDesc, ScreenInkRole.Body, selected, "joystick.row");
            string bound = selected && page.Phase == JoystickPagePhase.Capture ? "???" : page.BindingLabel(row);
            Put(bound.Length > 0 ? bound : "-", bindX, y, liveX - bindX - 12f, BindKey, ScreenInkRole.Highlight);
            Put(page.LiveLabel(row), liveX, y, x + inner - liveX, BindHeader, ScreenInkRole.Highlight);
        }

        // ── message and keys ─────────────────────────────────────────────────
        bool asks = page.Phase is not (JoystickPagePhase.Browse or JoystickPagePhase.Closed);
        Put(page.Message, x, bottom + 6f, inner, asks ? BindWarn : BindDesc,
            asks ? ScreenInkRole.Warning : ScreenInkRole.Body);
        var (keys, more) = page.Phase switch
        {
            JoystickPagePhase.Browse => ("Enter = bind  A = add another  Del = clear  I = invert  Left/Right = dead zone",
                "Up/Down = move  R = reset to built-in  Space = save  Esc = back"),
            JoystickPagePhase.Capture => ("Esc = cancel", ""),
            JoystickPagePhase.Conflict when page.CanKeepBoth => ("Y = use it here only   B = use it for both   N = cancel", ""),
            _ => ("Y = yes   N = no", ""),
        };
        Put(keys, x, bottom + 6f + line, inner, BindNote, ScreenInkRole.Dim);
        Put(more, x, bottom + 6f + 2f * line, inner, BindNote, ScreenInkRole.Dim);

        return new ScreenPanelFrame(viewport, Joystick, new RectangleF(panelX, panelY, panelW, panelH),
            fills, rows, Inks(BindHeader, BindDesc, BindNote));
    }

    public const string Joystick = "joystick";
}
