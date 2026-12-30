// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Office.Docx;
using PdfEzermester.Core.Office.Pptx;
using PdfEzermester.Core.Pdf;
using PdfSharp.Drawing;
using OColors = PdfEzermester.Core.Office.Colors;

namespace PdfEzermester.Core.Render;

/// <summary>PowerPoint to PDF: every slide that is not hidden becomes a page of the slide's size.</summary>
internal static class PptxRenderer
{
    private static readonly Dictionary<string, string> DefaultMap = new()
    {
        ["bg1"] = "lt1", ["tx1"] = "dk1", ["bg2"] = "lt2", ["tx2"] = "dk2",
        ["accent1"] = "accent1", ["accent2"] = "accent2", ["accent3"] = "accent3", ["accent4"] = "accent4",
        ["accent5"] = "accent5", ["accent6"] = "accent6", ["hlink"] = "hlink", ["folHlink"] = "folHlink",
    };

    public static void Render(string input, string output, Progress progress, CancellationToken ct, FontSet? fonts = null)
    {
        fonts ??= new FontSet();
        using var pkg = OoxmlPackage.OpenChecked(input);
        var pres = new PptxReader(pkg).Read(ct);
        progress(0.1);
        var visible = pres.Slides.Where(s => !s.Slide.Hidden).ToList();
        if (visible.Count == 0)
        {
            throw new OfficeException(OfficeProblem.Empty, "no visible slide");
        }
        using var pictures = new PictureCache(part => pkg.Bytes(part));
        using var pdf = new PdfOutput(Path.GetFileNameWithoutExtension(input));
        for (var i = 0; i < visible.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var set = visible[i];
            pdf.Page(pres.Width, pres.Height, canvas => new SlidePainter(pres, set, pictures, fonts).Paint(canvas));
            progress(0.1 + (i + 1.0) / visible.Count * 0.85);
        }
        pdf.Save(output);
        progress(1);
    }

    private enum Context
    {
        Master,
        Layout,
        Slide,
    }

    private sealed class SlidePainter
    {
        private readonly Presentation _pres;
        private readonly SlidePart _slide;
        private readonly SlidePart? _layout;
        private readonly SlidePart? _master;
        private readonly PictureCache _pictures;
        private readonly FontSet _fonts;
        private readonly Dictionary<string, string> _clrMap;
        private int _depth;

        public SlidePainter(Presentation pres, SlideSet set, PictureCache pictures, FontSet fonts)
        {
            _pres = pres;
            _slide = set.Slide;
            _layout = set.Layout;
            _master = set.Master;
            _pictures = pictures;
            _fonts = fonts;
            _clrMap = new Dictionary<string, string>(_master?.ClrMap ?? DefaultMap);
            foreach (var map in new[] { _layout?.ClrMap, _slide.ClrMap })
            {
                if (map is null)
                {
                    continue;
                }
                foreach (var (k, v) in map)
                {
                    _clrMap[k] = v;
                }
            }
        }

        public void Paint(PdfCanvas canvas)
        {
            PaintBackground(canvas, _slide.Background ?? _layout?.Background ?? _master?.Background);
            var showMaster = _slide.ShowMasterShapes && (_layout?.ShowMasterShapes ?? true);
            if (showMaster && _master is not null)
            {
                foreach (var s in _master.Shapes)
                {
                    if (!IsPlaceholder(s))
                    {
                        DrawItem(canvas, s, Context.Master);
                    }
                }
            }
            if (_slide.ShowMasterShapes && _layout is not null)
            {
                foreach (var s in _layout.Shapes)
                {
                    if (!IsPlaceholder(s))
                    {
                        DrawItem(canvas, s, Context.Layout);
                    }
                }
            }
            foreach (var s in _slide.Shapes)
            {
                DrawItem(canvas, s, Context.Slide);
            }
        }

        private static bool IsPlaceholder(ShapeItem s) => s is ShapeItem.Sp { Ph: not null } or ShapeItem.Pic { Ph: not null };

        // ---------------------------------------------------------------------------------- Colours

        private int? Color(ColorSpec? spec, int? placeholderColor = null)
        {
            if (spec is null)
            {
                return null;
            }
            int c;
            if (spec.Rgb is int rgb)
            {
                c = rgb;
            }
            else if (spec.Scheme == "phClr")
            {
                c = placeholderColor ?? OColors.Black;
            }
            else if (spec.Scheme is string scheme)
            {
                var name = _clrMap.TryGetValue(scheme, out var mapped) ? mapped : scheme;
                c = _pres.Theme.Colors[name] ?? _pres.Theme.Colors[scheme] ?? OColors.Black;
            }
            else
            {
                c = OColors.Black;
            }
            float lumMod = 1, lumOff = 0;
            var hasLum = false;
            foreach (var (m, v) in spec.Mods)
            {
                switch (m)
                {
                    case "lumMod":
                        lumMod = v;
                        hasLum = true;
                        break;
                    case "lumOff":
                        lumOff = v;
                        hasLum = true;
                        break;
                    case "tint":
                        c = OColors.DrawingTint(c, v);
                        break;
                    case "shade":
                        c = OColors.Shade(c, v);
                        break;
                    case "satMod":
                        c = OColors.SatMod(c, v);
                        break;
                    case "alpha":
                        c = OColors.WithAlpha(c, v);
                        break;
                }
            }
            if (hasLum)
            {
                c = OColors.Lum(c, lumMod, lumOff);
            }
            return c;
        }

        private void PaintBackground(PdfCanvas canvas, Background? bg)
        {
            var rect = new XRect(0, 0, _pres.Width, _pres.Height);
            if (bg?.Fill is FillSpec fill)
            {
                var path = new XGraphicsPath();
                path.AddRectangle(rect);
                FillShape(canvas, path, rect, fill, null);
                return;
            }
            canvas.FillRect(rect, Color(bg?.RefColor) ?? OColors.White);
        }

        // ---------------------------------------------------------------------------------- Shapes

        private void DrawItem(PdfCanvas canvas, ShapeItem item, Context ctx)
        {
            if (_depth > 64)
            {
                return;
            }
            _depth++;
            canvas.Save();
            try
            {
                switch (item)
                {
                    case ShapeItem.Sp sp:
                        DrawSp(canvas, sp, ctx);
                        break;
                    case ShapeItem.Pic pic:
                        DrawPic(canvas, pic);
                        break;
                    case ShapeItem.Group g:
                        DrawGroup(canvas, g, ctx);
                        break;
                    case ShapeItem.Tbl t when t.Xfrm is not null:
                        DrawTable(canvas, t.Xfrm, t.Table);
                        break;
                    case ShapeItem.Diagram d when d.Xfrm is not null:
                        canvas.Translate(d.Xfrm.X, d.Xfrm.Y);
                        foreach (var s in d.Shapes)
                        {
                            DrawItem(canvas, s, ctx);
                        }
                        break;
                }
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or OverflowException)
            {
                // One shape that cannot be drawn does not spoil the slide.
            }
            finally
            {
                canvas.Restore();
                _depth--;
            }
        }

        private static void WithXfrm(PdfCanvas canvas, Xfrm x, Action<XRect> draw)
        {
            var rect = new XRect(x.X, x.Y, Math.Max(0, x.W), Math.Max(0, x.H));
            var cx = rect.X + rect.Width / 2;
            var cy = rect.Y + rect.Height / 2;
            canvas.Save();
            if (x.Rot != 0)
            {
                canvas.Rotate(x.Rot, cx, cy);
            }
            if (x.FlipH || x.FlipV)
            {
                canvas.ScaleAt(x.FlipH ? -1 : 1, x.FlipV ? -1 : 1, cx, cy);
            }
            draw(rect);
            canvas.Restore();
        }

        private void DrawGroup(PdfCanvas canvas, ShapeItem.Group g, Context ctx)
        {
            var x = g.Xfrm;
            canvas.Save();
            if (x is not null && g.ChExt.W > 0 && g.ChExt.H > 0)
            {
                if (x.Rot != 0)
                {
                    canvas.Rotate(x.Rot, x.X + x.W / 2, x.Y + x.H / 2);
                }
                canvas.Translate(x.X, x.Y);
                canvas.Scale(x.W / g.ChExt.W, x.H / g.ChExt.H);
                canvas.Translate(-g.ChOff.X, -g.ChOff.Y);
            }
            foreach (var c in g.Children)
            {
                DrawItem(canvas, c, ctx);
            }
            canvas.Restore();
        }

        /// <summary>The placeholders of the layout and of the master this slide placeholder takes its looks from.</summary>
        private (ShapeItem.Sp? Layout, ShapeItem.Sp? Master) Inherited(Placeholder ph)
        {
            ShapeItem.Sp? Find(SlidePart? part, bool byType)
            {
                if (part is null)
                {
                    return null;
                }
                var sps = part.Shapes.OfType<ShapeItem.Sp>().Where(s => s.Ph is not null).ToList();
                if (!byType && ph.Idx is not null && sps.FirstOrDefault(s => s.Ph!.Idx == ph.Idx) is { } byIdx)
                {
                    return byIdx;
                }
                var t = MasterType(ph.Type);
                return sps.FirstOrDefault(s => s.Ph!.Type == ph.Type) ?? sps.FirstOrDefault(s => MasterType(s.Ph!.Type) == t);
            }
            return (Find(_layout, false), Find(_master, true));
        }

        private static string MasterType(string t) => t switch
        {
            "ctrTitle" or "title" => "title",
            "subTitle" or "body" or "obj" or "tbl" or "chart" or "dgm" or "media" or "clipArt" or "pic" => "body",
            _ => t,
        };

        private void DrawSp(PdfCanvas canvas, ShapeItem.Sp sp, Context ctx)
        {
            // Only slide placeholders are drawn; they take position and looks from the layout and the master.
            var (lp2, mp2) = sp.Ph is not null && ctx == Context.Slide ? Inherited(sp.Ph) : (null, null);
            var xfrm = sp.Xfrm ?? lp2?.Xfrm ?? mp2?.Xfrm;
            if (xfrm is null)
            {
                return;
            }
            var geom = sp.Geom ?? lp2?.Geom ?? mp2?.Geom ?? "rect";
            var style = sp.Style;
            var fill = sp.Fill ?? lp2?.Fill ?? mp2?.Fill ?? (style is { FillIdx: > 0, Fill: not null } ? new FillSpec.Solid(style.Fill) : null);
            var styleLineColor = style is { LineIdx: > 0 } ? style.Line : null;
            var line = sp.Line ?? lp2?.Line ?? mp2?.Line;
            var lineFill = line?.Fill ?? (styleLineColor is not null ? new FillSpec.Solid(styleLineColor) : null);
            var lineWidth = line?.Width ?? (style is { LineIdx: > 0 } ? 0.75f * Math.Min(style.LineIdx, 3) : 0.75f);
            WithXfrm(canvas, xfrm, rect =>
            {
                if (sp.Custom is { } custom)
                {
                    foreach (var gp in custom)
                    {
                        var path = CustomPath(gp, rect);
                        if (gp.Fill && fill is not null)
                        {
                            FillShape(canvas, path, rect, fill, null);
                        }
                        if (gp.Stroke && lineFill is not null)
                        {
                            StrokeShape(canvas, path, lineFill, lineWidth, line?.Dash);
                        }
                    }
                }
                else
                {
                    var path = Geometry.Path(geom, rect, sp.Adjust);
                    var open = Geometry.IsOpen(geom) || sp.Connector;
                    if (!open && fill is not null)
                    {
                        FillShape(canvas, path, rect, fill, null);
                    }
                    if (lineFill is not null && (open || line is not null || styleLineColor is not null))
                    {
                        StrokeShape(canvas, path, lineFill, lineWidth, line?.Dash);
                    }
                }
            });
            var text = sp.Text;
            if (text is null || text.Paras.All(p => p.Items.All(i => i is TextItem.Run { Text.Length: 0 })))
            {
                return;
            }
            // Text is not mirrored with the shape, but it does turn with it.
            var textXfrm = xfrm with { FlipH = false, FlipV = false };
            var fontColor = style?.Font is ColorSpec fc ? Color(fc) : null;
            WithXfrm(canvas, textXfrm, rect => DrawText(canvas, rect, text, sp.Ph, lp2?.Text, mp2?.Text, fontColor));
        }

        private void DrawPic(PdfCanvas canvas, ShapeItem.Pic pic)
        {
            if (pic.Part is not string part)
            {
                return;
            }
            var xfrm = pic.Xfrm;
            if (xfrm is null && pic.Ph is not null)
            {
                var (l, m) = Inherited(pic.Ph);
                xfrm = l?.Xfrm ?? m?.Xfrm;
            }
            if (xfrm is null)
            {
                return;
            }
            WithXfrm(canvas, xfrm, rect =>
            {
                canvas.Save();
                if (pic.Geom is string g && g != "rect")
                {
                    canvas.ClipPath(Geometry.Path(g, rect, new Dictionary<string, float>()));
                }
                _pictures.Draw(canvas, part, rect, pic.Crop);
                canvas.Restore();
                if (pic.Line?.Fill is FillSpec lf)
                {
                    var path = new XGraphicsPath();
                    path.AddRectangle(rect);
                    StrokeShape(canvas, path, lf, pic.Line.Width ?? 0.75f, pic.Line.Dash);
                }
            });
        }

        private void FillShape(PdfCanvas canvas, XGraphicsPath path, XRect rect, FillSpec fill, int? phColor)
        {
            switch (fill)
            {
                case FillSpec.Solid s:
                    canvas.FillPath(path, Color(s.Color, phColor) ?? OColors.Black);
                    break;
                case FillSpec.Gradient g:
                    FillGradient(canvas, path, rect, g, phColor);
                    break;
                case FillSpec.Picture p:
                    canvas.Save();
                    canvas.ClipPath(path);
                    _pictures.Draw(canvas, p.Part, rect, p.Crop);
                    canvas.Restore();
                    break;
            }
        }

        /// <summary>A linear gradient with any number of stops: one two-colour band between each pair of stops.</summary>
        private void FillGradient(PdfCanvas canvas, XGraphicsPath path, XRect rect, FillSpec.Gradient g, int? phColor)
        {
            var colors = g.Stops.Select(s => Color(s.Color, phColor) ?? OColors.Black).ToList();
            if (colors.Count == 1 || rect.Width <= 0 || rect.Height <= 0)
            {
                canvas.FillPath(path, colors[0]);
                return;
            }
            var a = g.Angle * Math.PI / 180;
            var cx = rect.X + rect.Width / 2;
            var cy = rect.Y + rect.Height / 2;
            var dx = Math.Cos(a) * rect.Width / 2;
            var dy = Math.Sin(a) * rect.Height / 2;
            var start = new XPoint(cx - dx, cy - dy);
            var end = new XPoint(cx + dx, cy + dy);
            var len = Math.Sqrt((end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y));
            if (len < 0.01)
            {
                canvas.FillPath(path, colors[0]);
                return;
            }
            var ux = (end.X - start.X) / len;
            var uy = (end.Y - start.Y) / len;
            var big = rect.Width + rect.Height + 10;
            XPoint At(double t) => new(start.X + ux * t * len, start.Y + uy * t * len);
            void Band(double t0, double t1, XBrush brush)
            {
                var p0 = At(t0);
                var p1 = At(t1);
                // A rectangle across the gradient direction, from p0 to p1, wide enough to cover the shape.
                var nx = -uy * big;
                var ny = ux * big;
                var band = new XGraphicsPath();
                band.AddPolygon([new XPoint(p0.X + nx, p0.Y + ny), new XPoint(p1.X + nx, p1.Y + ny), new XPoint(p1.X - nx, p1.Y - ny), new XPoint(p0.X - nx, p0.Y - ny)]);
                canvas.FillPath(band, brush);
            }
            canvas.Save();
            canvas.ClipPath(path);
            var stops = g.Stops;
            Band(-big / len, stops[0].Pos, new XSolidBrush(PdfCanvas.Color(colors[0])));
            for (var i = 0; i + 1 < stops.Count; i++)
            {
                var t0 = stops[i].Pos;
                var t1 = stops[i + 1].Pos;
                if (t1 - t0 < 0.0001)
                {
                    continue;
                }
                var brush = new XLinearGradientBrush(At(t0), At(t1), PdfCanvas.Color(colors[i]), PdfCanvas.Color(colors[i + 1]));
                // Overlap the bands a little so no hairline gap shows between them.
                Band(t0 - 0.002, t1 + 0.002, brush);
            }
            Band(stops[^1].Pos, 1 + big / len, new XSolidBrush(PdfCanvas.Color(colors[^1])));
            canvas.Restore();
        }

        private void StrokeShape(PdfCanvas canvas, XGraphicsPath path, FillSpec fill, double width, string? dash)
        {
            int? c = fill switch
            {
                FillSpec.Solid s => Color(s.Color),
                FillSpec.Gradient g => Color(g.Stops[0].Color),
                _ => null,
            };
            if (c is not int color)
            {
                return;
            }
            var w = Math.Max(0.25, width);
            double[]? pattern = dash switch
            {
                "dash" or "lgDash" or "sysDash" => [w * 4, w * 3],
                "dot" or "sysDot" => [w, w * 2],
                "dashDot" or "lgDashDot" or "sysDashDot" => [w * 4, w * 2, w, w * 2],
                _ => null,
            };
            canvas.StrokePath(path, PdfCanvas.Pen(color, w, pattern, roundJoin: true));
        }

        private static XGraphicsPath CustomPath(GeomPath gp, XRect rect)
        {
            var sx = gp.W > 0 ? rect.Width / gp.W : 1;
            var sy = gp.H > 0 ? rect.Height / gp.H : 1;
            var b = new PathBuilder();
            foreach (var (cmd, v) in gp.Commands)
            {
                double X(int i) => rect.X + v[i] * sx;
                double Y(int i) => rect.Y + v[i] * sy;
                switch (cmd)
                {
                    case 'M' when v.Length >= 2:
                        b.MoveTo(X(0), Y(1));
                        break;
                    case 'L' when v.Length >= 2:
                        b.LineTo(X(0), Y(1));
                        break;
                    case 'C' when v.Length >= 6:
                        b.CubicTo(X(0), Y(1), X(2), Y(3), X(4), Y(5));
                        break;
                    case 'Q' when v.Length >= 4:
                        b.QuadTo(X(0), Y(1), X(2), Y(3));
                        break;
                    case 'A' when v.Length >= 4:
                    {
                        var wr = v[0] * sx;
                        var hr = v[1] * sy;
                        var st = v[2];
                        var sw = v[3];
                        var r = st * Math.PI / 180;
                        var ox = b.Current.X - wr * Math.Cos(r);
                        var oy = b.Current.Y - hr * Math.Sin(r);
                        b.ArcTo(new XRect(ox - wr, oy - hr, 2 * wr, 2 * hr), st, sw);
                        break;
                    }
                    case 'Z':
                        b.Close();
                        break;
                }
            }
            return b.Path;
        }

        // ---------------------------------------------------------------------------------- Text

        /// <summary>The text styles a shape's paragraphs start from.</summary>
        private Levels? BaseLevels(Placeholder? ph)
        {
            var styles = _master?.TxStyles ?? new Dictionary<string, Levels>();
            Levels? Get(string k) => styles.TryGetValue(k, out var l) ? l : null;
            if (ph is null)
            {
                return _pres.DefaultText ?? Get("other");
            }
            return MasterType(ph.Type) switch
            {
                "title" => Get("title"),
                "body" => Get("body"),
                _ => Get("other") ?? _pres.DefaultText,
            };
        }

        private sealed record TextBlocks(List<(TextLayout Layout, double Gap)> Blocks, double Height, BodySpec Body, double Width);

        private TextBlocks Layout(TextBody text, Placeholder? ph, TextBody? layoutText, TextBody? masterText, int? styleFontColor, double boxWidth)
        {
            var body = new BodySpec().Merge(masterText?.Body).Merge(layoutText?.Body).Merge(text.Body);
            var l = body.LIns ?? 7.2f;
            var r = body.RIns ?? 7.2f;
            var width = Math.Max(4, boxWidth - l - r);
            double scale = body.FontScale ?? 1f;
            double lineRed = body.LineReduction ?? 0f;
            var levels = new[] { BaseLevels(ph), masterText?.LstStyle, layoutText?.LstStyle, text.LstStyle }.Where(x => x is not null).ToList();
            var counters = new int[9];
            var lastAutoLevel = -1;
            var blocks = new List<(TextLayout, double)>();
            double totalH = 0;
            double prevAfter = 0;
            for (var pi = 0; pi < text.Paras.Count; pi++)
            {
                var para = text.Paras[pi];
                var pp = new PProps();
                foreach (var lv in levels)
                {
                    pp = pp.Merge(lv![para.Level]);
                }
                pp = pp.Merge(para.Props);
                var baseRun = pp.DefRun ?? new RProps();
                var rt = new RichText();
                double firstSize = 0;
                foreach (var item in para.Items)
                {
                    switch (item)
                    {
                        case TextItem.Run run:
                        {
                            var rp = baseRun.Merge(run.Props);
                            // The shape's style colours its text, unless the run says otherwise.
                            var c = Color(run.Props.Color) ?? styleFontColor ?? Color(rp.Color);
                            var s = AppendRun(rt, rp.Caps == true ? run.Text.ToUpper(CultureInfo.CurrentCulture) : run.Text, rp, scale, c);
                            if (firstSize == 0 && run.Text.Length > 0)
                            {
                                firstSize = s;
                            }
                            break;
                        }
                        case TextItem.Break br:
                            AppendRun(rt, "\n", baseRun.Merge(br.Props), scale, null);
                            break;
                    }
                }
                var endRun = baseRun.Merge(para.EndProps);
                var size = firstSize > 0 ? firstSize : (endRun.Size ?? baseRun.Size ?? 18f) * scale;
                var empty = rt.IsEmpty;
                var endStyle = StyleOf(endRun, scale, null);
                // Bullet or number before the first line.
                string? label = null;
                var bullet = pp.Bullet;
                if (!empty && bullet is not null && bullet.Kind is not "none" and not "partial")
                {
                    label = bullet.Kind switch
                    {
                        "char" => BulletChar(bullet.Char, bullet.Font),
                        "auto" => AutoLabel(para.Level, bullet, counters, lastAutoLevel),
                        _ => null,
                    };
                    lastAutoLevel = bullet.Kind == "auto" ? para.Level : -1;
                }
                else
                {
                    lastAutoLevel = -1;
                }
                double marL = pp.MarL ?? 0f;
                double indent = pp.Indent ?? 0f;
                double firstIndent;
                double restIndent;
                IReadOnlyList<double>? stops = null;
                if (label is not null)
                {
                    // The label sits at marL + indent; the text at marL (or after the label, if it is wider).
                    var labelSize = size * (bullet?.SizePct ?? 1f);
                    var first = rt.FirstStyle;
                    var labelColor = Color(bullet?.Color) ?? first?.Color ?? OColors.Black;
                    var labelFace = bullet?.Font is string bf && !IsSymbolFont(bf) ? _fonts.Get(bf, false, false) : first?.Face ?? endStyle.Face;
                    var labelStyle = new TextStyle(labelFace, labelSize, labelColor);
                    var labelW = labelFace.Width(label + " ", labelSize);
                    var textStart = Math.Max(marL, marL + indent + labelW);
                    rt.Insert(0, label + "\t", labelStyle);
                    firstIndent = Math.Max(0, marL + indent);
                    restIndent = Math.Max(0, textStart);
                    stops = [Math.Max(1, textStart - firstIndent)];
                }
                else
                {
                    firstIndent = Math.Max(0, marL + indent);
                    restIndent = Math.Max(0, marL);
                }
                if (empty)
                {
                    rt.Add(" ", endStyle);
                }
                var align = pp.Align switch
                {
                    "ctr" => TextAlign.Center,
                    "r" => TextAlign.Right,
                    "just" or "dist" => TextAlign.Justify,
                    _ => TextAlign.Left,
                };
                var naturalFace = rt.FirstStyle?.Face ?? endStyle.Face;
                var natural = (naturalFace.Ascent + naturalFace.Descent) * size;
                double mult = 1, add = 0;
                if (pp.LineSpacingPts is float pts)
                {
                    add = pts * scale - natural;
                }
                else
                {
                    // PowerPoint's single spacing is about 1.2 times the font size.
                    mult = Math.Max(0.5, (pp.LineSpacingPct ?? 1f) - lineRed) * (1.2 * size / Math.Max(0.1, natural));
                }
                var format = new ParagraphFormat
                {
                    Width = width,
                    FirstIndent = firstIndent,
                    RestIndent = restIndent,
                    Align = align,
                    LineMultiplier = mult,
                    LineAdd = add,
                    TabStops = stops,
                    TabInterval = 72,
                    NoWrap = body.Wrap == false,
                    EmptyStyle = endStyle,
                    ExtraAbove = true,
                };
                var layout = new TextLayout(rt, format, _fonts);
                var before = pi == 0 ? 0 : pp.SpaceBeforePts ?? (pp.SpaceBeforePct ?? 0f) * size;
                double after = pp.SpaceAfterPts ?? (pp.SpaceAfterPct ?? 0f) * size;
                var gap = before + prevAfter;
                blocks.Add((layout, gap));
                totalH += gap + layout.Height;
                prevAfter = after;
            }
            return new TextBlocks(blocks, totalH, body, width);
        }

        private string AutoLabel(int level, Bullet bullet, int[] counters, int lastAutoLevel)
        {
            if (lastAutoLevel != level)
            {
                counters[level] = bullet.StartAt - 1;
            }
            counters[level]++;
            for (var d = level + 1; d < 9; d++)
            {
                counters[d] = 0;
            }
            return AutoNumber(counters[level], bullet.AutoType);
        }

        private void DrawText(PdfCanvas canvas, XRect rect, TextBody text, Placeholder? ph, TextBody? layoutText, TextBody? masterText, int? styleFontColor)
        {
            var tb = Layout(text, ph, layoutText, masterText, styleFontColor, rect.Width);
            var body = tb.Body;
            var l = body.LIns ?? 7.2f;
            var t = body.TIns ?? 3.6f;
            var b = body.BIns ?? 3.6f;
            var top = body.Anchor switch
            {
                "ctr" => rect.Top + t + (rect.Height - t - b - tb.Height) / 2,
                "b" => rect.Bottom - b - tb.Height,
                _ => rect.Top + t,
            };
            var y = top;
            foreach (var (layout, gap) in tb.Blocks)
            {
                y += gap;
                layout.Draw(canvas, rect.Left + l, y);
                y += layout.Height;
            }
        }

        private static bool IsSymbolFont(string font)
        {
            var f = font.ToLowerInvariant();
            return f.Contains("wingdings") || f.Contains("symbol") || f.Contains("webdings");
        }

        private TextStyle StyleOf(RProps rp, double scale, int? textColor)
        {
            var size = (rp.Size ?? 18f) * scale;
            var font = rp.Font switch
            {
                null or "+mn-lt" or "+mn-ea" or "+mn-cs" => _pres.Theme.MinorFont,
                "+mj-lt" or "+mj-ea" or "+mj-cs" => _pres.Theme.MajorFont,
                _ => rp.Font,
            };
            var face = _fonts.Get(font, rp.Bold == true, rp.Italic == true);
            double shift = 0;
            if (rp.Baseline is float bl && bl != 0)
            {
                shift = -bl * 1.2 * size * 0.7;
                size *= 0.7;
            }
            var color = textColor ?? Color(rp.Color) ?? Color(ColorSpec.OfScheme("tx1")) ?? OColors.Black;
            return new TextStyle(face, size, color, rp.Underline == true, rp.Strike == true, null, shift);
        }

        /// <summary>Appends a run; returns its font size.</summary>
        private double AppendRun(RichText rt, string text, RProps rp, double scale, int? textColor)
        {
            var style = StyleOf(rp, scale, textColor);
            rt.Add(text, style);
            return (rp.Size ?? 18f) * scale;
        }

        private static string BulletChar(string? c, string? font)
        {
            var ch = string.IsNullOrEmpty(c) ? "•" : c;
            if (font is not null && IsSymbolFont(font))
            {
                return DocxReader.SymbolText(ch[0], font);
            }
            return ch;
        }

        private static string AutoNumber(int n, string? type)
        {
            var t = type ?? "arabicPeriod";
            var core = t.StartsWith("alphaLc", StringComparison.Ordinal) ? Numbers.Letters(n).ToLowerInvariant()
                : t.StartsWith("alphaUc", StringComparison.Ordinal) ? Numbers.Letters(n)
                : t.StartsWith("romanLc", StringComparison.Ordinal) ? Numbers.Roman(n).ToLowerInvariant()
                : t.StartsWith("romanUc", StringComparison.Ordinal) ? Numbers.Roman(n)
                : n.ToString(CultureInfo.InvariantCulture);
            return t.EndsWith("ParenBoth", StringComparison.Ordinal) ? "(" + core + ")"
                : t.EndsWith("ParenR", StringComparison.Ordinal) ? core + ")"
                : t.EndsWith("Plain", StringComparison.Ordinal) ? core
                : core + ".";
        }

        // ---------------------------------------------------------------------------------- Tables

        /// <summary>
        /// Tables. Fills and borders given in the cells are used; otherwise the look of PowerPoint's default table
        /// style (accent colour header, banded light rows, white lines).
        /// </summary>
        private void DrawTable(PdfCanvas canvas, Xfrm x, TableSpec t)
        {
            if (t.Grid.Count == 0)
            {
                return;
            }
            var accent = Color(ColorSpec.OfScheme("accent1")) ?? OColors.Black;
            var light = OColors.DrawingTint(accent, 0.2f);
            var lighter = OColors.DrawingTint(accent, 0.4f);
            var colX = new double[t.Grid.Count + 1];
            for (var i = 0; i < t.Grid.Count; i++)
            {
                colX[i + 1] = colX[i] + t.Grid[i];
            }
            double y = x.Y;
            var white = OColors.White;
            var styled = t.StyleId is not null || t.FirstRow || t.BandRow;
            for (var ri = 0; ri < t.Rows.Count; ri++)
            {
                var (h0, cells) = t.Rows[ri];
                // Row height: at least what its text needs.
                var col = 0;
                double h = h0;
                var placed = new List<(int C0, int C1, TableCellSpec Cell)>();
                foreach (var cell in cells)
                {
                    var span = Math.Max(1, cell.GridSpan);
                    if (!cell.HMerge)
                    {
                        placed.Add((Math.Min(col, t.Grid.Count), Math.Min(col + span, t.Grid.Count), cell));
                    }
                    col += cell.HMerge ? 1 : span;
                }
                var header = t.FirstRow && ri == 0;
                foreach (var (c0, c1, cell) in placed)
                {
                    if (cell.VMerge || cell.Text is null || cell.RowSpan > 1 || c1 <= c0)
                    {
                        continue;
                    }
                    var innerW = colX[c1] - colX[c0] - cell.Margins[0] - cell.Margins[2];
                    var body = CellBody(cell.Text, cell.Anchor, header ? white : null, header);
                    var need = Layout(body, null, null, null, null, innerW).Height + cell.Margins[1] + cell.Margins[3];
                    h = Math.Max(h, need);
                }
                foreach (var (c0, c1, cell) in placed)
                {
                    if (c1 <= c0)
                    {
                        continue;
                    }
                    var rect = new XRect(x.X + colX[c0], y, colX[c1] - colX[c0], h);
                    var bandIndex = t.FirstRow ? ri - 1 : ri;
                    var defaultFill = header ? accent : t.BandRow && bandIndex % 2 == 0 ? lighter : light;
                    if (cell.Fill is FillSpec fill)
                    {
                        var path = new XGraphicsPath();
                        path.AddRectangle(rect);
                        FillShape(canvas, path, rect, fill, null);
                    }
                    else if (styled)
                    {
                        canvas.FillRect(rect, defaultFill);
                    }
                    if (cell.VMerge)
                    {
                        continue;
                    }
                    if (cell.Text is TextBody text)
                    {
                        var inner = new XRect(rect.Left + cell.Margins[0], rect.Top + cell.Margins[1], Math.Max(1, rect.Width - cell.Margins[0] - cell.Margins[2]), Math.Max(1, rect.Height - cell.Margins[1] - cell.Margins[3]));
                        var headerColor = header && cell.Fill is null ? white : (int?)null;
                        DrawText(canvas, inner, CellBody(text, cell.Anchor, headerColor, header), null, null, null, null);
                    }
                    // Lines: the cell's own, or the default white ones.
                    void Side(string key, double x0, double y0, double x1, double y1)
                    {
                        if (cell.Borders.TryGetValue(key, out var ls))
                        {
                            if (ls.Fill is FillSpec f and not FillSpec.None)
                            {
                                var path = new XGraphicsPath();
                                path.AddLine(x0, y0, x1, y1);
                                StrokeShape(canvas, path, f, ls.Width ?? 1f, ls.Dash);
                            }
                        }
                        else if (styled)
                        {
                            canvas.Line(x0, y0, x1, y1, white, 1);
                        }
                    }
                    Side("lnT", rect.Left, rect.Top, rect.Right, rect.Top);
                    Side("lnB", rect.Left, rect.Bottom, rect.Right, rect.Bottom);
                    Side("lnL", rect.Left, rect.Top, rect.Left, rect.Bottom);
                    Side("lnR", rect.Right, rect.Top, rect.Right, rect.Bottom);
                }
                y += h;
            }
        }

        /// <summary>A cell's text without insets, its anchor, and the header row's white bold text where the cell says nothing.</summary>
        private static TextBody CellBody(TextBody text, string? anchor, int? forcedColor, bool bold)
        {
            var body = text with { Body = text.Body with { LIns = 0f, TIns = 0f, RIns = 0f, BIns = 0f, Anchor = anchor ?? text.Body.Anchor } };
            if (forcedColor is null && !bold)
            {
                return body;
            }
            return body with
            {
                Paras = body.Paras.Select(p => p with
                {
                    Items = p.Items.Select(item => item is TextItem.Run r
                        ? r with
                        {
                            Props = r.Props with
                            {
                                Bold = r.Props.Bold ?? (bold ? true : null),
                                Color = r.Props.Color ?? (forcedColor is int fc ? ColorSpec.OfRgb(fc) : null),
                            },
                        }
                        : item).ToList(),
                }).ToList(),
            };
        }
    }
}
