"""Writes sheets/launcher_settings.json, the Game Launcher's settings (one row = one setting). Run once; edit the sheet afterwards."""
import json, os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC_X = "the emulator's own settings file xenia-canary-netplay.config.toml in the game folder (its comment for this key)"
SRC_C = ("xconfig.settings, the emulated console's settings (xenia src/xenia/kernel/xconfig.h: user block at 0x8E6; video_flags +0x30 Widescreen 0x10000, "
         "av_pack_hdmi_sz +0x15C, av_pack_component_sz +0x160; xboxkrnl_video.cc VdQueryVideoMode reads them)")


def opt(i, note):
    return ("game option byte %d of the 24 the game keeps per character (FUN_8225f320()+0x5200; 8239BCA8 reads id -> byte, 8239B778 applies it): %s" % (i, note))


TEN = [['1 (off)', '9'], ['2', '8'], ['3', '7'], ['4', '6'], ['5', '5'], ['6', '4'], ['7', '3'], ['8', '2'], ['9', '1'], ['10 (loudest)', '0']]
rows = [
    dict(id='output-resolution', tab='Display', label='Game resolution', kind='choice', target='xconfig', key='av_pack_hdmi_sz,av_pack_component_sz',
         values=[['480p (640 x 480)', '0x028001E0,0x028001E0'], ['720p (1280 x 720)', '0x050002D0,0x050002D0'], ['1080p (1920 x 1080)', '0x07800438,0x07800438']],
         purpose='The resolution the console tells the game it outputs at', source=SRC_C),
    dict(id='aspect-ratio', tab='Display', label='Aspect ratio', kind='choice', target='xconfig', key='video_flags_widescreen',
         values=[['16:9 widescreen', '1'], ['4:3 standard', '0']],
         purpose='The console widescreen setting; at 720p and 1080p the game always gets 16:9, so 4:3 needs 480p', source=SRC_C),
    dict(id='window-fit', tab='Display', label='Picture in the window', kind='choice', target='xenia', key='present_letterbox',
         values=[['Keep its shape (black bars)', 'true'], ['Stretch to fill the window', 'false']], purpose='How the picture fills a window of another shape', source=SRC_X),
    dict(id='fullscreen', tab='Display', label='Start in fullscreen', kind='choice', target='xenia', key='fullscreen',
         values=[['No', 'false'], ['Yes', 'true']], purpose='Fullscreen at start', source=SRC_X),
    dict(id='vsync', tab='Display', label='VSync', kind='choice', target='xenia', key='vsync',
         values=[['Off', 'false'], ['On', 'true']], purpose='Wait for the screen refresh (less tearing)', source=SRC_X),
    dict(id='render-scale', tab='Graphics', label='Render resolution', kind='choice', target='xenia', key='draw_resolution_scale_x,draw_resolution_scale_y',
         values=[["1x (the game's own)", '1,1'], ['2x (sharper, smoother edges)', '2,2'], ['3x (sharpest, needs a strong graphics card)', '3,3']],
         purpose='Draws the game at a multiple of its resolution and shrinks it to the window', source=SRC_X),
    dict(id='anti-aliasing', tab='Graphics', label='Anti-aliasing', kind='choice', target='xenia', key='postprocess_antialiasing',
         values=[['Off', '""'], ['FXAA', '"fxaa"'], ['FXAA extreme', '"fxaa_extreme"']], purpose='Smooths jagged edges on the finished picture', source=SRC_X),
    dict(id='texture-filtering', tab='Graphics', label='Texture filtering', kind='choice', target='xenia', key='anisotropic_override',
         values=[['Off', '0'], ['1x', '1'], ['2x', '2'], ['4x', '3'], ['8x', '4'], ['16x (sharpest)', '5']], purpose='Keeps ground and wall textures sharp at a slant', source=SRC_X),
    dict(id='texture-memory', tab='Graphics', label='Texture memory', kind='choice', target='xenia', key='texture_cache_memory_limit_soft,texture_cache_memory_limit_hard',
         values=[['Normal (384 / 768 MB)', '384,768'], ['High (768 / 1536 MB)', '768,1536'], ['Very high (1536 / 3072 MB)', '1536,3072']],
         purpose='How many textures stay loaded, so places reload less', source=SRC_X),
    dict(id='sharpening', tab='Graphics', label='Upscaling and sharpening', kind='choice', target='xenia', key='postprocess_scaling_and_sharpening',
         values=[['Plain', '""'], ['AMD CAS (sharpen)', '"cas"'], ['AMD FSR (upscale and sharpen)', '"fsr"']], purpose='How the picture is enlarged to the window', source=SRC_X),
    dict(id='music-volume', tab='Sound', label='Music volume', kind='slider', target='game_option', key='2', values=TEN,
         purpose="The game's Options > Music volume (10 steps)", source=opt(2, 'id 0x19, volume table 82029F28: 0 loudest, 9 silent')),
    dict(id='effects-volume', tab='Sound', label='Sound effect volume', kind='slider', target='game_option', key='3', values=TEN,
         purpose="The game's Options > Sound effect volume (10 steps)", source=opt(3, 'id 0x1A, same table, its other columns')),
    dict(id='mute', tab='Sound', label='All sound', kind='choice', target='xenia', key='mute',
         values=[['On', 'false'], ['Muted', 'true']], purpose='Mutes the emulator', source=SRC_X),
    dict(id='vibration', tab='System', label='Vibration', kind='choice', target='game_option', key='4',
         values=[['On', '0'], ['Off', '1']], purpose="The game's Options > Vibration", source=opt(4, 'id 0x1B: 0 -> 8234E810(1) rumble on, 1 -> off')),
    dict(id='radar-turn', tab='System', label='Radar map display', kind='choice', target='game_option', key='5',
         values=[['Based on direction', '0'], ['Based on camera', '1']], purpose="The game's Options > Radar map display (which way the radar turns)",
         source=opt(5, "id 0x1C: TRadarMap (828F9F88) +0x98; 822B1C28 sets +0x94 bit 2 when it is 0; labels 'Based on direction|Based on camera' in WindowText_AE")),
    dict(id='map-size', tab='System', label='Radar map size', kind='choice', target='game_code', key='radar',
         values=[['Small (the game\'s normal radar)', '0x822B1EBC=0x39600000;0x8227FE94=0x38600000'],
                 ['Big (the large radar from the game\'s menus)', '0x822B1EBC=0x39600001;0x8227FE94=0x38600001']],
         purpose="The radar's size in the field. The beta has two sizes: small and the big one its menus show",
         source=("radar size mode 828F9F8C: 0 small (TRadarMapCompass, +0x8C), 1 big (TRadarMapCompassLarge, +0x90); 822B1AC8 sets it. The TRadarMap ctor "
                 "822B1DD8 stores 0 (li r11,0 at 822B1EBC) and 8227FE48 puts it back to 0 when a menu closes (li r3,0 at 8227FE94); 822E1E18 sets 1 for menus")),
    dict(id='lod', tab='Graphics', label='Level of detail (LOD)', kind='choice', target='game_code', key='lod',
         values=[['High (the game\'s own: everyone in full detail)', '0x82718254=0x00000040;0x82718258=0x00000010'],
                 ['Medium (6 players in full detail, 6 simplified)', '0x82718254=0x00000006;0x82718258=0x00000006'],
                 ['Low (3 in full detail, 3 simplified, the rest simplest)', '0x82718254=0x00000003;0x82718258=0x00000003'],
                 ['Lowest (1 in full detail, the rest simplest)', '0x82718254=0x00000001;0x82718258=0x00000000']],
         purpose='How many players the game draws with their full model; the rest use its lower-detail models (lighter on the graphics card)',
         source=("TPlayerLODCtrl (ctor 821F24B0, update 821F2658 -> 821F2258): three lists of players, full / simplified / simplest; a list over its limit "
                 "moves the rest down. Limits 82718254 (full, 0x40) and 82718258 (simplified, 0x10) in .data")),
    dict(id='brightness', tab='System', label='Brightness', kind='slider', target='game_option', key='18',
         values=[['1 (dark)', '4'], ['2', '3'], ['3', '2'], ['4', '1'], ['5 (bright)', '0']],
         purpose="The game's Options > Brightness (5 steps)", source=opt(18, 'id 0x8E: gamma table 8203AB00 rows 0-4 {35,.985} {20,.985} {5,.99} {0,1} {-15,1}')),
    dict(id='text-speed', tab='System', label='Text display speed', kind='choice', target='game_option', key='19',
         values=[['Instant', '0'], ['Fast', '1'], ['Normal', '2'], ['Slow', '3']],
         purpose="The game's Options > Text display speed", source=opt(19, 'id 0xB: the message window (828F96CC +0x48 +0x8C) 82283F28; labels in the menu text order')),
    dict(id='cut-ins', tab='System', label='Cut-in display', kind='choice', target='game_option', key='6',
         values=[['Display on', '0'], ['Display off', '1']], purpose="The game's Options > Cut-in display", source=opt(6, 'id 0x1D')),
    dict(id='camera-left-right', tab='System', label='Camera left / right', kind='choice', target='game_option', key='9',
         values=[['Default', '0'], ['Reverse', '1']], purpose="The game's Options > Camera controls > Rotate", source=opt(9, 'id 9: camera (828F781C) +0xE0')),
    dict(id='camera-up-down', tab='System', label='Camera up / down', kind='choice', target='game_option', key='10',
         values=[['Default', '0'], ['Reverse', '1']], purpose="The game's Options > Camera controls > Raise/lower", source=opt(10, 'id 0x24: camera (828F781C) +0xE1')),
]
BUTTONS = [('a', 'A'), ('b', 'B'), ('x', 'X'), ('y', 'Y'), ('lb', 'Left bumper (LB)'), ('rb', 'Right bumper (RB)'), ('lt', 'Left trigger (LT)'),
           ('rt', 'Right trigger (RT)'), ('back', 'Back'), ('start', 'Start'), ('ls', 'Left stick click'), ('rs', 'Right stick click'),
           ('up', 'D-pad up'), ('down', 'D-pad down'), ('left', 'D-pad left'), ('right', 'D-pad right')]
for k, name in BUTTONS:
    rows.append(dict(id='button-' + k, tab='Controller', label=name, kind='button', target='remap', key=k,
                     values=[['(blank)', 'none']] + [[n, b] for b, n in BUTTONS], purpose='What pressing %s does in the game' % name,
                     source=("the launcher's xinput1_4.dll beside the emulator (gamelauncher/xinput_remap.c) rewrites each XInput read from "
                             "%LOCALAPPDATA%\\PSUPrivateServer\\controller.ini; the emulator loads xinput1_4.dll from its own folder first "
                             "(xenia src/xenia/hid/xinput/xinput_input_driver.cc LoadLibraryW) once hid = \"xinput\"")))
sheet = dict(
    sheet='launcher_settings',
    about=("Game Launcher.exe's settings (creator 2026-11-12: a launcher in the game folder with a gear for display, graphics, sound, system and controller "
           "settings; client only, never the server). One row = one setting, generated into gamelauncher/Generated/LauncherSettings.g.cs. kind: choice (a list), "
           "slider, button (a controller remap box). target: xenia = a key in xenia-canary-netplay.config.toml (comma separated keys take the matching comma "
           "separated values), xconfig = xconfig.settings (the console's own settings), game_option = one of the game's 24 option bytes, set as each character "
           "loads by the launcher's own patch '534507E9 - Game Launcher.patch.toml' (822171D4's copy into +0x5200 goes through a few stores at 82700230, the "
           "spare space after .text), game_code = fixed words written into the game's code or data by that same patch (value 'addr=word;addr=word'), remap = controller.ini for the launcher's xinput1_4.dll. Every row starts at 'As it is now' (the launcher leaves that "
           "setting alone). values: [label, value]."),
    columns=['id', 'tab', 'label', 'kind', 'target', 'key', 'values', 'purpose', 'source'], rows=rows)
json.dump(sheet, open(os.path.join(ROOT, 'sheets', 'launcher_settings.json'), 'w', encoding='utf-8'), indent=2, ensure_ascii=False)
print(len(rows), 'rows')
