Texture Dumper output.

Open "Texture Dumper.exe" in the folder above, tick what to dump (Fonts) and press "Dump checked".
Each set goes into its own folder here:

  fonts\font_atlas.png          every glyph of the game's text font on one sheet, white on transparent
  fonts\font_atlas_preview.png  the same sheet on black, easy to look at
  fonts\fonts.csv               one line per glyph: index, Shift-JIS code, Unicode, character, width, place on the sheet
  fonts\glyphs\                 one 16 x 16 picture per glyph, named <index>_U+<Unicode>.png

The pictures come from your own game files (DATA\de_font.nbl).
