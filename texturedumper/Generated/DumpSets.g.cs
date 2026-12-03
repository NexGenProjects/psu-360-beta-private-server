// Generated from sheets/texture_dump.json by tools/gen.py. Do not edit.
namespace TextureDumper.Generated
{
    public sealed class DumpSet { public string Id, Label, Kind, Archive, Glyphs, Widths, Map, Folder, Purpose; public int Cell, Bits, PerRow; }
    public static class DumpSets
    {
        public static readonly DumpSet[] Rows =
        {
            new DumpSet { Id = "fonts", Label = "Fonts", Kind = "font", Archive = "de_font.nbl", Glyphs = "segafon.bin", Widths = "sega.bin", Map = "sjis2uni.bin", Folder = "fonts", Purpose = "The game's text font: 8304 glyphs of 16 x 16 pixels in 4 shades (2 bits a pixel, 64 bytes a glyph), each with its width, as one sheet (font_atlas.png, white on transparent, and font_atlas_preview.png on black), one picture a glyph (glyphs/<index>_U+<code>.png) and a table of every glyph (fonts.csv: index, Shift-JIS code, Unicode, character, width, place on the sheet).", Cell = 16, Bits = 2, PerRow = 64 },
        };
    }
}
