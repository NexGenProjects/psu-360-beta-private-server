using System;                              // Core CLR types (Action, Func, EventArgs, StringComparison)
using System.Collections.Generic;          // List<T>, Dictionary<K,V>, HashSet<T> used for caches and control tracking
using System.Drawing;                      // GDI+ colors, fonts, rectangles, points, brushes, and pens
using System.Drawing.Drawing2D;            // GraphicsPath, LinearGradientBrush, PathGradientBrush, Matrix transforms for custom vector icons
using System.Drawing.Text;                 // PrivateFontCollection & ClearType/AntiAlias text rendering for custom .ttf fonts
using System.IO;                           // File & Directory lookups inside %LOCALAPPDATA%\Microsoft\Windows\Fonts
using System.Linq;                         // LINQ queries for filtering WinForms controls, menu items, and ribbon groups
using System.Reflection;                   // Reflection bindings so this skin binds to MainForm fields/methods without tight coupling
using System.Runtime.InteropServices;      // P/Invoke attributes for DWM glass, Win11 acrylic, window drag, and AddFontResourceEx
using System.Text.RegularExpressions;      // Regex scanning for planet keywords (Parum/Neudaiz/Moatoob) and lock/unlock emojis
using System.Windows.Forms;                // WinForms controls, OwnerDraw events, ToolStrip renderers, and keyboard shortcuts

namespace MissionImporter
{
    /// <summary>
    /// PSU Level Editor - Vista Aero / Office 2007 (Black) UI Skin &amp; Ribbon Extension (partial MainForm).
    /// Developer Map of UI Sections in this File:
    ///  1. "File" Infinity Orb Button (top-left of AeroHeader + AeroAppMenu / AppMenuPanel, shortcut Alt+F):
    ///     Round glossy orb with the stylized white PSU Infinity emblem (#FF6435 hover glow, #00C10E open state).
    ///     Opens the split Application Menu containing:
    ///       - Left column: "New" (starburst orb), "Copy" (1-2-3 pyramid blocks), "Import" (|&lt;&lt; chevrons),
    ///         "Export" (split storage case), and "Restore server's original" (gold orbs + rose wings) with icons.
    ///       - Right column: "Missions &amp; Quick Switch" (numbered 1-9) + "Switch to Mission / Lobby editor" with icons.
    ///       - Footer bar: "Close Menu" button.
    ///  2. Quick Access Toolbar (top-left dark capsule inside AeroHeader):
    ///     - "This map's objects (Map)" (Landale starship icon)
    ///     - "Undo" (Ctrl+Z return-arrow icon; Redo intentionally omitted)
    ///     - "Check" (wrench-in-circle validation badge)
    ///     - "Fit map" (spire-in-circle framing badge)
    ///     - "Mission" / "Lobby" glossy blue mode indicator pill
    ///  3. Top-Right Status Indicator (AeroHeader):
    ///     - Custom PSU emblem + "MongoDB connected" (green #00C10E) or "MongoDB not connected" (red #E82A2A).
    ///  4. Ribbon Tabs &amp; Pages (AeroHeader tabs + Aero.Apply ribbon body, shortcuts Alt+H / Alt+S / Alt+C):
    ///     - "Home": Mission (big Check wrench button, Auto helpers, Wake/Walk, Routes, Fit), Place Objects,
    ///       Sky View &amp; Layers, and Transform &amp; Snapping (ribbon Lock / Lock All use words, not emojis).
    ///     - "Server": MongoDB group with "Save to MongoDB" (Memory Stick PRO-HG Duo icon) &amp; "Delete from MongoDB" (Pete PM icon).
    ///     - "Change mode": Editor group with "Mission Editor" (GUARDIANS emblem) &amp; "Lobby Editor" (waving rounded-head person icon).
    ///  5. Centered Coordinate Readout Strip (Aero.CursorStrip):
    ///     - Sits directly beneath the ribbon; always uses OS font (excluded from PSU_DEFont.ttf) and never exceeds 12px.
    ///  6. Theme Colors (OfficeDarkColors &amp; OfficeButton):
    ///     - Dark glossy Office 2007 Black base, #FF6435 hover/press glow, #00C10E toggled-ON state with white text &amp; icons.
    ///  7. Font &amp; Emoji Engine (PsuPlanetFonts):
    ///     - Loads PSU_DEFont.ttf globally from %LOCALAPPDATA%\Microsoft\Windows\Fonts (OS fallback if missing).
    ///     - Detects "Parum" (PSU_PARUM.ttf), "Neudaiz" (PSU_NEUDAIZ.ttf), and "Moatoob" (PSU_MOTWOB.ttf) per word without overwriting them.
    ///     - Excludes "XYZ", "XYZR", and coordinate readouts from PSU_DEFont.ttf so they always use the OS font.
    ///     - Replaces 🔒/🔓 emojis outside the ribbon (e.g. right-panel Lock button &amp; list items) with custom yellow/blue-green padlock tiles.
    /// </summary>
    public sealed partial class MainForm
    {
        AeroHeader aeroHeader; // Top glass header control hosting the File Infinity orb, Quick Access bar, MongoDB status, and ribbon tabs
        Panel aeroRibbon;      // 134px Office 2007 Black ribbon body docked directly below aeroHeader

        /// <summary>Applies dark title bar, Win11 acrylic backdrop, and DWM glass margins as soon as the native Win32 handle exists.</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);                 // Let WinForms create the native HWND first
            try { Aero.ApplyFrame(this); } catch { } // Enable DWM dark mode / glass frame; safely ignored on unsupported OS themes
        }

        /// <summary>Builds the ribbon, glass header, custom fonts, and Office 2007 buttons once the form's original controls finish loading.</summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);                    // Let MainForm populate its original MenuStrip, ToolBars, and panels first
            try { Aero.Apply(this); } catch { } // Restyle into the Aero/Office ribbon; falls back cleanly to original UI on any error
        }

        /// <summary>Re-applies the DWM glass frame and repaints the header whenever Windows DWM composition or system theme changes.</summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m); // Standard Win32 message dispatch
            if (m.Msg == Aero.WM_DWMCOMPOSITIONCHANGED || m.Msg == Aero.WM_THEMECHANGED) // Glass toggled or Windows dark/light theme switched
            {
                try { Aero.ApplyFrame(this); aeroHeader?.Invalidate(); } catch { } // Refresh glass margins and redraw header
            }
        }

        /// <summary>Routes Alt+F (File Infinity orb menu) and Alt+H/S/C (Home/Server/Change mode ribbon tabs) before normal key handling.</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (aeroHeader != null && aeroHeader.HandleKey(keyData)) return true; // Consume handled Alt-key ribbon shortcuts
            return base.ProcessCmdKey(ref msg, keyData);                          // Pass all other keys through to MainForm
        }

        /// <summary>
        /// Reflection helper that reads private/public fields and invokes parameterless methods on MainForm by name
        /// (e.g. "lobbyMode", "mongoOk", "missions", "Undo", "floorCollisionBtn") so this file compiles cleanly even if MainForm changes.
        /// </summary>
        static class Own
        {
            const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic; // Match any instance member regardless of visibility

            /// <summary>Reads a field value by name from the target instance, returning null if not found or inaccessible.</summary>
            public static object Get(object o, string name) { try { return o.GetType().GetField(name, All)?.GetValue(o); } catch { return null; } }

            /// <summary>Typed helper that reads a reference-type field (e.g. ListBox, Control) by name from the target instance.</summary>
            public static T Get<T>(object o, string name) where T : class => Get(o, name) as T;

            /// <summary>Reads a boolean flag field by name (e.g. "lobbyMode", "mongoOk"), returning false if absent.</summary>
            public static bool Flag(object o, string name) => Get(o, name) is bool b && b;

            /// <summary>Invokes a parameterless method by name (e.g. "Undo") on the target instance; returns true if the method existed and ran.</summary>
            public static bool Call(object o, string name)
            {
                try
                {
                    var m = o.GetType().GetMethod(name, All, null, Type.EmptyTypes, null); // Locate parameterless method
                    if (m == null) return false;                                            // Skip if MainForm doesn't define it
                    m.Invoke(o, null);                                                      // Execute method on MainForm
                    return true;
                }
                catch { return false; } // Never crash the UI if reflection invocation fails
            }
        }
        /// <summary>
        /// Central PSU Typography &amp; Inline Badge Manager.
        /// Developer Customization Points:
        ///  - DefaultFontFile ("PSU_DEFont.ttf"): global UI font loaded from %LOCALAPPDATA%\Microsoft\Windows\Fonts (or Windows\Fonts).
        ///  - PlanetFiles dictionary: maps planet words ("Parum" -> PSU_PARUM.ttf, "Neudaiz" -> PSU_NEUDAIZ.ttf, "Moatoob" -> PSU_MOTWOB.ttf).
        ///    Add or edit entries here to register more custom word fonts; planet fonts are never overwritten by PSU_DEFont.ttf.
        ///  - StyleWholeMatchedLine: false = only the matched planet word changes font; set true to style the whole line instead.
        ///  - MaxCoordPixels (12f): maximum font height in pixels allowed for XYZ / XYZR coordinate readouts.
        ///  - OS Fallback: if any .ttf is missing, every lookup automatically falls back to SystemFonts.MessageBoxFont.
        ///  - Lock/Unlock Emojis: renders 🔒/🔓 inline as custom padlock tiles (DrawLockBadgeIcon) on non-ribbon controls.
        /// </summary>
        static class PsuPlanetFonts
        {
            public static bool StyleWholeMatchedLine = false;       // Set true if an entire line containing a planet word should use the planet font
            const string DefaultFontFile = "PSU_DEFont.ttf";        // Primary UI font filename searched in AppData\Local\Microsoft\Windows\Fonts
            const uint FR_PRIVATE = 0x10;                           // Win32 AddFontResourceEx flag: registers font privately for this process only
            [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
            static extern int AddFontResourceEx(string lpszFilename, uint fl, IntPtr pdv); // Registers .ttf with GDI so WinForms controls can draw it
            static readonly Dictionary<string, string> PlanetFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) // Word -> .ttf map
            {
                { "Parum", "PSU_PARUM.ttf" },                       // Renders the word "Parum" using PSU_PARUM.ttf
                { "Neudaiz", "PSU_NEUDAIZ.ttf" },                   // Renders the word "Neudaiz" using PSU_NEUDAIZ.ttf
                { "Moatoob", "PSU_MOTWOB.ttf" },                    // Renders the word "Moatoob" using PSU_MOTWOB.ttf
            };
            static readonly Regex PlanetRegex = new Regex(@"\b(Parum|Neudaiz|Moatoob)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled); // Matches whole planet names
            static readonly Regex TokenRegex = new Regex(@"\uD83D\uDD12\uFE0F?|\uD83D\uDD13\uFE0F?|\b(Parum|Neudaiz|Moatoob)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled); // Matches 🔒/🔓 emojis + planet names in one pass
            static readonly List<PrivateFontCollection> Collections = new List<PrivateFontCollection>(); // Keeps PrivateFontCollection instances alive for app lifetime
            static readonly Dictionary<string, FontFamily> Families = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase); // Loaded planet FontFamilies
            static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();             // Cache of created Font instances to prevent GDI handle leaks
            const float MaxCoordPixels = 12f;                                                            // Hard 12px ceiling for XYZ / XYZR coordinate readouts
            static readonly HashSet<Control> Hooked = new HashSet<Control>();                            // Tracks already-hooked controls so events attach once
            static readonly HashSet<Control> CoordControls = new HashSet<Control>();                     // Controls explicitly tagged as coordinate readouts (e.g. CursorStrip)
            static readonly HashSet<Control> Clamping = new HashSet<Control>();                          // Re-entrancy guard while adjusting control fonts in FontChanged/TextChanged
            static readonly Dictionary<Control, Font> OrigFonts = new Dictionary<Control, Font>();       // Baseline font saved per TextBox/RichTextBox
            static FontFamily DefaultFamily;                                                             // Loaded PSU_DEFont.ttf FontFamily (null if not installed -> OS fallback)
            static bool initialized;                                                                     // Ensures disk font scan runs only once

            /// <summary>True when PSU_DEFont.ttf was found and loaded; false when falling back to the OS default UI font.</summary>
            public static bool HasDefaultFont { get { EnsureInitialized(); return DefaultFamily != null; } }

            /// <summary>Scans %LOCALAPPDATA%\Microsoft\Windows\Fonts (and Windows\Fonts as fallback) once to load PSU_DEFont.ttf and planet .ttf files.</summary>
            public static void EnsureInitialized()
            {
                if (initialized) return; // Run font discovery only once per session
                initialized = true;
                try
                {
                    var dirs = new List<string>(); // Ordered search folders (per-user Windows Fonts first, system Fonts second)
                    string userDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"); // AppData\Local\Microsoft\Windows\Fonts
                    if (Directory.Exists(userDir)) dirs.Add(userDir);
                    string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts); // C:\Windows\Fonts fallback directory
                    if (!string.IsNullOrEmpty(sysDir) && Directory.Exists(sysDir) && !dirs.Contains(sysDir, StringComparer.OrdinalIgnoreCase)) dirs.Add(sysDir);
                    if (dirs.Count == 0) return;

                    DefaultFamily = TryLoadFromDirs(dirs, DefaultFontFile); // Load global UI font (PSU_DEFont.ttf)
                    foreach (var kv in PlanetFiles)                         // Load each planet font without overwriting others
                    {
                        var fam = TryLoadFromDirs(dirs, kv.Value);
                        if (fam != null) Families[kv.Key] = fam;
                    }
                }
                catch { } // Missing permissions or corrupt fonts silently fall back to OS fonts
            }

            /// <summary>Searches each candidate font directory in priority order and returns the first loaded FontFamily.</summary>
            static FontFamily TryLoadFromDirs(List<string> dirs, string fileName)
            {
                foreach (string dir in dirs)
                {
                    var fam = TryLoad(dir, fileName);
                    if (fam != null) return fam;
                }
                return null;
            }

            /// <summary>Loads a single .ttf file (case-insensitively) into a dedicated PrivateFontCollection and registers it privately with GDI.</summary>
            static FontFamily TryLoad(string dir, string fileName)
            {
                try
                {
                    string path = Path.Combine(dir, fileName); // Direct path lookup first
                    if (!File.Exists(path))                    // Case-insensitive scan fallback if casing differs on disk
                        path = Directory.EnumerateFiles(dir, "*.ttf").FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                    try { AddFontResourceEx(path, FR_PRIVATE, IntPtr.Zero); } catch { } // Expose private font to GDI/TextRenderer if supported
                    var pfc = new PrivateFontCollection();                              // Dedicated collection guarantees Families[0] is this exact file
                    pfc.AddFontFile(path);
                    if (pfc.Families.Length > 0) { Collections.Add(pfc); return pfc.Families[0]; } // Retain collection so GDI+ keeps font alive
                    pfc.Dispose();
                }
                catch { }
                return null;
            }

            /// <summary>Returns true if the given Font already belongs to one of the loaded planet fonts so PSU_DEFont.ttf never overwrites it.</summary>
            static bool IsPlanetFont(Font f)
            {
                if (f == null || Families.Count == 0) return false;
                foreach (var fam in Families.Values)
                    if (string.Equals(fam.Name, f.FontFamily.Name, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }

            /// <summary>Creates or retrieves a cached Font, safely downgrading unsupported Bold/Italic styles to an available style to avoid exceptions.</summary>
            static Font BuildCachedFont(FontFamily fam, float size, FontStyle style, GraphicsUnit unit, Font fallback)
            {
                Font fb = fallback ?? SystemFonts.MessageBoxFont; // Always guarantee a valid OS fallback font
                if (fam == null) return fb;
                FontStyle st = style;
                if (!fam.IsStyleAvailable(st))                    // Many game .ttf files only include Regular glyphs
                {
                    if (fam.IsStyleAvailable(FontStyle.Regular)) st = FontStyle.Regular;
                    else if (fam.IsStyleAvailable(FontStyle.Bold)) st = FontStyle.Bold;
                    else if (fam.IsStyleAvailable(FontStyle.Italic)) st = FontStyle.Italic;
                    else return fb;
                }
                string key = fam.Name + "|" + size.ToString("F2") + "|" + (int)unit + "|" + (int)st; // Cache key by family, size, unit, style
                if (Cache.TryGetValue(key, out var cached)) return cached;
                try { var f = new Font(fam, size, st, unit); Cache[key] = f; return f; }
                catch { return fb; }
            }

            /// <summary>Creates a UI Font at the requested point size using PSU_DEFont.ttf (used by AeroHeader tabs/badges and AppMenuPanel), with OS fallback.</summary>
            public static Font CreateFont(float size, FontStyle style = FontStyle.Regular)
            {
                EnsureInitialized();
                Font osFb = BuildCachedFont(SystemFonts.MessageBoxFont.FontFamily, size, style, GraphicsUnit.Point, SystemFonts.MessageBoxFont);
                return DefaultFamily != null ? BuildCachedFont(DefaultFamily, size, style, GraphicsUnit.Point, osFb) : osFb;
            }

            /// <summary>Converts any control's baseFont to PSU_DEFont.ttf at the same size/style, leaving planet fonts intact and falling back to OS font if missing.</summary>
            public static Font GetDefaultFont(Font baseFont)
            {
                Font fb = baseFont ?? SystemFonts.MessageBoxFont;
                EnsureInitialized();
                if (IsPlanetFont(fb) || DefaultFamily == null) return fb; // Never overwrite planet fonts; fall back cleanly if PSU_DEFont.ttf is absent
                return BuildCachedFont(DefaultFamily, fb.Size, fb.Style, fb.Unit, fb);
            }

            /// <summary>Looks up the loaded planet font for "Parum", "Neudaiz", or "Moatoob", falling back to PSU_DEFont.ttf or the OS font if missing.</summary>
            public static Font GetPlanetFont(string word, Font baseFont)
            {
                Font fb = GetDefaultFont(baseFont);
                EnsureInitialized();
                if (string.IsNullOrEmpty(word) || !Families.TryGetValue(word, out var fam)) return fb;
                return BuildCachedFont(fam, fb.Size, fb.Style, fb.Unit, fb);
            }

            /// <summary>Returns true if a text string contains a locked (🔒) or unlocked (🔓) Unicode padlock emoji.</summary>
            public static bool HasLockEmoji(string text) =>
                !string.IsNullOrEmpty(text) && (text.IndexOf("\uD83D\uDD12", StringComparison.Ordinal) >= 0 || text.IndexOf("\uD83D\uDD13", StringComparison.Ordinal) >= 0);

            /// <summary>Returns true only when text contains a planet keyword whose corresponding .ttf font is installed and loaded.</summary>
            public static bool HasActivePlanetWord(string text)
            {
                if (string.IsNullOrEmpty(text)) return false;
                EnsureInitialized();
                if (Families.Count == 0) return false;
                foreach (Match m in PlanetRegex.Matches(text))
                    if (Families.ContainsKey(m.Value)) return true;
                return false;
            }

            /// <summary>Finds the first loaded planet keyword in a line (used only when StyleWholeMatchedLine is set to true).</summary>
            static string FirstActiveWord(string line)
            {
                foreach (Match m in PlanetRegex.Matches(line))
                    if (Families.ContainsKey(m.Value)) return m.Value;
                return null;
            }

            /// <summary>Creates a tight typographic StringFormat so adjacent runs (normal text + planet word + lock icon) join without extra horizontal gaps.</summary>
            static StringFormat RunFormat() => new StringFormat(StringFormat.GenericTypographic)
            {
                FormatFlags = StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap, // Preserve spaces between words without wrapping mid-run
                Trimming = StringTrimming.None,
            };

            /// <summary>Measures rendered pixel width of a single label using PSU_DEFont.ttf + planet fonts (used to size ribbon tabs and buttons).</summary>
            public static int MeasureWidth(string text, Font baseFont)
            {
                if (string.IsNullOrEmpty(text)) return 0;
                Font f = GetDefaultFont(baseFont);
                try
                {
                    using (var bmp = new Bitmap(1, 1))
                    using (var g = Graphics.FromImage(bmp))
                        return (int)Math.Ceiling(MeasureLine(g, text, f).Width);
                }
                catch { return TextRenderer.MeasureText(text, f).Width; }
            }

            /// <summary>Measures exact width and height of one text line, summing normal runs, planet-font words, and inline custom lock badge icons.</summary>
            public static SizeF MeasureLine(Graphics g, string line, Font baseFont)
            {
                Font fb = IsOsOnlyText(line) ? GetOsFont(baseFont) : GetDefaultFont(baseFont); // Keep XYZ/XYZR text on OS font
                if (string.IsNullOrEmpty(line)) return SizeF.Empty;
                using (var sf = RunFormat())
                {
                    bool hasLock = HasLockEmoji(line);
                    bool hasPlanet = HasActivePlanetWord(line);
                    if (!hasLock && !hasPlanet) return g.MeasureString(line, fb, int.MaxValue, sf); // Fast path for plain lines
                    if (!hasLock && StyleWholeMatchedLine) return g.MeasureString(line, GetPlanetFont(FirstActiveWord(line), fb), int.MaxValue, sf);
                    float lh = Math.Max(fb.GetHeight(g), 13f);                  // Base line height
                    float iconSz = Math.Max(11f, Math.Min(lh - 1f, 15f));       // Inline lock badge square size
                    float w = 0f, h = lh; int pos = 0;
                    foreach (Match m in TokenRegex.Matches(line))
                    {
                        if (m.Index > pos) { var s = g.MeasureString(line.Substring(pos, m.Index - pos), fb, int.MaxValue, sf); w += s.Width; h = Math.Max(h, s.Height); }
                        if (m.Value.StartsWith("\uD83D\uDD12") || m.Value.StartsWith("\uD83D\uDD13"))
                            w += iconSz + 2f;                                   // Reserve width for inline lock/unlock tile icon
                        else
                        {
                            var ws = g.MeasureString(m.Value, GetPlanetFont(m.Value, fb), int.MaxValue, sf); // Measure planet word in its own .ttf
                            w += ws.Width; h = Math.Max(h, ws.Height);
                        }
                        pos = m.Index + m.Length;
                    }
                    if (pos < line.Length) { var t = g.MeasureString(line.Substring(pos), fb, int.MaxValue, sf); w += t.Width; h = Math.Max(h, t.Height); }
                    return new SizeF(w, h);
                }
            }

            /// <summary>
            /// Draws multi-font text with ClearType rendering: normal text uses PSU_DEFont.ttf (or OS font for XYZ/XYZR text),
            /// matched planet words switch to their planet .ttf font, and 🔒/🔓 emojis draw as custom yellow/blue-green padlock tiles.
            /// </summary>
            public static void DrawStyledText(Graphics g, string text, Font baseFont, Rectangle bounds, Color color, bool centerH = false, bool centerV = true, bool wordWrap = false)
            {
                if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0) return;
                Font fb = IsOsOnlyText(text) ? GetOsFont(baseFont) : GetDefaultFont(baseFont); // Choose OS font for XYZ/XYZR, else PSU_DEFont/OS fallback
                var prevHint = g.TextRenderingHint; var prevClip = g.Clip; var prevSmooth = g.SmoothingMode; // Save GDI+ state
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.SetClip(bounds, CombineMode.Intersect); // Clip text strictly inside target bounds
                try
                {
                    using (var br = new SolidBrush(color))
                    {
                        if (wordWrap && !HasActivePlanetWord(text) && !HasLockEmoji(text)) // Multi-line wrapped ribbon buttons (e.g. "Save to MongoDB")
                        {
                            using (var sfWrap = new StringFormat { Alignment = centerH ? StringAlignment.Center : StringAlignment.Near, LineAlignment = centerV ? StringAlignment.Center : StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter })
                                g.DrawString(text, fb, br, bounds, sfWrap);
                            return;
                        }
                        var lines = text.Replace("\r\n", "\n").Split('\n');                                         // Process line-by-line
                        float lh = Math.Max(fb.GetHeight(g), 13f);                                                  // Per-line vertical step
                        float iconSz = Math.Max(11f, Math.Min(lh - 1f, 15f));                                       // Inline lock icon size
                        float y = centerV ? bounds.Y + Math.Max(0f, (bounds.Height - lh * lines.Length) / 2f) : bounds.Y;
                        using (var sf = RunFormat())
                        {
                            foreach (string line in lines)
                            {
                                float x = centerH ? bounds.X + Math.Max(0f, (bounds.Width - MeasureLine(g, line, fb).Width) / 2f) : bounds.X;
                                bool hasLock = HasLockEmoji(line);
                                bool hasPlanet = HasActivePlanetWord(line);
                                if (!hasLock && !hasPlanet) { g.DrawString(line, fb, br, x, y, sf); } // Plain line
                                else if (!hasLock && StyleWholeMatchedLine)                           // Optional whole-line planet style
                                {
                                    var wf = GetPlanetFont(FirstActiveWord(line), fb);
                                    g.DrawString(line, wf, br, x, y + (lh - g.MeasureString(line, wf, int.MaxValue, sf).Height) / 2f, sf);
                                }
                                else // Mixed-token line: draw normal text, custom lock icons, and planet words sequentially
                                {
                                    int pos = 0;
                                    foreach (Match m in TokenRegex.Matches(line))
                                    {
                                        if (m.Index > pos) // Draw text preceding the token in default UI font
                                        {
                                            string pre = line.Substring(pos, m.Index - pos);
                                            g.DrawString(pre, fb, br, x, y, sf);
                                            x += g.MeasureString(pre, fb, int.MaxValue, sf).Width;
                                        }
                                        if (m.Value.StartsWith("\uD83D\uDD12") || m.Value.StartsWith("\uD83D\uDD13")) // Replace 🔒/🔓 with custom vector lock tile
                                        {
                                            g.SmoothingMode = SmoothingMode.AntiAlias;
                                            DrawLockBadgeIcon(g, new RectangleF(x, y + (lh - iconSz) / 2f, iconSz, iconSz), m.Value.StartsWith("\uD83D\uDD12"), color.A);
                                            x += iconSz + 2f;
                                        }
                                        else // Draw matched planet name in its dedicated planet .ttf font
                                        {
                                            Font wf = GetPlanetFont(m.Value, fb);
                                            var wsz = g.MeasureString(m.Value, wf, int.MaxValue, sf);
                                            g.DrawString(m.Value, wf, br, x, y + (lh - wsz.Height) / 2f, sf);
                                            x += wsz.Width;
                                        }
                                        pos = m.Index + m.Length;
                                    }
                                    if (pos < line.Length) g.DrawString(line.Substring(pos), fb, br, x, y, sf); // Trailing text after last token
                                }
                                y += lh;
                            }
                        }
                    }
                }
                finally { g.SmoothingMode = prevSmooth; g.Clip = prevClip; g.TextRenderingHint = prevHint; } // Restore caller Graphics state
            }

            /// <summary>Returns true when a string references "XYZ", "XYZR", or X:/Y:/Z:/Rot coordinate markers so it stays on the OS font instead of PSU_DEFont.ttf.</summary>
            public static bool IsOsOnlyText(string text)
            {
                if (string.IsNullOrEmpty(text)) return false;
                if (text.IndexOf("XYZ", StringComparison.OrdinalIgnoreCase) >= 0) return true; // Matches "XYZ", "XYZR", "Reset XYZ", etc.
                if (text.Length < 140)
                {
                    bool hasX = text.IndexOf("X:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasY = text.IndexOf("Y:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasZ = text.IndexOf("Z:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasR = text.IndexOf("Rot", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("R:", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("G:", StringComparison.OrdinalIgnoreCase) >= 0;
                    if ((hasX && (hasY || hasZ || hasR)) || (hasY && hasZ) || (hasZ && hasR))
                        return true;
                }
                return false;
            }

            /// <summary>Identifies coordinate readout controls (CursorStrip and inspector X/Y/Z/Rot labels) that must use the OS font capped at 12px.</summary>
            public static bool IsCoordReadout(Control c)
            {
                if (c == null) return false;
                if (CoordControls.Contains(c)) return true; // Explicitly marked by MarkCoordReadoutTree (CursorStrip)
                for (var p = c.Parent; p != null; p = p.Parent)
                    if (CoordControls.Contains(p)) return true;
                string name = c.Name ?? ""; // Heuristic match by control field name
                if (name.IndexOf("coord", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("cursor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("readout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("xyzg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("xyzr", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                string t = c.Text ?? ""; // Heuristic match by live coordinate text content
                if (t.Length > 0 && t.Length < 140)
                {
                    bool hasX = t.IndexOf("X:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasY = t.IndexOf("Y:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasZ = t.IndexOf("Z:", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasR = t.IndexOf("Rot", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("R:", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("G:", StringComparison.OrdinalIgnoreCase) >= 0;
                    if ((hasX && (hasY || hasZ || hasR)) || (hasY && hasZ) || (hasZ && hasR))
                        return true;
                }
                return false;
            }

            /// <summary>Returns true if a control must be excluded from PSU_DEFont.ttf (coordinate readouts and any XYZ / XYZR button or label).</summary>
            public static bool IsOsOnlyControl(Control c)
            {
                if (c == null) return false;
                if (IsCoordReadout(c)) return true;
                string name = c.Name ?? "";
                if (name.IndexOf("xyz", StringComparison.OrdinalIgnoreCase) >= 0) return true; // Covers Reset XYZ / XYZR controls by Name
                return IsOsOnlyText(c.Text);
            }

            /// <summary>Replaces PSU_DEFont.ttf with the OS default UI font while preserving size, style, and units (used for XYZ / XYZR / coordinate text).</summary>
            public static Font GetOsFont(Font baseFont)
            {
                Font fb = baseFont ?? SystemFonts.MessageBoxFont;
                if (DefaultFamily != null && string.Equals(fb.FontFamily.Name, DefaultFamily.Name, StringComparison.OrdinalIgnoreCase))
                    return BuildCachedFont(SystemFonts.MessageBoxFont.FontFamily, fb.Size, fb.Style, fb.Unit, SystemFonts.MessageBoxFont);
                return fb;
            }

            /// <summary>Returns an OS font guaranteed never to exceed maxPx (default 12px) for crisp, non-overflowing XYZR coordinate strips.</summary>
            public static Font GetMaxPixelOsFont(Font baseFont, float maxPx = MaxCoordPixels)
            {
                Font fb = GetOsFont(baseFont);
                float px = fb.Unit == GraphicsUnit.Pixel ? fb.Size : fb.SizeInPoints * 96f / 72f; // Convert pt to px at standard 96 DPI
                float clamped = Math.Min(px, maxPx);                                             // Enforce <= 12px limit
                if (fb.Unit == GraphicsUnit.Pixel && fb.Size <= maxPx + 0.05f) return fb;
                return BuildCachedFont(fb.FontFamily, clamped, fb.Style, GraphicsUnit.Pixel, fb);
            }

            /// <summary>Enforces the OS font and 12px ceiling on a coordinate readout control (guarded against recursive FontChanged events).</summary>
            public static void ClampCoordFont(Control c)
            {
                if (c == null || c.IsDisposed || !IsCoordReadout(c) || !Clamping.Add(c)) return;
                try
                {
                    Font target = GetMaxPixelOsFont(c.Font, MaxCoordPixels);
                    if (!ReferenceEquals(c.Font, target)) c.Font = target;
                    if (c is Label lbl) lbl.UseCompatibleTextRendering = false; // Native GDI rendering for crisp 12px OS numerals
                }
                catch { }
                finally { Clamping.Remove(c); }
            }

            /// <summary>Ensures any XYZ / XYZR / coordinate control uses the OS font (and caps coordinate readouts at 12px).</summary>
            public static void EnsureOsFont(Control c)
            {
                if (c == null || c.IsDisposed || !Clamping.Add(c)) return;
                try
                {
                    Font target = IsCoordReadout(c) ? GetMaxPixelOsFont(c.Font, MaxCoordPixels) : GetOsFont(c.Font);
                    if (!ReferenceEquals(c.Font, target)) c.Font = target;
                    if (c is ButtonBase bb) bb.UseCompatibleTextRendering = false;
                    else if (c is Label lbl) lbl.UseCompatibleTextRendering = false;
                }
                catch { }
                finally { Clamping.Remove(c); }
            }

            /// <summary>Recursively registers a container (such as the CursorStrip coordinate readout) as OS-font + 12px max.</summary>
            public static void MarkCoordReadoutTree(Control root)
            {
                if (root == null) return;
                CoordControls.Add(root);
                ClampCoordFont(root);
                foreach (Control child in root.Controls) MarkCoordReadoutTree(child);
            }

            /// <summary>Applies PSU_DEFont.ttf to a single control (and its ToolStrip items / DataGridView styles), excluding XYZ/XYZR controls and planet fonts.</summary>
            public static void ApplyDefaultFont(Control c)
            {
                if (c == null) return;
                try
                {
                    if (IsOsOnlyControl(c)) // Never apply PSU_DEFont.ttf to XYZ, XYZR coordinate controls
                    {
                        EnsureOsFont(c);
                        return;
                    }
                    if (!HasDefaultFont) return; // Keep OS font untouched when PSU_DEFont.ttf is not installed
                    if (!IsPlanetFont(c.Font))
                    {
                        Font target = GetDefaultFont(c.Font);
                        if (!ReferenceEquals(c.Font, target)) c.Font = target;
                    }
                    if (c is ButtonBase bb) bb.UseCompatibleTextRendering = true; // GDI+ rendering required to draw PrivateFontCollection fonts on WinForms buttons/labels
                    else if (c is Label lbl2) lbl2.UseCompatibleTextRendering = true;
                    if (c is ToolStrip ts)
                    {
                        foreach (ToolStripItem item in ts.Items)
                            if (!IsPlanetFont(item.Font) && !IsOsOnlyText(item.Text)) item.Font = GetDefaultFont(item.Font);
                    }
                    else if (c is DataGridView dgv)
                    {
                        if (dgv.DefaultCellStyle != null) dgv.DefaultCellStyle.Font = GetDefaultFont(dgv.DefaultCellStyle.Font ?? dgv.Font);
                        if (dgv.ColumnHeadersDefaultCellStyle != null) dgv.ColumnHeadersDefaultCellStyle.Font = GetDefaultFont(dgv.ColumnHeadersDefaultCellStyle.Font ?? dgv.Font);
                        if (dgv.RowHeadersDefaultCellStyle != null) dgv.RowHeadersDefaultCellStyle.Font = GetDefaultFont(dgv.RowHeadersDefaultCellStyle.Font ?? dgv.Font);
                    }
                }
                catch { }
            }

            /// <summary>Recursively attaches PSU_DEFont.ttf, planet-font word painting, XYZ exclusion, and custom lock icons across the entire form tree.</summary>
            public static void Attach(Control root)
            {
                if (root == null) return;
                EnsureInitialized();
                Hook(root);
                foreach (Control child in root.Controls) Attach(child); // Walk all child panels, tabs, and inspectors
            }

            /// <summary>Hooks OwnerDraw / Paint / TextChanged handlers onto a single control based on its WinForms control type.</summary>
            static void Hook(Control c)
            {
                if (c == null || !Hooked.Add(c)) return; // Ensure each control is hooked once
                c.Disposed += (s, e) => { Hooked.Remove(c); CoordControls.Remove(c); Clamping.Remove(c); OrigFonts.Remove(c); };
                c.ControlAdded += (s, e) => { if (e.Control != null) Attach(e.Control); }; // Auto-hook dynamically added child controls
                c.FontChanged += (s, e) => { if (IsOsOnlyControl(c)) EnsureOsFont(c); };   // Keep XYZ/XYZR/coord fonts locked to OS <= 12px
                c.TextChanged += (s, e) =>
                {
                    if (IsOsOnlyControl(c)) EnsureOsFont(c);
                    if (c is ButtonBase bb0 && HasLockEmoji(bb0.Text) && !Aero.IsInRibbon(bb0)) { OfficeButton.Attach(bb0); bb0.Invalidate(); } // Right-panel Lock button switches to custom padlock tile icon
                };
                ApplyDefaultFont(c);
                if (c is ButtonBase bbInit && HasLockEmoji(bbInit.Text) && !Aero.IsInRibbon(bbInit))
                {
                    OfficeButton.Attach(bbInit); // Attach OfficeButton painter to non-ribbon 🔒/🔓 buttons (e.g. right inspector Lock button)
                }
                else if (c is ListBox lb) // Missions list, Lobbies list, and "In this block" list
                {
                    bool custom = lb.DrawMode != DrawMode.Normal; // Respect existing custom DrawItem handlers if present
                    if (!custom) { lb.DrawMode = DrawMode.OwnerDrawFixed; if (lb.ItemHeight < 16) lb.ItemHeight = Math.Max(16, lb.Font.Height + 3); }
                    lb.DrawItem += (s, e) =>
                    {
                        if (e.Index < 0 || e.Index >= lb.Items.Count) return;
                        string text = lb.GetItemText(lb.Items[e.Index]);
                        if (custom && !HasActivePlanetWord(text) && !HasLockEmoji(text) && !HasDefaultFont) return;
                        bool sel = (e.State & DrawItemState.Selected) != 0;
                        using (var bg = new SolidBrush(sel ? Color.FromArgb(0, 120, 215) : lb.BackColor)) e.Graphics.FillRectangle(bg, e.Bounds); // Selection highlight fill
                        var tr = new Rectangle(e.Bounds.X + 2, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 4), e.Bounds.Height);
                        Color fg = sel ? Color.White : lb.ForeColor;
                        if (HasDefaultFont || HasActivePlanetWord(text) || HasLockEmoji(text)) DrawStyledText(e.Graphics, text, e.Font ?? lb.Font, tr, fg, false, true);
                        else TextRenderer.DrawText(e.Graphics, text, e.Font ?? lb.Font, tr, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                        e.DrawFocusRectangle();
                    };
                }
                else if (c is TreeView tv) // "Maps in your game" catalog tree (styles Parum / Neudaiz / Moatoob map names per word)
                {
                    tv.DrawMode = TreeViewDrawMode.OwnerDrawText;
                    tv.DrawNode += (s, e) =>
                    {
                        if (e.Node == null) return;
                        string text = e.Node.Text ?? "";
                        if (!HasDefaultFont && !HasActivePlanetWord(text) && !HasLockEmoji(text)) { e.DrawDefault = true; return; }
                        e.DrawDefault = false;
                        Font nf = GetDefaultFont(e.Node.NodeFont ?? tv.Font);
                        bool sel = (e.State & TreeNodeStates.Selected) != 0;
                        Color bgCol = sel ? ((e.State & TreeNodeStates.Focused) != 0 || tv.Focused ? Color.FromArgb(0, 120, 215) : Color.FromArgb(52, 58, 72)) : tv.BackColor;
                        Color fgCol = sel ? Color.White : (!e.Node.ForeColor.IsEmpty ? e.Node.ForeColor : tv.ForeColor);
                        int w = Math.Min(Math.Max(e.Bounds.Width, (int)Math.Ceiling(MeasureLine(e.Graphics, text, nf).Width) + 8), Math.Max(e.Bounds.Width, tv.ClientSize.Width - e.Bounds.X));
                        var rect = new Rectangle(e.Bounds.X, e.Bounds.Y, w, e.Bounds.Height);
                        using (var bg = new SolidBrush(bgCol)) e.Graphics.FillRectangle(bg, rect);
                        DrawStyledText(e.Graphics, text, nf, new Rectangle(rect.X + 2, rect.Y, Math.Max(0, rect.Width - 2), rect.Height), fgCol, false, true);
                    };
                }
                else if (c is DataGridView dgv) // Ranks, Drops, and Enemy roster grids
                {
                    dgv.CellPainting += (s, e) =>
                    {
                        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                        string text = Convert.ToString(e.FormattedValue);
                        if (!HasActivePlanetWord(text) && !HasLockEmoji(text)) return; // Only custom-paint cells containing planet names or lock emojis
                        e.PaintBackground(e.CellBounds, true);
                        bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
                        var tr = new Rectangle(e.CellBounds.X + 3, e.CellBounds.Y + 1, Math.Max(0, e.CellBounds.Width - 6), Math.Max(0, e.CellBounds.Height - 2));
                        DrawStyledText(e.Graphics, text, e.CellStyle.Font ?? dgv.Font, tr, sel ? e.CellStyle.SelectionForeColor : e.CellStyle.ForeColor, false, true);
                        e.Paint(e.CellBounds, DataGridViewPaintParts.Border);
                        e.Handled = true;
                    };
                }
                else if (c is RichTextBox rtb) // Multi-font rich text boxes: highlights each matched planet word independently
                {
                    bool busy = false;
                    void SyncRtb()
                    {
                        if (busy || rtb.IsDisposed) return;
                        busy = true;
                        try
                        {
                            int s0 = rtb.SelectionStart, sl = rtb.SelectionLength; // Preserve user caret/selection
                            Font orig = OrigFonts.TryGetValue(rtb, out var f0) ? f0 : (OrigFonts[rtb] = GetDefaultFont(rtb.Font));
                            rtb.SelectAll(); rtb.SelectionFont = orig;
                            if (HasActivePlanetWord(rtb.Text))
                                foreach (Match m in PlanetRegex.Matches(rtb.Text))
                                {
                                    Font wf = GetPlanetFont(m.Value, orig);
                                    if (!ReferenceEquals(wf, orig)) { rtb.Select(m.Index, m.Length); rtb.SelectionFont = wf; }
                                }
                            rtb.Select(s0, sl);
                        }
                        catch { }
                        finally { busy = false; }
                    }
                    rtb.TextChanged += (s, e) => SyncRtb();
                    SyncRtb();
                }
                else if (c is TextBox tb) // Single-line TextBox: swaps font when exact trimmed text is a planet name, else uses PSU_DEFont/OS font
                {
                    OrigFonts[tb] = GetDefaultFont(tb.Font);
                    void SyncTb()
                    {
                        if (!OrigFonts.TryGetValue(tb, out var orig)) return;
                        string trimmed = (tb.Text ?? "").Trim();
                        Font target = !tb.Multiline && PlanetFiles.ContainsKey(trimmed) ? GetPlanetFont(trimmed, orig) : orig;
                        if (!ReferenceEquals(tb.Font, target)) tb.Font = target;
                    }
                    tb.TextChanged += (s, e) => SyncTb();
                    SyncTb();
                }
                else if (c is Label lbl) // Standard Labels containing planet names or lock emojis
                {
                    lbl.Paint += (s, e) =>
                    {
                        if (!HasActivePlanetWord(lbl.Text) && !HasLockEmoji(lbl.Text)) return;
                        Color fill = lbl.BackColor;
                        if (fill == Color.Transparent) // Resolve opaque ancestor BackColor to cleanly overpaint base label text
                        {
                            Control p = lbl.Parent;
                            while (p != null && p.BackColor == Color.Transparent) p = p.Parent;
                            fill = p != null ? p.BackColor : Color.FromArgb(26, 27, 33);
                        }
                        using (var bg = new SolidBrush(fill)) e.Graphics.FillRectangle(bg, lbl.ClientRectangle);
                        bool ch = lbl.TextAlign == ContentAlignment.TopCenter || lbl.TextAlign == ContentAlignment.MiddleCenter || lbl.TextAlign == ContentAlignment.BottomCenter;
                        bool cv = lbl.TextAlign == ContentAlignment.MiddleLeft || lbl.TextAlign == ContentAlignment.MiddleCenter || lbl.TextAlign == ContentAlignment.MiddleRight;
                        var pad = lbl.Padding;
                        DrawStyledText(e.Graphics, lbl.Text, lbl.Font, new Rectangle(pad.Left, pad.Top, Math.Max(0, lbl.Width - pad.Horizontal), Math.Max(0, lbl.Height - pad.Vertical)), lbl.Enabled ? lbl.ForeColor : SystemColors.GrayText, ch, cv);
                    };
                }
            }
        }
        /// <summary>
        /// Win32 Desktop Window Manager (DWM) Glass Controller &amp; Office 2007 Ribbon Builder.
        /// Handles dark title-bar / Win11 Acrylic / Vista-7 Aero glass, reparents MainForm's original MenuStrip and ToolBar controls into
        /// three ribbon pages ("Home", "Server", "Change mode"), builds the centered CursorStrip, and attaches OfficeButton &amp; PsuPlanetFonts.
        /// </summary>
        static class Aero
        {
            public const int WM_DWMCOMPOSITIONCHANGED = 0x031E, WM_THEMECHANGED = 0x031A; // Win32 theme/glass broadcast messages watched by WndProc
            const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;                             // Win32 title-bar drag message sent when dragging empty AeroHeader glass
            const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19, DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_SYSTEMBACKDROP_TYPE = 38, DWMSBT_TRANSIENTWINDOW = 3; // Win10/11 DWM attributes
            [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int Left, Right, Top, Bottom; } // Glass margin insets passed to DwmExtendFrameIntoClientArea
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct OSVERSIONINFOEX // Struct for RtlGetVersion (bypasses Environment.OSVersion 6.2 compatibility lie on Win8.1/10/11)
            {
                public int dwOSVersionInfoSize, dwMajorVersion, dwMinorVersion, dwBuildNumber, dwPlatformId;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szCSDVersion;
                public ushort wServicePackMajor, wServicePackMinor, wSuiteMask; public byte wProductType, wReserved;
            }
            [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);         // Extends Aero glass downward into AeroHeader
            [DllImport("dwmapi.dll")] static extern int DwmIsCompositionEnabled(out bool enabled);                              // Checks if DWM glass composition is enabled
            [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);  // Enables Win10/11 dark title bar & acrylic backdrop
            [DllImport("ntdll.dll", CharSet = CharSet.Unicode)] static extern int RtlGetVersion(ref OSVERSIONINFOEX info);      // Queries the true Windows build number
            [DllImport("user32.dll")] static extern bool ReleaseCapture();                                                      // Releases mouse capture before native window drag
            [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);     // Initiates OS-native window dragging from glass area
            static Version real;

            /// <summary>Returns the real Windows OS version via ntdll!RtlGetVersion (cached after first lookup).</summary>
            public static Version Windows
            {
                get
                {
                    if (real != null) return real;
                    try
                    {
                        var v = new OSVERSIONINFOEX { dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEX)) };
                        real = RtlGetVersion(ref v) == 0 ? new Version(v.dwMajorVersion, v.dwMinorVersion, v.dwBuildNumber) : Environment.OSVersion.Version;
                    }
                    catch { real = Environment.OSVersion.Version; }
                    return real;
                }
            }
            static bool Composition { get { try { return DwmIsCompositionEnabled(out bool on) == 0 && on; } catch { return false; } } } // True when Windows DWM is active
            static bool Vista7 => Windows.Major == 6 && Windows.Minor <= 1;                                                               // True on Windows Vista / Windows 7
            static bool Win11Acrylic => Windows.Major >= 10 && Windows.Build >= 22621;                                                    // True on Windows 11 22H2+ (supports Acrylic)

            /// <summary>True when real DWM glass/acrylic should show behind AeroHeader; false paints custom smoky Vista glass instead.</summary>
            public static bool GlassActive(MainForm f) => Own.Get(f, "Shot") == null && Composition && (Vista7 || Win11Acrylic);

            /// <summary>Applies Win10/11 dark title bar, Win11 acrylic backdrop, and top glass frame margin matching AeroHeader.Height.</summary>
            public static void ApplyFrame(MainForm f)
            {
                if (!f.IsHandleCreated) return;
                if (Windows.Major >= 10 && Windows.Build >= 17763) // Windows 10 1809+ dark title bar support
                {
                    int on = 1;
                    if (DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, 4) != 0)
                        DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref on, 4);
                }
                if (Win11Acrylic) // Windows 11 22H2+ acrylic glass backdrop
                {
                    int backdrop = DWMSBT_TRANSIENTWINDOW;
                    DwmSetWindowAttribute(f.Handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, 4);
                }
                if (Composition && Windows.Major >= 6) // Extend DWM glass down by aeroHeader.Height (64px)
                {
                    var m = new MARGINS { Top = f.aeroHeader != null && GlassActive(f) ? f.aeroHeader.Height : 0 };
                    DwmExtendFrameIntoClientArea(f.Handle, ref m);
                }
            }

            /// <summary>Begins native OS window dragging when the user clicks and drags empty glass space inside AeroHeader.</summary>
            public static void DragWindow(Form f)
            {
                try { ReleaseCapture(); SendMessage(f.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero); } catch { }
            }
            public static readonly OfficeDarkRenderer Renderer = new OfficeDarkRenderer(); // Shared Office 2007 Black renderer for menus & StatusStrip

            /// <summary>Finds a top-level MenuStrip item by display name (ignoring '&amp;' mnemonic underscores).</summary>
            static ToolStripMenuItem Top(MenuStrip menu, string text) =>
                menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => string.Equals(i.Text.Replace("&", ""), text, StringComparison.OrdinalIgnoreCase));

            /// <summary>
            /// Main ribbon initialization called from MainForm.OnLoad:
            ///  - Locates MainForm's original File, Server, Map, Change mode menus and top toolbars.
            ///  - Builds "Home" tab (Mission, Place Objects, Sky View &amp; Layers, Transform &amp; Snapping groups).
            ///  - Builds "Server" tab (MongoDB group: "Save to MongoDB" Memory Stick icon + "Delete from MongoDB" Pete icon).
            ///  - Builds "Change mode" tab (Editor group: "Mission Editor" GUARDIANS icon + "Lobby Editor" Lobby Geasture icon).
            ///  - Mounts AeroHeader (top), aeroRibbon (middle, 134px), and centered CursorStrip (bottom, 32px), hiding legacy bars.
            /// </summary>
            public static void Apply(MainForm f)
            {
                PsuPlanetFonts.EnsureInitialized();                         // Load PSU_DEFont.ttf and planet .ttf fonts before measuring controls
                var menu = f.MainMenuStrip;
                if (menu == null || menu.Items.Count == 0) return;          // Abort safely if MainForm has no MenuStrip
                foreach (ToolStripItem top in menu.Items)
                    if (top is ToolStripMenuItem mi) StyleDropDown(mi);     // Apply dark Office renderer & PSU_DEFont to all dropdown menus
                foreach (var ss in f.Controls.OfType<StatusStrip>()) ss.Renderer = Renderer; // Apply Office 2007 Black gradient to bottom StatusStrip
                var tops = menu.Items.OfType<ToolStripMenuItem>().ToList();
                var file = Top(menu, "File") ?? tops.FirstOrDefault();      // "File" menu -> moved into the File Infinity orb popup (New, Copy, Import, Export, Restore)
                var server = Top(menu, "Server");                           // "Server" menu -> moved into "Server" ribbon tab (Save/Delete MongoDB)
                var map = Top(menu, "Map");                                 // "Map" menu -> first item wired to Quick Access Landale ship icon ("This map's objects")
                var mode = Top(menu, "Change mode");                        // "Change mode" menu -> wired to "Change mode" tab & File orb switcher
                var bars = f.Controls.OfType<FlowLayoutPanel>().Where(p => p.Dock == DockStyle.Top).ToList();
                var mainBar = bars.FirstOrDefault(b => b.Controls.Cast<Control>().Any(c => c is Button && c.Text == "Check"));          // Legacy top toolbar #1
                var qolBar = bars.FirstOrDefault(b => b != mainBar && b.Controls.Cast<Control>().Any(c => c is CheckBox && c.Text == "Floor Collision")); // Legacy toolbar #2
                var ribbon = new Panel { Dock = DockStyle.Top, Height = 134 }; // Ribbon body container (change Height here to resize ribbon vertically)
                Ribbon(ribbon);
                var home = Page();                                          // Ribbon Tab 1: "Home" (Alt+H)
                var serverPage = Page();                                    // Ribbon Tab 2: "Server" (Alt+S)
                var modePage = Page();                                      // Ribbon Tab 3: "Change mode" (Alt+C)
                var gMission = Group("Mission", 300);                       // Home Group 1: Big Check button + Auto helpers + Wake/Walk + Routes + Fit
                var gPlace = Group("Place Objects", 570);                   // Home Group 2: All placement tool radio buttons (Select/move, Enemy group, Box, Door, etc.)
                var gView = Group("Sky View & Layers", 322);                // Home Group 3: Floor/Wall Collision, Route Shape, Height Detection, 3D View, Door Models, Box Models, Switch Box Model, Text Fallback
                var gTransform = Group("Transform & Snapping", 330);        // Home Group 4: Rotate Y, Lock, Lock All, Reset Height, Reset XYZ, Snapping, Snap Height, Normalize Height
                var missionSide = new FlowLayoutPanel { Width = 300 - 78, Height = 102, WrapContents = true, BackColor = Color.Transparent, Margin = Padding.Empty, Padding = Padding.Empty };
                var missionRest = new List<Control>();
                Button checkBtn = null, fitBtn = null;                      // Captured so Quick Access "Check" and "Fit map" trigger the exact same handlers
                Control cursorReadout = null;                               // Captured from qolBar and relocated to centered CursorStrip below the ribbon
                if (mainBar != null)
                {
                    foreach (var c in mainBar.Controls.Cast<Control>().ToList())
                    {
                        if (c is RadioButton rb && rb.Appearance == Appearance.Button) { Move(c, gPlace.Inner); continue; } // Placement tool toggles -> Place Objects group
                        if (c is Label l && l.Text.Trim().StartsWith("Place")) { mainBar.Controls.Remove(c); continue; }    // Drop redundant "Place:" caption (replaced by group header)
                        if (c is Button b && b.Text == "Check")             // Promote "Check" into a large 60x96 button with custom wrench badge icon
                        {
                            checkBtn = b;
                            b.AutoSize = false;
                            b.Size = new Size(60, 96);
                            b.Margin = new Padding(2, 2, 6, 2);
                            OfficeButton.SetIcon(b, "check");               // Draws DrawCheckIcon (HD white circle with transparent diagonal wrench cutout)
                            Move(c, gMission.Inner);
                            continue;
                        }
                        if (c is Button fb && fb.Text == "Fit") fitBtn = fb; // Capture "Fit" button for Quick Access Fit map action
                        missionRest.Add(c);
                    }
                    gMission.Inner.Controls.Add(missionSide);               // Place Auto-* buttons first, then Wake/Walk, Routes, Fit beside big Check button
                    foreach (var c in missionRest.Where(x => x.Text.StartsWith("Auto")).Concat(missionRest.Where(x => !x.Text.StartsWith("Auto"))).ToList())
                        Move(c, missionSide);
                }
                if (qolBar != null)
                {
                    // Field names routed into "Sky View & Layers"; all remaining qolBar buttons go to "Transform & Snapping"
                    var view = new HashSet<string> { "floorCollisionBtn", "wallCollisionBtn", "routeShapeBtn", "heightDetectionBtn", "view3DBtn", "doorModelsBtn", "boxModelsBtn", "boxModelPickBtn", "textFallbackBtn" };
                    var viewControls = new HashSet<Control>(view.Select(n => Own.Get<Control>(f, n)).Where(x => x != null));
                    foreach (var c in qolBar.Controls.Cast<Control>().ToList())
                    {
                        if (!(c is ButtonBase)) { cursorReadout = c; continue; } // Non-button control in qolBar is the XYZR cursor readout label/panel
                        Move(c, viewControls.Contains(c) ? gView.Inner : gTransform.Inner);
                    }
                }
                foreach (var g in new[] { gMission, gPlace, gView, gTransform }) home.Controls.Add(g);
                var gServer = Group("MongoDB", 214);                        // Server tab group: Save (Memory Stick icon) & Delete (Pete PM icon)
                if (server != null)
                    foreach (var it in server.DropDownItems.OfType<ToolStripMenuItem>())
                        gServer.Inner.Controls.Add(BigButton(it.Text, it.Text.StartsWith("Save") ? "save" : "delete", () => it.PerformClick(), () => it.Enabled));
                serverPage.Controls.Add(gServer);
                var gMode = Group("Editor", 230);                           // Change mode tab group: Mission Editor (GUARDIANS) & Lobby Editor (Lobby Geasture)
                if (mode != null && mode.DropDownItems.Count >= 2)
                {
                    var mItem = mode.DropDownItems[0] as ToolStripMenuItem;
                    var lItem = mode.DropDownItems[1] as ToolStripMenuItem;
                    gMode.Inner.Controls.Add(BigToggle("Mission Editor", "mission", () => { mItem?.PerformClick(); f.aeroHeader?.Refresh(); }, () => !Own.Flag(f, "lobbyMode")));
                    gMode.Inner.Controls.Add(BigToggle("Lobby Editor", "lobby", () => { lItem?.PerformClick(); f.aeroHeader?.Refresh(); }, () => Own.Flag(f, "lobbyMode")));
                }
                modePage.Controls.Add(gMode);
                foreach (var p in new[] { home, serverPage, modePage }) { p.Visible = false; ribbon.Controls.Add(p); }
                home.Visible = true;                                        // Start on the "Home" ribbon tab
                var header = new AeroHeader(f, file, map, new[] { ("Home", (Control)home), ("Server", serverPage), ("Change mode", modePage) },
                    () => checkBtn?.PerformClick(), () => fitBtn?.PerformClick(), mode);
                f.aeroHeader = header;
                f.aeroRibbon = ribbon;
                if (cursorReadout != null)                                  // Dock centered XYZR readout strip right under the ribbon
                {
                    var strip = CursorStrip(cursorReadout);
                    f.Controls.Add(strip);
                    strip.SendToBack();
                }
                f.Controls.Add(ribbon);                                     // Docking order (SendToBack pushes closer to top): header -> ribbon -> cursor strip
                ribbon.SendToBack();
                f.Controls.Add(header);
                header.SendToBack();
                menu.Visible = false;                                       // Hide original WinForms MenuStrip and legacy toolbars (still alive for click delegation)
                if (mainBar != null) mainBar.Visible = false;
                if (qolBar != null) qolBar.Visible = false;
                Walk(f, c => { if (c is ButtonBase b && Equals(b.Tag, "aero") && b.FlatStyle != FlatStyle.System) OfficeButton.Attach(b); }); // Skin all Tag="aero" buttons
                PsuPlanetFonts.Attach(f);                                   // Apply PSU_DEFont.ttf, planet fonts, XYZ exclusion, 12px coord clamp, and non-ribbon lock badges
                foreach (var it in new[] { mode?.DropDownItems.Count > 0 ? mode.DropDownItems[0] : null, mode?.DropDownItems.Count > 1 ? mode.DropDownItems[1] : null }.OfType<ToolStripMenuItem>())
                    it.Click += (s, e) => f.BeginInvoke((Action)(() => { header.Invalidate(); ribbon.Refresh(); })); // Redraw Mission/Lobby badge & ribbon after mode switch
                ApplyFrame(f);
            }

            /// <summary>Returns true if a control lives inside a ribbon AeroGroup (used to keep ribbon Lock buttons text-only while right-panel Lock uses the icon tile).</summary>
            public static bool IsInRibbon(Control c)
            {
                for (var p = c; p != null; p = p.Parent)
                    if (p is AeroGroup) return true;
                return false;
            }

            /// <summary>
            /// Converts ribbon Lock / Lock All button emojis into clean action words:
            ///  - Unlocked (🔓 or unchecked) -> "Lock" / "Lock All"
            ///  - Locked   (🔒 or checked)   -> "Unlock" / "Unlock All"
            /// </summary>
            static string ReplaceLockEmojiWithWords(string text, bool isCheckable, bool isChecked, string controlName, bool isAllButton)
            {
                string raw = text ?? "";
                bool hasLockedEmoji = raw.IndexOf("\uD83D\uDD12", StringComparison.Ordinal) >= 0;   // 🔒 indicates currently locked -> next action is "Unlock"
                bool hasUnlockedEmoji = raw.IndexOf("\uD83D\uDD13", StringComparison.Ordinal) >= 0; // 🔓 indicates currently unlocked -> next action is "Lock"
                string cleaned = raw.Replace("\uD83D\uDD12", "").Replace("\uD83D\uDD13", "").Replace("\uFE0F", "").Trim();
                bool hasAll = isAllButton || cleaned.IndexOf("All", StringComparison.OrdinalIgnoreCase) >= 0 || (controlName ?? "").IndexOf("all", StringComparison.OrdinalIgnoreCase) >= 0;

                string word;
                if (hasUnlockedEmoji) word = "Lock";                                                // Unlocked state -> show "Lock"
                else if (hasLockedEmoji) word = "Unlock";                                           // Locked state -> show "Unlock"
                else if (isCheckable) word = isChecked ? "Unlock" : "Lock";                         // CheckBox fallback: unchecked -> "Lock", checked -> "Unlock"
                else if (cleaned.StartsWith("Unlock", StringComparison.OrdinalIgnoreCase)) word = "Unlock";
                else word = "Lock";

                return hasAll ? word + " All" : word;
            }

            /// <summary>Hooks ribbon Lock / Lock All buttons so their 🔒/🔓 emojis stay converted to "Lock", "Unlock", "Lock All", or "Unlock All" on state changes.</summary>
            static void HookRibbonLockWords(ButtonBase bb)
            {
                if (bb == null || bb.Text == "Check") return;
                string t0 = (bb.Text ?? "").Trim();
                string n0 = bb.Name ?? "";
                bool isLockBtn = t0.IndexOf("\uD83D\uDD12", StringComparison.Ordinal) >= 0 ||
                                 t0.IndexOf("\uD83D\uDD13", StringComparison.Ordinal) >= 0 ||
                                 n0.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 (bb.Image != null && (t0.Length == 0 || t0.Equals("All", StringComparison.OrdinalIgnoreCase)));
                if (!isLockBtn) return;
                bool isAll = t0.IndexOf("All", StringComparison.OrdinalIgnoreCase) >= 0 || n0.IndexOf("all", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isCheckable = bb is CheckBox || bb is RadioButton;
                bool updating = false;
                void SyncText()
                {
                    if (updating || bb.IsDisposed) return;
                    updating = true;
                    try
                    {
                        bool chk = (bb is CheckBox cb && cb.Checked) || (bb is RadioButton rb && rb.Checked);
                        string next = ReplaceLockEmojiWithWords(bb.Text, isCheckable, chk, bb.Name, isAll);
                        if (bb.Image != null) bb.Image = null;                                      // Clear any lock image so only clean words show in the ribbon
                        if (bb.Text != next) bb.Text = next;
                        int w = Math.Max(TextRenderer.MeasureText(bb.Text, bb.Font).Width, PsuPlanetFonts.MeasureWidth(bb.Text, bb.Font)) + 16;
                        if (!bb.AutoSize && bb.Width < w) bb.Width = w;                             // Widen ribbon button automatically if "Unlock All" needs more space
                    }
                    finally { updating = false; }
                }
                bb.TextChanged += (s, e) => SyncText();
                if (bb is CheckBox cb2) cb2.CheckedChanged += (s, e) => SyncText();
                SyncText();
            }

            /// <summary>Moves a legacy toolbar control into its target ribbon AeroGroup, applying PSU_DEFont.ttf, ribbon lock-word hooking, and 22px uniform height.</summary>
            static void Move(Control c, Control into)
            {
                c.Parent?.Controls.Remove(c);
                PsuPlanetFonts.ApplyDefaultFont(c);
                if (c is ButtonBase lockCandidate) HookRibbonLockWords(lockCandidate); // Strip 🔒/🔓 to words on ribbon buttons only
                c.Margin = c is Button b && b.Text == "Check" ? c.Margin : new Padding(1, 1, 2, 2);
                if (c is Label || (c is CheckBox cb && cb.Appearance == Appearance.Normal)) { c.BackColor = Color.Transparent; c.Padding = new Padding(0, 4, 0, 0); }
                if (c is ButtonBase bb && bb.AutoSize && !(bb is CheckBox nc && nc.Appearance == Appearance.Normal) && bb.Text != "Check")
                {
                    int w = Math.Max(bb.PreferredSize.Width, 24);
                    if (!string.IsNullOrEmpty(bb.Text))
                        w = Math.Max(w, Math.Max(TextRenderer.MeasureText(bb.Text, bb.Font).Width, PsuPlanetFonts.MeasureWidth(bb.Text, bb.Font)) + 14);
                    bb.AutoSize = false;
                    bb.Size = new Size(w, 22); // Compact 22px height lets 4 rows of buttons stack cleanly inside a 124px group
                }
                into.Controls.Add(c);
            }

            /// <summary>Creates the 32px dark bar directly beneath the ribbon that keeps the XYZR cursor/selection coordinate readout centered and capped at 12px OS font.</summary>
            static Panel CursorStrip(Control readout)
            {
                var strip = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Color.FromArgb(26, 27, 33) };
                readout.Parent?.Controls.Remove(readout);
                readout.Margin = Padding.Empty;
                PsuPlanetFonts.MarkCoordReadoutTree(readout); // Lock readout to OS font (no PSU_DEFont.ttf) and max 12px text size
                strip.Controls.Add(readout);
                void Centre()
                {
                    readout.Left = Math.Max(0, (strip.ClientSize.Width - readout.Width) / 2);
                    readout.Top = Math.Max(0, (strip.ClientSize.Height - readout.Height) / 2);
                }
                strip.Resize += (s, e) => Centre();           // Keep centered when window resizes
                readout.SizeChanged += (s, e) => Centre();    // Keep centered when coordinate text length changes
                strip.Paint += (s, e) =>
                {
                    var r = strip.ClientRectangle;
                    if (r.Width <= 0 || r.Height <= 0) return;
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(34, 35, 42), Color.FromArgb(22, 23, 28), LinearGradientMode.Vertical)) e.Graphics.FillRectangle(br, r);
                    using (var lo = new Pen(Color.FromArgb(10, 10, 14))) e.Graphics.DrawLine(lo, 0, r.Height - 1, r.Width, r.Height - 1);
                };
                Centre();
                return strip;
            }

            /// <summary>Creates a horizontal FlowLayoutPanel representing one ribbon tab page ("Home", "Server", or "Change mode").</summary>
            static FlowLayoutPanel Page() => new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(4, 4, 4, 2), WrapContents = false, FlowDirection = FlowDirection.LeftToRight };

            /// <summary>Creates a rounded 124px-tall ribbon group box with its category title drawn centered along the bottom edge.</summary>
            static AeroGroup Group(string caption, int width) => new AeroGroup(caption, width) { Height = 124 };

            /// <summary>Creates a large 96x74 action button for the "Server" ribbon tab ("Save to MongoDB" or "Delete from MongoDB") with a 30x30 vector icon above its label.</summary>
            static Button BigButton(string text, string icon, Action act, Func<bool> enabled)
            {
                var b = new Button { Text = text, AutoSize = false, Size = new Size(96, 74), Margin = new Padding(3), Tag = "aero", UseVisualStyleBackColor = true, TextAlign = ContentAlignment.BottomCenter };
                OfficeButton.SetIcon(b, icon); // "save" -> Memory Stick PRO-HG Duo, "delete" -> Pete PM
                b.Click += (s, e) => act();
                b.VisibleChanged += (s, e) => b.Enabled = enabled();
                b.MouseEnter += (s, e) => b.Enabled = enabled();
                return b;
            }

            /// <summary>Creates a large 100x74 toggle button for the "Change mode" ribbon tab ("Mission Editor" or "Lobby Editor") that lights up #00C10E when active.</summary>
            static CheckBox BigToggle(string text, string icon, Action act, Func<bool> on)
            {
                var b = new CheckBox { Text = text, Appearance = Appearance.Button, AutoSize = false, Size = new Size(100, 74), Margin = new Padding(3), Tag = "aero", UseVisualStyleBackColor = true, AutoCheck = false };
                OfficeButton.SetIcon(b, icon); // "mission" -> GUARDIANS emblem, "lobby" -> Lobby Geasture
                b.Checked = on();
                b.Click += (s, e) => { act(); b.Checked = on(); foreach (Control sib in b.Parent.Controls) if (sib is CheckBox o && o != b) o.Invalidate(); };
                b.Paint += (s, e) => { if (b.Checked != on()) b.Checked = on(); };
                return b;
            }

            /// <summary>Recursively traverses every descendant control under root and runs an action on each.</summary>
            static void Walk(Control root, Action<Control> act)
            {
                foreach (Control c in root.Controls) { act(c); Walk(c, act); }
            }

            /// <summary>Applies OfficeDarkRenderer, dark background/foreground colors, and PSU_DEFont.ttf recursively to a MenuStrip dropdown tree.</summary>
            static void StyleDropDown(ToolStripDropDownItem item)
            {
                item.DropDown.Renderer = Renderer;
                item.DropDown.Font = PsuPlanetFonts.GetDefaultFont(item.DropDown.Font);
                foreach (ToolStripItem sub in item.DropDownItems)
                {
                    sub.BackColor = OfficeDarkColors.DropBack;
                    sub.ForeColor = OfficeDarkColors.Text;
                    sub.Font = PsuPlanetFonts.GetDefaultFont(sub.Font);
                    if (sub is ToolStripDropDownItem dd && dd.HasDropDownItems) StyleDropDown(dd);
                }
            }

            /// <summary>Paints the 4-stop metallic Office 2007 Black gradient across the ribbon container panel with a top highlight and bottom shadow border.</summary>
            static void Ribbon(Panel bar)
            {
                bar.BackColor = Color.FromArgb(36, 38, 45);
                bar.Paint += (s, e) =>
                {
                    var r = bar.ClientRectangle;
                    if (r.Width <= 0 || r.Height <= 0) return;
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(58, 61, 70), Color.FromArgb(28, 29, 35), LinearGradientMode.Vertical))
                    {
                        br.InterpolationColors = new ColorBlend // Two-tone split metallic sheen at 50%/52%
                        {
                            Positions = new[] { 0f, 0.5f, 0.52f, 1f },
                            Colors = new[] { Color.FromArgb(56, 59, 68), Color.FromArgb(42, 44, 52), Color.FromArgb(36, 38, 45), Color.FromArgb(28, 29, 35) },
                        };
                        e.Graphics.FillRectangle(br, r);
                    }
                    using (var hi = new Pen(Color.FromArgb(34, 255, 255, 255))) e.Graphics.DrawLine(hi, 0, 0, r.Width, 0);               // Subtle glass top edge
                    using (var lo = new Pen(Color.FromArgb(12, 12, 16))) e.Graphics.DrawLine(lo, 0, r.Height - 1, r.Width, r.Height - 1); // Crisp bottom divider
                };
            }
        }
        /// <summary>
        /// Rounded translucent ribbon group container (e.g. "Mission", "Place Objects", "Sky View &amp; Layers",
        /// "Transform &amp; Snapping", "MongoDB", "Editor") with a subtle glass border and bottom category title bar.
        /// </summary>
        sealed class AeroGroup : Panel
        {
            public readonly FlowLayoutPanel Inner; // Inner wrapping container holding the group's buttons
            readonly string caption;               // Group title drawn centered in the bottom 16px band

            /// <summary>Initializes a ribbon group panel with the given bottom caption and fixed pixel width.</summary>
            public AeroGroup(string caption, int width)
            {
                this.caption = caption;
                Width = width;
                Padding = new Padding(4, 3, 4, 16); // Reserve 16px at bottom for the group title band
                Margin = new Padding(0, 0, 4, 0);   // 4px gap between adjacent ribbon groups
                BackColor = Color.Transparent;
                DoubleBuffered = true;              // Prevent flicker during resize/repaint
                Inner = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Color.Transparent, Padding = Padding.Empty, Margin = Padding.Empty };
                Controls.Add(Inner);
            }

            /// <summary>Paints the translucent glass card outline, inner specular rim, dark caption strip, and centered group title.</summary>
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(1.5f, 1.5f, Width - 4f, Height - 4f);
                using (var p = Round(r, 3f))
                {
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(40, 255, 255, 255), Color.FromArgb(6, 255, 255, 255), LinearGradientMode.Vertical)) g.FillPath(br, p); // Soft top glass sheen
                    using (var pen = new Pen(Color.FromArgb(90, 0, 0, 0))) g.DrawPath(pen, p);                                                                                       // Outer dark border
                }
                using (var inner = Round(new RectangleF(2.5f, 2.5f, Width - 6f, Height - 6f), 3f))
                using (var pen = new Pen(Color.FromArgb(28, 255, 255, 255))) g.DrawPath(pen, inner);                                                                                // Inner white bevel
                var cap = new RectangleF(2, Height - 17, Width - 6, 14);
                using (var b = new SolidBrush(Color.FromArgb(20, 0, 0, 0))) g.FillRectangle(b, cap);                                                                                 // Caption shade bar
                if (PsuPlanetFonts.HasDefaultFont || PsuPlanetFonts.HasActivePlanetWord(caption))
                    PsuPlanetFonts.DrawStyledText(g, caption, Font, Rectangle.Round(cap), Color.FromArgb(178, 182, 194), true, true);
                else
                    TextRenderer.DrawText(g, caption, Font, Rectangle.Round(cap), Color.FromArgb(178, 182, 194), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        /// <summary>
        /// Office 2007 (Black) WinForms ProfessionalColorTable for dropdown menus and the bottom StatusStrip.
        /// Edit HoverGlow (#FF6435) or ToggleGreen (#00C10E) here to restyle menu highlight and checked accents globally.
        /// </summary>
        sealed class OfficeDarkColors : ProfessionalColorTable
        {
            public static readonly Color DropBack = Color.FromArgb(34, 35, 41);      // Dark slate dropdown background
            public static readonly Color Text = Color.FromArgb(226, 227, 236);       // Default light menu & status-bar text
            public static readonly Color HoverGlow = Color.FromArgb(255, 100, 53);   // Primary hover accent color (#FF6435)
            public static readonly Color ToggleGreen = Color.FromArgb(0, 193, 14);   // Primary toggled/checked accent color (#00C10E)
            public override Color MenuStripGradientBegin => Color.FromArgb(30, 31, 37);
            public override Color MenuStripGradientEnd => Color.FromArgb(30, 31, 37);
            public override Color ToolStripDropDownBackground => DropBack;
            public override Color ImageMarginGradientBegin => Color.FromArgb(46, 48, 56);
            public override Color ImageMarginGradientMiddle => Color.FromArgb(42, 44, 52);
            public override Color ImageMarginGradientEnd => Color.FromArgb(38, 40, 47);
            public override Color MenuBorder => Color.FromArgb(12, 12, 16);
            public override Color MenuItemBorder => HoverGlow;                       // #FF6435 menu item hover border
            public override Color MenuItemSelected => HoverGlow;                     // #FF6435 menu item hover fill
            public override Color MenuItemSelectedGradientBegin => Color.FromArgb(255, 134, 96);
            public override Color MenuItemSelectedGradientEnd => HoverGlow;
            public override Color MenuItemPressedGradientBegin => HoverGlow;
            public override Color MenuItemPressedGradientEnd => Color.FromArgb(212, 64, 20);
            public override Color SeparatorDark => Color.FromArgb(62, 64, 74);
            public override Color SeparatorLight => Color.FromArgb(22, 22, 28);
            public override Color CheckBackground => ToggleGreen;                    // #00C10E checkmark badge
            public override Color CheckSelectedBackground => Color.FromArgb(32, 214, 44);
            public override Color CheckPressedBackground => Color.FromArgb(0, 158, 12);
            public override Color ButtonSelectedBorder => HoverGlow;
            public override Color StatusStripGradientBegin => Color.FromArgb(58, 61, 70);
            public override Color StatusStripGradientEnd => Color.FromArgb(30, 31, 37);
        }

        /// <summary>Custom ToolStripProfessionalRenderer that paints the glossy Office 2007 Black StatusStrip and renders menu/status text with PSU_DEFont + planet fonts.</summary>
        sealed class OfficeDarkRenderer : ToolStripProfessionalRenderer
        {
            public OfficeDarkRenderer() : base(new OfficeDarkColors()) { RoundedEdges = true; }

            /// <summary>Draws menu and status-bar item labels in white on hover, keeping XYZ/XYZR text on OS font and other text on PSU_DEFont/planet fonts.</summary>
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                bool hot = (e.Item.Selected || e.Item.Pressed) && !(e.ToolStrip is StatusStrip);
                e.TextColor = !e.Item.Enabled ? Color.FromArgb(112, 112, 124) : hot ? Color.White : OfficeDarkColors.Text;
                if (PsuPlanetFonts.IsOsOnlyText(e.Text)) // Keep XYZ/XYZR text on OS font
                {
                    e.TextFont = PsuPlanetFonts.GetOsFont(e.TextFont);
                    base.OnRenderItemText(e);
                    return;
                }
                if (PsuPlanetFonts.HasDefaultFont || PsuPlanetFonts.HasActivePlanetWord(e.Text))
                {
                    PsuPlanetFonts.DrawStyledText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, false, true);
                    return;
                }
                base.OnRenderItemText(e);
            }

            /// <summary>Paints the vertical metallic gradient and 1px glass top highlight along the bottom StatusStrip.</summary>
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is StatusStrip)
                {
                    var r = e.AffectedBounds;
                    if (r.Width <= 0 || r.Height <= 0) return;
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(58, 61, 70), Color.FromArgb(28, 29, 35), LinearGradientMode.Vertical))
                        e.Graphics.FillRectangle(br, r);
                    using (var hi = new Pen(Color.FromArgb(40, 255, 255, 255))) e.Graphics.DrawLine(hi, r.Left, r.Top, r.Right, r.Top);
                    return;
                }
                base.OnRenderToolStripBackground(e);
            }

            /// <summary>Suppresses the default WinForms border box around StatusStrip so it sits flush against the window edge.</summary>
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is StatusStrip) return;
                base.OnRenderToolStripBorder(e);
            }
        }

        /// <summary>
        /// Custom Owner-Paint Engine for all Ribbon &amp; Inspector Action Buttons (Button, CheckBox, RadioButton).
        /// Visual States (edit RGB stops inside Draw() to retheme buttons):
        ///  - Default:        Dark glossy metallic Office 2007 Black gradient with light grey-white text.
        ///  - Hover:          Warm ember tint + #FF6435 border &amp; inner halo glow + white text.
        ///  - Pressed:        Solid glossy #FF6435 gradient + white text.
        ///  - Toggled ON:     Vivid glossy #00C10E green gradient + white text &amp; white icons (plus #FF6435 border when also hovered).
        ///  - Lock buttons:   Outside the ribbon (right-side inspector), 🔒/🔓 text draws as the custom DrawLockBadgeIcon tile.
        ///  - Big buttons:    Named icon keys ("check", "save", "delete", "mission", "lobby") draw a 30x30 vector icon above wrapped text.
        /// </summary>
        static class OfficeButton
        {
            sealed class State { public bool Hot, Down; public string Icon; } // Per-button hover, pressed, and large-icon key state
            static readonly Dictionary<ButtonBase, State> states = new Dictionary<ButtonBase, State>();
            static readonly Dictionary<ButtonBase, string> icons = new Dictionary<ButtonBase, string>();

            /// <summary>Assigns a large 30x30 ribbon icon key ("check", "save", "delete", "mission", or "lobby") to a button.</summary>
            public static void SetIcon(ButtonBase b, string icon)
            {
                icons[b] = icon;
                if (states.TryGetValue(b, out var st)) st.Icon = icon;
            }

            /// <summary>Hooks mouse hover/press and Paint events onto a button so it renders with the custom glossy Office 2007 skin.</summary>
            public static void Attach(ButtonBase b)
            {
                if (states.ContainsKey(b)) return;
                var st = new State { Icon = icons.TryGetValue(b, out var ic) ? ic : null };
                states[b] = st;
                b.MouseEnter += (s, e) => { st.Hot = true; b.Invalidate(); };
                b.MouseLeave += (s, e) => { st.Hot = false; st.Down = false; b.Invalidate(); };
                b.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { st.Down = true; b.Invalidate(); } };
                b.MouseUp += (s, e) => { st.Down = false; b.Invalidate(); };
                b.EnabledChanged += (s, e) => b.Invalidate();
                b.Disposed += (s, e) => { states.Remove(b); icons.Remove(b); };
                b.Paint += (s, e) => Draw(b, st, e.Graphics);
                b.Invalidate();
            }

            /// <summary>Renders the split-gloss button capsule, #FF6435 hover glow, #00C10E toggle fill, custom icons/lock badges, and white text.</summary>
            static void Draw(ButtonBase b, State st, Graphics g)
            {
                var r = b.ClientRectangle;
                if (r.Width < 4 || r.Height < 4) return;
                bool on = (b is CheckBox cb && cb.Checked) || (b is RadioButton rb && rb.Checked); // True when toggle/tool is currently active
                bool en = b.Enabled;
                Color t1, t2, b1, b2, border, text; // Top-half gradient (t1->t2), bottom-half gradient (b1->b2), outline border, and label color
                if (!en && on)                      // Disabled while toggled ON (muted green, soft light text)
                {
                    t1 = Color.FromArgb(46, 128, 52); t2 = Color.FromArgb(36, 108, 42);
                    b1 = Color.FromArgb(24, 88, 30); b2 = Color.FromArgb(34, 104, 40);
                    border = Color.FromArgb(16, 62, 20); text = Color.FromArgb(210, 230, 212);
                }
                else if (!en)                       // Disabled neutral dark grey
                {
                    t1 = Color.FromArgb(52, 54, 62); t2 = Color.FromArgb(44, 46, 53);
                    b1 = Color.FromArgb(38, 40, 46); b2 = Color.FromArgb(42, 44, 50);
                    border = Color.FromArgb(26, 27, 32); text = Color.FromArgb(112, 112, 124);
                }
                else if (st.Down)                   // Mouse pressed down (#FF6435 orange-red glow + white text)
                {
                    t1 = Color.FromArgb(255, 134, 96); t2 = Color.FromArgb(255, 100, 53);
                    b1 = Color.FromArgb(218, 68, 24); b2 = Color.FromArgb(255, 108, 62);
                    border = Color.FromArgb(184, 56, 16); text = Color.White;
                }
                else if (on && st.Hot)              // Toggled ON (#00C10E) while hovered (#FF6435 border & inner glow) + white text
                {
                    t1 = Color.FromArgb(86, 236, 96); t2 = Color.FromArgb(28, 216, 40);
                    b1 = Color.FromArgb(0, 184, 14); b2 = Color.FromArgb(16, 208, 30);
                    border = Color.FromArgb(255, 100, 53); text = Color.White;
                }
                else if (on)                        // Toggled ON (#00C10E vibrant green) + white text
                {
                    t1 = Color.FromArgb(62, 226, 74); t2 = Color.FromArgb(16, 206, 28);
                    b1 = Color.FromArgb(0, 168, 12); b2 = Color.FromArgb(0, 193, 14);
                    border = Color.FromArgb(0, 126, 10); text = Color.White;
                }
                else if (st.Hot)                    // Hover over inactive button (#FF6435 border/glow) + white text
                {
                    t1 = Color.FromArgb(126, 86, 78); t2 = Color.FromArgb(92, 62, 56);
                    b1 = Color.FromArgb(72, 46, 42); b2 = Color.FromArgb(112, 62, 48);
                    border = Color.FromArgb(255, 100, 53); text = Color.White;
                }
                else                                // Default idle dark metallic Office 2007 Black button
                {
                    t1 = Color.FromArgb(80, 84, 96); t2 = Color.FromArgb(60, 63, 73);
                    b1 = Color.FromArgb(45, 47, 55); b2 = Color.FromArgb(53, 56, 65);
                    border = Color.FromArgb(18, 19, 24); text = Color.FromArgb(228, 229, 238);
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var back = new SolidBrush(Color.FromArgb(40, 42, 50))) g.FillRectangle(back, r);
                var body = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1.5f, r.Height - 1.5f);
                using (var path = Round(body, 3f))
                {
                    var top = new RectangleF(body.X, body.Y, body.Width, body.Height / 2f);
                    var bottom = new RectangleF(body.X, body.Y + body.Height / 2f, body.Width, body.Height / 2f + 0.5f);
                    var clip = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var tb = new LinearGradientBrush(new RectangleF(top.X, top.Y - 0.5f, top.Width, top.Height + 1f), t1, t2, LinearGradientMode.Vertical)) g.FillRectangle(tb, top);
                    using (var bb = new LinearGradientBrush(new RectangleF(bottom.X, bottom.Y - 0.5f, bottom.Width, bottom.Height + 1f), b1, b2, LinearGradientMode.Vertical)) g.FillRectangle(bb, bottom);
                    using (var gloss = new Pen(Color.FromArgb(en ? 75 : 25, 255, 255, 255))) g.DrawLine(gloss, body.X + 2, body.Y + 1.5f, body.Right - 2, body.Y + 1.5f); // Top glass highlight line
                    if (st.Hot && en)
                    {
                        using (var innerGlow = new Pen(Color.FromArgb(130, 255, 100, 53), 2.6f)) g.DrawPath(innerGlow, path); // Soft #FF6435 inner hover aura
                    }
                    g.Clip = clip;
                    using (var pen = new Pen(border, st.Hot && en ? 1.5f : 1f)) g.DrawPath(pen, path);
                }
                var textRect = r;
                if (st.Icon != null) // Large ribbon button layout: 30x30 vector icon at top + text below
                {
                    DrawIcon(g, st.Icon, new RectangleF(r.X + (r.Width - 30) / 2f, r.Y + 8, 30, 30), en, on);
                    textRect = new Rectangle(r.X + 2, r.Y + 40, r.Width - 4, r.Height - 42);
                }
                if (st.Icon == null && PsuPlanetFonts.HasLockEmoji(b.Text)) // Right-panel Lock/Unlock button: replace 🔒/🔓 with custom padlock tile
                {
                    bool isLocked = b.Text.IndexOf("\uD83D\uDD12", StringComparison.Ordinal) >= 0;
                    string rest = b.Text.Replace("\uD83D\uDD12", "").Replace("\uD83D\uDD13", "").Replace("\uFE0F", "").Trim();
                    float sz = Math.Max(12f, Math.Min(Math.Min(r.Width - 6f, r.Height - 4f), 18f));
                    int alpha = en ? 255 : 120;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    if (rest.Length == 0) // Icon-only Lock/Unlock button (centered)
                    {
                        DrawLockBadgeIcon(g, new RectangleF(r.X + (r.Width - sz) / 2f, r.Y + (r.Height - sz) / 2f, sz, sz), isLocked, alpha);
                    }
                    else // Lock tile + trailing text (e.g. if a non-ribbon button has text beside 🔒/🔓)
                    {
                        int tw = PsuPlanetFonts.MeasureWidth(rest, b.Font);
                        float totalW = sz + 4f + tw;
                        float ix = r.X + Math.Max(3f, (r.Width - totalW) / 2f);
                        DrawLockBadgeIcon(g, new RectangleF(ix, r.Y + (r.Height - sz) / 2f, sz, sz), isLocked, alpha);
                        var restRect = new Rectangle((int)Math.Ceiling(ix + sz + 3f), r.Y, Math.Max(0, r.Right - (int)Math.Ceiling(ix + sz + 4f)), r.Height);
                        PsuPlanetFonts.DrawStyledText(g, rest, b.Font, restRect, text, false, true);
                    }
                    return;
                }
                g.SmoothingMode = SmoothingMode.Default;
                if (b.Image != null && st.Icon == null) // Draw native button Image if present
                {
                    var ir = new Rectangle(r.X + (r.Width - b.Image.Width) / 2, r.Y + (r.Height - b.Image.Height) / 2, b.Image.Width, b.Image.Height);
                    if (en) g.DrawImage(b.Image, ir); else ControlPaint.DrawImageDisabled(g, b.Image, ir.X, ir.Y, Color.Transparent);
                }
                if (!string.IsNullOrEmpty(b.Text)) // Draw button text (OS font for XYZ/XYZR buttons; PSU_DEFont + planet fonts otherwise)
                {
                    bool osOnly = PsuPlanetFonts.IsOsOnlyText(b.Text);
                    if (!osOnly && (PsuPlanetFonts.HasDefaultFont || PsuPlanetFonts.HasActivePlanetWord(b.Text)))
                        PsuPlanetFonts.DrawStyledText(g, b.Text, b.Font, textRect, text, true, st.Icon == null, st.Icon != null);
                    else
                    {
                        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                        flags |= st.Icon != null ? TextFormatFlags.Top | TextFormatFlags.WordBreak : TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
                        TextRenderer.DrawText(g, b.Text, osOnly ? PsuPlanetFonts.GetOsFont(b.Font) : b.Font, textRect, text, flags);
                    }
                }
            }

            /// <summary>Dispatches a large 30x30 ribbon button icon key ("check", "save", "delete", "mission", "lobby") to its GDI+ vector painter.</summary>
            static void DrawIcon(Graphics g, string icon, RectangleF r, bool en, bool on)
            {
                int a = en ? 255 : 110;                         // Full opacity when enabled, dimmed when disabled
                Color white = Color.FromArgb(a, 255, 255, 255); // Icons stay white even when toggled ON
                switch (icon)
                {
                    case "check":                               // Home > Mission > "Check" (Validate current mission or lobby)
                        DrawCheckIcon(g, r, white, false);
                        break;
                    case "save":                                // Server > MongoDB > "Save to MongoDB" (Memory Stick PRO-HG Duo)
                        DrawSaveIcon(g, r, a);
                        break;
                    case "delete":                              // Server > MongoDB > "Delete from MongoDB" (Pete Partner Machinery)
                        DrawDeleteIcon(g, r, a);
                        break;
                    case "mission":                             // Change mode > Editor > "Mission Editor" (GUARDIANS emblem)
                        DrawMissionIcon(g, r, white);
                        break;
                    case "lobby":                               // Change mode > Editor > "Lobby Editor" (Lobby Geasture)
                        DrawLobbyIcon(g, r, white);
                        break;
                }
            }
        }
        /// <summary>
        /// Renders the custom PSU Lock / Unlock tile icon wherever 🔒 or 🔓 appears outside the ribbon
        /// (right-side selected-object Lock button and inline locked indicators in ListBox/TreeView/DataGridView/Label).
        ///  - locked=true:  Bright yellow rounded tile (#F5F022 -> #BFB800) + solid black closed padlock + glowing cream keyhole.
        ///  - locked=false: Vibrant indigo-blue rounded tile (#5D5CF4 -> #4240D4) + lifted icy-cyan open shackle + lime-green body + dark-green keyhole.
        /// Designed on a normalized 100x100 grid scaled to RectangleF r with alpha a.
        /// </summary>
        static void DrawLockBadgeIcon(Graphics g, RectangleF r, bool locked, int a)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f, s = Math.Min(sx, sy);
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);

            if (locked)
            {
                // Yellow rounded tile
                var bgRect = Rc(2f, 2f, 96f, 96f);
                using (var tile = Round(bgRect, Math.Max(1.5f, 12f * s)))
                {
                    using (var pg = new PathGradientBrush(tile) { CenterPoint = P(50f, 46f), CenterColor = Color.FromArgb(a, 245, 240, 34), SurroundColors = new[] { Color.FromArgb(a, 191, 184, 0) } })
                        g.FillPath(pg, tile);
                    using (var pen = new Pen(Color.FromArgb(a, 154, 146, 0), Math.Max(0.6f, 3f * s))) g.DrawPath(pen, tile);
                }
                // Closed solid black shackle arch (with yellow center cutout)
                using (var shackle = new GraphicsPath(FillMode.Alternate))
                {
                    shackle.StartFigure();
                    shackle.AddLine(P(25f, 51f), P(25f, 34f));
                    shackle.AddBezier(P(25f, 34f), P(25f, 25f), P(31f, 22f), P(36f, 22f));
                    shackle.AddLine(P(36f, 22f), P(64f, 22f));
                    shackle.AddBezier(P(64f, 22f), P(69f, 22f), P(75f, 25f), P(75f, 34f));
                    shackle.AddLine(P(75f, 34f), P(75f, 51f));
                    shackle.CloseFigure();

                    using (var hole = Round(Rc(37f, 33f, 26f, 16f), Math.Max(0.6f, 3.5f * s)))
                        shackle.AddPath(hole, false);
                    using (var blk = new SolidBrush(Color.FromArgb(a, 10, 11, 8))) g.FillPath(blk, shackle);
                }
                // Solid black lock body
                using (var body = Round(Rc(13f, 48f, 74f, 43f), Math.Max(0.8f, 6f * s)))
                using (var blk = new SolidBrush(Color.FromArgb(a, 10, 11, 8)))
                    g.FillPath(blk, body);
                // Glowing pale yellow-white keyhole
                using (var kh = Round(Rc(41f, 61f, 18f, 18f), Math.Max(0.5f, 3f * s)))
                {
                    using (var br = new SolidBrush(Color.FromArgb(a, 255, 251, 224))) g.FillPath(br, kh);
                    using (var pen = new Pen(Color.FromArgb(a, 229, 220, 104), Math.Max(0.5f, 2.5f * s))) g.DrawPath(pen, kh);
                }
            }
            else
            {
                // Blue-indigo rounded tile
                var bgRect = Rc(2f, 2f, 96f, 96f);
                using (var tile = Round(bgRect, Math.Max(1.5f, 12f * s)))
                {
                    using (var br = new LinearGradientBrush(bgRect, Color.FromArgb(a, 93, 92, 244), Color.FromArgb(a, 66, 64, 212), LinearGradientMode.Vertical))
                        g.FillPath(br, tile);
                    using (var pen = new Pen(Color.FromArgb(a, 49, 47, 166), Math.Max(0.6f, 3f * s))) g.DrawPath(pen, tile);
                }
                // Lifted icy white-cyan open shackle (clear gap above body)
                using (var shackle = new GraphicsPath())
                {
                    shackle.StartFigure();
                    shackle.AddLine(P(24f, 40f), P(24f, 22f));
                    shackle.AddBezier(P(24f, 22f), P(24f, 12f), P(31f, 7f), P(40f, 7f));
                    shackle.AddLine(P(40f, 7f), P(60f, 7f));
                    shackle.AddBezier(P(60f, 7f), P(69f, 7f), P(76f, 12f), P(76f, 22f));
                    shackle.AddLine(P(76f, 22f), P(76f, 40f));
                    shackle.AddLine(P(76f, 40f), P(62f, 40f));
                    shackle.AddLine(P(62f, 40f), P(62f, 24f));
                    shackle.AddBezier(P(62f, 24f), P(62f, 21f), P(60f, 20f), P(57f, 20f));
                    shackle.AddLine(P(57f, 20f), P(43f, 20f));
                    shackle.AddBezier(P(43f, 20f), P(40f, 20f), P(38f, 21f), P(38f, 24f));
                    shackle.AddLine(P(38f, 24f), P(38f, 40f));
                    shackle.CloseFigure();
                    using (var br = new SolidBrush(Color.FromArgb(a, 220, 248, 255))) g.FillPath(br, shackle);
                }
                // Lime-green lock body with pale mint-white glowing border
                var bodyRect = Rc(11f, 49f, 78f, 43f);
                using (var body = Round(bodyRect, Math.Max(0.8f, 6f * s)))
                {
                    using (var br = new LinearGradientBrush(bodyRect, Color.FromArgb(a, 184, 242, 124), Color.FromArgb(a, 140, 224, 76), LinearGradientMode.Vertical))
                        g.FillPath(br, body);
                    using (var pen = new Pen(Color.FromArgb(a, 232, 254, 234), Math.Max(0.75f, 4.5f * s))) g.DrawPath(pen, body);
                }
                // Dark forest-green square keyhole
                using (var kh = Round(Rc(42f, 63f, 16f, 16f), Math.Max(0.5f, 2.5f * s)))
                using (var br = new SolidBrush(Color.FromArgb(a, 30, 90, 25)))
                    g.FillPath(br, kh);
            }
        }
        /// <summary>
        /// Renders the "Check" / "Validate current mission or lobby" icon (used on both the Quick Access bar and the large Home &gt; Mission &gt; Check button).
        /// Draws a smooth white circular badge with a transparent exterior and a transparent 45-degree open-end wrench cutout (FillMode.Alternate).
        /// Set halo=true on the glass Quick Access bar to add a subtle dark rim for contrast.
        /// </summary>
        static void DrawCheckIcon(Graphics g, RectangleF r, Color c, bool halo)
        {
            using (var wrench = new GraphicsPath())
            {
                wrench.StartFigure();
                wrench.AddLine(24f, 42.2f, 43.502f, 42.2f);
                wrench.AddArc(42f, 29f, 42f, 42f, 201.80f, 139.88f);
                wrench.AddLine(82.936f, 43.4f, 64.5f, 43.4f);
                wrench.AddArc(57.9f, 43.4f, 13.2f, 13.2f, 270f, -180f);
                wrench.AddLine(64.5f, 56.6f, 82.936f, 56.6f);
                wrench.AddArc(42f, 29f, 42f, 42f, 18.32f, 139.88f);
                wrench.AddLine(43.502f, 57.8f, 24f, 57.8f);
                wrench.AddArc(16.2f, 42.2f, 15.6f, 15.6f, 90f, 180f);
                wrench.CloseFigure();
                using (var rot = new Matrix())
                {
                    rot.RotateAt(-45f, new PointF(50f, 50f));
                    wrench.Transform(rot);
                }
                using (var badge = new GraphicsPath(FillMode.Alternate))
                {
                    badge.AddEllipse(4f, 4f, 92f, 92f);
                    badge.AddPath(wrench, false);
                    using (var fit = new Matrix())
                    {
                        fit.Translate(r.X, r.Y);
                        fit.Scale(r.Width / 100f, r.Height / 100f);
                        badge.Transform(fit);
                    }
                    if (halo)
                    {
                        using (var hp = new Pen(Color.FromArgb(145, 0, 0, 0), 1.8f))
                            g.DrawEllipse(hp, r.X + r.Width * 0.04f, r.Y + r.Height * 0.04f, r.Width * 0.92f, r.Height * 0.92f);
                    }
                    using (var br = new SolidBrush(c))
                        g.FillPath(br, badge);
                }
            }
        }
        /// <summary>
        /// Renders the Quick Access "Fit map" button icon (fits the current block/lobby map into the viewport).
        /// Draws a smooth white circular badge with a transparent outer area and a transparent centered spire/pedestal cutout on a 100x100 grid.
        /// Set halo=true on glass backgrounds to paint a dark contrast rim.
        /// </summary>
        static void DrawFitMapIcon(Graphics g, RectangleF r, Color c, bool halo)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var badge = new GraphicsPath(FillMode.Alternate))
            {
                badge.AddEllipse(r.X + r.Width * 0.04f, r.Y + r.Height * 0.04f, r.Width * 0.92f, r.Height * 0.92f);
                badge.StartFigure();
                badge.AddBezier(P(50f, 18f), P(55.5f, 18f), P(57.5f, 23f), P(58.2f, 31f));
                badge.AddBezier(P(58.2f, 31f), P(59.5f, 41f), P(64.5f, 48f), P(65.5f, 58f));
                badge.AddBezier(P(65.5f, 58f), P(66.2f, 65f), P(69.5f, 68f), P(74.5f, 72f));
                badge.AddBezier(P(74.5f, 72f), P(77.2f, 74f), P(77.5f, 80f), P(73.5f, 80f));
                badge.AddLine(P(73.5f, 80f), P(26.5f, 80f));
                badge.AddBezier(P(26.5f, 80f), P(22.5f, 80f), P(22.8f, 74f), P(25.5f, 72f));
                badge.AddBezier(P(25.5f, 72f), P(30.5f, 68f), P(33.8f, 65f), P(34.5f, 58f));
                badge.AddBezier(P(34.5f, 58f), P(35.5f, 48f), P(40.5f, 41f), P(41.8f, 31f));
                badge.AddBezier(P(41.8f, 31f), P(42.5f, 23f), P(44.5f, 18f), P(50f, 18f));
                badge.CloseFigure();
                if (halo)
                {
                    using (var hp = new Pen(Color.FromArgb(145, 0, 0, 0), 1.8f))
                        g.DrawEllipse(hp, r.X + r.Width * 0.04f, r.Y + r.Height * 0.04f, r.Width * 0.92f, r.Height * 0.92f);
                }
                using (var br = new SolidBrush(c))
                    g.FillPath(br, badge);
            }
        }
        /// <summary>
        /// Renders the "Server &gt; MongoDB &gt; Save to MongoDB" large ribbon button icon (30x30 design grid scaled to r, opacity a).
        /// Draws a matte-black Sony Memory Stick PRO-HG Duo HX 64GB card with bottom-left chamfer, twin right grip notches,
        /// white "MEMORY STICK PRO-HG Duo" branding, vivid red-orange (#EF3E1E -> #D92B10) sticker, black racing stripes,
        /// slanted "HX" letters, white triangle + "64GB", and "MAGICGATE" label on a transparent background.
        /// </summary>
        static void DrawSaveIcon(Graphics g, RectangleF r, int a)
        {
            float sx = r.Width / 30f, sy = r.Height / 30f, s = Math.Min(sx, sy);
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);
            Color white = Color.FromArgb(a, 255, 255, 255);
            Color blk = Color.FromArgb(a, 20, 21, 25);
            void DrawFitText(string txt, RectangleF dst, Color col, FontStyle style)
            {
                using (var tp = new GraphicsPath())
                {
                    tp.AddString(txt, FontFamily.GenericSansSerif, (int)style, 10f, PointF.Empty, StringFormat.GenericTypographic);
                    var b = tp.GetBounds();
                    if (b.Width <= 0.01f || b.Height <= 0.01f) return;
                    using (var m = new Matrix())
                    {
                        m.Translate(dst.X, dst.Y);
                        m.Scale(dst.Width / b.Width, dst.Height / b.Height);
                        m.Translate(-b.X, -b.Y);
                        tp.Transform(m);
                    }
                    using (var br = new SolidBrush(col)) g.FillPath(br, tp);
                }
            }
            // Matte black Memory Stick PRO-HG Duo shell with bottom-left chamfer & twin right grip notches
            using (var p = new GraphicsPath())
            {
                p.StartFigure();
                p.AddLine(P(1.4f, 5.2f), P(28.6f, 5.2f));
                p.AddLine(P(28.6f, 5.2f), P(28.6f, 7.6f));
                p.AddBezier(P(28.6f, 7.6f), P(27.6f, 8.2f), P(27.6f, 10.6f), P(28.6f, 11.2f));
                p.AddLine(P(28.6f, 11.2f), P(28.6f, 17.8f));
                p.AddBezier(P(28.6f, 17.8f), P(27.6f, 18.4f), P(27.6f, 21.0f), P(28.6f, 21.6f));
                p.AddLine(P(28.6f, 21.6f), P(28.6f, 24.4f));
                p.AddLine(P(28.6f, 24.4f), P(4.6f, 24.4f));
                p.AddLine(P(4.6f, 24.4f), P(1.4f, 21.6f));
                p.CloseFigure();
                using (var br = new LinearGradientBrush(Rc(1.4f, 5.2f, 27.2f, 19.2f), Color.FromArgb(a, 42, 44, 50), Color.FromArgb(a, 13, 14, 17), LinearGradientMode.Vertical))
                    g.FillPath(br, p);
                using (var edge = new Pen(Color.FromArgb((int)(a * 0.78f), 165, 172, 184), Math.Max(0.75f, 0.9f * s)) { LineJoin = LineJoin.Round })
                    g.DrawPath(edge, p);
            }
            // Subtle molded left seam & top edge bevel
            using (var seam = new Pen(Color.FromArgb((int)(a * 0.18f), 255, 255, 255), Math.Max(0.5f, 0.55f * s)))
            {
                g.DrawLine(seam, P(2.5f, 5.8f), P(2.5f, 21.9f));
                g.DrawLine(seam, P(2.0f, 5.8f), P(28.0f, 5.8f));
            }
            // White top header: MEMORY STICK PRO-HG Duo
            DrawFitText("MEMORY STICK PRO-HG Duo", Rc(5.1f, 10.55f, 21.7f, 2.0f), white, FontStyle.Bold);
            // Red-orange PRO-HG Duo HX 64GB label sticker
            var labelRect = Rc(5.1f, 13.6f, 21.7f, 9.4f);
            using (var redBr = new LinearGradientBrush(labelRect, Color.FromArgb(a, 239, 62, 30), Color.FromArgb(a, 217, 43, 16), LinearGradientMode.Vertical))
                g.FillRectangle(redBr, labelRect);
            // Twin black horizontal racing stripes
            using (var blkBr = new SolidBrush(blk))
            {
                g.FillRectangle(blkBr, Rc(5.1f, 14.55f, 15.8f, 0.95f));
                g.FillRectangle(blkBr, Rc(5.1f, 16.05f, 12.3f, 0.95f));
            }
            // Slanted bold black "HX"
            using (var hxPen = new Pen(blk, Math.Max(0.75f, 0.82f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(hxPen, P(22.2f, 14.6f), P(21.5f, 17.7f));
                g.DrawLine(hxPen, P(23.6f, 14.6f), P(22.9f, 17.7f));
                g.DrawLine(hxPen, P(21.9f, 16.1f), P(23.3f, 16.1f));
                g.DrawLine(hxPen, P(24.5f, 14.6f), P(25.7f, 17.7f));
                g.DrawLine(hxPen, P(26.0f, 14.6f), P(24.2f, 17.7f));
            }
            // White left-pointing triangle indicator
            using (var wBr = new SolidBrush(white))
                g.FillPolygon(wBr, new[] { P(5.6f, 21.15f), P(7.4f, 20.0f), P(7.4f, 22.3f) });
            // Bold white "64"
            using (var capPen = new Pen(white, Math.Max(0.75f, 0.85f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                using (var six = new GraphicsPath())
                {
                    six.AddBezier(P(10.2f, 18.4f), P(9.1f, 18.0f), P(8.3f, 18.8f), P(8.3f, 20.4f));
                    six.AddBezier(P(8.3f, 20.4f), P(8.3f, 21.8f), P(9.0f, 22.3f), P(9.7f, 22.2f));
                    six.AddBezier(P(9.7f, 22.2f), P(10.4f, 22.1f), P(10.6f, 21.3f), P(10.4f, 20.6f));
                    six.AddBezier(P(10.4f, 20.6f), P(10.2f, 20.0f), P(9.1f, 19.9f), P(8.4f, 20.5f));
                    g.DrawPath(capPen, six);
                }
                g.DrawLines(capPen, new[] { P(12.9f, 18.2f), P(11.2f, 21.0f), P(13.5f, 21.0f) });
                g.DrawLine(capPen, P(12.9f, 18.2f), P(12.9f, 22.2f));
            }
            // Crisp white "GB"
            using (var gbPen = new Pen(white, Math.Max(0.55f, 0.62f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(gbPen, new[] { P(15.3f, 20.0f), P(14.3f, 20.0f), P(14.2f, 22.1f), P(15.3f, 22.1f), P(15.3f, 21.1f), P(14.8f, 21.1f) });
                g.DrawLines(gbPen, new[] { P(16.0f, 20.0f), P(16.0f, 22.1f), P(16.9f, 22.1f), P(17.0f, 21.2f), P(16.0f, 21.0f), P(16.9f, 20.8f), P(16.9f, 20.0f), P(16.0f, 20.0f) });
            }
            // Crisp white "MAGICGATE"
            DrawFitText("MAGICGATE", Rc(17.7f, 20.85f, 8.6f, 1.4f), white, FontStyle.Bold);
        }
        /// <summary>
        /// Renders the "Server &gt; MongoDB &gt; Delete from MongoDB" large ribbon button icon (100x100 design grid scaled to r, opacity a).
        /// Draws PSU's Partner Machinery "Pete" head on a transparent background: creamy off-white sphere with soft mint top glow,
        /// twin mint-cyan oval eyes, wavy coral-orange cheek stripe, terracotta/red lower shell, brown chin plate,
        /// glowing cyan back ear dome, red-orange ear fin, and shaded ear-cup module with white Gurhal lettering.
        /// </summary>
        static void DrawDeleteIcon(Graphics g, RectangleF r, int a)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f, s = Math.Min(sx, sy);
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);

            // Top-left back ear fin
            using (var finL = new GraphicsPath())
            {
                finL.AddBezier(P(28f, 13f), P(33f, 7f), P(39f, 4f), P(43f, 4.5f));
                finL.AddLine(P(43f, 4.5f), P(48f, 9.5f));
                finL.CloseFigure();
                using (var br = new SolidBrush(Color.FromArgb(a, 229, 68, 34))) g.FillPath(br, finL);
                using (var brBlue = new SolidBrush(Color.FromArgb(a, 127, 174, 224))) g.FillPolygon(brBlue, new[] { P(41f, 4.6f), P(47f, 8.5f), P(43f, 9.5f) });
                using (var pen = new Pen(Color.FromArgb(a, 44, 36, 32), Math.Max(0.6f, 1.6f * s)) { LineJoin = LineJoin.Round }) g.DrawPath(pen, finL);
            }

            // Back right cyan/sky-blue glowing ear dome
            using (var dome = new GraphicsPath())
            {
                dome.AddBezier(P(81f, 9f), P(93f, 11f), P(98f, 20f), P(96f, 30f));
                dome.AddBezier(P(96f, 30f), P(94f, 37f), P(88f, 40f), P(83f, 39f));
                dome.CloseFigure();
                using (var br = new LinearGradientBrush(Rc(81f, 8f, 17f, 32f), Color.FromArgb(a, 154, 244, 231), Color.FromArgb(a, 91, 136, 207), 55f))
                    g.FillPath(br, dome);
                using (var pen = new Pen(Color.FromArgb(a, 42, 53, 66), Math.Max(0.6f, 1.6f * s)) { LineJoin = LineJoin.Round }) g.DrawPath(pen, dome);
            }

            // Main spherical head body (clipped so all bands stay crisp inside sphere)
            var headRect = Rc(5f, 8f, 84f, 86f);
            using (var headPath = new GraphicsPath())
            {
                headPath.AddEllipse(headRect);
                var saved = g.Save();
                g.SetClip(headPath, CombineMode.Intersect);

                // Creamy off-white face with subtle pale mint glow near top
                using (var faceBr = new PathGradientBrush(headPath)
                {
                    CenterPoint = P(46f, 24f),
                    CenterColor = Color.FromArgb(a, 224, 250, 244),
                    SurroundColors = new[] { Color.FromArgb(a, 238, 243, 239) },
                })
                    g.FillPath(faceBr, headPath);

                // Lower deep terracotta base
                using (var terra = new GraphicsPath())
                {
                    terra.AddBezier(P(3f, 60f), P(16f, 70f), P(30f, 72f), P(42f, 62f));
                    terra.AddBezier(P(42f, 62f), P(51f, 54f), P(60f, 54f), P(68f, 58f));
                    terra.AddLine(P(68f, 58f), P(91f, 58f));
                    terra.AddLine(P(91f, 58f), P(91f, 96f));
                    terra.AddLine(P(91f, 96f), P(3f, 96f));
                    terra.CloseFigure();
                    using (var br = new SolidBrush(Color.FromArgb(a, 173, 68, 56))) g.FillPath(br, terra);
                }

                // Bright coral-orange wavy cheek/chin stripe
                using (var coral = new GraphicsPath())
                {
                    coral.AddBezier(P(4f, 61f), P(16f, 70f), P(29f, 72f), P(41f, 62f));
                    coral.AddBezier(P(41f, 62f), P(50f, 54f), P(59f, 54f), P(67f, 58f));
                    coral.AddLine(P(67f, 58f), P(68f, 68f));
                    coral.AddBezier(P(68f, 68f), P(56f, 71f), P(45f, 81f), P(30f, 82f));
                    coral.AddBezier(P(30f, 82f), P(18f, 82f), P(10f, 76f), P(4f, 69f));
                    coral.CloseFigure();
                    using (var br = new SolidBrush(Color.FromArgb(a, 251, 99, 64))) g.FillPath(br, coral);
                }

                // Bright red-orange lower right rim
                using (var rim = new GraphicsPath())
                {
                    rim.AddBezier(P(52f, 93f), P(66f, 89f), P(78f, 81f), P(84f, 68f));
                    rim.AddLine(P(84f, 68f), P(90f, 73f));
                    rim.AddLine(P(90f, 73f), P(76f, 95f));
                    rim.AddLine(P(76f, 95f), P(52f, 95f));
                    rim.CloseFigure();
                    using (var br = new SolidBrush(Color.FromArgb(a, 234, 56, 26))) g.FillPath(br, rim);
                }

                // Dark brown bottom chin vent plate
                using (var chin = new GraphicsPath())
                {
                    chin.AddLine(P(23f, 93f), P(26f, 85f));
                    chin.AddBezier(P(26f, 85f), P(32f, 83f), P(39f, 84f), P(48f, 93f));
                    chin.CloseFigure();
                    using (var br = new SolidBrush(Color.FromArgb(a, 120, 70, 53))) g.FillPath(br, chin);
                    using (var pen = new Pen(Color.FromArgb(a, 71, 40, 30), Math.Max(0.6f, 1.6f * s))) g.DrawPath(pen, chin);
                }

                g.Restore(saved);
                using (var pen = new Pen(Color.FromArgb(a, 47, 41, 38), Math.Max(0.75f, 1.8f * s))) g.DrawPath(pen, headPath);
            }

            // Two mint-cyan vertical oval eyes
            using (var eyeBr = new SolidBrush(Color.FromArgb(a, 130, 234, 211)))
            using (var eyePen = new Pen(Color.FromArgb(a, 60, 94, 89), Math.Max(0.55f, 1.4f * s)))
            {
                var e1 = Rc(11.7f, 43.0f, 4.2f, 11.0f);
                var e2 = Rc(30.6f, 41.6f, 4.8f, 11.8f);
                g.FillEllipse(eyeBr, e1); g.DrawEllipse(eyePen, e1);
                g.FillEllipse(eyeBr, e2); g.DrawEllipse(eyePen, e2);
            }

            // Upper right ear inner joint & hooked red-orange crest fin
            using (var joint = new GraphicsPath())
            {
                joint.AddBezier(P(68f, 29f), P(69f, 21f), P(74f, 19f), P(80f, 22f));
                joint.AddLine(P(80f, 22f), P(84f, 31f));
                joint.CloseFigure();
                using (var br = new SolidBrush(Color.FromArgb(a, 244, 73, 32))) g.FillPath(br, joint);
                using (var pen = new Pen(Color.FromArgb(a, 47, 35, 30), Math.Max(0.55f, 1.4f * s))) g.DrawPath(pen, joint);
            }
            using (var crest = new GraphicsPath())
            {
                crest.AddBezier(P(63f, 16f), P(67f, 8f), P(76f, 6f), P(84f, 9f));
                crest.AddBezier(P(84f, 9f), P(87f, 16f), P(88f, 26f), P(86f, 36f));
                crest.AddBezier(P(86f, 36f), P(81f, 26f), P(75f, 18f), P(63f, 16f));
                crest.CloseFigure();
                using (var br = new LinearGradientBrush(Rc(63f, 6f, 25f, 30f), Color.FromArgb(a, 245, 65, 28), Color.FromArgb(a, 105, 127, 115), 35f))
                    g.FillPath(br, crest);
                using (var pen = new Pen(Color.FromArgb(a, 45, 38, 35), Math.Max(0.6f, 1.6f * s)) { LineJoin = LineJoin.Round }) g.DrawPath(pen, crest);
            }

            // Right oval ear-cup module with warm brown shaded lower-right crescent
            using (var cupPath = new GraphicsPath())
            {
                cupPath.AddEllipse(Rc(58.5f, 27f, 31f, 52f));
                using (var m = new Matrix()) { m.RotateAt(-4f, P(74f, 53f)); cupPath.Transform(m); }

                var saved = g.Save();
                g.SetClip(cupPath, CombineMode.Intersect);
                using (var br = new LinearGradientBrush(Rc(58f, 27f, 32f, 52f), Color.FromArgb(a, 232, 59, 24), Color.FromArgb(a, 186, 42, 20), 40f))
                    g.FillPath(br, cupPath);
                using (var shade = new GraphicsPath())
                {
                    shade.AddBezier(P(75f, 26f), P(83f, 33f), P(88f, 46f), P(89f, 60f));
                    shade.AddLine(P(89f, 60f), P(89f, 81f));
                    shade.AddLine(P(89f, 81f), P(59f, 81f));
                    shade.AddLine(P(59f, 81f), P(58f, 63f));
                    shade.AddBezier(P(58f, 63f), P(66f, 60f), P(72f, 58f), P(76f, 52f));
                    shade.AddBezier(P(76f, 52f), P(77f, 42f), P(76f, 34f), P(75f, 26f));
                    shade.CloseFigure();
                    using (var sbr = new SolidBrush(Color.FromArgb(a, 124, 68, 42))) g.FillPath(sbr, shade);
                }
                g.Restore(saved);
                using (var pen = new Pen(Color.FromArgb(a, 43, 33, 29), Math.Max(0.75f, 1.8f * s))) g.DrawPath(pen, cupPath);
            }

            // White PSU Gurhal markings on the ear-cup
            using (var bigPen = new Pen(Color.FromArgb(a, 242, 244, 247), Math.Max(0.85f, 2.4f * s)) { StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Round })
            {
                g.DrawLines(bigPen, new[] { P(61.2f, 44.5f), P(61.2f, 54.8f), P(66.8f, 54.8f), P(70.6f, 51.0f), P(70.6f, 44.5f), P(64.5f, 44.5f) });
                g.DrawLines(bigPen, new[] { P(73.2f, 44.5f), P(80.5f, 44.5f), P(80.5f, 48.2f), P(73.2f, 51.8f), P(73.2f, 54.8f), P(80.8f, 54.8f) });
                g.DrawLines(bigPen, new[] { P(83.6f, 44.5f), P(83.6f, 54.8f), P(87.2f, 54.8f), P(87.2f, 44.5f) });
            }
            using (var smPen = new Pen(Color.FromArgb(a, 217, 223, 232), Math.Max(0.55f, 1.25f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(smPen, new[] { P(67.5f, 58.6f), P(67.5f, 62.4f), P(70.2f, 61.6f), P(70.2f, 58.6f) });
                g.DrawLines(smPen, new[] { P(72.1f, 58.6f), P(72.1f, 62.4f), P(74.6f, 62.4f), P(74.6f, 60.5f), P(72.1f, 60.5f) });
                g.DrawLines(smPen, new[] { P(76.5f, 58.6f), P(79.1f, 58.6f), P(76.5f, 62.4f), P(79.1f, 62.4f) });
                g.DrawRectangle(smPen, r.X + 80.7f * sx, r.Y + 58.7f * sy, 1.8f * sx, 3.6f * sy);
                g.DrawRectangle(smPen, r.X + 83.6f * sx, r.Y + 58.7f * sy, 1.8f * sx, 3.6f * sy);
                g.DrawRectangle(smPen, r.X + 86.2f * sx, r.Y + 58.7f * sy, 1.4f * sx, 3.6f * sy);
            }
        }
        /// <summary>
        /// Renders the "Mission Editor" icon used on both "Change mode &gt; Mission Editor" and the File Infinity orb's "Switch to Mission editor" row.
        /// Draws the PSU GUARDIANS emblem on a 100x100 grid with a transparent background (FillMode.Alternate):
        /// domed inverted-triangle shield, three transparent interior cutouts, twin nested crescents, and stylized Gurhal "GUARDIANS" script.
        /// </summary>
        static void DrawMissionIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);
            using (var br = new SolidBrush(c))
            using (var p = new GraphicsPath(FillMode.Alternate))
            {
                // Outer GUARDIANS domed inverted-triangle shield silhouette
                p.StartFigure();
                p.AddLine(P(2f, 33.5f), P(22.25f, 33.5f));
                p.AddArc(Rc(21.5f, 11.5f, 57f, 57f), 193.19f, 153.62f);
                p.AddLine(P(77.75f, 33.5f), P(98f, 33.5f));
                p.AddLine(P(98f, 33.5f), P(50f, 89.5f));
                p.AddLine(P(50f, 89.5f), P(2f, 33.5f));
                p.CloseFigure();

                // Transparent cutout 1: central circular cavity + right-wing keyhole slot
                p.StartFigure();
                p.AddArc(Rc(28.8f, 19.3f, 42.4f, 42.4f), 20f, 328f);
                p.AddBezier(P(70.74f, 36.09f), P(73.8f, 36.8f), P(74.6f, 38.6f), P(76.2f, 39.2f));
                p.AddLine(P(76.2f, 39.2f), P(82.0f, 39.7f));
                p.AddLine(P(82.0f, 39.7f), P(76.8f, 46.2f));
                p.AddBezier(P(76.8f, 46.2f), P(74.4f, 47.4f), P(72.2f, 47.2f), P(69.92f, 47.75f));
                p.CloseFigure();

                // Transparent cutout 2: left-wing small triangle
                p.AddPolygon(new[] { P(17.6f, 39.6f), P(23.8f, 39.6f), P(24.4f, 47.4f) });

                // Transparent cutout 3: bottom inverted triangle
                p.StartFigure();
                p.AddBezier(P(41.2f, 65.8f), P(47.0f, 66.8f), P(53.0f, 66.8f), P(58.8f, 65.8f));
                p.AddLine(P(58.8f, 65.8f), P(50.0f, 76.2f));
                p.AddLine(P(50.0f, 76.2f), P(41.2f, 65.8f));
                p.CloseFigure();

                g.FillPath(br, p);

                // Twin nested crescents inside the transparent circular cavity
                using (var crescents = new GraphicsPath())
                {
                    crescents.StartFigure();
                    crescents.AddBezier(P(61.5f, 33.8f), P(53.2f, 21.8f), P(31.0f, 24.4f), P(31.0f, 41.2f));
                    crescents.AddBezier(P(31.0f, 41.2f), P(31.0f, 58.0f), P(53.2f, 60.6f), P(61.5f, 48.6f));
                    crescents.AddBezier(P(61.5f, 48.6f), P(52.8f, 55.2f), P(38.0f, 52.8f), P(38.0f, 41.2f));
                    crescents.AddBezier(P(38.0f, 41.2f), P(38.0f, 29.6f), P(52.8f, 27.2f), P(61.5f, 33.8f));
                    crescents.CloseFigure();

                    crescents.StartFigure();
                    crescents.AddBezier(P(58.0f, 36.2f), P(52.4f, 31.2f), P(42.6f, 33.4f), P(42.6f, 41.2f));
                    crescents.AddBezier(P(42.6f, 41.2f), P(42.6f, 49.0f), P(52.4f, 51.2f), P(58.0f, 46.2f));
                    crescents.AddBezier(P(58.0f, 46.2f), P(53.2f, 48.6f), P(46.8f, 46.6f), P(46.8f, 41.2f));
                    crescents.AddBezier(P(46.8f, 41.2f), P(46.8f, 35.8f), P(53.2f, 33.8f), P(58.0f, 36.2f));
                    crescents.CloseFigure();

                    g.FillPath(br, crescents);
                }
            }
            // Stylized Gurhal "GUARDIANS" script across the transparent right-side slot
            using (var pen = new Pen(c, Math.Max(0.6f, 1.05f * Math.Min(sx, sy))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(pen, new[] { P(48.8f, 40.5f), P(51.3f, 40.5f), P(51.3f, 42.8f), P(48.8f, 44.0f) });
                g.DrawLines(pen, new[] { P(52.1f, 40.5f), P(52.1f, 44.0f), P(54.6f, 42.8f), P(54.6f, 40.5f) });
                g.DrawLines(pen, new[] { P(55.4f, 40.5f), P(57.9f, 40.5f), P(57.9f, 44.0f), P(55.5f, 44.0f), P(55.5f, 42.2f), P(57.9f, 42.2f) });
                g.DrawLines(pen, new[] { P(61.1f, 40.5f), P(58.7f, 40.5f), P(58.7f, 44.0f), P(61.2f, 44.0f) });
                g.DrawLine(pen, P(58.7f, 42.2f), P(60.7f, 42.2f));
                g.DrawLines(pen, new[] { P(64.5f, 40.5f), P(64.5f, 44.0f), P(62.0f, 44.0f), P(62.0f, 42.1f), P(64.5f, 42.1f) });
                g.DrawLines(pen, new[] { P(65.5f, 40.5f), P(65.5f, 44.0f), P(67.4f, 42.6f) });
                g.DrawLines(pen, new[] { P(68.3f, 40.5f), P(70.8f, 40.5f), P(70.8f, 44.0f), P(68.4f, 44.0f), P(68.4f, 42.2f), P(70.8f, 42.2f) });
                g.DrawLines(pen, new[] { P(71.7f, 44.0f), P(71.7f, 40.5f), P(74.1f, 40.5f), P(74.1f, 44.0f) });
                g.DrawLines(pen, new[] { P(77.4f, 40.5f), P(75.0f, 40.5f), P(75.0f, 42.2f), P(77.4f, 42.2f), P(77.4f, 44.0f), P(74.9f, 44.0f) });
            }
        }
        /// <summary>
        /// Renders the "Lobby Editor" icon used on both "Change mode &gt; Lobby Editor" and the File Infinity orb's "Switch to Lobby editor" row.
        /// Draws a clean lobbu geasture silhouette on a 100x100 transparent canvas: perfectly rounded circular head (FillEllipse)
        /// above a smoothly rounded raised waving arm, horizontal shoulder bridge, and torso block.
        /// </summary>
        static void DrawLobbyIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var br = new SolidBrush(c))
            {
                // Perfectly rounded circular head
                g.FillEllipse(br, r.X + 42.5f * sx, r.Y + 6.5f * sy, 39f * sx, 39f * sy);
                // Raised waving arm -> shoulder -> torso
                using (var p = new GraphicsPath())
                {
                    p.StartFigure();
                    p.AddBezier(P(11.5f, 3f), P(15.8f, 3f), P(19f, 6f), P(19f, 10f));
                    p.AddLine(P(19f, 10f), P(19f, 54f));
                    p.AddLine(P(19f, 54f), P(84f, 54f));
                    p.AddBezier(P(84f, 54f), P(92f, 54f), P(97f, 59f), P(97f, 67f));
                    p.AddLine(P(97f, 67f), P(97f, 97f));
                    p.AddLine(P(97f, 97f), P(39f, 97f));
                    p.AddLine(P(39f, 97f), P(39f, 73f));
                    p.AddLine(P(39f, 73f), P(15f, 73f));
                    p.AddBezier(P(15f, 73f), P(8f, 73f), P(4f, 68f), P(4f, 61f));
                    p.AddLine(P(4f, 61f), P(4f, 10f));
                    p.AddBezier(P(4f, 10f), P(4f, 6f), P(7.2f, 3f), P(11.5f, 3f));
                    p.CloseFigure();
                    g.FillPath(br, p);
                }
            }
        }
        /// <summary>
        /// Renders the Quick Access "Undo (Ctrl+Z)" icon on a 100x100 transparent canvas (Redo button intentionally removed).
        /// Draws the upper-left triangular arrowhead, sweeping right-to-bottom return hook, and bottom-left foot square.
        /// Set halo=true on the glass header for a subtle dark outline shadow.
        /// </summary>
        static void DrawUndoIcon(Graphics g, RectangleF r, Color c, bool halo)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var p = new GraphicsPath())
            {
                // Upper-left triangular arrowhead
                p.AddPolygon(new[] { P(0f, 38f), P(38f, 0f), P(43f, 0f), P(43f, 43f), P(0f, 43f) });
                // Sweeping right-to-bottom return hook
                p.StartFigure();
                p.AddLine(P(56f, 18f), P(81f, 18f));
                p.AddBezier(P(81f, 18f), P(91f, 18f), P(98f, 25f), P(98f, 35f));
                p.AddLine(P(98f, 35f), P(98f, 81f));
                p.AddBezier(P(98f, 81f), P(98f, 91f), P(91f, 99f), P(81f, 99f));
                p.AddLine(P(81f, 99f), P(34f, 99f));
                p.AddLine(P(34f, 99f), P(34f, 81f));
                p.AddLine(P(34f, 81f), P(72f, 81f));
                p.AddBezier(P(72f, 81f), P(77f, 81f), P(80f, 78f), P(80f, 73f));
                p.AddLine(P(80f, 73f), P(80f, 45f));
                p.AddBezier(P(80f, 45f), P(80f, 40f), P(77f, 37f), P(72f, 37f));
                p.AddLine(P(72f, 37f), P(56f, 37f));
                p.CloseFigure();
                // Bottom-left white foot square
                p.AddRectangle(new RectangleF(r.X, r.Y + 81f * sy, 19f * sx, 18f * sy));
                if (halo)
                {
                    using (var hp = new Pen(Color.FromArgb(145, 0, 0, 0), 1.8f) { LineJoin = LineJoin.Round })
                        g.DrawPath(hp, p);
                }
                using (var br = new SolidBrush(c))
                    g.FillPath(br, p);
            }
        }
        /// <summary>
        /// Renders the "File" Infinity orb menu &gt; "New" ("Start a blank mission") icon on a 100x100 transparent canvas.
        /// Draws a symmetrical 6-ray starburst silhouette with concave side bays, a transparent circular moat (FillMode.Alternate), and a solid center orb.
        /// </summary>
        static void DrawNewIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var br = new SolidBrush(c))
            {
                using (var p = new GraphicsPath(FillMode.Alternate))
                {
                    p.StartFigure();
                    p.AddLine(P(44f, 2f), P(56f, 2f));
                    p.AddLine(P(56f, 2f), P(58f, 16f));
                    p.AddBezier(P(58f, 16f), P(60f, 21f), P(63f, 24f), P(67f, 24f));
                    p.AddLine(P(67f, 24f), P(98f, 24f));
                    p.AddBezier(P(98f, 24f), P(85f, 33f), P(84f, 42f), P(84f, 50f));
                    p.AddBezier(P(84f, 50f), P(84f, 58f), P(85f, 67f), P(98f, 76f));
                    p.AddLine(P(98f, 76f), P(67f, 76f));
                    p.AddBezier(P(67f, 76f), P(63f, 76f), P(60f, 79f), P(58f, 84f));
                    p.AddLine(P(58f, 84f), P(56f, 98f));
                    p.AddLine(P(56f, 98f), P(44f, 98f));
                    p.AddLine(P(44f, 98f), P(42f, 84f));
                    p.AddBezier(P(42f, 84f), P(40f, 79f), P(37f, 76f), P(33f, 76f));
                    p.AddLine(P(33f, 76f), P(2f, 76f));
                    p.AddBezier(P(2f, 76f), P(15f, 67f), P(16f, 58f), P(16f, 50f));
                    p.AddBezier(P(16f, 50f), P(16f, 42f), P(15f, 33f), P(2f, 24f));
                    p.AddLine(P(2f, 24f), P(33f, 24f));
                    p.AddBezier(P(33f, 24f), P(37f, 24f), P(40f, 21f), P(42f, 16f));
                    p.CloseFigure();

                    // Transparent circular moat cutout
                    p.AddEllipse(r.X + 22.5f * sx, r.Y + 22.5f * sy, 55f * sx, 55f * sy);
                    g.FillPath(br, p);
                }
                // Solid central orb
                g.FillEllipse(br, r.X + 31.5f * sx, r.Y + 31.5f * sy, 37f * sx, 37f * sy);
            }
        }
        /// <summary>
        /// Renders the "File" Infinity orb menu &gt; "Copy" ("Duplicate the current mission") icon on a 100x100 transparent canvas.
        /// Draws a 1-2-3 pyramid stack of 6 softly rounded blocks separated by clean transparent gaps.
        /// </summary>
        static void DrawCopyIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            float rad = Math.Max(0.4f, 2.5f * Math.Min(sx, sy));
            var blocks = new[]
            {
                new RectangleF(37f, 10f, 26f, 22f),
                new RectangleF(20f, 41f, 26f, 22f),
                new RectangleF(54f, 41f, 26f, 22f),
                new RectangleF(3f, 72f, 26f, 22f),
                new RectangleF(37f, 72f, 26f, 22f),
                new RectangleF(71f, 72f, 26f, 22f),
            };
            using (var br = new SolidBrush(c))
            {
                foreach (var b in blocks)
                {
                    using (var p = Round(new RectangleF(r.X + b.X * sx, r.Y + b.Y * sy, b.Width * sx, b.Height * sy), rad))
                        g.FillPath(br, p);
                }
            }
        }
        /// <summary>
        /// Renders the "File" Infinity orb menu &gt; "Import" ("Open a .psumission file") icon on a 100x100 transparent canvas.
        /// Draws a left vertical stop bar paired with twin left-pointing notched chevrons (|&lt;&lt;).
        /// </summary>
        static void DrawImportIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var br = new SolidBrush(c))
            {
                using (var bar = Round(new RectangleF(r.X + 2f * sx, r.Y + 6f * sy, 16f * sx, 88f * sy), Math.Max(0.4f, 3f * Math.Min(sx, sy))))
                    g.FillPath(br, bar);
                g.FillPolygon(br, new[] { P(22f, 50f), P(58f, 17f), P(58f, 39f), P(47f, 50f), P(58f, 61f), P(58f, 83f) });
                g.FillPolygon(br, new[] { P(62f, 50f), P(98f, 17f), P(98f, 39f), P(87f, 50f), P(98f, 61f), P(98f, 83f) });
            }
        }
        /// <summary>
        /// Renders the "File" Infinity orb menu &gt; "Export" ("Write a .psumission file") icon on a 100x100 transparent canvas.
        /// Draws a rounded split storage container (top lid + bottom case) separated by a transparent horizontal band and circular clasp ring around a floating center orb.
        /// </summary>
        static void DrawExportIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);
            using (var br = new SolidBrush(c))
            {
                // Top lid with circular center cutout
                using (var top = new GraphicsPath())
                {
                    top.StartFigure();
                    top.AddArc(Rc(2f, 2f, 20f, 20f), 180f, 90f);
                    top.AddLine(P(12f, 2f), P(88f, 2f));
                    top.AddArc(Rc(78f, 2f, 20f, 20f), 270f, 90f);
                    top.AddLine(P(98f, 12f), P(98f, 30f));
                    top.AddLine(P(98f, 30f), P(74.23f, 30f));
                    top.AddArc(Rc(22.5f, 15.5f, 55f, 55f), 331.78f, -123.56f);
                    top.AddLine(P(25.77f, 30f), P(2f, 30f));
                    top.CloseFigure();
                    g.FillPath(br, top);
                }
                // Bottom case base with semicircular center cutout
                using (var bot = new GraphicsPath())
                {
                    bot.StartFigure();
                    bot.AddLine(P(2f, 43f), P(22.5f, 43f));
                    bot.AddArc(Rc(22.5f, 15.5f, 55f, 55f), 180f, -180f);
                    bot.AddLine(P(77.5f, 43f), P(98f, 43f));
                    bot.AddLine(P(98f, 43f), P(98f, 88f));
                    bot.AddArc(Rc(78f, 78f, 20f, 20f), 0f, 90f);
                    bot.AddLine(P(88f, 98f), P(12f, 98f));
                    bot.AddArc(Rc(2f, 78f, 20f, 20f), 90f, 90f);
                    bot.CloseFigure();
                    g.FillPath(br, bot);
                }
                // Floating central clasp orb
                g.FillEllipse(br, Rc(35f, 28f, 30f, 30f));
            }
        }
        /// <summary>
        /// Renders the "File" Infinity orb menu &gt; "Restore server's original" ("Put back the server's own") icon on a 100x100 transparent canvas.
        /// Draws three radially-shaded golden-amber orbs (top-center, mid-left, mid-right) framed by coral-rose upper wings and a lower upright cross-petal (dimmed via alpha a when disabled).
        /// </summary>
        static void DrawRestoreIcon(Graphics g, RectangleF r, int a)
        {
            float sx = r.Width / 100f, sy = r.Height / 100f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);

            void FillRadial(GraphicsPath path, Color center, Color edge)
            {
                using (var pg = new PathGradientBrush(path) { CenterColor = center, SurroundColors = new[] { edge } })
                    g.FillPath(pg, path);
            }

            Color goldC = Color.FromArgb(a, 248, 200, 112), goldE = Color.FromArgb(a, 184, 108, 32);
            Color roseC = Color.FromArgb(a, 244, 164, 168), roseE = Color.FromArgb(a, 176, 78, 88);

            // Three golden-amber glowing orbs (top-center, mid-left, mid-right)
            foreach (var orbRc in new[] { Rc(35.5f, 0.5f, 29f, 29f), Rc(10f, 41f, 30f, 32f), Rc(60f, 41f, 30f, 32f) })
            {
                using (var orb = new GraphicsPath())
                {
                    orb.AddEllipse(orbRc);
                    FillRadial(orb, goldC, goldE);
                }
            }

            // Upper-left coral-rose wing
            using (var wl = new GraphicsPath())
            {
                wl.AddBezier(P(4f, 12f), P(13f, 6f), P(24f, 7f), P(31f, 15f));
                wl.AddLine(P(31f, 15f), P(36f, 31f));
                wl.AddBezier(P(36f, 31f), P(36f, 36f), P(31f, 38f), P(25f, 36f));
                wl.AddLine(P(25f, 36f), P(14f, 33f));
                wl.AddBezier(P(14f, 33f), P(9f, 29f), P(5f, 21f), P(4f, 12f));
                wl.CloseFigure();
                FillRadial(wl, roseC, roseE);
            }

            // Upper-right coral-rose wing
            using (var wr = new GraphicsPath())
            {
                wr.AddBezier(P(96f, 12f), P(87f, 6f), P(76f, 7f), P(69f, 15f));
                wr.AddLine(P(69f, 15f), P(64f, 31f));
                wr.AddBezier(P(64f, 31f), P(64f, 36f), P(69f, 38f), P(75f, 36f));
                wr.AddLine(P(75f, 36f), P(86f, 33f));
                wr.AddBezier(P(86f, 33f), P(91f, 29f), P(95f, 21f), P(96f, 12f));
                wr.CloseFigure();
                FillRadial(wr, roseC, roseE);
            }

            // Bottom-center coral-rose upright cross/diamond petal
            using (var bot = new GraphicsPath())
            {
                bot.AddBezier(P(50f, 54f), P(55f, 56f), P(58f, 63f), P(58f, 70f));
                bot.AddLine(P(58f, 70f), P(63f, 77f));
                bot.AddBezier(P(63f, 77f), P(63f, 83f), P(58f, 86f), P(56f, 91f));
                bot.AddLine(P(56f, 91f), P(55f, 98f));
                bot.AddLine(P(55f, 98f), P(45f, 98f));
                bot.AddLine(P(45f, 98f), P(44f, 91f));
                bot.AddBezier(P(44f, 91f), P(42f, 86f), P(37f, 83f), P(37f, 77f));
                bot.AddLine(P(37f, 77f), P(42f, 70f));
                bot.AddBezier(P(42f, 70f), P(42f, 63f), P(45f, 56f), P(50f, 54f));
                bot.CloseFigure();
                FillRadial(bot, roseC, roseE);
            }
        }
        /// <summary>
        /// Renders the top-right MongoDB connection status emblem next to "MongoDB connected" / "MongoDB not connected" inside AeroHeader.
        /// Drawn on a 100x86 transparent canvas with a soft dark halo and colored glow: green (#00C10E) when mongoOk is true, red (#E82A2A) when disconnected.
        /// </summary>
        static void DrawMongoIcon(Graphics g, RectangleF r, Color c)
        {
            float sx = r.Width / 100f, sy = r.Height / 86f;
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            using (var p = new GraphicsPath())
            {
                // Top-right diagonal wing
                p.StartFigure();
                p.AddBezier(P(47f, 47f), P(52f, 30f), P(62f, 12f), P(74f, 0f));
                p.AddLine(P(74f, 0f), P(97f, 0f));
                p.AddBezier(P(97f, 0f), P(94f, 12f), P(80f, 34f), P(64f, 44f));
                p.AddBezier(P(64f, 44f), P(55f, 49f), P(48f, 50f), P(47f, 47f));
                p.CloseFigure();

                // Upper-left hooked crest lobe
                p.StartFigure();
                p.AddBezier(P(21f, 3f), P(29f, 4f), P(40f, 9f), P(46f, 15f));
                p.AddBezier(P(46f, 15f), P(40f, 16f), P(36f, 18f), P(35f, 23f));
                p.AddBezier(P(35f, 23f), P(35f, 29f), P(39f, 36f), P(42f, 42f));
                p.AddBezier(P(42f, 42f), P(37f, 42f), P(30f, 34f), P(23f, 22f));
                p.AddBezier(P(23f, 22f), P(18f, 13f), P(18f, 5f), P(21f, 3f));
                p.CloseFigure();

                // Far-left diagonal blade
                p.AddPolygon(new[] { P(2f, 14f), P(32f, 47f), P(28f, 51f), P(3f, 23f) });

                // Lower-left teardrop wing
                p.StartFigure();
                p.AddBezier(P(41f, 43f), P(42f, 54f), P(35f, 68f), P(20f, 80f));
                p.AddBezier(P(20f, 80f), P(14f, 82f), P(11f, 79f), P(13f, 73f));
                p.AddBezier(P(13f, 73f), P(18f, 61f), P(28f, 49f), P(41f, 43f));
                p.CloseFigure();

                // Center connector + left arched leg
                p.StartFigure();
                p.AddLine(P(49f, 49f), P(60f, 54f));
                p.AddBezier(P(60f, 54f), P(60f, 60f), P(56f, 62f), P(50f, 64f));
                p.AddBezier(P(50f, 64f), P(41f, 68f), P(35f, 76f), P(30f, 86f));
                p.AddLine(P(30f, 86f), P(23f, 86f));
                p.AddBezier(P(23f, 86f), P(28f, 74f), P(36f, 63f), P(48f, 58f));
                p.AddLine(P(48f, 58f), P(53f, 56f));
                p.AddLine(P(53f, 56f), P(46f, 52f));
                p.CloseFigure();

                // Middle curved leg
                p.StartFigure();
                p.AddLine(P(58f, 55f), P(64f, 56f));
                p.AddBezier(P(64f, 56f), P(64f, 68f), P(60f, 78f), P(53f, 86f));
                p.AddLine(P(53f, 86f), P(46f, 86f));
                p.AddBezier(P(46f, 86f), P(53f, 77f), P(56f, 67f), P(56f, 58f));
                p.CloseFigure();

                // Lower-right split V-prongs
                p.AddPolygon(new[] { P(64f, 59f), P(96f, 79f), P(91f, 81f), P(63f, 65f) });
                p.AddPolygon(new[] { P(61f, 69f), P(93f, 82f), P(85f, 84f), P(60f, 75f) });

                using (var halo = new Pen(Color.FromArgb(150, 0, 0, 0), 2.2f) { LineJoin = LineJoin.Round }) g.DrawPath(halo, p);
                using (var glow = new Pen(Color.FromArgb(85, c), 1.4f) { LineJoin = LineJoin.Round }) g.DrawPath(glow, p);
                using (var br = new SolidBrush(c)) g.FillPath(br, p);
            }
        }
        /// <summary>
        /// Renders the Quick Access "This map's objects (Map)" icon (first button beside the File Infinity orb, 28px wide slot).
        /// Draws the PSU Landale starship on a 100x58 transparent canvas: sleek white/ice-blue tapered fuselage, cobalt-blue dorsal arch &amp; armor plates,
        /// triple rear tail struts, central dark intake pod, white starboard nacelle, and 5 glowing orange (#FF5A00) thruster/beacon highlights.
        /// </summary>
        static void DrawMapShipIcon(Graphics g, RectangleF r, int a)
        {
            float sx = r.Width / 100f, sy = r.Height / 58f, s = Math.Min(sx, sy);
            PointF P(float x, float y) => new PointF(r.X + x * sx, r.Y + y * sy);
            RectangleF Rc(float x, float y, float w, float h) => new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);
            Color outlineCol = Color.FromArgb(a, 26, 42, 62);
            Color orange = Color.FromArgb(a, 255, 90, 0);

            using (var penOut = new Pen(outlineCol, Math.Max(0.55f, 1.5f * s)) { LineJoin = LineJoin.Round })
            using (var hullBr = new LinearGradientBrush(Rc(1f, 6f, 75f, 50f), Color.FromArgb(a, 243, 249, 255), Color.FromArgb(a, 194, 223, 255), 315f))
            using (var blueBr = new LinearGradientBrush(Rc(26f, 6f, 73f, 36f), Color.FromArgb(a, 114, 188, 255), Color.FromArgb(a, 38, 108, 214), 45f))
            {
                // Rear tail struts & upper parallel fins
                using (var f1 = new SolidBrush(Color.FromArgb(a, 140, 196, 255)))
                {
                    var pts = new[] { P(60f, 6f), P(74f, 2f), P(66f, 9f) };
                    g.FillPolygon(f1, pts); g.DrawPolygon(penOut, pts);
                }
                using (var f2 = new SolidBrush(Color.FromArgb(a, 204, 230, 255)))
                {
                    var pts = new[] { P(66f, 8f), P(82f, 1.5f), P(82.5f, 3.6f), P(71f, 12f) };
                    g.FillPolygon(f2, pts); g.DrawPolygon(penOut, pts);
                }
                using (var f3 = new SolidBrush(Color.FromArgb(a, 158, 182, 204)))
                {
                    var pts = new[] { P(71f, 15f), P(83f, 11.5f), P(83.5f, 13.8f), P(73f, 19f) };
                    g.FillPolygon(f3, pts); g.DrawPolygon(penOut, pts);
                }

                // Main fuselage & sleek tapered nose
                using (var hull = new GraphicsPath())
                {
                    hull.AddBezier(P(1.5f, 55.5f), P(8f, 46f), P(21f, 37f), P(33f, 25f));
                    hull.AddBezier(P(33f, 25f), P(36f, 16f), P(40f, 10f), P(49f, 7.5f));
                    hull.AddBezier(P(49f, 7.5f), P(58f, 5f), P(67f, 6f), P(73f, 11f));
                    hull.AddLine(P(73f, 11f), P(74f, 18f));
                    hull.AddLine(P(74f, 18f), P(62f, 28f));
                    hull.AddLine(P(62f, 28f), P(49f, 32f));
                    hull.AddBezier(P(49f, 32f), P(45f, 41f), P(42f, 44f), P(34f, 45f));
                    hull.AddBezier(P(34f, 45f), P(22f, 49f), P(12f, 54.5f), P(1.5f, 55.5f));
                    hull.CloseFigure();
                    g.FillPath(hullBr, hull);
                    g.DrawPath(penOut, hull);
                }

                // Upper mid-fuselage cobalt blue armor plates & cockpit detail
                using (var armor = new GraphicsPath())
                {
                    armor.AddBezier(P(27f, 32f), P(34f, 24f), P(38f, 15f), P(47f, 10f));
                    armor.AddBezier(P(47f, 10f), P(55f, 8f), P(61f, 11f), P(63f, 18f));
                    armor.AddLine(P(63f, 18f), P(48f, 27f));
                    armor.AddLine(P(48f, 27f), P(36f, 33f));
                    armor.CloseFigure();
                    g.FillPath(blueBr, armor);
                    g.DrawPath(penOut, armor);
                }
                using (var panelPen = new Pen(Color.FromArgb(a, 47, 77, 112), Math.Max(0.45f, 1.1f * s)))
                    g.DrawLine(panelPen, P(6f, 53f), P(43f, 39f));

                // Central dark engine intake pod
                using (var cowl = new GraphicsPath())
                {
                    cowl.AddBezier(P(48.5f, 44f), P(50f, 37f), P(51f, 31f), P(56f, 29f));
                    cowl.AddBezier(P(56f, 29f), P(61f, 28f), P(63f, 34f), P(61f, 39f));
                    cowl.AddBezier(P(61f, 39f), P(58f, 43f), P(52f, 45f), P(48.5f, 44f));
                    cowl.CloseFigure();
                    using (var cbr = new SolidBrush(Color.FromArgb(a, 214, 235, 255))) g.FillPath(cbr, cowl);
                    g.DrawPath(penOut, cowl);
                }
                using (var intake = new GraphicsPath())
                {
                    intake.AddBezier(P(50.5f, 41.5f), P(51.5f, 36.5f), P(52.5f, 32.5f), P(56f, 31.5f));
                    intake.AddBezier(P(56f, 31.5f), P(59f, 31.5f), P(59.5f, 36f), P(57.5f, 39f));
                    intake.AddBezier(P(57.5f, 39f), P(55.5f, 41.5f), P(52f, 42.5f), P(50.5f, 41.5f));
                    intake.CloseFigure();
                    using (var ibr = new SolidBrush(Color.FromArgb(a, 38, 44, 52))) g.FillPath(ibr, intake);
                }

                // Sweeping starboard blue wing arch + right wingtip spar
                using (var wing = new GraphicsPath())
                {
                    wing.AddBezier(P(53f, 7.5f), P(61f, 6f), P(68f, 11f), P(72f, 18f));
                    wing.AddLine(P(72f, 18f), P(83f, 22f));
                    wing.AddLine(P(83f, 22f), P(98f, 13f));
                    wing.AddLine(P(98f, 13f), P(98.5f, 15f));
                    wing.AddLine(P(98.5f, 15f), P(85f, 28f));
                    wing.AddBezier(P(85f, 28f), P(82f, 36f), P(74f, 42f), P(64f, 40f));
                    wing.AddLine(P(64f, 40f), P(60f, 36f));
                    wing.AddBezier(P(60f, 36f), P(63f, 31f), P(64f, 25f), P(63f, 19f));
                    wing.AddBezier(P(63f, 19f), P(61f, 13f), P(58f, 10f), P(53f, 7.5f));
                    wing.CloseFigure();
                    g.FillPath(blueBr, wing);
                    g.DrawPath(penOut, wing);
                }

                // Rounded pearl-white starboard nacelle pod
                using (var pod = new GraphicsPath())
                {
                    pod.AddBezier(P(63f, 38f), P(67f, 31f), P(76f, 26f), P(84f, 26f));
                    pod.AddBezier(P(84f, 26f), P(83f, 34f), P(77f, 41f), P(68f, 41.5f));
                    pod.AddBezier(P(68f, 41.5f), P(65f, 41.5f), P(63.5f, 40f), P(63f, 38f));
                    pod.CloseFigure();
                    g.FillPath(hullBr, pod);
                    g.DrawPath(penOut, pod);
                }
            }

            // Glowing bright orange highlights (#FF5A00)
            using (var oPen = new Pen(orange, Math.Max(0.95f, 3.6f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(oPen, P(7.5f, 55.2f), P(16.5f, 52.2f));
            using (var corePen = new Pen(orange, Math.Max(0.75f, 2.1f * s)) { LineJoin = LineJoin.Round })
                g.DrawPolygon(corePen, new[] { P(53.0f, 39.2f), P(54.0f, 35.4f), P(56.4f, 33.4f), P(57.4f, 36.4f), P(55.2f, 38.6f) });
            using (var oBr = new SolidBrush(orange))
            {
                float d1 = Math.Max(1.6f, 4.4f * s), d2 = Math.Max(1.8f, 5.2f * s), d3 = Math.Max(1.4f, 4.0f * s);
                var pt1 = P(74f, 2.2f); g.FillEllipse(oBr, pt1.X - d1 / 2f, pt1.Y - d1 / 2f, d1, d1);
                var pt2 = P(98f, 13.2f); g.FillEllipse(oBr, pt2.X - d2 / 2f, pt2.Y - d2 / 2f, d2, d2);
                var pt3 = P(76f, 39.8f); g.FillEllipse(oBr, pt3.X - d3 / 2f, pt3.Y - d3 / 2f, d3, d3);
            }
        }
        /// <summary>Builds a closed rounded-rectangle GraphicsPath for buttons, ribbon groups, badges, lock tiles, and popup menu highlights.</summary>
        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        /// <summary>
        /// Top Vista Aero / Win11 Acrylic Glass Header Control (64px tall = 38px TopRow + 26px Ribbon Tab Row).
        /// Contains:
        ///  - Top-left: "File" Infinity orb button (Alt+F) opening AeroAppMenu ("New, Copy, Import, Export, Restore" + Quick Switch).
        ///  - Beside the orb: Quick Access capsule with "This map's objects (Map)" (Landale ship), "Undo" (Ctrl+Z), "Check" (wrench badge),
        ///    "Fit map" (spire badge), and the glossy blue "Mission" / "Lobby" mode indicator pill.
        ///  - Top-right: Custom PSU MongoDB icon + "MongoDB connected" (green #00C10E) / "MongoDB not connected" (red #E82A2A).
        ///  - Bottom row: Ribbon tabs "Home" (Alt+H), "Server" (Alt+S), and "Change mode" (Alt+C) with #FF6435 hover highlight.
        ///  - Empty glass area: click-and-drag moves the window; double-click maximizes/restores it.
        /// </summary>
        sealed class AeroHeader : Control
        {
            enum Kind { Orb, Quick, Tab } // Interactive hotspot categories tracked in hots[]
            sealed class Hot { public Kind Kind; public Rectangle Rect; public Action Act; public Func<bool> Enabled; public string Tip; public string Glyph; public Control Page; public string Text; }
            readonly MainForm form;
            readonly ToolStripMenuItem file, map, mode;
            readonly List<Hot> hots = new List<Hot>();                                 // Hit-testable hotspots: [0]=File Orb, [1..4]=Quick Access, [5..7]=Ribbon Tabs
            readonly ToolTip tip = new ToolTip { InitialDelay = 400, ReshowDelay = 200 };
            readonly Font tabFont = PsuPlanetFonts.CreateFont(9.5f);                   // Ribbon tab & MongoDB status font (PSU_DEFont.ttf or OS fallback)
            readonly Font tabBoldFont = PsuPlanetFonts.CreateFont(9.5f, FontStyle.Bold); // Active ribbon tab bold font
            readonly Font smallFont = PsuPlanetFonts.CreateFont(8.25f, FontStyle.Bold);  // Mission / Lobby mode badge font
            int hover = -1, activeTab;                                                 // Index of hovered hotspot (-1 = none) and currently open ribbon tab
            bool orbOpen;                                                              // True while the "File" Infinity orb menu popup is open (turns orb #00C10E)
            string lastTip;
            const int TopRow = 38;                                                     // Height of top orb/Quick Access/MongoDB row (tabs occupy the 26px below)

            /// <summary>Builds the glass header hotspots: File Infinity orb, Quick Access buttons (Map, Undo, Check, Fit), and Ribbon tabs (Home, Server, Change mode).</summary>
            public AeroHeader(MainForm form, ToolStripMenuItem file, ToolStripMenuItem map, (string, Control)[] pages, Action check, Action fit, ToolStripMenuItem mode)
            {
                this.form = form; this.file = file; this.map = map; this.mode = mode;
                Dock = DockStyle.Top;
                Height = TopRow + 26;                                                  // Total header height = 64px (matches DWM glass Top margin)
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
                SetStyle(ControlStyles.OptimizedDoubleBuffer, false);                  // Disabled intentionally so real DWM glass alpha renders properly
                hots.Add(new Hot { Kind = Kind.Orb, Rect = new Rectangle(4, 2, 34, 34), Tip = "Menu (Alt+F): new, copy, import and export missions, restore the server's original, switch missions" }); // "File" Infinity orb button
                int x = 46;                                                            // Starting X position of the Quick Access toolbar capsule
                var mapItem = map?.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault();
                hots.Add(Quick(ref x, "map", () => mapItem?.PerformClick(), () => mapItem != null && mapItem.Enabled && mapItem.Available, mapItem != null ? mapItem.Text.TrimEnd('.') + " (Map)" : "Map", 28)); // Landale ship icon (28px wide)
                hots.Add(Quick(ref x, "undo", () => Undo(), () => true, "Undo (Ctrl+Z)")); // Custom Undo return-hook icon (Redo intentionally omitted)
                hots.Add(Quick(ref x, "check", check, () => true, "Check"));               // Wrench-in-circle validation badge
                hots.Add(Quick(ref x, "fit", fit, () => true, "Fit map"));                 // Spire-in-circle Fit map badge
                int tx = 52;                                                           // Starting X position of ribbon tabs ("Home", "Server", "Change mode")
                foreach (var (text, page) in pages)
                {
                    int w = Math.Max(TextRenderer.MeasureText(text, tabFont).Width, PsuPlanetFonts.MeasureWidth(text, tabFont)) + 24;
                    hots.Add(new Hot { Kind = Kind.Tab, Rect = new Rectangle(tx, TopRow + 2, w, 24), Page = page, Text = text, Tip = text + " (Alt+" + text[0] + ")" });
                    tx += w + 2;
                }
            }

            /// <summary>Creates a Quick Access icon hotspot at x, advancing x by width + 2px spacing.</summary>
            static Hot Quick(ref int x, string glyph, Action act, Func<bool> enabled, string tip, int width = 22)
            {
                var h = new Hot { Kind = Kind.Quick, Rect = new Rectangle(x, 9, width, 20), Glyph = glyph, Act = act, Enabled = enabled, Tip = tip };
                x += width + 2;
                return h;
            }

            /// <summary>Invokes MainForm.Undo() via reflection if defined, otherwise sends Ctrl+Z to the currently focused input control.</summary>
            void Undo()
            {
                if (Own.Call(form, "Undo")) return;
                SendKeys.Send("^z");
            }

            /// <summary>Handles Alt+F (opens "File" Infinity orb menu) and Alt+H / Alt+S / Alt+C (switches to Home / Server / Change mode ribbon tabs).</summary>
            public bool HandleKey(Keys key)
            {
                if ((key & Keys.Modifiers) != Keys.Alt) return false;
                var k = key & Keys.KeyCode;
                if (k == Keys.F) { OpenOrb(); return true; }
                for (int i = 0; i < hots.Count; i++)
                    if (hots[i].Kind == Kind.Tab && char.ToUpperInvariant(hots[i].Text[0]) == (char)k) { SelectTab(i); return true; }
                return false;
            }

            /// <summary>Hides all other ribbon pages, reveals the selected tab's page, and repaints the tab strip.</summary>
            void SelectTab(int i)
            {
                var tabs = hots.Where(h => h.Kind == Kind.Tab).ToList();
                foreach (var t in tabs) t.Page.Visible = false;
                hots[i].Page.Visible = true;
                hots[i].Page.Refresh();
                activeTab = tabs.IndexOf(hots[i]);
                Invalidate();
            }

            /// <summary>Opens the "File" Infinity orb Application Menu (New, Copy, Import, Export, Restore + Quick Switch) anchored directly below the orb.</summary>
            void OpenOrb()
            {
                var menu = new AeroAppMenu(form, file, mode);
                orbOpen = true;  // Turns the File Infinity orb green (#00C10E) while open
                Invalidate();
                menu.Closed += (s, e) => { orbOpen = false; Invalidate(); };
                menu.Show(this, new Point(2, hots[0].Rect.Bottom + 2));
            }

            /// <summary>Hit-tests mouse coordinates against the circular File orb, Quick Access buttons, and ribbon tabs; returns -1 on empty glass.</summary>
            int HitTest(Point p)
            {
                for (int i = 0; i < hots.Count; i++)
                {
                    var r = hots[i].Rect;
                    if (hots[i].Kind == Kind.Orb) // Circular hit test for the 34px File Infinity orb
                    {
                        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                        if ((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy) <= (r.Width / 2f + 1) * (r.Width / 2f + 1)) return i;
                    }
                    else if (r.Contains(p)) return i;
                }
                return -1;
            }

            /// <summary>Updates hovered hotspot highlight and native tooltip text as the pointer moves across the glass header.</summary>
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = HitTest(e.Location);
                if (h != hover) { hover = h; Invalidate(); }
                string t = h >= 0 ? hots[h].Tip : null;
                if (t != lastTip) { lastTip = t; tip.SetToolTip(this, t); }
            }

            /// <summary>Clears hover state when the mouse leaves the glass header.</summary>
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (hover != -1) { hover = -1; Invalidate(); }
            }

            /// <summary>Dispatches clicks on the File orb, Quick Access icons, and ribbon tabs; empty glass drags the window or double-clicks to maximize.</summary>
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                int h = HitTest(e.Location);
                if (h < 0) // Empty glass background -> drag or double-click maximize
                {
                    if (e.Clicks >= 2) form.WindowState = form.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                    else Aero.DragWindow(form);
                    return;
                }
                var hot = hots[h];
                if (hot.Kind == Kind.Orb) { if (!orbOpen) OpenOrb(); return; }
                if (hot.Kind == Kind.Tab) { SelectTab(h); return; }
                if (hot.Enabled == null || hot.Enabled()) hot.Act?.Invoke();
            }

            /// <summary>Re-syncs DWM glass margins whenever the header width/height changes.</summary>
            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (form.IsHandleCreated) { try { Aero.ApplyFrame(form); } catch { } }
            }

            /// <summary>Paints real DWM glass (or Vista smoky glass), File Infinity orb, Quick Access capsule, Mission/Lobby badge, MongoDB status, and ribbon tabs.</summary>
            protected override void OnPaint(PaintEventArgs e)
            {
                bool glass = Aero.GlassActive(form);
                var g = e.Graphics;
                var r = ClientRectangle;
                if (glass) // Real Aero glass / Win11 acrylic: clearing to Black exposes the OS glass sheet behind the header
                {
                    g.Clear(Color.Black);
                    using (var tint = new SolidBrush(Color.FromArgb(56, 8, 10, 16))) g.FillRectangle(tint, r);
                }
                else PaintSmokyGlass(g, r); // Software fallback smoky glass with diagonal Vista reflections
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var quicks = hots.Where(h => h.Kind == Kind.Quick).ToList();
                string badge = Own.Flag(form, "lobbyMode") ? "Lobby" : "Mission"; // Mode badge reflects MainForm.lobbyMode
                var bsz = g.MeasureString(badge, smallFont);
                var badgeRect = new RectangleF(quicks.Last().Rect.Right + 8, 11, bsz.Width + 14, 17);
                using (var qp = Round(new RectangleF(quicks[0].Rect.X - 6, 6, badgeRect.Right - quicks[0].Rect.X + 10, 26), 12f)) // Translucent capsule behind Quick Access + badge
                {
                    using (var qb = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillPath(qb, qp);
                    using (var qpen = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawPath(qpen, qp);
                }
                for (int i = 0; i < hots.Count; i++) // Paint File Infinity orb and Quick Access icons
                {
                    var h = hots[i];
                    bool hot = i == hover;
                    if (h.Kind == Kind.Orb) DrawOrb(g, h.Rect, hot, orbOpen);
                    else if (h.Kind == Kind.Quick) DrawQuick(g, h, hot, h.Enabled == null || h.Enabled());
                }
                using (var bp = Round(badgeRect, 8f)) // Glossy blue "Mission" / "Lobby" pill badge
                {
                    using (var bb = new LinearGradientBrush(badgeRect, Color.FromArgb(200, 70, 140, 220), Color.FromArgb(200, 30, 80, 160), LinearGradientMode.Vertical)) g.FillPath(bb, bp);
                    using (var bpen = new Pen(Color.FromArgb(160, 150, 200, 255))) g.DrawPath(bpen, bp);
                }
                GlowText(g, badge, smallFont, new PointF(badgeRect.X + 7, badgeRect.Y + (badgeRect.Height - bsz.Height) / 2f), Color.White);
                bool ok = Own.Flag(form, "mongoOk"); // Top-right MongoDB live connection status (custom PSU emblem: green #00C10E or red #E82A2A)
                string state = ok ? "MongoDB connected" : "MongoDB not connected";
                var ssz = g.MeasureString(state, tabFont);
                float sx = r.Width - ssz.Width - 14;
                DrawMongoIcon(g, new RectangleF(sx - 21f, TopRow / 2f - 7.5f, 17f, 15f), ok ? Color.FromArgb(0, 193, 14) : Color.FromArgb(232, 42, 42));
                GlowText(g, state, tabFont, new PointF(sx, (TopRow - ssz.Height) / 2f), Color.FromArgb(220, 224, 232));
                var tabs = hots.Where(h => h.Kind == Kind.Tab).ToList(); // Paint ribbon tab headers ("Home", "Server", "Change mode")
                for (int t = 0; t < tabs.Count; t++)
                {
                    var h = tabs[t];
                    bool active = t == activeTab, hot = hots.IndexOf(h) == hover;
                    var tr = new RectangleF(h.Rect.X + 0.5f, h.Rect.Y + 0.5f, h.Rect.Width - 1, h.Rect.Height + 2);
                    if (active) // Active tab joins seamlessly into the dark metallic ribbon below
                    {
                        using (var p = TabPath(tr))
                        {
                            using (var br = new LinearGradientBrush(tr, Color.FromArgb(70, 74, 86), Color.FromArgb(56, 59, 68), LinearGradientMode.Vertical)) g.FillPath(br, p);
                            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255))) g.DrawPath(pen, p);
                        }
                    }
                    else if (hot) // Hovered inactive tab glows with #FF6435 border and tint
                    {
                        using (var p = TabPath(tr))
                        {
                            using (var br = new LinearGradientBrush(tr, Color.FromArgb(92, 255, 100, 53), Color.FromArgb(24, 255, 100, 53), LinearGradientMode.Vertical)) g.FillPath(br, p);
                            using (var pen = new Pen(Color.FromArgb(215, 255, 100, 53))) g.DrawPath(pen, p);
                        }
                    }
                    Font tf = active ? tabBoldFont : tabFont;
                    var tsz = g.MeasureString(h.Text, tf);
                    var at = new PointF(h.Rect.X + (h.Rect.Width - tsz.Width) / 2f, h.Rect.Y + (h.Rect.Height - tsz.Height) / 2f + 1);
                    if (active) { using (var b = new SolidBrush(Color.White)) g.DrawString(h.Text, tf, b, at); }
                    else GlowText(g, h.Text, tf, at, Color.FromArgb(230, 232, 240));
                }
                using (var line = new Pen(Color.FromArgb(glass ? 70 : 50, 255, 255, 255))) g.DrawLine(line, 0, r.Height - 1, r.Width, r.Height - 1); // Glass divider line above ribbon
            }

            /// <summary>Builds a top-rounded, bottom-open GraphicsPath for a ribbon tab header.</summary>
            static GraphicsPath TabPath(RectangleF r)
            {
                var p = new GraphicsPath();
                const float d = 6;
                p.AddLine(r.X, r.Bottom, r.X, r.Y + d / 2);
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddLine(r.Right, r.Y + d / 2, r.Right, r.Bottom);
                return p;
            }

            /// <summary>Paints simulated Vista-style dark smoked glass with slanted reflection streaks when OS DWM glass is inactive.</summary>
            static void PaintSmokyGlass(Graphics g, Rectangle r)
            {
                if (r.Width <= 0 || r.Height <= 0) return;
                using (var br = new LinearGradientBrush(r, Color.FromArgb(52, 57, 68), Color.FromArgb(22, 24, 30), LinearGradientMode.Vertical)) g.FillRectangle(br, r);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var (x0, w, a) in new[] { (r.Width * 0.18f, 60f, 16), (r.Width * 0.24f, 22f, 12), (r.Width * 0.62f, 90f, 10), (r.Width * 0.71f, 30f, 14) }) // Slanted glass specular bands
                {
                    using (var p = new GraphicsPath())
                    {
                        p.AddPolygon(new[] { new PointF(x0, 0), new PointF(x0 + w, 0), new PointF(x0 + w - r.Height * 1.2f, r.Height), new PointF(x0 - r.Height * 1.2f, r.Height) });
                        using (var b = new SolidBrush(Color.FromArgb(a, 255, 255, 255))) g.FillPath(b, p);
                    }
                }
                using (var top = new LinearGradientBrush(new Rectangle(0, 0, r.Width, r.Height / 2 + 1), Color.FromArgb(38, 255, 255, 255), Color.FromArgb(4, 255, 255, 255), LinearGradientMode.Vertical))
                    g.FillRectangle(top, 0, 0, r.Width, r.Height / 2); // Top half glossy highlight
                g.SmoothingMode = SmoothingMode.Default;
            }

            /// <summary>Draws Aero glass header text with a soft multi-pass dark shadow halo so labels stay readable over transparent glass.</summary>
            static void GlowText(Graphics g, string s, Font f, PointF at, Color color)
            {
                using (var path = new GraphicsPath())
                {
                    float em = g.DpiY * f.SizeInPoints / 72f;
                    path.AddString(s, f.FontFamily, (int)f.Style, em, at, StringFormat.GenericDefault);
                    using (var glow2 = new Pen(Color.FromArgb(60, 0, 0, 0), 7f) { LineJoin = LineJoin.Round }) g.DrawPath(glow2, path);  // Wide outer dark halo
                    using (var glow = new Pen(Color.FromArgb(120, 0, 0, 0), 4f) { LineJoin = LineJoin.Round }) g.DrawPath(glow, path);  // Tight inner contrast outline
                    using (var b = new SolidBrush(color)) g.FillPath(b, path);
                }
            }

            /// <summary>Paints a single Quick Access toolbar button (#FF6435 hover highlight + custom icon for "map", "undo", "check", or "fit").</summary>
            static void DrawQuick(Graphics g, Hot h, bool hot, bool enabled)
            {
                if (hot && enabled) // #FF6435 warm hover button highlight
                    using (var p = Round(new RectangleF(h.Rect.X + 0.5f, h.Rect.Y + 0.5f, h.Rect.Width - 1, h.Rect.Height - 1), 3f))
                    {
                        using (var br = new LinearGradientBrush(h.Rect, Color.FromArgb(175, 255, 132, 92), Color.FromArgb(155, 255, 100, 53), LinearGradientMode.Vertical)) g.FillPath(br, p);
                        using (var pen = new Pen(Color.FromArgb(245, 255, 100, 53))) g.DrawPath(pen, p);
                    }
                if (h.Glyph == "map") // "This map's objects (Map)" -> PSU Landale starship icon
                {
                    DrawMapShipIcon(g, new RectangleF(h.Rect.X + 1f, h.Rect.Y + 2f, h.Rect.Width - 2f, h.Rect.Height - 4f), enabled ? 255 : 115);
                    return;
                }
                float cx = h.Rect.X + h.Rect.Width / 2f, cy = h.Rect.Y + h.Rect.Height / 2f;
                var iconColor = enabled ? Color.White : Color.FromArgb(110, 112, 122);
                if (h.Glyph == "undo") // "Undo (Ctrl+Z)" -> remastered Undo hook icon
                {
                    DrawUndoIcon(g, new RectangleF(cx - 7.5f, cy - 7.5f, 15f, 15f), iconColor, true);
                    return;
                }
                if (h.Glyph == "check") // "Check" -> wrench-in-circle validation badge
                {
                    DrawCheckIcon(g, new RectangleF(cx - 7.5f, cy - 7.5f, 15f, 15f), iconColor, true);
                    return;
                }
                if (h.Glyph == "fit") // "Fit map" -> spire-in-circle framing badge
                {
                    DrawFitMapIcon(g, new RectangleF(cx - 7.5f, cy - 7.5f, 15f, 15f), iconColor, true);
                    return;
                }
            }

            /// <summary>
            /// Renders the stylized Phantasy Star Portable 2 Infinity ribbon emblem centered inside the "File" Infinity orb button.
            /// Uses a 1000x800 vector coordinate system scaled to rad: notched diagonal spikes (top-right &amp; bottom-left), outer wing barbs,
            /// twin tilted almond holes (FillMode.Alternate), crisp dark outline halo, and interior calligraphic ink flow lines.
            /// </summary>
            static void DrawInfinity(Graphics g, PointF c, float rad)
            {
                float s = rad * 0.001895f;
                PointF Pt(float x, float y) => new PointF(c.X + (x - 514f) * s, c.Y + (y - 399f) * s);
                using (var p = new GraphicsPath(FillMode.Alternate))
                {
                    // Outer white PSU Infinity ribbon silhouette (clockwise from top-right split razor spike)
                    p.StartFigure();
                    p.AddLine(Pt(742, 46), Pt(741, 74));
                    p.AddLine(Pt(741, 74), Pt(755, 60));
                    p.AddLine(Pt(755, 60), Pt(707, 178));
                    p.AddBezier(Pt(707, 178), Pt(830, 176), Pt(924, 252), Pt(952, 372));
                    p.AddLine(Pt(952, 372), Pt(910, 354));
                    p.AddBezier(Pt(910, 354), Pt(884, 486), Pt(786, 644), Pt(636, 656));
                    p.AddBezier(Pt(636, 656), Pt(548, 662), Pt(496, 604), Pt(475, 508));
                    p.AddBezier(Pt(475, 508), Pt(418, 584), Pt(350, 668), Pt(276, 752));
                    p.AddLine(Pt(276, 752), Pt(279, 724));
                    p.AddLine(Pt(279, 724), Pt(264, 738));
                    p.AddLine(Pt(264, 738), Pt(297, 653));
                    p.AddBezier(Pt(297, 653), Pt(192, 666), Pt(96, 592), Pt(75, 476));
                    p.AddLine(Pt(75, 476), Pt(100, 494));
                    p.AddBezier(Pt(100, 494), Pt(146, 346), Pt(244, 198), Pt(372, 184));
                    p.AddBezier(Pt(372, 184), Pt(452, 176), Pt(502, 232), Pt(525, 326));
                    p.AddBezier(Pt(525, 326), Pt(588, 232), Pt(666, 138), Pt(742, 46));
                    p.CloseFigure();
                    // Left tilted almond counter-space hole
                    p.StartFigure();
                    p.AddBezier(Pt(464, 304), Pt(412, 290), Pt(340, 318), Pt(288, 390));
                    p.AddBezier(Pt(288, 390), Pt(248, 446), Pt(238, 518), Pt(272, 544));
                    p.AddBezier(Pt(272, 544), Pt(314, 574), Pt(400, 526), Pt(468, 414));
                    p.AddBezier(Pt(468, 414), Pt(466, 374), Pt(465, 336), Pt(464, 304));
                    p.CloseFigure();
                    // Right tilted almond counter-space hole
                    p.StartFigure();
                    p.AddBezier(Pt(532, 424), Pt(534, 486), Pt(548, 544), Pt(582, 552));
                    p.AddBezier(Pt(582, 552), Pt(640, 564), Pt(712, 494), Pt(732, 406));
                    p.AddBezier(Pt(732, 406), Pt(744, 352), Pt(720, 302), Pt(680, 298));
                    p.AddBezier(Pt(680, 298), Pt(626, 294), Pt(570, 354), Pt(532, 424));
                    p.CloseFigure();
                    using (var outline = new Pen(Color.FromArgb(235, 12, 10, 10), Math.Max(1.1f, 44f * s)) { LineJoin = LineJoin.Round }) g.DrawPath(outline, p); // Dark contrast edge
                    using (var fill = new SolidBrush(Color.White)) g.FillPath(fill, p);                                                                           // Pure white ribbon fill
                }
                // Interior dark calligraphic ink flow strokes
                using (var ink = new Pen(Color.FromArgb(220, 16, 18, 24), Math.Max(0.55f, 16f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    using (var d1 = new GraphicsPath())
                    {
                        d1.AddBezier(Pt(358, 206), Pt(266, 254), Pt(184, 368), Pt(152, 496));
                        d1.AddLine(Pt(152, 496), Pt(130, 484));
                        d1.AddBezier(Pt(130, 484), Pt(146, 536), Pt(184, 588), Pt(240, 614));
                        d1.AddBezier(Pt(240, 614), Pt(194, 562), Pt(204, 440), Pt(288, 342));
                        d1.AddBezier(Pt(288, 342), Pt(344, 276), Pt(410, 242), Pt(476, 244));
                        g.DrawPath(ink, d1);
                    }
                    g.DrawBezier(ink, Pt(294, 334), Pt(338, 286), Pt(392, 252), Pt(468, 256));
                    using (var d3 = new GraphicsPath())
                    {
                        d3.AddBezier(Pt(684, 268), Pt(770, 226), Pt(832, 288), Pt(818, 398));
                        d3.AddBezier(Pt(818, 398), Pt(804, 504), Pt(716, 588), Pt(628, 594));
                        g.DrawPath(ink, d3);
                    }
                    g.DrawBezier(ink, Pt(786, 534), Pt(742, 578), Pt(684, 606), Pt(626, 576));
                    g.DrawLine(ink, Pt(678, 198), Pt(616, 286));
                    g.DrawLine(ink, Pt(568, 278), Pt(574, 316));
                    g.DrawLine(ink, Pt(544, 316), Pt(548, 352));
                    g.DrawLine(ink, Pt(486, 470), Pt(508, 446));
                    g.DrawLine(ink, Pt(488, 516), Pt(512, 488));
                    g.DrawLine(ink, Pt(906, 298), Pt(903, 334));
                }
            }

            /// <summary>
            /// Renders the top-left "File" Infinity orb button (34x34 glossy Office 2007 sphere with DrawInfinity emblem).
            /// Click or Alt+F opens AeroAppMenu containing "New, Copy, Import, Export, Restore server's original" with icons.
            /// Colors: dark slate idle, #FF6435 outer/rim hover glow, #00C10E glowing green while the File menu is open.
            /// </summary>
            static void DrawOrb(Graphics g, Rectangle r, bool hot, bool open)
            {
                var c = new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                float rad = r.Width / 2f;
                if (hot || open) // Outer radial glow halo (#FF6435 on hover, #00C10E when menu is open)
                {
                    using (var glowPath = new GraphicsPath())
                    {
                        glowPath.AddEllipse(c.X - rad - 4, c.Y - rad - 4, (rad + 4) * 2, (rad + 4) * 2);
                        using (var pg = new PathGradientBrush(glowPath)
                        {
                            CenterColor = open ? Color.FromArgb(190, 0, 193, 14) : Color.FromArgb(195, 255, 100, 53),
                            SurroundColors = new[] { open ? Color.FromArgb(0, 0, 193, 14) : Color.FromArgb(0, 255, 100, 53) },
                        })
                            g.FillPath(pg, glowPath);
                    }
                }
                var body = new RectangleF(c.X - rad, c.Y - rad, rad * 2, rad * 2);
                using (var path = new GraphicsPath()) // Shaded 3D sphere body + metallic rim
                {
                    path.AddEllipse(body);
                    using (var pg = new PathGradientBrush(path)
                    {
                        CenterPoint = new PointF(c.X, c.Y + rad * 0.35f),
                        CenterColor = open ? Color.FromArgb(0, 193, 14) : hot ? Color.FromArgb(168, 78, 54) : Color.FromArgb(68, 75, 94),
                        SurroundColors = new[] { open ? Color.FromArgb(0, 74, 8) : hot ? Color.FromArgb(24, 14, 14) : Color.FromArgb(14, 15, 20) },
                    })
                        g.FillPath(pg, path);
                    using (var ring = new Pen(open ? Color.FromArgb(235, 92, 238, 104) : hot ? Color.FromArgb(255, 100, 53) : Color.FromArgb(184, 160, 172, 196), 1.5f)) g.DrawEllipse(ring, body);
                    using (var inner = new Pen(Color.FromArgb(56, 255, 255, 255))) g.DrawEllipse(inner, body.X + 1.5f, body.Y + 1.5f, body.Width - 3, body.Height - 3);
                }
                using (var gloss = new GraphicsPath()) // Upper glass specular highlight behind the white Infinity emblem
                {
                    var gr = new RectangleF(body.X + 3.2f, body.Y + 1.5f, body.Width - 6.4f, body.Height * 0.48f);
                    gloss.AddEllipse(gr);
                    using (var gb = new LinearGradientBrush(new RectangleF(gr.X, gr.Y - 0.5f, gr.Width, gr.Height + 1), Color.FromArgb(108, 255, 255, 255), Color.FromArgb(5, 255, 255, 255), LinearGradientMode.Vertical))
                        g.FillPath(gb, gloss);
                }
                DrawInfinity(g, c, rad);               // Draw crisp white stylized PSU Infinity emblem on top
                using (var sheen = new GraphicsPath()) // Subtle top-edge glass sheen over the emblem
                {
                    var sr = new RectangleF(body.X + 4.5f, body.Y + 1.5f, body.Width - 9f, body.Height * 0.34f);
                    sheen.AddEllipse(sr);
                    using (var sb = new LinearGradientBrush(new RectangleF(sr.X, sr.Y - 0.5f, sr.Width, sr.Height + 1), Color.FromArgb(48, 255, 255, 255), Color.FromArgb(2, 255, 255, 255), LinearGradientMode.Vertical))
                        g.FillPath(sb, sheen);
                }
            }

            /// <summary>Releases the ToolTip component (tab/small fonts are shared via PsuPlanetFonts cache and must not be disposed here).</summary>
            protected override void Dispose(bool disposing)
            {
                if (disposing) tip.Dispose();
                base.Dispose(disposing);
            }
        }
        /// <summary>
        /// Popup host container for the "File" Infinity orb button menu (opened via click or Alt+F).
        /// Wraps AppMenuPanel inside a ToolStripDropDown so clicking outside or pressing Escape auto-closes it cleanly.
        /// </summary>
        sealed class AeroAppMenu : ToolStripDropDown
        {
            /// <summary>Creates the drop-shadowed File orb application menu hosting AppMenuPanel.</summary>
            public AeroAppMenu(MainForm form, ToolStripMenuItem file, ToolStripMenuItem mode)
            {
                AutoClose = true;
                DropShadowEnabled = true;
                Padding = Padding.Empty;
                Renderer = Aero.Renderer;
                var panel = new AppMenuPanel(this, form, file, mode);
                Items.Add(new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = panel.Size });
            }
        }

        /// <summary>
        /// Two-column Office 2007 Application Menu opened by the "File" Infinity orb button (480px total width = 240px left + 240px right).
        ///  - Left column: "New, Copy, Import, Export, Restore server's original" commands with custom vector icons &amp; descriptions.
        ///  - Right column: "Missions &amp; Quick Switch" (numbered 1-9 from MainForm.missions, active item highlighted in #00C10E)
        ///    followed by "Switch to Mission editor" / "Switch to Lobby editor" with GUARDIANS / waving-person icon.
        ///  - Bottom footer strip: "Close Menu" button.
        ///  - Hovering any enabled item highlights it with #FF6435 orange-red glow and white text.
        /// </summary>
        sealed class AppMenuPanel : Control
        {
            sealed class Row { public Rectangle Rect; public string Text, Sub, Icon; public Action Act; public bool Enabled, Active; public int Number; } // Clickable row descriptor
            readonly ToolStripDropDown owner;
            readonly List<Row> rows = new List<Row>();
            readonly Font big = PsuPlanetFonts.CreateFont(9.75f, FontStyle.Bold), small = PsuPlanetFonts.CreateFont(8.25f), head = PsuPlanetFonts.CreateFont(8.75f); // Menu fonts (PSU_DEFont.ttf or OS fallback)
            int hover = -1;
            const int W = 480, LeftW = 240; // Menu total width (480px) and left/right column split (240px)

            /// <summary>Populates the left File commands ("New, Copy, Import, Export, Restore") and right Quick Switch / Mode Switch rows.</summary>
            public AppMenuPanel(ToolStripDropDown owner, MainForm form, ToolStripMenuItem file, ToolStripMenuItem mode)
            {
                this.owner = owner;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                var items = file?.DropDownItems.OfType<ToolStripMenuItem>().ToList() ?? new List<ToolStripMenuItem>();
                ToolStripMenuItem Find(string start) => items.FirstOrDefault(i => i.Text.Replace("&", "").StartsWith(start, StringComparison.OrdinalIgnoreCase));
                int y = 8;
                // Left column: "File" Infinity orb commands - New, Copy, Import, Export, Restore server's original; with custom icons
                foreach (var (it, sub, icon) in new[]
                {
                    (Find("New"), "Start a blank mission", "new"),            // DrawNewIcon (starburst around orb)
                    (Find("Copy"), "Duplicate the current mission", "copy"),  // DrawCopyIcon (1-2-3 stacked blocks pyramid)
                    (Find("Import"), "Open a .psumission file", "import"),    // DrawImportIcon (|<< wall + twin left chevrons)
                    (Find("Export"), "Write a .psumission file", "export"),   // DrawExportIcon (split storage case + clasp orb)
                    (Find("Mission Explorer"), "Find and share missions", "import"), // Mission Explorer Online (Sharing/MainForm.Share.cs, added 2026-12-23)
                    (Find("Restore"), "Put back the server's own", "restore"), // DrawRestoreIcon (golden-amber orbs + coral-rose wings)
                })
                {
                    if (it == null) continue;
                    var item = it;
                    rows.Add(new Row { Rect = new Rectangle(6, y, LeftW - 12, 44), Text = item.Text.Replace("&", ""), Sub = sub, Icon = icon, Act = () => item.PerformClick(), Enabled = item.Enabled && item.Available });
                    y += 46;
                }
                int leftBottom = y, ry = 32;
                // Right column: up to 9 quick-switch missions read from MainForm.missions (planet names styled via PsuPlanetFonts)
                var list = Own.Get<ListBox>(form, "missions");
                if (list != null)
                {
                    for (int i = 0; i < list.Items.Count && i < 9; i++)
                    {
                        int index = i;
                        rows.Add(new Row { Rect = new Rectangle(LeftW + 6, ry, W - LeftW - 12, 26), Text = list.GetItemText(list.Items[i]), Number = i + 1, Active = list.SelectedIndex == i, Enabled = true, Act = () => list.SelectedIndex = index });
                        ry += 28;
                    }
                }
                // Right column footer action: toggle between Mission Editor (GUARDIANS icon) and Lobby Editor (waving person icon)
                bool lobby = Own.Flag(form, "lobbyMode");
                var target = mode != null && mode.DropDownItems.Count >= 2 ? mode.DropDownItems[lobby ? 0 : 1] as ToolStripMenuItem : null;
                if (target != null)
                {
                    ry += 6;
                    rows.Add(new Row { Rect = new Rectangle(LeftW + 6, ry, W - LeftW - 12, 28), Text = lobby ? "Switch to Mission editor" : "Switch to Lobby editor", Icon = lobby ? "mission" : "lobby", Enabled = true, Act = () => target.PerformClick() });
                    ry += 30;
                }
                int h = Math.Max(leftBottom, ry) + 10;
                rows.Add(new Row { Rect = new Rectangle(W - 92, h + 6, 84, 24), Text = "Close Menu", Enabled = true, Act = () => { } }); // Bottom-right dismiss button
                Size = new Size(W, h + 38);
            }

            /// <summary>Returns the row index under point p, or -1 if hovering empty menu chrome.</summary>
            int Hit(Point p) { for (int i = 0; i < rows.Count; i++) if (rows[i].Rect.Contains(p)) return i; return -1; }
            protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

            /// <summary>Closes the File orb popup menu and invokes the clicked row's bound command.</summary>
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int h = Hit(e.Location);
                if (h < 0 || !rows[h].Enabled) return;
                owner.Close(ToolStripDropDownCloseReason.ItemClicked);
                rows[h].Act?.Invoke();
            }

            /// <summary>Paints both columns, divider borders, #FF6435 hover rows, #00C10E active mission highlight, custom icons, and PSU_DEFont/planet text.</summary>
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = ClientRectangle;
                using (var bg = new SolidBrush(Color.FromArgb(30, 31, 37))) g.FillRectangle(bg, r);                                                   // Left column dark slate fill
                using (var right = new SolidBrush(Color.FromArgb(38, 40, 47))) g.FillRectangle(right, LeftW, 0, W - LeftW, r.Height - 36);            // Right column slightly lighter slate fill
                using (var sep = new Pen(Color.FromArgb(60, 62, 72))) { g.DrawLine(sep, LeftW, 0, LeftW, r.Height - 36); g.DrawLine(sep, 0, r.Height - 36, W, r.Height - 36); } // Column & footer dividers
                using (var foot = new LinearGradientBrush(new Rectangle(0, r.Height - 36, W, 36), Color.FromArgb(46, 48, 56), Color.FromArgb(28, 29, 35), LinearGradientMode.Vertical))
                    g.FillRectangle(foot, 0, r.Height - 35, W, 35);                                                                                   // Glossy footer strip
                void DrawLabel(string s, Font f, Rectangle rect, Color col, bool ch = false, bool cv = true)
                {
                    if (PsuPlanetFonts.HasDefaultFont || PsuPlanetFonts.HasActivePlanetWord(s))
                        PsuPlanetFonts.DrawStyledText(g, s, f, rect, col, ch, cv);
                    else
                        TextRenderer.DrawText(g, s, f, rect, col, (ch ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) | (cv ? TextFormatFlags.VerticalCenter : TextFormatFlags.Top) | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                DrawLabel("Missions & Quick Switch", head, new Rectangle(LeftW + 12, 6, W - LeftW - 18, 20), Color.FromArgb(170, 174, 186)); // Right-column header
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    bool hot = i == hover && row.Enabled;
                    bool isClose = row.Text == "Close Menu";
                    if (hot || row.Active || isClose) // Hover (#FF6435), Active mission (#00C10E), or Close Menu glossy pill
                    {
                        using (var p = Round(new RectangleF(row.Rect.X + 0.5f, row.Rect.Y + 0.5f, row.Rect.Width - 1, row.Rect.Height - 1), 3f))
                        {
                            Color c1 = hot ? Color.FromArgb(255, 134, 96) : row.Active ? Color.FromArgb(10, 158, 20) : Color.FromArgb(70, 74, 86);
                            Color c2 = hot ? Color.FromArgb(255, 100, 53) : row.Active ? Color.FromArgb(0, 114, 10) : Color.FromArgb(50, 53, 62);
                            using (var br = new LinearGradientBrush(row.Rect, c1, c2, LinearGradientMode.Vertical)) g.FillPath(br, p);
                            using (var pen = new Pen(hot ? Color.FromArgb(255, 100, 53) : row.Active ? Color.FromArgb(0, 193, 14) : Color.FromArgb(18, 19, 24))) g.DrawPath(pen, p);
                        }
                    }
                    Color text = !row.Enabled ? Color.FromArgb(110, 110, 122) : hot || row.Active ? Color.White : Color.FromArgb(230, 232, 240); // White on hover/active
                    if (isClose) { DrawLabel(row.Text, small, row.Rect, text, true, true); continue; }
                    if (row.Number > 0) // Numbered Quick Switch mission row (1-9)
                    {
                        DrawLabel(row.Number.ToString(), small, new Rectangle(row.Rect.X + 6, row.Rect.Y, 16, row.Rect.Height), hot || row.Active ? text : Color.FromArgb(150, 154, 166));
                        DrawLabel(row.Text, head, new Rectangle(row.Rect.X + 24, row.Rect.Y, row.Rect.Width - 28, row.Rect.Height), text);
                        continue;
                    }
                    if (row.Icon != null) DrawRowIcon(g, row.Icon, new RectangleF(row.Rect.X + 6, row.Rect.Y + (row.Rect.Height - 20) / 2f, 20, 20), text, row.Enabled); // 20x20 custom row icon
                    if (row.Sub != null) // Two-line left File command (bold title + subtitle description)
                    {
                        DrawLabel(row.Text, big, new Rectangle(row.Rect.X + 34, row.Rect.Y + 4, row.Rect.Width - 38, 19), text, false, false);
                        DrawLabel(row.Sub, small, new Rectangle(row.Rect.X + 34, row.Rect.Y + 23, row.Rect.Width - 38, 17), hot ? Color.FromArgb(255, 242, 236) : Color.FromArgb(150, 154, 166), false, false);
                    }
                    else // Single-line mode switch row ("Switch to Mission / Lobby editor")
                    {
                        DrawLabel(row.Text, head, new Rectangle(row.Rect.X + 32, row.Rect.Y, row.Rect.Width - 34, row.Rect.Height), text);
                    }
                }
                using (var border = new Pen(Color.FromArgb(12, 12, 16))) g.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1); // Crisp 1px outer popup frame
            }

            /// <summary>Dispatches each File Infinity orb menu row icon ("new", "copy", "import", "export", "restore", "lobby", "mission") to its vector drawer.</summary>
            static void DrawRowIcon(Graphics g, string icon, RectangleF r, Color c, bool enabled)
            {
                switch (icon)
                {
                    case "new": DrawNewIcon(g, r, c); break;                               // Starburst + center orb
                    case "copy": DrawCopyIcon(g, r, c); break;                             // 1-2-3 stacked blocks pyramid
                    case "import": DrawImportIcon(g, r, c); break;                         // Left stop wall + twin left chevrons
                    case "export": DrawExportIcon(g, r, c); break;                         // Split storage case + floating center clasp orb
                    case "restore": DrawRestoreIcon(g, r, enabled ? 255 : 110); break;     // Golden-amber orbs + coral-rose wings
                    case "lobby": DrawLobbyIcon(g, r, c); break;                           // Lobby Geasture
                    case "mission": DrawMissionIcon(g, r, c); break;                       // GUARDIANS emblem
                }
            }
        }
    }
}
