"""Generate the server's C# tables from the design sheets (sheets/*.json).

One sheet row -> one generated piece of code:
  packets.json     -> a builder (S2C) or reader (C2S) class per row   -> server/Generated/Packets.g.cs
  systems.json     -> a port constant per network component           -> server/Generated/Systems.g.cs
  game_patch.json  -> one Xenia patch entry per row                   -> server/Generated/GamePatch.g.cs
  bullets.json     -> one kind of gun per row (tools/bullets.py)        -> server/Generated/Zones.g.cs
  photon_arts.json -> one art per row (tools/photon_arts.py)            -> server/Generated/Zones.g.cs
  run_speed.json   -> the run's code and hook (tools/run_patch.py)      -> two more Xenia patch entries
  type_window.json -> the type change window from a talk (tools/type_patch.py) -> three more Xenia patch entries, Counters.TypeWindow*
  bag_palette.json -> mag take-outs and shop buys stay off the palette (tools/bag_patch.py) -> three more Xenia patch entries
  launcher_update.json -> the Game Launcher's updates (signed list)    -> server/Generated/Systems.g.cs (Lu*)
  mag_auto.json    -> the PSP's R-Mag (tools/mag_patch.py)              -> five more Xenia patch entries
  roll.json        -> the player's roll (tools/roll_patch.py)           -> nine more Xenia patch entries, dlcimporter/Generated/RollPatch.g.cs (the PSPI roll's own patch)
  speed_meter.json -> the run speed box's settings (Game Launcher)     -> server/Generated/Systems.g.cs (Sm*)
  content_share.json -> the files a host shares with joiners           -> server/Generated/Systems.g.cs (Content*)
  xenia_launch.json-> one emulator flag per row                        -> server/Generated/XeniaLaunch.g.cs
  xenia_api.json   -> one HTTP route per row                           -> server/Generated/XeniaApi.g.cs
  zones.json       -> one lobby map per row                            -> server/Generated/Zones.g.cs
  music_tracks.json -> one track of the game's music table per row (tools/music_tracks.py) -> server/Generated/Zones.g.cs
  exits.json       -> one walk-in exit per row                         -> server/Generated/Zones.g.cs
  doors.json       -> one door the game walks through per row          -> server/Generated/Zones.g.cs
  enemies.json     -> one enemy per row                                -> server/Generated/Zones.g.cs
  enemy_parts.json -> the weapon parts each kind starts with              -> server/Generated/Zones.g.cs
  enemy_forms.json -> the forms, skins and elements of each enemy row    -> server/Generated/Zones.g.cs
  enemy_attacks.json -> every attack of every creature type             -> server/Generated/Zones.g.cs
  ailments.json    -> burning, freezing and the rest                    -> server/Generated/Zones.g.cs
  player_ailments.json -> what players' weapons, bullets, technics and traps give -> server/Generated/Zones.g.cs
  player_reactions.json -> what players' shots, technics and traps do to the creature they hurt -> server/Generated/Zones.g.cs
  spawn_fields.json -> whether an enemy entry's element and level count   -> server/Generated/Zones.g.cs
  enemy_levels.json -> one level per row (an enemy's stats before its rates) -> server/Generated/Zones.g.cs
  damage_rules.json-> one number per row                               -> server/Generated/Zones.g.cs
  consumables.json -> one healing item per row                         -> server/Generated/Zones.g.cs
  stack_limits.json -> how many of an item one bag slot holds             -> server/Generated/Zones.g.cs
  grind_rates.json -> one grinder strength (+1 to +5) per row: its chance by grind -> server/Generated/Zones.g.cs
  art_caps.json    -> the highest art level each class uses (beta and AOTI rules) -> server/Generated/Zones.g.cs
  class_picks.json -> one class a new character can pick per row          -> server/Generated/Zones.g.cs
  levels.json      -> one level of one race and sex per row; level_rules picks AOTI's or the beta's levels, class levels and levels-aoti-* patch rows -> server/Generated/Zones.g.cs
  spawns.json      -> one enemy spawn point per row                    -> server/Generated/Zones.g.cs
  boxes.json       -> one breakable box per row                        -> server/Generated/Zones.g.cs
  map_doors.json   -> one door in a mission map per row                -> server/Generated/Zones.g.cs
  block_doors.json -> one door between two blocks per row              -> server/Generated/Zones.g.cs
  keys.json        -> one key in a mission map per row                 -> server/Generated/Zones.g.cs
  teleporters.json -> one warp pad inside a block per row              -> server/Generated/Zones.g.cs
  lifts.json -> one floor of the Colony's lift per row (its button and arrival) -> server/Generated/Zones.g.cs
  bosses.json      -> one boss gate (TBossGate) per row, and its fight -> server/Generated/Zones.g.cs
  boss_moves.json, boss_motions.json, dragon_forms.json -> each boss's think table -> server/Generated/Zones.g.cs
  robot_moves.json, robot_forms.json -> robot-style bosses' tables (Adahna Degahna, Magas Maggahna) -> server/Generated/Zones.g.cs
  gyaos_moves.json, gyaos_forms.json -> Gyaos-style bosses' think tables (Onmagoug, Dimmagolus) -> server/Generated/Zones.g.cs
  transporters.json -> party teleporters (TObjBossTransporter)                -> server/Generated/Zones.g.cs
  dressing_room.json, clothes_suits.json -> dressing rooms (TObjColliDressRoom) and clothes slots -> server/Generated/Zones.g.cs
  starter_gear.json-> one item in a new bag per row                    -> server/Generated/Zones.g.cs
  class_stats.json -> one race, sex and class per row                  -> server/Generated/Zones.g.cs
  enemy_drops.json, box_drops.json -> one drop per row                 -> server/Generated/Zones.g.cs
  mission_rewards.json, rank_times.json, mission_score.json -> one reward, one rank, one score line per row -> server/Generated/Zones.g.cs
  class_levels.json  -> one class level of one class per row            -> server/Generated/Zones.g.cs
  item_details.json-> one item code per row (tools/item_details.py)     -> server/Generated/Zones.g.cs
  weapon_ranks.json-> one class per row; class_rules picks beta or AOTI ranks -> server/Generated/Zones.g.cs
  map_objects.json -> one kind of map object (obj_param row range) per row -> server/Generated/Zones.g.cs
  photon_chargers.json -> what a photon charger takes for PP -> server/Generated/RoomFile.g.cs (ChargerRules, added 2026-12-24)
  story_partners.json -> a story mission's own computer partners -> server/Generated/RoomFile.g.cs (StoryPartners, added 2026-12-23)
  season_enemies.json -> the season number and the enemy rows it swaps -> server/Generated/Zones.g.cs (Season*)
  lobby_decorations.json -> the 16 lobby decorations, the host's picks, the date calendar -> server/Generated/Zones.g.cs (Decoration*)
  infinity_ranks.json -> Clad 6's (Infinity) missions as the PSP rates them -> server/Generated/InfinityRanks.g.cs
  infinity_discs.json -> Mission Discs and Clad 6's Code counter -> server/Generated/InfinityDiscs.g.cs
  new_class.json   -> Braver, Clad 6's own type (job 15)                  -> server/Generated/NewClass.g.cs
  unused_weapons.json -> what creatures drop of the weapons Sega left unused -> server/Generated/UnusedWeapons.g.cs (their other rows: tools/unused_weapons.py sheets)
  counters.json    -> one mission counter per row                      -> server/Generated/Counters.g.cs
  talk_npcs.json, talk_menus.json -> one NPC you talk to, one choice window per row -> server/Generated/Counters.g.cs
  shops.json       -> one shop clerk and counter per row               -> server/Generated/Shops.g.cs
  shop_items.json  -> one item on one shop counter per row             -> server/Generated/Shops.g.cs
  npc_models.json  -> one NPC model a clerk can wear per row (tools/npc_models.py) -> server/Generated/Shops.g.cs
  launcher_settings.json -> one Game Launcher setting per row          -> gamelauncher/Generated/LauncherSettings.g.cs
  sim_players.json -> one part of the launcher's simulated players per row -> gamelauncher/Generated/SimPlan.g.cs
  texture_dump.json -> one set of textures the Texture Dumper can dump per row -> texturedumper/Generated/DumpSets.g.cs
  memory_profiler.json -> the Memory Profiler's addresses and offsets        -> memoryprofiler/Generated/Profiler.g.cs
  missions.json    -> one rank of a mission per row                    -> server/Generated/Counters.g.cs
  player_stats.json-> one stat field per row                           -> server/Generated/PlayerStats.g.cs
  room_data.json   -> one field of the room the game gets per row      -> server/Generated/RoomFile.g.cs
  mag_storage.json -> one Your Room action (130D kind) per row        -> server/Generated/RoomFile.g.cs (MagActs)
  mag_feeds.json   -> what feeding the mag one item gives, per row     -> server/Generated/RoomFile.g.cs (MagActs.Feeds)
  mag_evolution.json -> one mag evolution (form, from, level, lead) per row -> server/Generated/RoomFile.g.cs (MagActs.Evolutions)
  mag_talk.json    -> one topic the mag explains when you pick Talk     -> server/Generated/RoomFile.g.cs (MagTalk)
  vision_phone.json -> one of the Vision phone's news, its Help windows  -> server/Generated/RoomFile.g.cs (VisionPhoneSheet, added 2026-12-24)
usage: python -I tools/gen.py   (run from the project root; run tools/preflight.py first)
"""
import hashlib, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import run_patch
import coin_patch
import slot_patch
import counter_patch
import counter_text_patch
import type_patch
import bag_patch
import jukebox_patch
import level_patch
import mag_patch
import roll_patch

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SHEETS = os.path.join(ROOT, 'sheets')
OUT = os.path.join(ROOT, 'server', 'Generated')
ROOM_DATA_END = 0x980       # 1327 ends with the 0x74 bytes at +0x90C
ROOM_STORAGE_END = 0x1E78   # 130A with no stored items ends at the item list +0x1E78


def load(name):
    with open(os.path.join(SHEETS, name), encoding='utf-8') as f:
        d = json.load(f)
    if name in ('item_catalog.json', 'item_values.json', 'item_details.json'): mission_disc(name, d['rows'])
    return d


def mission_disc(name, rows):
    """The Mission Disc is an item of the server's only while infinity_discs.json is on: the game's files have it only then (tools/disc_item.py; added 2026-12-25)."""
    d = load('infinity_discs.json')
    if not d['on'] or any(r['item'].lower() == d['item'] for r in rows): return
    row = {'id': 'item-' + d['item'], 'item': d['item'], 'source': 'infinity_discs.json'}
    if name != 'item_details.json': row.update(price=d['price'], sell=d['price'] // 2)
    if name == 'item_catalog.json': row.update(name=d['item_name'], folder='Consumables - Mission Discs')
    if name == 'item_details.json': row.update(detail='00' * 24, tail='01' + '00' * 19, equip='00' * 16, pp_seconds=0, grind_pp='00' * 10, grind_atp='00' * 10)      # one a slot
    rows.append(row)


def cs_str(s):
    return '"' + s.replace('\\', '\\\\').replace('"', '\\"').replace('\n', '\\n').replace('\r', '\\r') + '"'


def pascal(s):
    return ''.join(p[:1].upper() + p[1:] for p in s.replace('_', '-').split('-'))


HEADER = '// <auto-generated> from sheets/{0} by tools/gen.py. Edit the sheet, not this file. </auto-generated>\n'

CS_TYPES = {'u8': 'byte', 'u16': 'ushort', 'u32': 'uint', 'u16be': 'ushort', 'u32be': 'uint', 'f32': 'float',
            'bytes': 'byte[]', 'ascii': 'string', 'utf16': 'string'}
WRITE = {'u8': 'W.U8', 'u16': 'W.U16', 'u32': 'W.U32', 'u16be': 'W.U16Be', 'u32be': 'W.U32Be', 'f32': 'W.F32'}
READ = {'u8': 'R.U8', 'u16': 'R.U16', 'u32': 'R.U32', 'u16be': 'R.U16Be', 'u32be': 'R.U32Be', 'f32': 'R.F32'}


def gen_packets():
    sheet = load('packets.json')
    out = [HEADER.format('packets.json'), 'namespace PsuServer.Generated', '{',
           '    using PsuServer.Net;', '']
    for row in sheet['rows']:
        cls = row['name']
        cat, sub = int(row['cmd'][:2], 16), int(row['cmd'][2:], 16)
        out.append('    /// <summary>{0} ({1} {2}, {3}). Client handler {4}. {5}</summary>'.format(
            row['id'], row['cmd'], row['dir'], row['verified'], row['client_handler'],
            row['notes'].replace('<', '').replace('>', '')))
        out.append('    public static class ' + cls)
        out.append('    {')
        out.append('        public const byte Category = 0x%02X, Sub = 0x%02X, Channel = %d;' % (cat, sub, row['channel']))
        out.append('        public const int Size = %d;' % row['size'])
        if 'hold_ms' in row:
            out.append('        public const int HoldMs = %d;     // sent this long after the rest of its load' % row['hold_ms'])
        if 'block_hold_ms' in row:
            out.append('        public const int BlockHoldMs = %d;     // a mission block after the first (block to block)' % row['block_hold_ms'])
        if 'arrive_gap_ms' in row:
            out.append('        public const int ArriveGapMs = %d;     // a player arriving in a mission block waits this long after the last arrival there' % int(row['arrive_gap_ms']))
        if 'blocks_at_start' in row:
            out.append('        public const bool BlocksAtStart = %s;     // every block of a mission is built when its leader starts it at the counter' % ('true' if int(row['blocks_at_start']) else 'false'))
        if row['dir'] == 'S2C':
            args = [f for f in row['fields'] if f['value'] == 'arg']
            params = ', '.join(['%s %s' % (CS_TYPES[f['type']], f['name'][:1].lower() + f['name'][1:]) for f in args] +
                               (['byte[] tail'] if row.get('tail') else []))
            out.append('        public static byte[] Build(%s)' % params)
            out.append('        {')
            out.append('            var p = W.New(%s, Category, Sub, Channel);' % ('(Size + tail.Length + 3) & ~3' if row.get('tail') else 'Size'))
            sizes = [f for f in row['fields'] if 'len' in f]
            for f in row['fields']:
                v = (f['name'][:1].lower() + f['name'][1:]) if f['value'] == 'arg' else f['value']
                t = f['type']
                if t in WRITE:
                    cast = '(%s)(%s)' % (CS_TYPES[t], v)
                    if t == 'f32':
                        cast = '(float)(%s)' % v
                    out.append('            %s(p, 0x%X, %s);' % (WRITE[t], f['off'], cast))
                elif t == 'bytes':
                    out.append('            W.Bytes(p, 0x%X, %s, %d);' % (f['off'], v, f['len']))
                elif t == 'ascii':
                    out.append('            W.Ascii(p, 0x%X, %s, %d);' % (f['off'], v, f['len']))
                elif t == 'utf16':
                    out.append('            W.Utf16(p, 0x%X, %s, %d);' % (f['off'], v, f['len']))
            if row.get('tail'):
                out.append('            W.Bytes(p, Size, tail, tail.Length);')
            out.append('            return p;')
            out.append('        }')
            for f in sizes:
                out.append('        public const int %sSize = %d;' % (f['name'], f['len']))
        else:
            for f in row['fields']:
                if 'len' in f:
                    out.append('        public const int %sSize = %d;' % (f['name'], f['len']))
                out.append('        public static %s %s(byte[] p) { return %s; }' % (
                    CS_TYPES[f['type']], f['name'],
                    ('%s(p, 0x%X)' % (READ[f['type']], f['off'])) if f['type'] in READ else
                    ('R.Bytes(p, 0x%X, %d)' % (f['off'], f['len'])) if f['type'] == 'bytes' else
                    ('R.Ascii(p, 0x%X, %d)' % (f['off'], f['len'])) if f['type'] == 'ascii' else
                    ('R.Utf16(p, 0x%X, %d)' % (f['off'], f['len']))))
        out.append('    }')
        out.append('')
    out.append('}')
    return '\n'.join(out) + '\n'


def gen_systems():
    sheet = load('systems.json')
    out = [HEADER.format('systems.json'), 'namespace PsuServer.Generated', '{',
           '    public static class Systems', '    {']
    for r in sheet['rows']:
        if r['port']:
            out.append('        /// <summary>%s</summary>' % r['purpose'])
            out.append('        public const int %sPort = %d;' % (pascal(r['id']), r['port']))
    sim = {r['id']: r['value'] for r in load('sim_players.json')['rows'] if r['kind'] == 'setting'}
    out += ['        /// <summary>sheets/sim_players.json: the launcher\'s simulated players log in as this and 3 hex digits; the server counts them apart from real players.</summary>',
            '        public const string SimXuidPrefix = %s;' % cs_str(sim['xuid']),
            '        public const int MostSims = %d, SimsPerCopy = %d;' % (int(sim['most-players']), int(sim['per-copy']))]
    rules = {r['id']: r['value'] for r in load('save_rules.json')['rows']}
    out += ['        /// <summary>sheets/save_rules.json: background saves, the periodic check, and the signed copies on players\' PCs.</summary>',
            '        public const int SaveWriteSeconds = %d, SaveCheckMinutes = %d, CopyEverySeconds = %d, StopWaitSeconds = %d;' % (
                int(rules['write-every']), int(rules['check-every']), int(rules['copy-every']), int(rules['stop-wait'])),
            '        public const string SaveKeyFile = %s, CopyFolder = %s, DeletedFolder = %s;' % (cs_str(rules['key-file']), cs_str(rules['copy-folder']), cs_str(rules['deleted-folder'])),
            '        public const int DeletedMarginSeconds = %d;' % int(rules['deleted-margin'])]
    net = {r['id']: r['value'] for r in load('net_rules.json')['rows']}
    out += ['        /// <summary>sheets/net_rules.json: outgoing queues, write timeout, ready threads, MongoDB read memory, the log\'s writing.</summary>',
            '        public const int SendQueueBytes = %d * 1024 * 1024, SendTimeoutMs = %d * 1000, PoolThreads = %d, DbRememberSeconds = %d;' % (
                int(net['send-queue-limit']), int(net['send-timeout']), int(net['pool-threads']), int(net['db-remember'])),
            '        public const int LogFlushMs = %d;' % int(net['log-flush']),
            '        public static readonly string[] LogBrief = { %s };' % ', '.join(cs_str(x.strip().upper()) for x in net['log-brief'].split(','))]
    pw = {r['id']: r['value'] for r in load('palette_watch.json')['rows']}
    num = lambda v: int(v, 16) if isinstance(v, str) else int(v)
    out += ['        /// <summary>sheets/palette_watch.json: the Game Launcher\'s palette recorder (read only) and the server\'s palette logs.</summary>',
            '        public const int PwReadMs = %d, PwSendSeconds = %d, PwMostKb = %d;' % (num(pw['read-every']), num(pw['send-every']), num(pw['most-kb'])),
            '        public const uint PwLocalPlayer = 0x%X, PwBagHolder = 0x%X;' % (num(pw['local-player']), num(pw['bag-holder'])),
            '        public const int PwContainer = 0x%X, PwListCount = 0x%X, PwItemState = 0x%X, PwItemSlot = 0x%X, PwItemRows = 0x%X, PwBagImage = 0x%X, PwBagPaletteItems = 0x%X;' % tuple(
                num(pw[k]) for k in ('container', 'list-count', 'item-state', 'item-slot', 'item-rows', 'bag-image', 'bag-palette-items')),
            '        public const int PwBagCheckSeconds = %d, PwBagConfirmSeconds = %d;' % (num(pw['bag-check-every']), num(pw['bag-confirm'])),
            '        public static readonly string[] PwStarterHealers = { %s };' % ', '.join(cs_str(x.strip()) for x in pw['starter-healers'].split(',')),
            '        public const bool PwServerFills = %s, PwServerHolds = %s;      // the server puts things on the palette / in hand (creator 2026-11-27: only players do)' % ('true' if pw['server-fills'] else 'false', 'true' if pw['server-holds'] else 'false'),
            '        public const bool PwStarterPalette = %s;      // a character whose palette was never set gets one, once (palette_watch.json starter-palette)' % ('true' if pw['starter-palette'] else 'false')]
    bp = {r['id']: r['value'] for r in load('bag_palette.json')['rows']}
    out += ['        /// <summary>sheets/bag_palette.json fixed_ rows: the goggles every character holds, always on one row of the item palette (added 2026-12-23).</summary>',
            '        public static readonly bool FixedOn = %s;' % ('true' if bp['fixed_on'] else 'false'),
            '        public const uint FixedItem = 0x%08X;' % int(bp['fixed_item'], 16),
            '        public const int FixedRow = %d;' % bp['fixed_row'],
            '        public const string FixedName = %s;' % cs_str(bp['fixed_name'])]
    sm = {r['id']: r['value'] for r in load('speed_meter.json')['rows']}
    hexnum = lambda v: int(v, 16) if isinstance(v, str) else int(v)
    out += ['        /// <summary>sheets/speed_meter.json: the run speed box (the Game Launcher reads its own game position).</summary>',
            '        public const bool SmEnabled = %s;' % ('true' if sm['enabled'] else 'false'),
            '        public const uint SmPlayer = 0x%X;' % hexnum(sm['player_address']),
            '        public const int SmPositionAt = 0x%X, SmReadMs = %d, SmSmoothSamples = %d, SmLeftPx = %d, SmBottomPx = %d;' % (hexnum(sm['position_offset']), sm['read_ms'], sm['smooth_samples'], sm['left_px'], sm['bottom_px']),
            '        public const double SmUnitsPerMeter = %s, SmMaxMps = %s, SmFontSize = %s, SmOpacity = %s;' % (repr(float(sm['units_per_meter'])), repr(float(sm['max_mps'])), repr(float(sm['font_size'])), repr(float(sm['opacity']))),
            '        public const string SmBackColor = %s, SmTextColor = %s, SmTextFormat = %s;' % (cs_str(sm['back_color']), cs_str(sm['text_color']), cs_str(sm['text_format']))]
    lu = {r['id']: r['value'] for r in load('launcher_update.json')['rows']}
    out += ['        /// <summary>sheets/launcher_update.json: the Game Launcher updates from the update server (a signed list of files).</summary>',
            '        public const bool LuEnabled = %s;' % ('true' if lu['enabled'] else 'false'),
            '        public const string LuBaseUrl = %s, LuManifest = %s, LuSignature = %s, LuOldSuffix = %s;' % (cs_str(lu['base_url']), cs_str(lu['manifest']), cs_str(lu['signature']), cs_str(lu['old_suffix'])),
            '        public const int LuTimeoutSeconds = %d;' % lu['timeout_seconds'],
            '        public const string LuKeyN = %s, LuKeyE = %s;' % (cs_str(lu['public_key_n']), cs_str(lu['public_key_e']))]
    ma = {r['id']: r['value'] for r in load('mag_auto.json')['rows']}
    out += ['        /// <summary>sheets/mag_auto.json: where the R-Mag code keeps its counters, and its factory hook (noted by the Game Launcher recorder).</summary>',
            '        public const uint MagGlobals = %s, MagFactoryHook = %s, MagCode = %s;' % (ma['globals_address'], ma['factory_hook'], ma['code_address'])]
    cs = load('content_share.json')['rows']
    cs_on = next(r for r in cs if r['id'] == 'enabled')['value']
    out += ['        /// <summary>sheets/content_share.json: what a host shares with joiners (psu/content, psu/content-file).</summary>',
            '        public const bool ContentShareEnabled = %s;' % ('true' if cs_on else 'false'),
            '        public static readonly (string Id, string Place, string File)[] ContentFiles = {']
    out += ['            (%s, %s, %s),' % (cs_str(r['id']), cs_str(r['place']), cs_str(r['file'])) for r in cs if r['id'] != 'enabled' and r['value']]
    out += ['        };']
    out += ['    }', '}']
    return '\n'.join(out) + '\n'


def level_rules():
    """sheets/levels.json level_rules (added 2026-12-22): 'aoti' or 'beta'; the game patch's levels-aoti-* rows only go with 'aoti'."""
    r = load('levels.json').get('level_rules', 'beta')
    if r not in ('aoti', 'beta'):
        raise SystemExit('levels.json level_rules: aoti or beta, not %r' % r)
    return r


def level_set(rows, key, cap):
    """The rows level_rules picks (added 2026-12-22): AOTI's up to cap, or the in_beta ones with the beta's own numbers (beta) over them."""
    if level_rules() == 'aoti':
        return [r for r in rows if r[key] <= cap]
    return [dict(r, **r.get('beta', {})) for r in rows if r['in_beta']]


def own_type_rows():
    """The rows that make AOTI's enemies types of their own, while sheets/own_types.json is on (added 2026-12-23)."""
    # with them always the two pieces of code that keep the types file: AOTI's descriptions stand in it too, not only Portable 2 Infinity's (added 2026-12-25)
    if load('own_types.json')['on']: return load('own_types_patch.json')['rows'] + load('pspi_types_patch.json')['rows']
    if load('pspi_types.json')['on']: raise SystemExit('pspi_types.json is on, but own_types.json is off: its rows are needed')
    return []


def patch_rows():
    return [r for r in load('game_patch.json')['rows'] if level_rules() == 'aoti' or not r['id'].startswith('levels-aoti-')] + run_patch.rows(load('run_speed.json')) + type_patch.rows(load('type_window.json')) + bag_patch.rows(load('bag_palette.json')) + jukebox_patch.rows(load('jukebox.json')) + mag_patch.rows(load('mag_auto.json')) + roll_patch.rows(load('roll.json')) + coin_patch.rows(load('coin_box.json')) + slot_patch.rows(load('slot_view.json'), load('coin_box.json')) + counter_patch.rows(load('counter_menu.json')) + level_patch.rows(load('levels.json')) + own_type_rows() + counter_text_patch.rows(load('counter_text.json'))


def bullet_row(r):
    """The 0x1C bytes of 0A0A +0x2180, as 82212538 and 82211B28 swap them."""
    d = bytearray.fromhex(r['data'])
    d[4] = r['pp_cost']
    d[0x10:0x12] = r['speed'].to_bytes(2, 'big')
    for at in range(0xE, 0x18, 2):
        d[at], d[at + 1] = d[at + 1], d[at]
    return (r['attack_percent'].to_bytes(2, 'little') + r['accuracy_percent'].to_bytes(2, 'little') + bytes(d)).hex().upper()


def art_tier(tier, category='skill'):
    """One tier of an art as C#: the numbers, and the head and pairs as the bag carries them (822123D0: a skill's pairs swap as u16s,
    a bullet's 0x18 bytes as a plain shot's do, 82211B28)."""
    pairs = bytearray.fromhex(tier['pairs'])
    if category == 'technic':
        d = bytearray.fromhex(tier['head']) + pairs     # 82211C18: u16 at +2 +4 +6, u32 at +8 +0xC +0x10, u16 from +0x1C to +0x27
        swaps = [(a, 2) for a in (2, 4, 6)] + [(a, 4) for a in (8, 0xC, 0x10)] + [(a, 2) for a in range(0x1C, 0x28, 2)]
        for at, n in swaps:
            d[at:at + n] = d[at:at + n][::-1]
        tier = dict(tier, head=d[:0xC].hex())
        pairs = d[0xC:]
    elif category == 'bullet':
        d = bytearray.fromhex(tier['head']) + pairs
        for at in range(0xE, 0x18, 2):
            d[at], d[at + 1] = d[at + 1], d[at]
        tier = dict(tier, head=d[:0xC].hex())
        pairs = d[0xC:]
    else:
        for at in range(0, len(pairs), 2):
            pairs[at], pairs[at + 1] = pairs[at + 1], pairs[at]
    wa, wc = tier.get('wiki_attack', [0, 0]), tier.get('wiki_accuracy', [0, 0])
    return ('new ArtTier { Exp = %d, ExpStep = %d, Attack = %d, AttackGrowth = %d, Accuracy = %d, AccuracyGrowth = %d, WikiAttack = new[] { %d, %d }, WikiAccuracy = new[] { %d, %d }, Head = %s, Pairs = %s }' % (
        tier['exp'], tier['exp_step'], tier['attack'], tier['attack_growth'], tier['accuracy'], tier['accuracy_growth'], wa[0], wa[1], wc[0], wc[1], cs_str(tier['head'].upper()), cs_str(bytes(pairs).hex().upper())))


def gen_game_patch():
    sheet = load('game_patch.json')
    out = [HEADER.format('game_patch.json'), 'namespace PsuServer.Generated', '{',
           '    public static class GamePatch', '    {',
           '        public const string TitleId = %s;' % cs_str(sheet['title_id']),
           '        public const string ModuleHash = %s;' % cs_str(sheet['module_hash']),
           '        public sealed class Entry { public string Id, Type, Value, Purpose; public uint Address; public int MaxLen; }',
           '        public static readonly Entry[] Entries =', '        {']
    for r in patch_rows():
        out.append('            new Entry { Id = %s, Type = %s, Address = %s, Value = %s, MaxLen = %d, Purpose = %s },' % (
            cs_str(r['id']), cs_str(r['type']), r['address'], cs_str(r['value']), r['max_len'], cs_str(r['purpose'])))
    import base64
    out += ['        };', '        /// <summary>The whole patch file (dist/pkg/patches), base64: the Game Launcher of a joiner takes it from the host (psu/game-patch).</summary>',
            '        public const string TomlBase64 = "%s";' % base64.b64encode(gen_patch_toml().encode('utf-8')).decode('ascii'), '    }', '}']
    return '\n'.join(out) + '\n'


def gen_patch_toml():
    """The static Xenia patch file shipped in the package (Melty installs it into <xenia>/patches)."""
    sheet = load('game_patch.json')
    # a row whose "original" bytes aren't the beta's is never written into the patch file (added 2026-12-22)
    import patch_check
    bad = patch_check.problems(patch_rows(), patch_check.image())
    if bad:
        raise SystemExit('game patch refused:\n  ' + '\n  '.join(bad))
    lines = ['# PSU 360 Beta Private Server: generated from sheets/game_patch.json by tools/gen.py',
             'title_name = "Phantasy Star Universe (online beta)"',
             'title_id = "%s"' % sheet['title_id'],
             'hash = "%s"' % sheet['module_hash'], '',
             '[[patch]]', '    name = "PSU Private Server"',
             '    desc = "Sends the patch check to this PC instead of the closed SEGA servers"',
             '    author = "PSU 360 Beta Private Server"', '    is_enabled = true']
    for r in patch_rows():
        lines += ['', '    # ' + r['purpose'], '    [[patch.%s]]' % r['type'].replace('bytes', 'array'), '        address = %s' % r['address']]
        if r['type'] == 'bytes':
            lines.append('        value = "0x%s"' % r['value'])
        elif r['type'] == 'array':
            b = r['value'].encode('ascii')
            if len(b) > r['max_len']:
                raise SystemExit('game_patch/%s: value longer than max_len' % r['id'])
            b += bytes(r['max_len'] + 1 - len(b))
            lines.append('        value = "0x%s"' % b.hex().upper())
        else:
            lines.append('        value = %s' % r['value'])
    return '\n'.join(lines) + '\n'


def gen_xenia_launch():
    sheet = load('xenia_launch.json')
    out = [HEADER.format('xenia_launch.json'), 'namespace PsuServer.Generated', '{',
           '    public static class XeniaLaunch', '    {',
           '        public static readonly string[][] Flags =', '        {']
    for r in sheet['rows']:
        out.append('            new[] { %s, %s },' % (cs_str(r['flag']), cs_str(r['value'])))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_xenia_api():
    sheet = load('xenia_api.json')
    out = [HEADER.format('xenia_api.json'), 'namespace PsuServer.Generated', '{',
           '    public static class XeniaApiRoutes', '    {',
           '        public sealed class Route { public string Id, Method, Path, Body; public int Status; }',
           '        public static readonly Route[] Routes =', '        {']
    for r in sheet['rows']:
        out.append('            new Route { Id = %s, Method = %s, Path = %s, Status = %d, Body = %s },' % (
            cs_str(r['id']), cs_str(r['method']), cs_str(r['path']), r['status'], cs_str(r['body'])))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_zones():
    path = os.path.join(SHEETS, 'zones.json')
    if not os.path.exists(path):
        return None
    sheet = load('zones.json')
    out = [HEADER.format('zones.json'), 'namespace PsuServer.Generated', '{',
           '    public static class Zones', '    {',
           '        public sealed class Map { public string Id, File, Name, Kind, Menu, Title; public int Quest, Zone, Area, MapId, Entry, Music; public float X, Y, Z, Dir; public uint[] Init; }',
           '        public sealed class MusicTrack { public int Track; public string File, Name; public bool OnDisc; }',
           '        public sealed class Obj { public string Id, Place, Kind; public int Class, Type, I, Entry; public float X, Y, Z, Rx, Ry, Rz; }',
           '        public sealed class Lift { public string Id, Place, Menu, Network; public uint Uni; public float ArriveX, ArriveY, ArriveZ, ArriveDir, X, Y, Z; }',
           '        public sealed class Exit { public string Id, Place, To; public float X, Z, Radius, Low, ToX, ToY, ToZ, ToDir; }',
           '        public sealed class Door { public string Id, Place, Only; public int Counter, Entry, Anim; public bool Button; public float X, Y, Z, Rx, Ry, Rz, BackX, BackY, BackZ, BackDir; public float[] Box, Move, CameraBox, CameraMove; }',
           '        public sealed class Enemy { public string Id, Name; public int Row, Kind, Hp, Atp, Dfp, Ata, Evp, Luck, Exp, Element, ElementPercent; public float AtpLow, HpRate, AtpRate, DfpRate, AtaRate, EvpRate, LuckRate, ExpRate; }',
           '        public sealed class EnemyLevel { public int Level, Hp, Atp, Dfp, Ata, Evp, Luck, Exp; }',
           '        public sealed class DamageRule { public string Id; public double Value; }',
           '        public sealed class Bullet { public int Family, AttackPercent, AccuracyPercent; public string Row; }',
           '        public sealed class PhotonArt { public string Id, Name; public uint Code, Disk; public int Family, Kind, MaxLevel; public bool Starter, Bullet, Technic; public ArtTier[] Tiers; }',
           '        public sealed class ArtTier { public int Exp, ExpStep, Attack, AttackGrowth, Accuracy, AccuracyGrowth; public int[] WikiAttack, WikiAccuracy; public string Head, Pairs; }',
           '        public sealed class ClassPick { public string Id, Name, Text, StartsWith; public int Job, Quest, ChangePrice; public bool FirstPick; public uint[] Items, Arts; public int[] Counts; public string[] ItemNames; public int[] NeedJobs, NeedLevels; }',      # Need*: class_picks needs (added 2026-12-22)
           '        public sealed class ArtCap { public int Job, SkillCap, BulletCap, TechnicCap, SupportCap; public string Class; }',
           '        public sealed class Restore { public string Id, Xuid, Character, Give, Name; public uint Item; public int Count; }',
           '        public sealed class Consumable { public string Name; public uint Code; public int Heal, Level; public uint Ailment; public bool Percent, Revive, HealsHp, Near, Cures; }',
           '        public sealed class StackLimit { public string Id, Prefix; public int Max; public bool NewStack; }',
           '        public sealed class GrindRate { public string Id; public int Plus, Strength, FirstPercent, HighPercent, HighBelow, LowPercent, NoneFrom; }',
           '        public sealed class MapDoor { public string Id, Place; public int Model, Locked, Key, ClearFlag; public float X, Y, Z, Ry; }',
           '        public sealed class Teleporter { public string Id, Place; public float X, Y, Z, Ry, ToX, ToY, ToZ, ToDir, Radius; public bool Warp; public int ShowFlag, Model; }',
           '        public sealed class Boss { public string Id, Place; public float X, Y, Z, Ry; public int Kind, Slot, IntroEvent, Event, FlagStart, FlagDefeat, FlagEnd, SaveBit, Cutscene, DefeatScene, LevelBonus, PartMode, HitFirst, HitLast; public float HpRate, AtpRate, DfpRate, AtaRate, EvpRate, LuckRate, ExpRate, ReportWait, MoveWait; public string Style, Moves, Arena, Map; public int Form, Variant; public float[][] Param; public byte Element; }',
           '        public sealed class RobotMove { public string Id, Boss; public int Phase, Band, Order, Step, Weight, Seconds; public int[] Ints; public float[] Floats; }',      # added 2026-12-23
           '        public sealed class RobotForm { public string Id, Boss; public int[] Phases, PhaseSteps, StaySteps, RoamSteps; public float[] Bands; public float Together, Roam, Elsewhere, Beside; public int RandomTarget, ChargeStep, ChargeDamage, ChargeRow, ChargeSeconds, ChargeEndStep, GoneStep, GoneRow, FinalRow, FinalFirst, FinalAgain, FinalTimes, PairStep, WeakPart, WeakHits, WeakSeconds, StaggerWait, StaggerRow; public bool ThreatFades; }',
           '        public sealed class Transporter { public string Id, Place, Door; public float X, Y, Z, Ry; public int Model; }',
           '        public sealed class DressingRoom { public string Id, Place, Only; public float X, Y, Z, Ry, Radius, BackX, BackY, BackZ, BackDir; public int Entry; }',
           '        public sealed class StoryScene { public string Id, Place, Kind, Script, Then; public int Movie, Fade, B, C; public string[] Lines; public float[] From, To; }',
           '        public sealed class LobbyObject { public string Id, Place; public int Class, Type, Talk; public float X, Y, Z, Rx, Ry, Rz; public byte[] Params; public string[] Lines; public string Caption; }',
           '        public sealed class ClothesSuit { public uint Code; public int Sex, Kind, Number; }',      # Number: the row\'s piece number (added 2026-12-22)
           '        public sealed class GyaosMove { public string Id, Boss; public int Form, Group, Order, Type, Target, Point, Summon, List18, Reset; public float A, Seconds, C; public float[][] Conditions; }',
           '        public sealed class DragonForm { public string Id, Boss; public int Command, FirstGroup, EnrageWait, EnrageCount; public float[][] GroundPoints, AirPoints; }',      # added 2026-12-23
           '        public sealed class GyaosForm { public string Id, Boss; public int Form, FirstGroup, Arena, Stagger; public float StaggerSeconds; public float[] ArenaData, Step11, Step12, Step13; public int[] Step12Bytes, Step13Ints; public float[][] Points, List18; public int[][] Summons; }',
           '        public sealed class BossMove { public string Id, Boss; public int Group, Order, Type, Target, Point, Head, Body, Tail, Flag; public float F1, Seconds; public float[][] Conditions; }',
           '        public sealed class BossMotion { public string Id, Boss; public int Part, Index; public float[][] Steps; }',
           '        public sealed class Key { public string Id, Place, After; public int Kind, Piece, IconFlag, PieceFlag, DoorFlag, ShowFlag; public float X, Y, Z, Reach, OpenReach; }',
           '        public sealed class Fence { public string Id, Place; public int Model, Wall, Key, Flag, TerminalModel; public float AX, AY, AZ, BX, BY, BZ, TX, TY, TZ, TRy, Reach; }',
           '        public sealed class BlockDoor { public string Id, Place, To, Ends; public int Number, Entry, Anim; public bool Button; public float X, Y, Z, Ry, ArriveX, ArriveY, ArriveZ, ArriveDir; public float[] Box, Move, CameraBox, CameraMove; }',
           '        public sealed class Item { public string Id, Name; public uint Code; public int Type, Count, Atp; }',
           '        public sealed class ClassRow { public int Race, Sex, Job, Variant, HpRate, RaceRate; public int[] StatRates; }',
           '        public sealed class Drop { public string Group, Name, Tier; public int Roll, Amount, AmountMax; public uint Code; public float Percent; }',
           '        public sealed class Reward { public string Mission, Rank, Name; public uint Code; }',
           '        public sealed class ItemDetail { public uint Code; public string Detail, Tail, Equip, GrindPp, GrindAtp; public int PpSeconds; }',
           '        public sealed class RankTime { public string Rank; public int MinScore, MissionPoints; }',
           '        public sealed class ScoreRow { public string Id, Label, Kind; public int Points, Step, Limit; }',
           '        public sealed class ClassLevel { public int Job, Level, Points, HpRate; public int[] StatRates, RaceRates; }',
           '        /// <summary>Element: the entry\'s own (1-6, elements.json), 0 = none; Level: added to the rank\'s creature level (server/Data/SpawnFields.cs, added 2026-12-23).</summary>',
           '        public sealed class WaveEnemy { public int Row, Count, Element, Level; public string Enemy; public int[] Starts; }',
           '        /// <summary>enemy_forms.json: one form of an EnemyLVTable row. Skins: bit = 1 << element number (bit 0 its plain one); Element: its byte in a hit.</summary>',
           '        public sealed class EnemyForm { public int Row, Kind, From, To, Skins, Element, ElementPercent; public string Name; }',
           '        public sealed class Wave { public int Formation, Delay, AtOnce; public WaveEnemy[] Enemies; }',
           '        public sealed class Spawn { public string Id, Place; public int Size, Group, Slot; public float X, Y, Z, Rx, Ry, Rz, Trigger, Roam; public Wave[] Waves; }',
           '        public sealed class Box { public string Id, Place, MongoList; public int Model, Slot, Hits, Table, Type, ShowFlag; public float X, Y, Z, Ry; }',
           '        public static Map[] Maps =', '        {']
    tracks = {r['id']: r['track'] for r in load('music.json')['rows']}
    for r in sheet['rows']:
        out.append('            new Map { Id = %s, Quest = %d, Zone = %d, Area = %d, MapId = %d, Music = %d, File = %s, Name = %s, Entry = %d, X = %sf, Y = %sf, Z = %sf, Dir = %sf, Kind = %s, Menu = %s, Title = %s, Init = new uint[] { %s } },' % (
            cs_str(r['id']), r['quest'], r['zone'], r['area'], r['map'], tracks.get(r['music'], -1), cs_str(r['file']), cs_str(r['name']), r['entry'],
            r['spawn'][0], r['spawn'][1], r['spawn'][2], r['dir'], cs_str(r['kind']), cs_str(r['menu']), cs_str(r['title']), ', '.join('0x%X' % v for v in r['init'])))
    out += ['        };', '        /// <summary>sheets/music_tracks.json: every track sound.play_bgm can play (8202DAD8) and whether the beta holds its file.</summary>', '        public static readonly MusicTrack[] MusicTracks =', '        {']
    for r in load('music_tracks.json')['rows']:
        out.append('            new MusicTrack { Track = %d, File = %s, Name = %s, OnDisc = %s },' % (r['track'], cs_str(r['file']), cs_str(r['name']), 'true' if r['on_disc'] else 'false'))
    out += ['        };', '        public static Obj[] Objects =', '        {']
    for r in load('objects.json')['rows']:
        out.append('            new Obj { Id = %s, Place = %s, Kind = %s, Class = %d, Type = %d, I = %d, Entry = %d, X = %sf, Y = %sf, Z = %sf, Rx = %sf, Ry = %sf, Rz = %sf },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['kind']), r['class'], r['type'], r['i'], r['entry'],
            r['pos'][0], r['pos'][1], r['pos'][2], r['rot'][0], r['rot'][1], r['rot'][2]))
    lifts = load('lifts.json')      # the Colony's floor lift (added 2026-12-21): each stop's button is a uni-cube with the sheet's entry
    for r in lifts['rows']:
        out.append('            new Obj { Id = %s, Place = %s, Kind = "lift", Class = 0, Type = 60, I = 0, Entry = %d, X = %sf, Y = %sf, Z = %sf, Rx = 0f, Ry = 0f, Rz = 0f },' % (
            cs_str(r['id']), cs_str(r['place']), lifts['entry'], r['cube'][0], r['cube'][1], r['cube'][2]))
    out += ['        };', '        public const int LiftEntry = %d;      // lifts.json entry: the number a lift button sends in 021D' % lifts['entry'], '        public static readonly Lift[] Lifts =', '        {']
    for r in lifts['rows']:
        out.append('            new Lift { Id = %s, Place = %s, Menu = %s, Network = %s, Uni = 0x%X, X = %sf, Y = %sf, Z = %sf, ArriveX = %sf, ArriveY = %sf, ArriveZ = %sf, ArriveDir = %sf },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['menu']), cs_str(r.get('network', 'colony')), r['uni'], r['cube'][0], r['cube'][1], r['cube'][2], r['arrive'][0], r['arrive'][1], r['arrive'][2], r['arrive_dir']))
    out += ['        };', '        public const int ExitLeaveNoticeMs = %d;      // exits.json leave_notice_ms: a player who walks out through an exit leaves the other games this much later' % load('exits.json')['leave_notice_ms'], '        public static Exit[] Exits =', '        {']
    for r in load('exits.json')['rows']:
        out.append('            new Exit { Id = %s, Place = %s, To = %s, X = %sf, Z = %sf, Radius = %sf, Low = %sf, ToX = %sf, ToY = %sf, ToZ = %sf, ToDir = %sf },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['to']), r['at'][0], r['at'][2], r['radius'], r['low'], r['arrive'][0], r['arrive'][1], r['arrive'][2], r['dir']))
    out += ['        };', '        public static Door[] Doors =', '        {']
    for r in load('doors.json')['rows']:
        floats = lambda v: 'new[] { ' + ', '.join('%sf' % x for x in v) + ' }'
        out.append('            new Door { Id = %s, Place = %s, Only = %s, Counter = %d, Entry = %d, Anim = %d, X = %sf, Y = %sf, Z = %sf, Rx = %sf, Ry = %sf, Rz = %sf, BackX = %sf, BackY = %sf, BackZ = %sf, BackDir = %sf, Box = %s, Move = %s, CameraBox = %s, CameraMove = %s%s },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['only']), r['counter'], r['entry'], r['anim'], r['pos'][0], r['pos'][1], r['pos'][2], r['rot'][0], r['rot'][1], r['rot'][2],
            r['back'][0], r['back'][1], r['back'][2], r['back_dir'], floats(r['box']), floats(r['move']), floats(r['camera_box']), floats(r['camera_move']), ', Button = true' if r.get('button') else ''))
    enemies = {r['id']: r for r in load('enemies.json')['rows']}
    out += ['        };', '        public static readonly Enemy[] Enemies =', '        {']
    for r in enemies.values():
        element_byte = next((e['byte'] for e in load('elements.json')['rows'] if e['id'] == r['element']), 0)
        out.append('            new Enemy { Id = %s, Name = %s, Row = %d, Kind = %d, Hp = %d, Atp = %d, Dfp = %d, Ata = %d, Evp = %d, Luck = %d, Exp = %d, Element = %d, ElementPercent = %d, AtpLow = %sf, '
                   'HpRate = %rf, AtpRate = %rf, DfpRate = %rf, AtaRate = %rf, EvpRate = %rf, LuckRate = %rf, ExpRate = %rf },' % (
                       cs_str(r['id']), cs_str(r['name']), r['row'], r['kind'], r['hp'], r['atp'], r['dfp'], r['ata'], r['evp'], r['luck'], r['exp'], element_byte, r['element_percent'], r['atp_low'],
                       r['hp_rate'], r['atp_rate'], r['dfp_rate'], r['ata_rate'], r['evp_rate'], r['luck_rate'], r['exp_rate']))
    out += ['        };', '        /// <summary>sheets/elements.json: an item element number (1-6) -> its byte in a hit (pair | side).</summary>',
            '        public static readonly System.Collections.Generic.Dictionary<int, int> ElementBytes = new System.Collections.Generic.Dictionary<int, int> { %s };' % ', '.join('{ %d, %d }' % (e['number'], e['byte']) for e in load('elements.json')['rows']),
            '        public static readonly System.Collections.Generic.Dictionary<int, string> ElementNames = new System.Collections.Generic.Dictionary<int, string> { %s };' % ', '.join('{ %d, %s }' % (e['number'], cs_str(e['name'])) for e in load('elements.json')['rows'])]
    out += ['        public static readonly EnemyLevel[] EnemyLevels =', '        {']
    ELS = {'none': (0, 0), **{e['id']: (e['number'], e['byte']) for e in load('elements.json')['rows']}}
    on = {r['id']: 'true' if r['on'] else 'false' for r in load('spawn_fields.json')['rows']}
    out[-2:-2] = ['        /// <summary>sheets/spawn_fields.json: which of an enemy entry\'s fields count (server/Data/SpawnFields.cs).</summary>',
                  '        public static readonly bool SpawnElements = %s, SpawnLevelOffsets = %s, SpawnOwnElement = %s, SpawnSegaWaves = %s;' % (on['elements'], on['level_offsets'], on['own_element'], on['sega_waves']),
                  '        public static readonly EnemyForm[] EnemyForms =', '        {'] + [
                  '            new EnemyForm { Row = %d, Kind = %d, Name = %s, From = %d, To = %d, Skins = 0x%X, Element = %d, ElementPercent = %d },' % (
                      r['row'], r['kind'], cs_str(r['name']), r['from'], r['to'], sum(1 << ELS[s][0] for s in r['skins']), ELS[r['element']][1], r['element_percent']) for r in load('enemy_forms.json')['rows']] + ['        };',
                  '        /// <summary>sheets/enemy_parts.json: kind -> the parts it starts with switched on (bit = 1 << part), its weapons among them.</summary>',
                  '        public static readonly System.Collections.Generic.Dictionary<int, int> EnemyParts = new System.Collections.Generic.Dictionary<int, int> { %s };' % ', '.join(
                      '{ %d, %d }' % (r['kind'], sum(1 << p for p in r['parts'])) for r in load('enemy_parts.json')['rows'])]
    ea = load('enemy_attacks.json')      # added 2026-12-26
    row = lambda a: 'new PsuServer.Data.EnemyHits.Row(0x%s, 0x%s, %s, %sf, %sf, %sf)' % tuple(a.split())
    tier = lambda a: 'new[] { 0x%s, 0x%s, %s, %s, %s }' % tuple(a.split())
    out[-2:-2] = ['        /// <summary>sheets/enemy_attacks.json: creature type -> its attacks by their number; its TP rate over its ATP rate; the technics creatures cast (element, tiers of flags, ailments, level, percent, growth); TP by level.</summary>',
                  '        public static readonly System.Collections.Generic.Dictionary<int, PsuServer.Data.EnemyHits.Row[]> EnemyAttacks = new System.Collections.Generic.Dictionary<int, PsuServer.Data.EnemyHits.Row[]>', '        {'] + [
                  '            { %d, new[] { %s } },      // %s' % (r['kind'], ', '.join(row(a) for a in r['attacks']), r['name']) for r in ea['rows']] + ['        };',
                  '        public static readonly System.Collections.Generic.Dictionary<int, float> EnemyTpRates = new System.Collections.Generic.Dictionary<int, float> { %s };' % ', '.join('{ %d, %sf }' % (r['kind'], r['tp_per_atp']) for r in ea['rows']),
                  '        public static readonly System.Collections.Generic.Dictionary<int, int[][]> EnemyTechnics = new System.Collections.Generic.Dictionary<int, int[][]>', '        {'] + [
                  '            { %d, new[] { new[] { %d }, %s } },' % (t['technic'], t['element'], ', '.join(tier(a) for a in t['tiers'])) for t in ea['technics']] + ['        };',
                  '        public static readonly int[] EnemyTp = { %s };' % ', '.join(map(str, ea['tp'])),
                  '        /// <summary>creature type -> its STA against ailments, and those that never take on it.</summary>',
                  '        public static readonly System.Collections.Generic.Dictionary<int, uint[]> EnemyNature = new System.Collections.Generic.Dictionary<int, uint[]> { %s };' % ', '.join('{ %d, new uint[] { %d, 0x%s } }' % (r['kind'], r['sta'], r['immune']) for r in ea['rows'])]
    al = load('ailments.json')      # added 2026-12-26
    A = 'PsuServer.Data.Ailments.'
    plain, stats = [r for r in al['rows'] if r['id'].split()[-1] not in ('up', 'down')], lambda way: ', '.join('new[] { %s }' % ', '.join('new %sStatRow(%d, %sf, %d)' % (A, *l) for l in r['levels']) for r in al['rows'] if r['id'].endswith(way))
    out[-2:-2] = ['        /// <summary>sheets/ailments.json: the game\'s own table of ailments (server/Data/Ailments.cs), and what cures them all.</summary>',
                  '        public static readonly %sTable AilmentTable = new %sTable' % (A, A), '        {',
                  '            KeptOutBy = new uint[] { %s },' % ', '.join('0x' + r['kept_out_by'] for r in plain),
                  '            Rows = new[] { %s },' % ', '.join('new[] { %s }' % ', '.join('new %sRow(%d, %d, %d, %d, %d, %d)' % (A, *l) for l in r['levels']) for r in plain),
                  '            Up = new[] { %s },' % stats(' up'), '            Down = new[] { %s }' % stats(' down'), '        };',
                  '        public static readonly uint[] AilmentCureItems = { %s }, AilmentCureTechnics = { %s };' % (', '.join('0x' + x for x in al['cures']['items']), ', '.join('0x' + x for x in al['cures']['technics']))]
    pa = load('player_ailments.json')      # added 2026-12-26
    out[-2:-2] = ['        /// <summary>sheets/player_ailments.json: item, bullet or technic code -> its status, whether it always takes, whether it only lowers (Jellen, Zalure, Zoldeel: no blow that has to hurt), its level in AOTI and in the beta for the art\'s levels 1-10, 11-20, 21 and up.</summary>',
                  '        public sealed class PlayerAilment { public uint Bit, Reaction; public bool Always, Harmless; public int[] Levels, BetaLevels; }',
                  '        public static readonly System.Collections.Generic.Dictionary<uint, PlayerAilment> PlayerAilments = new System.Collections.Generic.Dictionary<uint, PlayerAilment>', '        {'] + [
                  '            { 0x%s, new PlayerAilment { Bit = 0x%s, Always = %s, %s%sLevels = new[] { %s }, BetaLevels = new[] { %s } } },     // %s' % (r['code'].upper(), r['bit'], 'true' if r['always'] else 'false', 'Reaction = 0x%X, ' % {1: 0x10, 3: 0x20, 4: 0x30, 5: 0x40}[r['reaction']] if r.get('reaction') else '', 'Harmless = true, ' if r['kind'] == 'technic' and int(r['bit'], 16) & 0x7C000 else '', ', '.join(map(str, r['levels'])), ', '.join(map(str, r['beta_levels'])), r['name'])
                  for r in pa['rows']] + ['        };']
    pr = load('player_reactions.json')      # added 2026-12-26
    out[-2:-2] = ['        /// <summary>sheets/player_reactions.json: bullet, technic, trap or plain shot (01, its kind of gun, 0000) -> the number of its row for the art\'s levels 1-10, 11-20, 21 and up, AOTI\'s and the beta\'s.</summary>',
                  '        public static readonly System.Collections.Generic.Dictionary<uint, int[][]> PlayerReactions = new System.Collections.Generic.Dictionary<uint, int[][]>', '        {'] + [
                  '            { 0x%s, new[] { new[] { %s }, new[] { %s } } },     // %s' % (r['code'].upper(), ', '.join(map(str, r['does'])), ', '.join(map(str, r['beta_does'])), r['name']) for r in pr['rows']] + ['        };']
    out[-2:-2] = ['        /// <summary>player_ailments.json units: a line shield\'s unit -> the ailments it keeps off its wearer.</summary>',
                  '        public static readonly System.Collections.Generic.Dictionary<uint, uint> UnitKeepsOut = new System.Collections.Generic.Dictionary<uint, uint> { %s };' % ', '.join('{ 0x%s, 0x%s }' % (r['code'].upper(), r['keeps_out']) for r in pa['units'])]
    for r in load('enemy_levels.json')['rows']:
        out.append('            new EnemyLevel { Level = %d, Hp = %d, Atp = %d, Dfp = %d, Ata = %d, Evp = %d, Luck = %d, Exp = %d },' % (
            r['level'], r['hp'], r['atp'], r['dfp'], r['ata'], r['evp'], r['luck'], r['exp']))
    out += ['        };', '        public static Spawn[] Spawns =', '        {']
    for r in load('spawns.json')['rows']:
        waves = ', '.join('new Wave { Formation = %d, Delay = %d, Enemies = new[] { %s } }' % (
            w['formation'], w['delay'], ', '.join('new WaveEnemy { Row = %d, Count = %d, Enemy = %s%s }' % (enemies[e['enemy']]['row'], e['count'], cs_str(e['enemy']),
                (', Element = %d' % ELS[e['element']][0] if e.get('element') else '') + (', Level = %d' % e['level'] if e.get('level') else '')) for e in w['enemies'])) for w in r['waves'])
        out.append('            new Spawn { Id = %s, Place = %s, Size = %d, Group = %d, Slot = %d, X = %sf, Y = %sf, Z = %sf, Rx = %sf, Ry = %sf, Rz = %sf, Trigger = %sf, Roam = %sf, Waves = new[] { %s } },' % (
            cs_str(r['id']), cs_str(r['place']), r['size'], r['group'], r['slot'], r['pos'][0], r['pos'][1], r['pos'][2], r['rot'][0], r['rot'][1], r['rot'][2], r['trigger'], r['roam'], waves))
    out += ['        };', '        public static Box[] Boxes =', '        {']
    for r in load('boxes.json')['rows']:
        out.append('            new Box { Id = %s, Place = %s, MongoList = %s, Model = %d, Slot = %d, Hits = %d, Table = %d, Type = %d, ShowFlag = %d, X = %sf, Y = %sf, Z = %sf, Ry = %sf },' % (cs_str(r['id']), cs_str(r['place']), cs_str(r['mongo_list']), r['model'], r['slot'], r['hits'], r['table'], r['type'], r['show_flag'], r['pos'][0], r['pos'][1], r['pos'][2], r['ry']))
    out += ['        };', '        public static BlockDoor[] BlockDoors =', '        {']
    for r in load('block_doors.json')['rows']:
        floats = lambda v: 'new[] { ' + ', '.join('%sf' % x for x in v) + ' }'
        out.append('            new BlockDoor { Id = %s, Place = %s, To = %s, Ends = %s, Number = %d, Entry = %d, Anim = %d, X = %sf, Y = %sf, Z = %sf, Ry = %sf, ArriveX = %sf, ArriveY = %sf, ArriveZ = %sf, ArriveDir = %sf, Box = %s, Move = %s, CameraBox = %s, CameraMove = %s%s },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['to']), cs_str(r['ends']), r['number'], r['entry'], r['anim'], r['pos'][0], r['pos'][1], r['pos'][2], r['ry'],
            r['arrive'][0], r['arrive'][1], r['arrive'][2], r['arrive_dir'], floats(r['box']), floats(r['move']), floats(r['camera_box']), floats(r['camera_move']), ', Button = true' if r.get('button') else ''))
    keys = load('keys.json')
    names = {
        'key_kinds': 'KeyKinds', 'first_two_piece_kind': 'FirstTwoPieceKind',
        'first_four_piece_kind': 'FirstFourPieceKind', 'max_pieces_per_key': 'MaxPiecesPerKey',
        'first_show_flag': 'FirstKeyShowFlag', 'last_show_flag': 'LastKeyShowFlag',
        'finish_pad_flag': 'FinishPadFlag',
    }
    out += ['        };']
    for key, name in names.items():
        out.append('        public const int %s = %d;' % (name, keys['import_limits'][key]))
    out += ['        public static Key[] Keys =', '        {']
    for r in keys['rows']:
        out.append('            new Key { Id = %s, Place = %s, After = %s, Kind = %d, Piece = %d, IconFlag = %d, PieceFlag = %d, DoorFlag = %d, ShowFlag = %d, X = %sf, Y = %sf, Z = %sf, Reach = %sf, OpenReach = %sf },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['after']), r['kind'], r['piece'], r['icon_flag'], r['piece_flag'], r['door_flag'], r['show_flag'], r['pos'][0], r['pos'][1], r['pos'][2], r['reach'], r['open_reach']))
    out += ['        };', '        public static Fence[] Fences =', '        {']
    for r in load('laser_fences.json')['rows']:
        out.append('            new Fence { Id = %s, Place = %s, Model = %d, Wall = %d, Key = %d, Flag = %d, TerminalModel = %d, AX = %sf, AY = %sf, AZ = %sf, BX = %sf, BY = %sf, BZ = %sf, TX = %sf, TY = %sf, TZ = %sf, TRy = %sf, Reach = %sf },' % (
            cs_str(r['id']), cs_str(r['place']), r['model'], r['wall'], r['key'], r['flag'], r['terminal_model'], r['a'][0], r['a'][1], r['a'][2], r['b'][0], r['b'][1], r['b'][2],
            r['terminal'][0], r['terminal'][1], r['terminal'][2], r['terminal_ry'], r['reach']))
    out += ['        };', '        public static Teleporter[] Teleporters =', '        {']
    for r in load('teleporters.json')['rows']:
        out.append('            new Teleporter { Id = %s, Place = %s, X = %sf, Y = %sf, Z = %sf, Ry = %sf, ToX = %sf, ToY = %sf, ToZ = %sf, ToDir = %sf, Radius = %sf, Warp = %s, ShowFlag = %d, Model = %d },' % (
            cs_str(r['id']), cs_str(r['place']), r['pos'][0], r['pos'][1], r['pos'][2], r['ry'], r['to'][0], r['to'][1], r['to'][2], r['to_dir'], r['radius'], 'true' if r['warp'] else 'false', r['show_flag'], r.get('model', 0)))
    out += ['        };', '        public static Boss[] Bosses =', '        {']
    for r in load('bosses.json')['rows']:
        out.append('            new Boss { Id = %s, Place = %s, X = %sf, Y = %sf, Z = %sf, Ry = %sf, Kind = %d, Slot = %d, IntroEvent = %d, Event = %d, FlagStart = %d, FlagDefeat = %d, FlagEnd = %d, SaveBit = %d, Cutscene = %d, DefeatScene = %d },' % (
            cs_str(r['id']), cs_str(r['place']), r['pos'][0], r['pos'][1], r['pos'][2], r['ry'], r['boss'], r['slot'], r['intro_event'], r['event'], r['flag_start'], r['flag_defeat'], r['flag_end'], r['save_bit'], r['cutscene'],
            r.get('defeat_scene', r['cutscene'] + 1 if r['cutscene'] >= 0 else -1)))      # the scene table numbers each boss's death one after its start (2026-12-23)
        out[-1] = out[-1][:-3] + ', LevelBonus = %d, PartMode = %d, HitFirst = %d, HitLast = %d, HpRate = %sf, AtpRate = %sf, DfpRate = %sf, AtaRate = %sf, EvpRate = %sf, LuckRate = %sf, ExpRate = %sf, ReportWait = %sf, MoveWait = %sf, Style = %s, Form = %d, Moves = %s, Arena = %s },' % (
            r['level_bonus'], r['part_mode'], r['hit_ids'][0], r['hit_ids'][1], r['hp_rate'], r['atp_rate'], r['dfp_rate'], r['ata_rate'], r['evp_rate'], r['luck_rate'], r['exp_rate'], r['report_wait'], r['move_wait'], cs_str(r['style']), r['form'], cs_str(r.get('moves') or r['id']), cs_str(r.get('arena') or ''))
        if r.get('param'):      # the boss's own Param file, base and growth a level: hp atp dfp ata evp luck exp element% (added 2026-12-23)
            q = r['param']
            out[-1] = out[-1][:-3] + ', Element = %d, Param = new float[][] { %s } },' % (q.get('element', 0), ', '.join('new[] { %sf, %sf }' % tuple(q[k]) for k in ('hp', 'atp', 'dfp', 'ata', 'evp', 'luck', 'exp', 'element_percent')))
        if r.get('variant'):      # the gate's +0xA (added 2026-12-23)
            out[-1] = out[-1][:-3] + ', Variant = %d },' % r['variant']
        if r.get('map'):      # the map file its place must be on (added 2026-12-25)
            out[-1] = out[-1][:-3] + ', Map = %s },' % cs_str(r['map'])
    pairs = lambda v: 'new float[][] { ' + ', '.join('new[] { ' + ', '.join('%sf' % x for x in c) + ' }' for c in v) + ' }'
    out += ['        };', '        public static readonly BossMove[] BossMoves =', '        {']
    for r in load('boss_moves.json')['rows']:
        out.append('            new BossMove { Id = %s, Boss = %s, Group = %d, Order = %d, Type = %d, Target = %d, Point = %d, Head = %d, Body = %d, Tail = %d, Flag = %d, F1 = %sf, Seconds = %sf, Conditions = %s },' % (
            cs_str(r['id']), cs_str(r['boss']), r['group'], r['order'], r['type'], r['target'], r.get('point', 0), r['head'], r['body'], r['tail'], r['flag'], r['f1'], r['seconds'], pairs(r['conditions'])))
    out += ['        };', '        public static readonly BossMotion[] BossMotions =', '        {']
    for r in load('boss_motions.json')['rows']:
        out.append('            new BossMotion { Id = %s, Boss = %s, Part = %d, Index = %d, Steps = %s },' % (cs_str(r['id']), cs_str(r['boss']), r['part'], r['index'], pairs(r['steps'])))
    out += ['        };', '        public static readonly DragonForm[] DragonForms =', '        {']      # dragon_forms.json: a dragon boss's own think (tools/boss_think.py, added 2026-12-23)
    for r in load('dragon_forms.json')['rows']:
        out.append('            new DragonForm { Id = %s, Boss = %s, Command = 0x%s, FirstGroup = %d, EnrageWait = %d, EnrageCount = %d, GroundPoints = %s, AirPoints = %s },' % (
            cs_str(r['id']), cs_str(r['boss']), r['command'][2:], r['first_group'], r['enrage_wait'], r['enrage_count'], pairs(r['ground_points']), pairs(r['air_points'])))
    # party teleporters (added 2026-12-12): transporters.json
    out += ['        };', '        public static readonly Transporter[] Transporters =', '        {']
    for r in load('transporters.json')['rows']:
        out.append('            new Transporter { Id = %s, Place = %s, X = %sf, Y = %sf, Z = %sf, Ry = %sf, Model = %d, Door = %s },' % (
            cs_str(r['id']), cs_str(r['place']), r['pos'][0], r['pos'][1], r['pos'][2], r['ry'], r['model'], cs_str(r['door'])))
    # dressing rooms and what each clothes item covers (added 2026-12-20): dressing_room.json, clothes_suits.json
    # the full game's own lobby objects, raw (added 2026-12-21: the full conversion): lobby_objects.json
    out += ['        };', '        public static readonly LobbyObject[] LobbyObjects =', '        {']
    for r in load('lobby_objects.json')['rows']:
        b = bytes.fromhex(r['params'])
        out.append('            new LobbyObject { Id = %s, Place = %s, Class = %d, Type = %d, X = %sf, Y = %sf, Z = %sf, Rx = %sf, Ry = %sf, Rz = %sf, Params = new byte[] { %s }, Talk = %d, Lines = new string[] { %s }, Caption = %s },' % (
            cs_str(r['id']), cs_str(r['place']), r['class'], r['type'], r['pos'][0], r['pos'][1], r['pos'][2], r['rot'][0], r['rot'][1], r['rot'][2], ', '.join('0x%02X' % x for x in b),
            r.get('talk', -1), ', '.join(''.join(ch if ord(ch) < 128 else '\\u%04x' % ord(ch) for ch in cs_str(x)) for x in r.get('lines', [])), ''.join(ch if ord(ch) < 128 else '\\u%04x' % ord(ch) for ch in cs_str(r['caption'])) if r.get('caption') else 'null'))      # talk / lines: what a person says (tools/full360_talk.py, added 2026-12-21)
    out += ['        };', '        public static readonly StoryScene[] StoryScenes =', '        {']      # story_scenes.json: the full game's story movies and chats (tools/full360_scenes.py, added 2026-12-21)
    u = lambda x: ''.join(ch if ord(ch) < 128 else '\\u%04x' % ord(ch) for ch in cs_str(x))
    for r in load('story_scenes.json')['rows']:
        out.append('            new StoryScene { Id = %s, Place = %s, Kind = %s, Script = %s, Then = %s, Movie = %d, Fade = %d, B = %d, C = %d, Lines = new string[] { %s }, From = new float[] { %s }, To = new float[] { %s } },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['kind']), cs_str(r['script']) if r.get('script') else 'null', cs_str(r['then']) if r.get('then') else 'null', r.get('movie', 0), r.get('fade', 0), r.get('b', 0), r.get('c', 0), ', '.join(u(x) for x in r.get('lines', [])),      # script: a staged scene (kind script; added 2026-12-23)
            ', '.join('%sf' % x for x in r.get('from', [])), ', '.join('%sf' % x for x in r.get('to', []))))
    out += ['        };', '        public static readonly DressingRoom[] DressingRooms =', '        {']
    for r in load('dressing_room.json')['rows']:
        out.append('            new DressingRoom { Id = %s, Place = %s, X = %sf, Y = %sf, Z = %sf, Ry = %sf, Radius = %sf, Entry = %d, BackX = %sf, BackY = %sf, BackZ = %sf, BackDir = %sf, Only = %s },' % (
            cs_str(r['id']), cs_str(r['place']), r['pos'][0], r['pos'][1], r['pos'][2], r['ry'], r['radius'], r['entry'], r['back'][0], r['back'][1], r['back'][2], r['back_dir'], cs_str(r['only'])))
    out += ['        };', '        public static readonly ClothesSuit[] ClothesSuits =', '        {']
    for r in load('clothes_suits.json')['rows']:
        out.append('            new ClothesSuit { Code = 0x%s, Sex = %d, Kind = %d, Number = %d },' % (r['code'], r['sex'], r['kind'], r['number']))      # code by position, number = its piece (added 2026-12-22)
    # Gyaos-style bosses (added 2026-12-11, Onmagoug): gyaos_moves.json and gyaos_forms.json
    fl = lambda v: 'new float[] { ' + ', '.join('%sf' % x for x in v) + ' }'
    il = lambda v: 'new int[] { ' + ', '.join('%d' % x for x in v) + ' }'
    out += ['        };', '        public static readonly GyaosMove[] GyaosMoves =', '        {']
    for r in load('gyaos_moves.json')['rows']:
        out.append('            new GyaosMove { Id = %s, Boss = %s, Form = %d, Group = %d, Order = %d, Type = %d, A = %sf, Seconds = %sf, C = %sf, Target = %d, Point = %d, Summon = %d, List18 = %d, Reset = %d, Conditions = %s },' % (
            cs_str(r['id']), cs_str(r['boss']), r['form'], r['group'], r['order'], r['type'], r['a'], r['seconds'], r['c'], r['target'], r['point'], r['summon'], r['list18'], r['reset'], pairs(r['conditions'])))
    out += ['        };', '        public static readonly GyaosForm[] GyaosForms =', '        {']
    for r in load('gyaos_forms.json')['rows']:
        out.append('            new GyaosForm { Id = %s, Boss = %s, Form = %d, FirstGroup = %d, Arena = %d, Stagger = %d, StaggerSeconds = %sf, ArenaData = %s, Step11 = %s, Step12 = %s, Step12Bytes = %s, Step13 = %s, Step13Ints = %s, Points = %s, List18 = %s, Summons = new int[][] { %s } },' % (
            cs_str(r['id']), cs_str(r['boss']), r['form'], r['first_group'], r['arena'], r['stagger'], r['stagger_seconds'], fl(r['arena_data']), fl(r['step11']), fl(r['step12']), il(r['step12_bytes']), fl(r['step13'][0]), il(r['step13'][1] + r['step13'][2]),
            pairs(r['points']), pairs([[x[0]] + x[1] for x in r['list18']]), ', '.join(il(x) for x in r['summons'])))
    # robot-style bosses (added 2026-12-23, Adahna Degahna and Magas Maggahna): robot_moves.json and robot_forms.json
    out += ['        };', '        public static readonly RobotMove[] RobotMoves =', '        {']
    for r in load('robot_moves.json')['rows']:
        out.append('            new RobotMove { Id = %s, Boss = %s, Phase = %d, Band = %d, Order = %d, Step = %d, Weight = %d, Seconds = %d, Ints = %s, Floats = %s },' % (
            cs_str(r['id']), cs_str(r['boss']), r['phase'], r['band'], r['order'], r['step'], r['weight'], r['seconds'], il(r['ints']), fl(r['floats'])))
    out += ['        };', '        public static readonly RobotForm[] RobotForms =', '        {']
    for r in load('robot_forms.json')['rows']:
        out.append('            new RobotForm { Id = %s, Boss = %s, Phases = %s, PhaseSteps = %s, StaySteps = %s, RoamSteps = %s, Bands = %s, Together = %sf, Roam = %sf, Elsewhere = %sf, Beside = %sf, ThreatFades = %s, %s },' % (
            cs_str(r['id']), cs_str(r['boss']), il(r['phases']), il(r['phase_steps']), il(r['stay_steps']), il(r['roam_steps']), fl(r['bands']), r['together'], r['roam'], r['elsewhere'], r['beside'], 'true' if r['threat_fades'] else 'false',
            ', '.join('%s = %d' % (''.join(w.capitalize() for w in c.split('_')), r[c]) for c in ('random_target', 'charge_step', 'charge_damage', 'charge_row', 'charge_seconds', 'charge_end_step', 'gone_step', 'gone_row',
                'final_row', 'final_first', 'final_again', 'final_times', 'pair_step', 'weak_part', 'weak_hits', 'weak_seconds', 'stagger_wait', 'stagger_row'))))
    out += ['        };', '        public static MapDoor[] MapDoors =', '        {']
    for r in load('map_doors.json')['rows']:
        out.append('            new MapDoor { Id = %s, Place = %s, Model = %d, Locked = %d, Key = %d, ClearFlag = %d, X = %sf, Y = %sf, Z = %sf, Ry = %sf },' % (cs_str(r['id']), cs_str(r['place']), r['model'], r['locked'], r['key'], r['clear_flag'], r['pos'][0], r['pos'][1], r['pos'][2], r['ry']))
    out += ['        };', '        public static readonly Item[] Starter =', '        {']
    for r in load('starter_gear.json')['rows']:
        out.append('            new Item { Id = %s, Name = %s, Code = 0x%s, Type = %d, Count = %d, Atp = %d },' % (cs_str(r['id']), cs_str(r['name']), r['item'], r['type'], r['count'], r['atp']))
    out += ['        };', '        public static readonly ClassRow[] Classes =', '        {']
    for r in load('class_stats.json')['rows']:
        out.append('            new ClassRow { Race = %d, Sex = %d, Job = %d, Variant = %d, HpRate = %d, RaceRate = %d, StatRates = new[] { %s } },' % (r['race'], r['sex'], r['job'], r['variant'], r['hp_rate'], r['race_rate'], ', '.join(str(v) for v in r['stat_rates'])))
    out += ['        };', '        public static readonly Drop[] EnemyDrops =', '        {']
    ed = load('enemy_drops.json')
    if ed.get('drop_rules', 'aoti') not in ('aoti', 'beta'):       # added 2026-12-23: AOTI's drops (rows) or the beta's (beta_rows)
        raise SystemExit('enemy_drops.json drop_rules: aoti or beta')
    for r in ed['beta_rows' if ed.get('drop_rules') == 'beta' else 'rows']:
        out.append('            new Drop { Group = %s, Roll = %d, Code = 0x%s, Name = %s, Percent = %sf, Amount = %d, Tier = %s },' % (cs_str(r['enemy']), r['roll'], r['item'], cs_str(r['name']), r['percent'], r['amount'], cs_str(r['tier'])))
    out += ['        };', '        public static readonly Drop[] BoxDrops =', '        {']
    for r in load('box_drops.json')['rows']:
        out.append('            new Drop { Group = %s, Roll = %d, Code = 0x%s, Name = %s, Percent = %sf, Amount = 1, Tier = %s },' % (cs_str('type-%d' % r['type']), r['table'], r['item'], cs_str(r['name']), r['percent'], cs_str(r['tier'])))
    out += ['        };', '        public static Reward[] Rewards =', '        {']
    for r in load('mission_rewards.json')['rows']:
        out.append('            new Reward { Mission = %s, Rank = %s, Code = 0x%s, Name = %s },' % (cs_str(r['mission']), cs_str(r['rank']), r['item'], cs_str(r['name'])))
    out += ['        };', '        public static readonly ItemDetail[] ItemDetails =', '        {']
    for r in load('item_details.json')['rows']:
        out.append('            new ItemDetail { Code = 0x%s, Detail = %s, Tail = %s, Equip = %s, PpSeconds = %d, GrindPp = %s, GrindAtp = %s },' % (r['item'], cs_str(r['detail']), cs_str(r['tail']), cs_str(r['equip']), r['pp_seconds'], cs_str(r['grind_pp']), cs_str(r['grind_atp'])))
    # added 2026-12-22: both rule sets, one per job (a job with no row: all 0), and the one class_rules picks as WeaponRanks
    wr = load('weapon_ranks.json')
    rank_jobs = max(r['job'] for r in wr['rows']) + 1
    out += ['        };', '        public const string ClassRules = %s;      // weapon_ranks.json class_rules: aoti or beta' % cs_str(wr['class_rules'])]
    for name, key in (('BetaWeaponRanks', 'ranks'), ('AotiWeaponRanks', 'aoti_ranks')):
        out += ['        public static readonly int[][] %s =' % name, '        {']
        for job in range(rank_jobs):
            row = next((r for r in wr['rows'] if r['job'] == job), None)
            out.append('            new[] { %s },' % ', '.join(str(v) for v in (row[key] if row else [0] * 25)))
        out.append('        };')
    out += ['        public static readonly int[][] WeaponRanks = %s;' % ('AotiWeaponRanks' if wr['class_rules'] == 'aoti' else 'BetaWeaponRanks')]
    out += ['        // race * 2 + sex, then level - 1: { exp, hp, 8 stats }', '        public static readonly int[][][] Levels =', '        {']
    ls = load('levels.json')
    levels = level_set(ls['rows'], 'level', ls.get('aoti_level_cap', 200))      # added 2026-12-22: level_rules picks AOTI's or the beta's
    for key in sorted({r['race'] * 2 + r['sex'] for r in levels}):
        out.append('            new[] {')
        for r in sorted((x for x in levels if x['race'] * 2 + x['sex'] == key), key=lambda x: x['level']):
            out.append('                new[] { %s },' % ', '.join(str(v) for v in [r['exp'], r['hp']] + r['stats']))
        out.append('            },')
    out += ['        };', '        public static readonly Consumable[] Consumables =', '        {']
    for r in load('consumables.json')['rows']:
        out.append('            new Consumable { Name = %s, Code = 0x%s, Heal = %d, Percent = %s, Revive = %s, HealsHp = %s, Near = %s, Cures = %s, Ailment = 0x%s, Level = %d },' % (
            cs_str(r['name']), r['item'], r['heal'], *(str(r[k]).lower() for k in ('percent', 'revive', 'heals_hp', 'near', 'cures')), r['ailment'], r['level']))
    out += ['        };', '        /// <summary>sheets/player_traps.json: a trap\'s strength, and whether the creature\'s DFP counts (added 2026-12-26).</summary>',
            '        public static readonly System.Collections.Generic.Dictionary<uint, (int Power, bool PastDefence)> PlayerTraps = new System.Collections.Generic.Dictionary<uint, (int, bool)> { %s };' % ', '.join('{ 0x%s, (%d, %s) }' % (r['code'], r['power'], 'true' if r['past_defence'] else 'false') for r in load('player_traps.json')['rows']),
            '        public static readonly StackLimit[] StackLimits =', '        {']
    for r in load('stack_limits.json')['rows']:
        out.append('            new StackLimit { Id = %s, Prefix = %s, Max = %d, NewStack = %s },' % (cs_str(r['id']), cs_str(r['item']), r['max'], str(r['new_stack']).lower()))
    out += ['        };', '        public const double GrindChanceWaitSeconds = %s;' % repr(float(load('grind_rates.json')['chance_wait_seconds']))]
    gr = load('grind_rates.json')
    out += ['        public const bool GrindReloadAfterEvery = %s;      // grind_rates bag_refresh_after_grind (creator 2026-11-27: no reload during a grind)' % ('true' if gr['bag_refresh_after_grind'] else 'false'),
            '        public const double GrindBagRefreshSeconds = %s;' % repr(float(gr['bag_refresh_seconds'])), '        public const double ShopBagRefreshSeconds = %s;' % repr(float(gr['shop_refresh_seconds'])),
            '        public const bool ShopReloadAfter = %s;      // grind_rates shop_refresh_after (creator 2026-11-27: no reload after a shop)' % ('true' if gr['shop_refresh_after'] else 'false'),
            '        public const bool LearnReloadAfter = %s;      // grind_rates learn_refresh_after (creator 2026-11-29: no reload after learning an art)' % ('true' if gr['learn_refresh_after'] else 'false'),
            '        public const bool ArtLevelReload = %s;      // grind_rates art_level_reload (creator 2026-11-29: arts level up from use, at once)' % ('true' if gr['art_level_reload'] else 'false')]
    out += ['        public const double GrindCriticalPercent = %s;' % repr(float(gr['critical_percent'])),
            '        public const int GrindCriticalLimit = %d, GrindCriticalAtpTimes = %d, GrindCriticalElementPercent = %d;' % (gr['critical_limit'], gr['critical_atp_times'], gr['critical_element_percent'])]
    out += ['        public static readonly GrindRate[] GrindRates =', '        {']
    for r in sorted(load('grind_rates.json')['rows'], key=lambda x: x['plus']):
        out.append('            new GrindRate { Id = %s, Plus = %d, Strength = %d, FirstPercent = %d, HighPercent = %d, HighBelow = %d, LowPercent = %d, NoneFrom = %d },' % (
            cs_str(r['id']), r['plus'], r['strength'], r['first_percent'], r['high_percent'], r['high_below'], r['low_percent'], r['none_from']))
    out += ['        };', '        public static readonly Bullet[] Bullets =', '        {']
    for r in sorted(load('bullets.json')['rows'], key=lambda x: x['family']):
        out.append('            new Bullet { Family = %d, AttackPercent = %d, AccuracyPercent = %d, Row = %s },' % (
            r['family'], r['attack_percent'], r['accuracy_percent'], cs_str(bullet_row(r))))
    out += ['        };', '        public static readonly PhotonArt[] PhotonArts =', '        {']
    for r in load('photon_arts.json')['rows']:
        out.append('            new PhotonArt { Id = %s, Name = %s, Code = 0x%s, Disk = 0x%s, Family = %d, Kind = %d, MaxLevel = %d, Starter = %s, Bullet = %s, Technic = %s, Tiers = new[] { %s } },' % (
            cs_str(r['id']), cs_str(r['name']), r['code'].upper(), r['disk'].upper(), r['family'], r['kind'], r['max_level'], str(r['starter']).lower(),
            str(r['category'] == 'bullet').lower(), str(r['category'] == 'technic').lower(), ', '.join(art_tier(x, r['category']) for x in r['tiers'])))
    # added 2026-12-22: the beta rules' caps (one technic cap for both groups) and AOTI's (aoti), and the set weapon_ranks.json class_rules picks
    caps = load('art_caps.json')
    out += ['        };', '        public static readonly ArtCap[] BetaArtCaps =', '        {']
    for r in caps['rows']:
        out.append('            new ArtCap { Job = %d, Class = %s, SkillCap = %d, BulletCap = %d, TechnicCap = %d, SupportCap = %d },' % (r['job'], cs_str(r['class']), r['skill_cap'], r['bullet_cap'], r['technic_cap'], r['technic_cap']))
    out += ['        };', '        public static readonly ArtCap[] AotiArtCaps =', '        {']
    for r in caps['rows']:
        a = r['aoti']
        out.append('            new ArtCap { Job = %d, Class = %s, SkillCap = %d, BulletCap = %d, TechnicCap = %d, SupportCap = %d },' % (r['job'], cs_str(r['class']), a['skill'], a['bullet'], a['attack_technic'], a['support_technic']))
    out += ['        };', '        public static readonly ArtCap[] ArtCaps = %s;' % ('AotiArtCaps' if load('weapon_ranks.json')['class_rules'] == 'aoti' else 'BetaArtCaps')]
    support = [r['code'].upper() for r in load('photon_arts.json')['rows'] if r['category'] == 'technic' and r['name'] in caps['support_technics']]
    out += ['        public static readonly uint[] SupportTechnics = { %s };      // art_caps.json support_technics' % ', '.join('0x' + c for c in support)]
    out += ['        public static readonly ClassPick[] ClassPicks =', '        {']
    for r in load('class_picks.json')['rows']:
        out.append('            new ClassPick { Id = %s, Name = %s, Text = %s, StartsWith = %s, Job = %d, Quest = %d, ChangePrice = %d, FirstPick = %s, Items = new uint[] { %s }, Counts = new int[] { %s }, ItemNames = new string[] { %s }, Arts = new uint[] { %s }, NeedJobs = new int[] { %s }, NeedLevels = new int[] { %s } },' % (
            cs_str(r['id']), cs_str(r['name']), cs_str(r['text']).replace('\n', '\\n'), cs_str(r['starts_with']).replace('\n', '\\n'), r['job'], r['quest'], r['change_price'], 'true' if r['first_pick'] else 'false',
            ', '.join('0x' + i['item'].upper() for i in r['items']), ', '.join(str(i['count']) for i in r['items']), ', '.join(cs_str(i['name']) for i in r['items']),
            ', '.join('0x' + a.upper() for a in r['arts']), ', '.join(str(n['job']) for n in r.get('needs', [])), ', '.join(str(n['level']) for n in r.get('needs', []))))
    out += ['        };', '        public static readonly Restore[] Restores =', '        {']
    for r in load('restores.json')['rows']:
        out.append('            new Restore { Id = %s, Xuid = %s, Character = %s, Give = %s, Item = 0x%s, Name = %s, Count = %d },' % (
            cs_str(r['id']), cs_str(r['xuid']), cs_str(r['character']), cs_str(r['give']), r['item'].upper(), cs_str(r['name']), r['count']))
    out += ['        };', '        public static readonly DamageRule[] DamageRules =', '        {']
    for r in load('damage_rules.json')['rows']:
        out.append('            new DamageRule { Id = %s, Value = %s },' % (cs_str(r['id']), repr(float(r['value']))))
    out += ['        };', '        public static readonly RankTime[] RankTimes =', '        {']
    for r in load('rank_times.json')['rows']:
        out.append('            new RankTime { Rank = %s, MinScore = %d, MissionPoints = %d },' % (cs_str(r['rank']), r['min_score'], r['mission_points']))
    out += ['        };', '        public static readonly ScoreRow[] ScoreRows =', '        {']
    for r in load('mission_score.json')['rows']:
        out.append('            new ScoreRow { Id = %s, Label = %s, Kind = %s, Points = %d, Step = %d, Limit = %d },' % (cs_str(r['id']), cs_str(r['label']), cs_str(r['kind']), r['points'], r['step'], r['limit']))
    class_levels = level_set(load('class_levels.json')['rows'], 'class_level', 30)      # added 2026-12-22: levels.json level_rules picks the set
    out += ['        };', '        public const string LevelRules = %s;      // levels.json level_rules: aoti or beta (added 2026-12-22)' % cs_str(level_rules()),
            '        public const int LevelCap = %d, ClassLevelCap = %d;      // the highest level and class level under LevelRules' % (
                max(r['level'] for r in levels), max(r['class_level'] for r in class_levels)),
            '        public const int AotiLevelCap = %d, SegaLevelCap = %d, BetaLevelCap = %d, AotiClassLevelCap = %d, BetaClassLevelCap = %d;      // both sets, for dev/Level Rules.json' % (
                min(ls.get('aoti_level_cap', 200), max(r['level'] for r in ls['rows'])), max(r['level'] for r in ls['rows'] if not r.get('made')), max(r['level'] for r in ls['rows'] if r['in_beta']),
                max(r['class_level'] for r in load('class_levels.json')['rows']), max(r['class_level'] for r in load('class_levels.json')['rows'] if r['in_beta'])),
            "        // each class's levels in order, from class_levels.json", '        public static readonly ClassLevel[] ClassLevels =', '        {']
    for r in sorted(class_levels, key=lambda x: (x['job'], x['class_level'])):
        out.append('            new ClassLevel { Job = %d, Level = %d, Points = %d, HpRate = %d, StatRates = new[] { %s }, RaceRates = new[] { %s } },' % (
            r['job'], r['class_level'], r['points'], r['hp_rate'], ', '.join(str(v) for v in r['stat_rates']), ', '.join(str(v) for v in r['race_rates'])))
    out += ['        };', '        /// <summary>sheets/map_objects.json: the kinds of object a beta map carries, by obj_param row range (the Level Editor\'s Map objects).</summary>',
            '        public sealed class MapObjectKind { public string Id, Label, Tool; public int First, Last, ModelBase, ObjType, ParamSize; }',
            '        /// <summary>A Map object a mission places (the Level Editor\'s Map object tool): its kind (MapObjectKinds), model, spot and size.</summary>',
            '        public sealed class Thing { public string Id, Place, Kind; public int Model; public float X, Y, Z, Ry, Scale; }',
            '        public static Thing[] Things = new Thing[0];',
            '        public static readonly MapObjectKind[] MapObjectKinds =', '        {']
    for r in load('map_objects.json')['rows']:
        out.append('            new MapObjectKind { Id = %s, Label = %s, Tool = %s, First = %d, Last = %d, ModelBase = %d, ObjType = %d, ParamSize = %d },' % (cs_str(r['id']), cs_str(r['label']), cs_str(r['tool']), r['first_row'], r['last_row'], r['model_base'], r['obj_type'], r['param_size']))
    out += ['        };']
    # sheets/lobby_decorations.json (added 2026-12-22): the client's 16 decorations, the host's picks (all / a lobby id), the date calendar
    ld = load('lobby_decorations.json')
    out += ['        /// <summary>sheets/lobby_decorations.json: one of the client\'s 16 lobby decorations (82719BD8; 82223C48 loads DATA/Object/xf_ob_&lt;name&gt;.nbl for index 0-15).</summary>',
            '        public sealed class Decoration { public int Index; public string Name, File; public bool InBeta, Aoti; }',
            '        /// <summary>A date range (both days included) the date pick gives a decoration.</summary>',
            '        public sealed class DecorationDate { public int FromMonth, FromDay, ToMonth, ToDay; public string Decoration; }',
            '        public static readonly Decoration[] Decorations =', '        {']
    for d in ld['decorations']:
        out.append('            new Decoration { Index = %d, Name = %s, File = %s, InBeta = %s, Aoti = %s },' % (d['index'], cs_str(d['name']), cs_str(d['file']), 'true' if d['in_beta'] else 'false', 'true' if d['aoti'] else 'false'))
    out += ['        };', '        /// <summary>The host\'s picks: "all" or a zones.json lobby id -> none, date or a decoration name.</summary>',
            '        public static readonly System.Collections.Generic.Dictionary<string, string> DecorationPicks = new System.Collections.Generic.Dictionary<string, string>', '        {']
    for r in ld['rows']:
        out.append('            { %s, %s },' % (cs_str(r['id']), cs_str(r['value'])))
    out += ['        };', '        public static readonly DecorationDate[] DecorationCalendar =', '        {']
    for c in ld['calendar']:
        fm, fd = (int(x) for x in c['from'].split('-'))
        tm, td = (int(x) for x in c['to'].split('-'))
        out.append('            new DecorationDate { FromMonth = %d, FromDay = %d, ToMonth = %d, ToDay = %d, Decoration = %s },' % (fm, fd, tm, td, cs_str(c['decoration'])))
    out += ['        };']
    # sheets/season_enemies.json (added 2026-12-23): the season number of 1005 +0x508 and the enemy rows 823D2DA8 swaps for it
    se = load('season_enemies.json')
    out += ['        /// <summary>sheets/season_enemies.json: the season numbers, and the EnemyLVTable row each swaps for another (823D2DA8).</summary>',
            '        public sealed class Season { public int Number, FromRow, ToRow; public string Id; }',
            '        public sealed class SeasonDate { public int FromMonth, FromDay, ToMonth, ToDay; public string Season; }',
            '        public const string SeasonPick = %s;' % cs_str(next(r['value'] for r in se['rows'] if r['id'] == 'season')),
            '        public static readonly Season[] Seasons =', '        {']
    for s in se['seasons']:
        out.append('            new Season { Number = %d, Id = %s, FromRow = %d, ToRow = %d },' % (s['number'], cs_str(s['id']), s['from_row'], s['to_row']))
    out += ['        };', '        public static readonly SeasonDate[] SeasonCalendar =', '        {']
    for c in se['calendar']:
        fm, fd = (int(x) for x in c['from'].split('-'))
        tm, td = (int(x) for x in c['to'].split('-'))
        out.append('            new SeasonDate { FromMonth = %d, FromDay = %d, ToMonth = %d, ToDay = %d, Season = %s },' % (fm, fd, tm, td, cs_str(c['season'])))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_infinity_ranks():
    """Clad 6's (Infinity) missions with the PSP's own ranks, rating and pay (added 2026-12-25)."""
    d = load('infinity_ranks.json'); ints = lambda v: 'new[] { %s }' % ', '.join(str(x) for x in v); b = lambda v: 'true' if v else 'false'
    out = [HEADER.format('infinity_ranks.json'), 'using PsuServer.Data;', 'namespace PsuServer.Generated', '{', '    public static class InfinityRankRows', '    {',
           '        public static readonly bool On = %s, CFirst = %s, Rating = %s;' % (b(d['on']), b(d['c_first']), b(d['rating'])),
           '        public const string Letter = "%s"; public const int LateSeconds = %d;' % (''.join('\\u%04X' % ord(c) for c in d['letter']), d['late_seconds']),
           '        public static readonly InfinityRanks.Row[] Rows =', '        {']
    for r in d['rows']:
        out.append('            new InfinityRanks.Row { Mission = %s, Bands = %s, Points = new[] { %s }, Meseta = new[] { %s }, Lines = new[] { %s } },' % (cs_str(r['mission']), ints(r['bands']), ', '.join(map(ints, r['points'])), ', '.join(map(ints, r['meseta'])),
            ', '.join('new InfinityRanks.Line { Label = %s, Kind = %s, Most = %d, Least = %d, Each = %d, Of = %s }' % (cs_str(l['label']), cs_str(l['kind']), l['most'], l['least'], l['each'], ints(l['of'])) for l in r['lines'])))
    return '\n'.join(out + ['        };', '    }', '}']) + '\n'


def gen_infinity_discs():
    """Mission Discs and the Code counter that takes them (added 2026-12-25)."""
    d = load('infinity_discs.json'); door = d['door']; menus = load('counter_menu.json')
    f = lambda v: ', '.join('%sf' % x for x in v)
    menu = [r['id'] for r in menus['rows']].index(d['menu']) + 1 if menus['on'] else 0      # as gen_counters numbers them
    out = [HEADER.format('infinity_discs.json'), 'using PsuServer.Data;', 'namespace PsuServer.Generated', '{', '    public static class InfinityDiscRows', '    {',
           '        public static readonly bool On = %s;' % ('true' if d['on'] else 'false'),
           '        public const uint Item = 0x%s; public const string ItemName = %s, Title = %s;' % (d['item'], cs_str(d['item_name']), cs_str(d['title'])),
           '        public const int Counter = %d, AtCounter = %d, Menu = %d, Most = %d;' % (d['counter'], d['at_counter'], menu, d['most']),
           '        public static readonly double[] Chance = { %s };' % ', '.join(str(x) for x in d['chance']),
           '        public static readonly Zones.Door Door = new Zones.Door { Id = "door-code-counter", Place = %s, Only = "always", Counter = %d, Entry = %d, Anim = 0, Button = true, X = %sf, Y = %sf, Z = %sf, Box = new float[] { %s }, Move = new float[] { 0, 0, 0 }, CameraBox = new float[] { %s }, CameraMove = new float[] { 0, 0, 0 }, BackX = %sf, BackY = %sf, BackZ = %sf, BackDir = %sf };' % (
               (cs_str(door['place']), d['counter'], door['entry']) + tuple(door['pos']) + (f(door['box']), f(door['box'])) + tuple(door['back']) + (door['back_dir'],)),
           '        public static readonly InfinityDiscs.Boss[] Bosses =', '        {']
    out += ['            new InfinityDiscs.Boss { Number = %d, Name = %s, Mission = %s },' % (r['boss'], cs_str(r['name']), cs_str(r['mission']) if r['mission'] else 'null') for r in d['rows']]
    out += ['        };', '        /// <summary>Each disc of the PSP: its area, its boss, its creatures.</summary>',
            '        public static readonly int[][] Discs = { %s };' % ', '.join('new[] { %d, %d, %d }' % tuple(x) for x in d['discs']), '    }', '}']
    return '\n'.join(out) + '\n'


def gen_new_class():
    """Braver, the type that is only had in Clad 6 (sheets/new_class.json; added 2026-12-26)."""
    v = {r['id']: r['value'] for r in load('new_class.json')['rows']}
    yes = lambda k: 'true' if v[k] else 'false'
    return '\n'.join([HEADER.format('new_class.json'), 'using System.Collections.Generic;', 'namespace PsuServer.Generated', '{', '    public static class NewClassRow', '    {',
        '        public static readonly bool On = %s, KeepOutside = %s, LineShields = %s;' % (yes('on'), yes('keep_outside'), yes('line_shields')),
        '        public const int Job = %d;' % v['job'], '        public const string Name = %s;' % cs_str(v['name']),
        '        public static readonly int Price = %d, PriceBack = %d;' % (v['price'], v['price_back']),
        '        public static readonly HashSet<string> Places = new HashSet<string> { %s };' % ', '.join(cs_str(x) for x in v['places']),
        '        public static readonly HashSet<int> Counters = new HashSet<int> { %s };' % ', '.join(str(x) for x in v['counters']),
        '        /// <summary>What its clerk offers; no class_picks row, so nothing else that lists the types has it.</summary>',
        '        public static readonly Zones.ClassPick Pick = new Zones.ClassPick { Id = "new-class", Name = Name, Text = %s, StartsWith = "", Job = Job, ChangePrice = %d, Items = new uint[0], Counts = new int[0], ItemNames = new string[0], Arts = new uint[0], NeedJobs = new int[] { %s }, NeedLevels = new int[] { %s } };' % (
            cs_str(v['description']['AE']), v['price'], ', '.join(str(n['job']) for n in v['needs']), ', '.join(str(n['level']) for n in v['needs'])),
        '    }', '}']) + '\n'


def gen_unused_weapons():
    """The weapons Sega left unused: what creatures drop of them, and what is off sale while the sheet's on is 0 (added 2026-12-26). Their stats are rows of item_details like any weapon's."""
    d = load('unused_weapons.json'); rows = [r for r in d['rows'] if r['install']]; have = {r['code'] for r in rows} | {r['board']['code'] for r in rows if 'board' in r}
    out = [HEADER.format('unused_weapons.json'), 'using System.Collections.Generic;', 'namespace PsuServer.Generated', '{', '    public static class UnusedWeaponRows', '    {',
           '        public static readonly bool On = %s;' % ('true' if d['on'] else 'false'),
           '        /// <summary>The weapons and their synthesis boards.</summary>',
           '        public static readonly HashSet<uint> Codes = new HashSet<uint> { %s };' % ', '.join('0x' + c for c in sorted(have)),
           '        public sealed class Drop { public string From, Name; public uint Code; public double Percent; public int Level; }',
           '        public static readonly Drop[] Drops =', '        {']
    out += ['            new Drop { From = %s, Name = %s, Code = 0x%s, Percent = %s, Level = %d },' % (cs_str(r['from']), cs_str(r['name']), r['item'], float(r['percent']), r['level'])
            for r in d['drops'] if r['item'] in have or r['item'][:2] not in ('01', '0d')]
    return '\n'.join(out + ['        };', '    }', '}']) + '\n'


def gen_counters():
    out = [HEADER.format('counters.json and missions.json'), 'namespace PsuServer.Generated', '{',
           '    public static class Counters', '    {',
           '        public sealed class Row { public string Id, City, Name, Text, List; public int Number, MissionsFrom, Background, CursorX, CursorY; public int? MovedTo; public string[] Missions = new string[0]; public bool BackHere, InOrder; }',
           '        /// <summary>A menu in a counter\'s list (sheets/counter_menu.json, added 2026-12-25): In is the menu it stands in (0 the first window), Art its planet picture (-1 none of its own).</summary>',
           '        public sealed class Menu { public string Name, Text; public int Counter, Number, In, Art; public string[] Missions; public bool KeepEmpty; }',
           '        public sealed class Mission { public string Id, City, Group, Rank, Title, Location, Orders, ClearText; public int Counter, Order, Quest, RequiredLevel, EnemyLevel, Difficulty, PartyMin, PartyMax, Reward, HpPercent, DamagePercent, ExpPercent; }',
           '        /// <summary>sheets/guardians_counter.json: the GUARDIANS counter\'s choices (kind section) and its lessons (kind lesson).</summary>',
           '        public sealed class Guardian { public string Id, Kind, Title, Text, More, Chat, Door; public string[] Talk; public int Order, Quest; }',
           '        public static readonly Guardian[] Guardians =', '        {']
    esc = lambda t: cs_str(t).replace('\n', '\\n')
    strs = lambda xs: 'new string[] { ' + ', '.join(esc(x) for x in xs) + ' }'
    for r in sorted(load('guardians_counter.json')['rows'], key=lambda r: (r['kind'] != 'section', r['order'])):
        out.append('            new Guardian { Id = %s, Kind = %s, Title = %s, Text = %s, More = %s, Chat = %s, Door = %s, Talk = %s, Order = %d, Quest = %d },' % (
            cs_str(r['id']), cs_str(r['kind']), cs_str(r['title']), esc(r['text']), esc(r['more']), cs_str(r['chat']), cs_str(r['door']), strs(r['talk']), r['order'], r['quest']))
    out += ['        };',
            '        /// <summary>sheets/talk_npcs.json: people you talk to (the zone script runs EVENT.coli_unit&lt;map&gt;_npc&lt;talk&gt;).</summary>',
            '        public sealed class TalkNpc { public string Id, Place, LobbyNpc, Greeting, Menu; public int Talk, Model; public float X, Y, Z, Ry, Radius; public string[] CounterDoors; public string[][] CounterTalk; }',
            '        public static readonly TalkNpc[] TalkNpcs =', '        {']
    own = {r['id']: r['value'] for r in load('new_class.json')['rows']}      # Clad 6's own type clerk (added 2026-12-26): not there while the type is off, and her last words only while they are true
    for r in load('talk_npcs.json')['rows']:
        if r['id'] == own['npc']:
            if not own['on']:
                continue
            if not own['keep_outside']:
                r = dict(r, counter_lines=[[k, pages + [own['away_line']] if k == 'type-window' else pages] for k, pages in r['counter_lines']])
        out.append('            new TalkNpc { Id = %s, Place = %s, LobbyNpc = %s, Greeting = %s, Menu = %s, Talk = %d, Model = %d, X = %rf, Y = %rf, Z = %rf, Ry = %rf, Radius = %rf, CounterDoors = %s, CounterTalk = new string[][] { %s } },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['lobby_npc']), esc(r['greeting']), cs_str(r['menu']), r['talk'], r['model'],
            float(r['pos'][0]), float(r['pos'][1]), float(r['pos'][2]), float(r['ry']), float(r['radius']),
            strs([c[0] for c in r['counter_lines']]), ', '.join(strs(c[1]) for c in r['counter_lines'])))
    out += ['        };',
            '        /// <summary>sheets/talk_menus.json: the choice windows a talking NPC shows. Labels[i] does Does[i] (menu:, list:, lesson:, leave).</summary>',
            '        public sealed class TalkMenu { public string Id, Npc, Question, Back; public string[] Labels, Does; }',
            '        public static TalkMenu[] TalkMenus =', '        {']
    for r in load('talk_menus.json')['rows']:
        out.append('            new TalkMenu { Id = %s, Npc = %s, Question = %s, Back = %s, Labels = %s, Does = %s },' % (
            cs_str(r['id']), cs_str(r['npc']), esc(r['question']), cs_str(r['back']), strs([c[0] for c in r['choices']]), strs([c[1] for c in r['choices']])))
    tw = {r['id']: r['value'] for r in load('type_window.json')['rows']}
    out += ['        };',
            '        /// <summary>sheets/type_window.json: the script call that opens the type change window of the game, and the rows of its table.</summary>',
            '        public const int TypeWindowSyscall = %d, TypeWindowRows = %d;' % (tw['syscall'], tw['rows']),
            "        public const bool TypeWindowAnyPlace = %s;      // type_window.json any_place: the beta's own Type Counters list types too" % ('true' if tw['any_place'] else 'false'),
           '        public static Row[] Rows =', '        {']
    for r in load('counters.json')['rows']:
        out.append('            new Row { Id = %s, City = %s, Name = %s, Text = %s, List = %s, Number = %d, MissionsFrom = %d, Background = %d, CursorX = %d, CursorY = %d%s },' % (
            cs_str(r['id']), cs_str(r['city']), cs_str(r['name']).replace('\n', '\\n'), cs_str(r['text']).replace('\n', '\\n'), cs_str(r['list']), r['counter'], r['missions_from'], r['background'], r['cursor'][0], r['cursor'][1],
            ('' if r.get('moved_to') is None else ', MovedTo = %d' % r['moved_to']) + ('' if not r['missions'] else ', Missions = ' + strs(r['missions'])) + (', BackHere = true' if r.get('back_here') else '') + (', InOrder = true' if r.get('in_order') else '')))
    menus = load('counter_menu.json')
    out += ['        };', '        /// <summary>A kind\'s missions come only when it is picked (counter_menu.json own_lists).</summary>', '        public const bool OwnLists = %s;' % ('true' if menus['own_lists'] else 'false'),
            '        public static readonly Menu[] Menus =', '        {']
    number = {r['id']: i + 1 for i, r in enumerate(menus['rows'])}
    for r in sorted(menus['rows'] if menus['on'] else [], key=lambda r: (r['counter'], r['order'])):
        out.append('            new Menu { Counter = %d, Number = %d, In = %d, Name = %s, Text = %s, Art = %d, KeepEmpty = %s, Missions = %s },' % (
            r['counter'], number[r['id']], number.get(r['in'], 0), cs_str(r['name']), cs_str(r['text']).replace('\n', '\\n'), -1 if r['background'] is None else r['background'], 'true' if r['keep_empty'] else 'false', strs(r['missions'])))
    out += ['        };', '        public static Mission[] Missions =', '        {']
    for r in load('missions.json')['rows']:
        out.append('            new Mission { Id = %s, City = %s, Group = %s, Rank = %s, Title = %s, Location = %s, Orders = %s, ClearText = %s, Counter = %d, Order = %d, Quest = %d, RequiredLevel = %d, EnemyLevel = %d, Difficulty = %d, PartyMin = %d, PartyMax = %d, Reward = %d, HpPercent = %d, DamagePercent = %d, ExpPercent = %d },' % (
            cs_str(r['id']), cs_str(r['city']), cs_str(r['group']), cs_str(r['rank']), cs_str(r['title']), cs_str(r['location']), cs_str(r['orders']), cs_str(r['clear_text']), r['counter'], r['order'], r['quest'],
            r['required_level'], r['enemy_level'], r['difficulty'], r['party_min'], r['party_max'], r['reward'], r['hp_percent'], r['damage_percent'], r['exp_percent']))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_room_data():
    sheet = load('room_data.json')
    def fills(packet):
        lines = []
        for r in sheet['rows']:
            if r['packet'] != packet:
                continue
            at = r['off'] - 0x34
            if r['fill'] == 'owner-name':
                lines.append('            W.Utf16(b, %d, ownerName, %d);' % (at, r['size']))
            elif r['fill'] == 'mag-name':
                lines.append('            W.Utf16(b, %d, magName, %d);' % (at, r['size']))
            elif r['fill'] == 'mag-form':
                lines.append('            W.U16(b, %d, (ushort)magForm);' % at)
            elif r['fill'] == 'mag-level':
                lines.append('            W.U16(b, %d, (ushort)magLevel);' % at)
            elif r['fill'] == 'mag-stats':
                lines.append('            for (int i = 0; i < %d && i < magStats.Length; i++) W.U16(b, %d + i * 2, (ushort)magStats[i]);' % (r['size'] // 2, at))
            elif r['fill'] == 'mag-meseta':
                lines.append('            W.U32(b, %d, (uint)magMeseta);' % at)
            elif r['fill'] == 'mag-flag':
                lines.append('            W.U16(b, %d, (ushort)(magName.Length > 0 ? 1 : 0));' % at)
            elif r['fill'] == 'mag-text':
                lines.append('            W.Bytes(b, %d, magText, %d);' % (at, r['size']))
            elif r['fill'] == 'capacity':
                lines.append('            W.U16(b, %d, Capacity);' % at)
            elif r['fill'] == 'ff':
                lines.append('            for (int i = 0; i < %d; i++) b[%d + i] = 0xFF;' % (r['size'], at))
            elif r['fill'] == 'room-goods':      # added 2026-12-22: the placed goods' objpack entries, FF empty
                lines.append('            for (int i = 0; i < %d; i++) b[%d + i] = goods != null && i < goods.Length ? goods[i] : (byte)0xFF;      // Your Room\'s goods' % (r['size'], at))
            elif r['fill'] == 'stored-count':
                lines.append('            W.U32(b, %d, (uint)storedCount);' % at)
            elif r['fill'] == 'mag-boards':
                lines.append('            if (magBoards != null) W.Bytes(b, %d, magBoards, System.Math.Min(magBoards.Length, %d));      // the mag\'s synthesis board box' % (at, r['size']))
            elif r['fill'] == 'stored-items':
                lines.append('            W.Bytes(b, %d, stored, stored.Length);      // %d bytes each' % (at, r['size']))
        return lines
    out = [HEADER.format('room_data.json'), 'namespace PsuServer.Generated', '{',
           '    using PsuServer.Net;', '', '    public static class RoomFile', '    {',
           '        const int Start = 0x34, RoomEnd = 0x%X, StorageEnd = 0x%X;' % (ROOM_DATA_END, ROOM_STORAGE_END),
           '        const ushort Capacity = 300;',
           '        public static byte[] Room(string ownerName, string magName, long magMeseta, int magForm, int magLevel, int[] magStats, byte[] magBoards = null, byte[] goods = null)', '        {',
           '            var b = new byte[RoomEnd - Start];'] + fills('1327') + ['            return b;', '        }', '',
           '        public const int StoredBytes = %d;' % next(r['size'] for r in sheet['rows'] if r['fill'] == 'stored-items'),
           '        public static byte[] Storage(byte[] magText, int storedCount, byte[] stored)', '        {',
           '            var b = new byte[StorageEnd - Start + stored.Length];'] + fills('130A') + ['            return b;', '        }', '    }', '']
    ms = load('mag_storage.json')
    out += ['    /// <summary>From sheets/mag_storage.json: the mag storage\'s database and Your Room\'s actions (C2S 130D kinds).</summary>',
            '    public static class MagActs', '    {',
            '        public const string Database = %s, MagDoc = %s, StorageField = %s, MesetaField = %s;      // one database for every mag (<mongo_db> + Database), a collection per player holding one mag document' % (cs_str(ms['database']), cs_str(ms['mag_doc']), cs_str(ms['storage_field']), cs_str(ms['meseta_field'])),
            '        public const string OldDatabase = %s, OldFeedsDatabase = %s, OldSharedDatabase = %s;      // 0.6.205-0.6.211, moved in once at start' % (cs_str(ms['old_database']), cs_str(ms['old_feeds_database']), cs_str(ms['old_shared_database'])),
            '        public const long MesetaMax = %d;' % ms['meseta_max'],
            '        public const string BoardsField = %s; public const int BoardSlots = %d, MaterialSlots = %d; public static readonly int[] InsertBoardKinds = { %s };      // mag_storage.json boards' % (
                cs_str(ms['boards_field']), ms['board_slots'], ms['material_slots'], ', '.join(str(k) for k in ms['insert_board_kinds'])),
            '        public const int FeedKind = %d, FeedReadyKind = %d, LevelMax = %d, StatMax = %d;' % (ms['feed_kind'], ms['feed_ready_kind'], ms['level_max'], ms['stat_max']),
            '        public const string FeedsCollection = %s;' % cs_str(ms['feeds_collection']),
            '        public const string PartnerCardsCollection = %s, PartnerCardsDoc = %s;      // <mongo_db> / this / this: everyone’s partner cards (mag_storage.json)' % (cs_str(ms['partner_cards_collection']), cs_str(ms['partner_cards_doc'])),
            '        public sealed class Feed { public string Id, Prefix, Name; public int[] Gains; }',
            '        /// <summary>From sheets/mag_feeds.json: what one fed item gives, by item code prefix (stat1-stat5, 100 points = a level).</summary>',
            '        public static readonly Feed[] Feeds =', '        {'] + [
            '            new Feed { Id = %s, Prefix = %s, Name = %s, Gains = new[] { %d, %d, %d, %d, %d } },' % (cs_str(f['id']), cs_str(f['prefix']), cs_str(f['name']), f['stat1'], f['stat2'], f['stat3'], f['stat4'], f['stat5'])
            for f in load('mag_feeds.json')['rows']] + ['        };',
            '        /// <summary>sheets/mag_feeds.json old_seed: the 0.6.211 rows; a MongoDB feed table still exactly these is rewritten from Feeds once.</summary>',
            '        public static readonly Feed[] OldFeeds =', '        {'] + [
            '            new Feed { Id = %s, Prefix = %s, Name = %s, Gains = new[] { %d, %d, %d, %d, %d } },' % (cs_str(f['id']), cs_str(f['prefix']), cs_str(f['name']), f['stat1'], f['stat2'], f['stat3'], f['stat4'], f['stat5'])
            for f in load('mag_feeds.json')['old_seed']] + ['        };',
            '        public sealed class Evolution { public string Id, Lead, Armor; public int Form, Level, CombatAtLeast; public int[] From; public bool Partner; }',
            '        public const uint CardGidBase = 0x%X; public const byte CardRace = %d, CardSex = %d; public const string CardComment = %s;      // mag_evolution.json card: the mag partner card' % (int(load('mag_evolution.json')['card']['gid_base'], 16), load('mag_evolution.json')['card']['race'], load('mag_evolution.json')['card']['sex'], cs_str(load('mag_evolution.json')['card']['comment'])),
            '        public const ushort PartyNpcId = %d; public const byte PartySlotKind = %d, PartyOnline = %d; public const uint PartySlotHead = 0x%X;      // mag_evolution.json party: the mag in a party slot' % (load('mag_evolution.json')['party']['npc_id'], load('mag_evolution.json')['party']['slot_kind'], load('mag_evolution.json')['party']['online'], int(load('mag_evolution.json')['party']['slot_head'], 16)),
            '        public const int PartyCreateSyscall = %d, PartyTeamSyscall = %d, PartyTeamSlot = %d; public const float PartyBeside = %sf;      // mag_evolution.json party: the mag in a mission' % (load('mag_evolution.json')['party']['create_syscall'], load('mag_evolution.json')['party']['team_syscall'], load('mag_evolution.json')['party']['team_slot'], repr(float(load('mag_evolution.json')['party']['beside']))),
            '        public const int PartyApcFlagAt = %d, PartyApcNpcAt = %d; public static readonly ushort[] PartyObjectIds = { %s }; public const string PartyLook = %s;      // mag_evolution.json party: the partner 0201' % (load('mag_evolution.json')['party']['apc_flag_at'], load('mag_evolution.json')['party']['apc_npc_at'], ', '.join(str(x) for x in load('mag_evolution.json')['party']['object_ids']), cs_str(load('mag_evolution.json')['party']['look'])),
            '        public static readonly (uint Code, string Name, int Count, bool Worn)[] PartyKit = { %s };      // mag_evolution.json party kit: the mag partner own bag in a mission' % ', '.join(
                '(0x%s, %s, %d, %s)' % (k['item'].upper(), cs_str(k['name']), k['count'], 'true' if k['worn'] else 'false') for k in load('mag_evolution.json')['party']['kit']),
            '        public const float PartySwingReach = %sf; public const int PartySwingSeenSeconds = %d, PartySwingMinMs = %d; public const bool PartySwingSpawnArea = %s;      // mag_evolution.json party swing: the server lands the mag partner hits' % (load('mag_evolution.json')['party']['swing_reach'], load('mag_evolution.json')['party']['swing_seen_seconds'], load('mag_evolution.json')['party']['swing_min_ms'], 'true' if load('mag_evolution.json')['party']['swing_spawn_area'] else 'false'),
            '        public const float PartyShotReach = %sf;      // mag_evolution.json party shot_reach: a shooting or technic mag lands on enemies this far (added 2026-12-22)' % load('mag_evolution.json')['party']['shot_reach'],
            '        public sealed class PartyForm { public int Form; public ushort Npc; public byte Build; public ushort Part; public (uint Code, string Name, int Count, bool Worn)[] Kit; public byte[] Links; }      // Links: the worn rod\'s or wand\'s technics, (number, level - 1) a button (party links_about; added 2026-12-22)',
            '        /// <summary>mag_evolution.json party forms (added 2026-12-22): the beta\'s own partner machine for each combat form, npc 42-71 (Chara/Param/Item_p01-p30), its body part, build byte and kit.</summary>',
            '        public static readonly PartyForm[] PartyForms =', '        {'] + [
            '            new PartyForm { Form = %d, Npc = %d, Build = %d, Part = 0x%04X, Kit = new (uint, string, int, bool)[] { %s }%s },' % (f['form'], f['npc'], f['build'], int(f['part'], 16), ', '.join(
                '(0x%s, %s, %d, %s)' % (k['item'].upper(), cs_str(k['name']), k['count'], 'true' if k['worn'] else 'false') for k in f['kit']),
                ''.join(', Links = new byte[] { %s }' % ', '.join('0x%02X' % b for b in bytes.fromhex(k['links'])) for k in f['kit'] if k.get('links')))
            for f in load('mag_evolution.json')['party']['forms']] + ['        };',
            '        /// <summary>From sheets/mag_evolution.json: one row = one evolution, tried in order after each feed (MagEvolution.Next).</summary>',
            '        public static readonly Evolution[] Evolutions =', '        {'] + [
            '            new Evolution { Id = %s, Form = %d, From = new[] { %s }, Level = %d, Lead = %s, CombatAtLeast = %d, Armor = %s, Partner = %s },' % (cs_str(e['id']), e['form'], ', '.join(str(x) for x in e['from']), e['level'], cs_str(e['lead']), e['combat_at_least'], cs_str(e['armor']), 'true' if e['partner'] else 'false')
            for e in load('mag_evolution.json')['rows']] + ['        };',
            '        public const int Capacity = %d, ReadyKind = %d, ReadyDelayMs = %d;' % (ms['capacity'], ms['ready_kind'], ms['ready_delay_ms']),
            '        public const int JukeboxSongs = %d, JukeboxPlayKind = %d;      // mag_storage.json jukebox' % (ms['jukebox_songs'], ms['jukebox_play_kind']),
            '        public const byte NoPaletteSlot = %d;      // sheets/bag_palette.json: the 0106 Slot a mag take-out carries so the game patch keeps it off the palette' % {r['id']: r['value'] for r in load('bag_palette.json')['rows']}['no_palette_slot'],
            '        public sealed class Act { public string Id, Does; public uint Kind; }',
            '        public static readonly Act[] Rows =', '        {']
    for r in ms['rows']:
        out.append('            new Act { Id = %s, Kind = %d, Does = %s },      // %s' % (cs_str(r['id']), r['kind'], cs_str(r['does']), r['purpose']))
    out += ['        };', '    }']
    sy = load('synthesis.json')
    out += ['', '    /// <summary>From sheets/synthesis.json: the mag synthesis recipes, from the game xf_BoardParam.nbl (tools/synthesis.py).</summary>',
            '    public static class Synthesis', '    {',
            '        public const int SelectKind = %d, MaterialKind = %d, MaterialReplyKind = %d, SuccessPercent = %d;' % (sy['select_kind'], sy['material_kind'], sy['material_reply_kind'], sy['success_percent']),
            '        public static readonly int[] MakeKinds = { %s }, SelectReplyKinds = { %s };' % (', '.join(str(k) for k in sy['make_kinds']), ', '.join(str(k) for k in sy['select_reply_kinds'])),
            '        public const double LevelSpeedPercent = %r, LevelSpeedMaxPercent = %r;      // synthesis.json: a mag level takes this %% off the time, at most this' % (float(sy['level_speed_percent']), float(sy['level_speed_max_percent'])),
            '        public const int ChoiceKind = %d, TakePickKind = %d, DiscardKind = %d, RoomSynthesizingAt = %d, TakeSuccess = %d;' % (sy['choice_kind'], sy['take_pick_kind'], sy['discard_kind'], sy['room_synthesizing_at'], sy['take_success']),
            '        public const bool BoardsKept = %s, BoardStack = %s, MakeAtOnce = %s; public const int BoardStackMax = %d;      // synthesis.json boards_kept, board_stack, make_at_once' % ('true' if sy['boards_kept'] else 'false', 'true' if sy['board_stack'] else 'false', 'true' if sy['make_at_once'] else 'false', sy['board_stack_max']),
            '        /// <summary>synthesis.json first_material_only_before: imported boards that asked for the first of their materials only until 0.6.439 (tools/aoti_boards.py, added 2026-12-26).</summary>',
            '        public static readonly System.Collections.Generic.HashSet<uint> FirstMaterialOnlyBefore = new System.Collections.Generic.HashSet<uint> { %s };' % ', '.join('0x' + b.upper() for b in sy['first_material_only_before']),
            '        public const int StartKind = %d, StartReplyKind = %d, TakeKind = %d, TakeReplyKind = %d, CancelKind = %d, CancelReplyKind = %d, ItemKind = %d;' % (sy['start_kind'], sy['start_reply_kind'], sy['take_kind'], sy['take_reply_kind'], sy['cancel_kind'], sy['cancel_reply_kind'], sy['item_cmd_kind']),
            '        public sealed class Material { public int How, Count; public uint Item; public string Name; public uint[] Choices; public int[] ChoiceCounts; public string[] ChoiceNames; }',
            '        public sealed class Output { public uint Product; public string Name; public int Rate, Element, Rank, Minutes; }',
            '        public sealed class ElementRow { public int Row, Element; public int[] Percents, Weights; }',
            '        /// <summary>synthesis.json element_rows: the game ElementTbl (823EBF70), an output Element names a row.</summary>',
            '        public static readonly ElementRow[] ElementRows = { %s };' % ', '.join('new ElementRow { Row = %d, Element = %d, Percents = new[] { %s }, Weights = new[] { %s } }' % (e['row'], e['element'], ', '.join(str(c['percent']) for c in e['chances']), ', '.join(str(c['weight']) for c in e['chances'])) for e in sy['element_rows']),
            '        public sealed class Recipe { public string Id, BoardName, Table, ProductName; public uint Board, Product; public int Row, BoardByte, Rate, Rank, Minutes; public Material[] Materials; public Output[] Outputs; }',
            '        public static readonly Recipe[] Recipes =', '        {']
    for r in sy['rows']:
        out.append('            new Recipe { Id = %s, Board = 0x%s, BoardName = %s, Table = %s, Row = %d, BoardByte = %d, Product = 0x%s, ProductName = %s, Rate = %d, Rank = %d, Minutes = %d, Materials = new[] { %s }, Outputs = new[] { %s } },' % (
            cs_str(r['id']), r['board'].upper(), cs_str(r['board_name']), cs_str(r['table']), r['row'], r['board_byte'], r['product'].upper(),
            cs_str(r['product_name']), r['rate'], r['rank'], r['minutes'], ', '.join('new Material { How = %d, Item = 0x%s, Name = %s, Count = %d, Choices = new uint[] { %s }, ChoiceCounts = new int[] { %s }, ChoiceNames = new string[] { %s } }' % (m['how'], m['item'].upper(), cs_str(m['name']), m['count'],
                ', '.join('0x' + c['item'].upper() for c in m['choices']), ', '.join(str(c['count']) for c in m['choices']), ', '.join(cs_str(c['name']) for c in m['choices'])) for m in r['materials']),
            ', '.join('new Output { Product = 0x%s, Name = %s, Rate = %d, Element = %d, Rank = %d, Minutes = %d }' % (o['product'].upper(), cs_str(o['name']), o['rate'], o['element'], o['rank'], o['minutes']) for o in r['outputs'])))
    out += ['        };', '    }']
    out += ['', '    /// <summary>From sheets/photon_chargers.json: the Meseta a photon charger takes for one missing PP, by the weapon\'s stars (added 2026-12-24).</summary>',
            '    public static class ChargerRules { public static readonly float[] StarPrices = { %s }; }' % ', '.join('%sf' % float(x) for x in load('photon_chargers.json')['star_prices'])]
    sp = load('story_partners.json')      # added 2026-12-23
    hx = lambda h: 'new byte[] { %s }' % ', '.join('0x%02X' % b for b in bytes.fromhex(h)) if h else 'new byte[0]'
    out += ['', '    /// <summary>From sheets/story_partners.json: who fights beside a player alone in a story mission (Lobby.StoryTeam).</summary>',
            '    public static class StoryPartners', '    {',
            '        public static readonly bool On = %s; public static readonly int[] Seats = { %s }; public const double Beside = %r, HealReach = %r;' % ('true' if sp['on'] else 'false', ', '.join(map(str, sp['seats'])), float(sp['beside']), float(sp['heal_reach'])),
            '        public sealed class Person { public int Npc; public string Name, WeaponName; public byte[] Body, Face, Links; public uint[] Parts; public uint Weapon; public (uint Code, string Name, bool Worn)[] Kit; }      // Kit: AOTI\'s weapons for them (added 2026-12-24)',
            '        public sealed class Team { public string Mission; public int Block; public int[] Npcs; }',
            '        public static readonly Person[] People =', '        {'] + [
            '            new Person { Npc = %d, Name = %s, Body = %s, Parts = new uint[] { %s }, Face = %s, Weapon = 0x%s, WeaponName = %s, Links = %s, Kit = new (uint, string, bool)[] { %s } },' % (
                w['npc'], cs_str(w['name']), hx(w['body']), ', '.join(w['parts']), hx(w['face']), w['weapon'].upper(), cs_str(w['weapon_name']), hx(w['links']), ', '.join('(0x%s, %s, %s)' % (k['item'].upper(), cs_str(k['name']), 'true' if k['worn'] else 'false') for k in w.get('kit') or [{'item': w['weapon'], 'name': w['weapon_name'], 'worn': True}])) for w in sp['people']] + [
            '        };', '        public static readonly Team[] Teams =', '        {'] + [
            '            new Team { Mission = %s, Block = %d, Npcs = new[] { %s } },' % (cs_str(r['mission']), r['block'], ', '.join(map(str, r['npcs']))) for r in sp['rows']] + ['        };',
            '        /// <summary>Whose partner card finishing a story gives (added 2026-12-24).</summary>',
            '        public sealed class Card { public string Mission, Comment; public int Npc; }', '        public static readonly Card[] Cards =', '        {'] + [
            '            new Card { Mission = %s, Npc = %d, Comment = %s },' % (cs_str(r['mission']), r['npc'], cs_str(r['comment'])) for r in sp['cards']] + ['        };', '    }']
    jb = load('jukebox.json')
    out += ['', '    /// <summary>From sheets/jukebox.json: which Jukebox slots the list shows (S2C 1325) and their titles (the game patch does the rest).</summary>',
            '    public static class Jukebox', '    {',
            '        public static readonly bool[] Shown = { %s };' % ', '.join('true' if jukebox_patch.shown(jb, r) else 'false' for r in sorted(jb['rows'], key=lambda r: r['slot'])),
            '        public static readonly string[] Titles = { %s };' % ', '.join(cs_str(r['title']) for r in sorted(jb['rows'], key=lambda r: r['slot'])),
            '        public static readonly string[] Files = { %s };      // in the game\'s DATA folder (added 2026-12-24)' % ', '.join(cs_str(r['file']) for r in sorted(jb['rows'], key=lambda r: r['slot'])),
            '    }']
    mt = load('mag_talk.json')
    out += ['', '    /// <summary>From sheets/mag_talk.json: what the mag says when you pick Talk (Your Room\'s EVENT.p_robo, TalkScript.MagTalk).</summary>',
            '    public static class MagTalk', '    {',
            '        public const string Event = %s, Greeting = %s, Question = %s, LeaveLabel = %s;' % (cs_str(mt['event']), cs_str(mt['greeting']), cs_str(mt['question']), cs_str(mt['leave_label'])),
            '        public sealed class Topic { public string Id, Label; public string[] Pages; }',
            '        public static readonly Topic[] Topics =', '        {']
    for r in mt['rows']:
        out.append('            new Topic { Id = %s, Label = %s, Pages = new[] { %s } },' % (cs_str(r['id']), cs_str(r['label']), ', '.join(cs_str(p) for p in r['pages'])))
    out += ['        };', '    }']
    vp = load('vision_phone.json')
    out += ['', '    /// <summary>From sheets/vision_phone.json: the news of Your Room\'s Vision phone and what its Help says (Lobby.PhoneNews, TalkScript.PhoneHelp; added 2026-12-24).</summary>',
            '    public static class VisionPhoneSheet', '    {',
            '        public const string Event = %s;' % cs_str(vp['event']),
            '        public static readonly string[] Help = { %s };' % ', '.join(cs_str(p) for p in vp['help']),
            '        public sealed class Item { public string Id, Title, Sender, Text; public int Year, Month, Day; }',
            '        public static readonly Item[] News =', '        {']
    for r in vp['rows']:
        out.append('            new Item { Id = %s, Title = %s, Sender = %s, Year = %d, Month = %d, Day = %d, Text = %s },' % ((cs_str(r['id']), cs_str(r['title']), cs_str(r['sender'])) + tuple(int(x) for x in r['date'].split('-')) + (cs_str(r['text']),)))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_player_stats():
    sheet = load('player_stats.json')
    out = [HEADER.format('player_stats.json'), 'namespace PsuServer.Generated', '{',
           '    using PsuServer.Net;', '', '    public static class PlayerStats', '    {',
           '        public const int Level = %d, Hp = %d, Atp = %d, Dfp = %d;' % tuple(next(r['value'] for r in sheet['rows'] if r['id'] == i) for i in ('level', 'hp-max', 'stat-0', 'stat-1')),
           '        public static void Write(byte[] block, int at)', '        {']
    for r in sheet['rows']:
        out.append('            %s(block, at + 0x%X, %s); // %s' % (WRITE[r['type']], r['off'], '(%s)%d' % (CS_TYPES[r['type']], r['value']), r['purpose']))
    out += ['        }', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_shops():
    out = [HEADER.format('shops.json, shop_items.json, item_values.json and item_catalog.json'), 'namespace PsuServer.Generated', '{',
           '    public static class Shops', '    {',
           '        public sealed class Row { public string Id, Place, City, Name; public int Shop, Category, Menu, Clerk, Npc, Model, Window, Title; public float X, Y, Z, Ry, AtX, AtY, AtZ, Radius; public float[] Camera; }',
           '        public sealed class Item { public string Id, Counter, Name; public int Order, Price; public uint Code; }',
           '        public sealed class Value { public uint Code; public int Price, Sell; }',
           '        public sealed class CatalogItem { public string Name, Folder; public uint Code; public int Price, Sell; }',
           '        public sealed class NpcModel { public int Model, Size, Look; public string File, Sex, Race, Cap, Hair, Outfit; public bool ShopMoves; }',
           '        public static Row[] Rows =', '        {']
    f = lambda v: '%sf' % repr(float(v))
    for r in load('shops.json')['rows']:
        out.append('            new Row { Id = %s, Place = %s, City = %s, Name = %s, Shop = %d, Category = %d, Menu = %d, Clerk = %d, Npc = %d, Model = %d, X = %s, Y = %s, Z = %s, Ry = %s, AtX = %s, AtY = %s, AtZ = %s, Radius = %s, Camera = new float[] { %s }, Window = %d, Title = %d },' % (
            cs_str(r['id']), cs_str(r['place']), cs_str(r['city']), cs_str(r['name']), r['shop'], r['category'], r['menu'], r['clerk'], r['model'], r['model'],
            f(r['pos'][0]), f(r['pos'][1]), f(r['pos'][2]), f(r['ry']), f(r['at'][0]), f(r['at'][1]), f(r['at'][2]), f(r['radius']), ', '.join(f(v) for v in r['camera']), r['heading'][0], r['heading'][1]))
    out += ['        };', '        public static readonly Item[] Items =', '        {']
    for r in load('shop_items.json')['rows']:
        out.append('            new Item { Id = %s, Counter = %s, Name = %s, Order = %d, Price = %d, Code = 0x%s },' % (
            cs_str(r['id']), cs_str(r['counter']), cs_str(r['name']), r['order'], r['price'], r['item'].upper()))
    out += ['        };', '        /// <summary>sheets/shop_items.json add_to_existing: rows put into a counter list that already exists, once, when its item is missing.</summary>',
            '        public static readonly string[] AddToExisting = { %s };' % ', '.join(cs_str(i) for i in load('shop_items.json').get('add_to_existing', [])),
            '        public static readonly Value[] Values =', '        {']
    for r in load('item_values.json')['rows']:
        out.append('            new Value { Code = 0x%s, Price = %d, Sell = %d },' % (r['item'].upper(), r['price'], r['sell']))
    out += ['        };', '        public static readonly CatalogItem[] Catalog =', '        {']
    for r in load('item_catalog.json')['rows']:
        out.append('            new CatalogItem { Code = 0x%s, Name = %s, Folder = %s, Price = %d, Sell = %d },' % (r['item'].upper(), cs_str(r['name']), cs_str(r['folder']), r['price'], r['sell']))
    out += ['        };', '        /// <summary>sheets/npc_models.json: every NPC model in Object/xf_obj_npc.afs (ob_<model>_<kind>_0.nbl).</summary>', '        public static readonly NpcModel[] NpcModels =', '        {']
    for r in load('npc_models.json')['rows']:
        out.append('            new NpcModel { Model = %d, File = %s, Sex = %s, Race = %s, ShopMoves = %s, Cap = %s, Hair = %s, Outfit = %s, Look = %d, Size = %d },' % (r['model'], cs_str(r['file']), cs_str(r['sex']), cs_str(r['race']), 'true' if r['shop_moves'] else 'false', cs_str(r['cap']), cs_str(r['hair']), cs_str(r['outfit']), r['look'], r['size']))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def gen_launcher_settings():
    """sheets/launcher_settings.json -> gamelauncher/Generated/LauncherSettings.g.cs: one Setting per row."""
    out = ['// Generated from sheets/launcher_settings.json by tools/gen.py. Do not edit.', 'namespace GameLauncher.Generated', '{',
           '    public sealed class Setting { public string Id, Tab, Label, Kind, Target, Key, Purpose; public string[][] Values; }',
           '    public static class LauncherSettings', '    {', '        public static readonly Setting[] Rows =', '        {']
    for r in load('launcher_settings.json')['rows']:
        vals = ', '.join('new[] { %s, %s }' % (cs_str(a), cs_str(b)) for a, b in r['values'])
        out.append('            new Setting { Id = %s, Tab = %s, Label = %s, Kind = %s, Target = %s, Key = %s, Purpose = %s, Values = new[] { %s } },' % (
            cs_str(r['id']), cs_str(r['tab']), cs_str(r['label']), cs_str(r['kind']), cs_str(r['target']), cs_str(r['key']), cs_str(r['purpose']), vals))
    out += ['        };']
    # map copies (added 2026-12-20): a zones.json row with copy_of is a disc map loaded under another area's code; the launcher makes the copy
    out += ['        /// <summary>Maps the launcher copies in DATA\\Scene before the game starts (zones.json copy_of): From.nbl -> To.nbl.</summary>',
            '        public static readonly string[][] MapCopies =', '        {']
    merges = load('dlc_import.json').get('map_merges', [])
    for r in load('zones.json')['rows']:
        if r.get('copy_of'):
            # third: a stamp of the DLC Importer's merge rows for this file, so the launcher makes it again when they change (added 2026-12-21)
            rows = [m for m in merges if r['file'] in m['target']]
            stamp = hashlib.sha1(json.dumps(rows, sort_keys=True).encode('utf-8')).hexdigest()[:12] if rows else ''
            out.append('            new[] { %s, %s, %s },' % (cs_str(r['copy_of']), cs_str(r['file']), cs_str(stamp)))
    out += ['        };',
            '        /// <summary>Songs the launcher has the DLC Importer make in DATA when one is missing (dlc_import.json songs): its file, the importer\'s source.</summary>',
            '        public static readonly string[][] Songs = { %s };' % ', '.join('new[] { %s, %s }' % (cs_str(s['target']), cs_str(s['from'])) for s in load('dlc_import.json').get('songs', [])),
            '    }', '}']
    return '\n'.join(out) + '\n'


def gen_roll_patch():
    """sheets/roll.json -> dlcimporter/Generated/RollPatch.g.cs: the [[patch]] block of the PSPI roll's own patch file (added 2026-12-19)."""
    block = roll_patch.pspi_block(load('roll.json'))
    return '\n'.join([HEADER.format('roll.json'), 'namespace NpcViewer', '{', '    static class RollPatch', '    {',
                      '        public const string File = "534507E9 - PSPI Roll.patch.toml";',
                      '        public const int Slot = %d;' % roll_patch.PSPI_SLOT,
                      '        public const bool Motion = %s;' % ('true' if int({r['id']: r['value'] for r in load('roll.json')['rows']}.get('pspi_roll_motion', 0)) == 1 else 'false'),
                      '        public const int MotionMode = %d;' % int({r['id']: r['value'] for r in load('roll.json')['rows']}.get('pspi_roll_motion', 0)),
                      '        public const bool On = %s;' % ('true' if int({r['id']: r['value'] for r in load('roll.json')['rows']}.get('enabled', 1)) else 'false'),
                      '        public const bool Bar = %s;' % ('true' if all(int({r['id']: r['value'] for r in load('roll.json')['rows']}.get(k, 1)) for k in ('enabled', 'with_stamina', 'with_pspi_bar')) else 'false'),
                      '        public const int Writes = %d;' % len(roll_patch.pspi_rows(load('roll.json'))),
                      '        public const string Block = @"' + block.replace('"', '""') + '";', '    }', '}', ''])


def gen_memory_profiler():
    """sheets/memory_profiler.json -> memoryprofiler/Generated/Profiler.g.cs: one constant per row (added 2026-12-15)."""
    out = ['// Generated from sheets/memory_profiler.json by tools/gen.py. Do not edit.', 'namespace MemoryProfiler.Generated', '{', '    public static class Profiler', '    {']
    for r in load('memory_profiler.json')['rows']:
        v = str(r['value'])
        name = ''.join(w.capitalize() for w in r['id'].split('_'))
        if '.' in v:
            out.append('        public const float %s = %sf;      // %s' % (name, v, r['meaning'].replace('\n', ' ')[:150]))
        elif v.lower().startswith('0x') and int(v, 16) > 0xFFFFFFFF:
            out.append('        public const long %s = %s;      // %s' % (name, v, r['meaning'][:150]))
        else:
            out.append('        public const uint %s = %s;      // %s' % (name, v, r['meaning'][:150]))
    out += ['    }', '}']
    return '\n'.join(out) + '\n'


def gen_texture_dump():
    """sheets/texture_dump.json -> texturedumper/Generated/DumpSets.g.cs: one DumpSet per row."""
    out = ['// Generated from sheets/texture_dump.json by tools/gen.py. Do not edit.', 'namespace TextureDumper.Generated', '{',
           '    public sealed class DumpSet { public string Id, Label, Kind, Archive, Glyphs, Widths, Map, Folder, Purpose; public int Cell, Bits, PerRow; }',
           '    public static class DumpSets', '    {', '        public static readonly DumpSet[] Rows =', '        {']
    for r in load('texture_dump.json')['rows']:
        out.append('            new DumpSet { Id = %s, Label = %s, Kind = %s, Archive = %s, Glyphs = %s, Widths = %s, Map = %s, Folder = %s, Purpose = %s, Cell = %d, Bits = %d, PerRow = %d },' % (
            cs_str(r['id']), cs_str(r['label']), cs_str(r['kind']), cs_str(r['archive']), cs_str(r['glyphs']), cs_str(r['widths']), cs_str(r['map']),
            cs_str(r['folder']), cs_str(r['purpose']), r['cell'], r['bits'], r['per_row']))
    out += ['        };', '    }', '}']
    return '\n'.join(out) + '\n'


def sim_resolve():
    """sheets/sim_players.json with what its rows name looked up in the other sheets; preflight.py checks the same lookups."""
    rows = {r['id']: r for r in load('sim_players.json')['rows']}
    by = lambda kind: [r for r in rows.values() if r['kind'] == kind]
    missions, zones = load('missions.json')['rows'], load('zones.json')['rows']
    doors, block_doors, exits = load('doors.json')['rows'], load('block_doors.json')['rows'], load('exits.json')['rows']
    shops, items, picks = load('shops.json')['rows'], load('shop_items.json')['rows'], load('class_picks.json')['rows']
    zone = {z['id']: z for z in zones}
    out = {'settings': {r['id']: r['value'] for r in by('setting')}, 'missions': [], 'routes': {}, 'buys': {}, 'grind': None}
    out['jobs'] = []
    for c in out['settings']['classes'].split(','):
        p = next(p for p in picks if p['id'] == c.strip())
        out['jobs'].append((int(p['job']), p['name']))
    for r in by('mission'):
        m = next(x for x in missions if x['id'] == r['target'])
        group = [x for x in missions if x['counter'] == m['counter'] and x['group'] == m['group']]
        played = next(x['quest'] for x in group if any(z['quest'] == x['quest'] for z in zones))
        blocks = [z for z in zones if z['quest'] == played]
        moved = next((c.get('moved_to') for c in load('counters.json')['rows'] if c['counter'] == m['counter']), None)      # where the counter's missions list now (added 2026-12-22)
        door = next(d for d in doors if d['counter'] == (m['counter'] if moved is None else moved))
        end = next(d for d in block_doors if d['place'] == blocks[-1]['id'] and d['ends'] == 'finish')
        home = zone[end['to']]
        out['missions'].append(dict(id=r['id'], title=m['group'], counter=door['counter'], quest=m['quest'],
                                    door=(zone[door['place']]['zone'], zone[door['place']]['map'], door['entry']),
                                    blocks=[(b['zone'], b['map']) for b in blocks], end=(home['quest'], home['zone'], home['map'], end['entry'])))
    for r in by('route'):
        pts = []
        for p in json.loads(r['value']):
            pts.append(tuple(p) if isinstance(p, list) else tuple(next(e for e in exits if e['id'] == p)['at']))
        out['routes'][r['id']] = pts
    for r in by('shop'):
        shop = next(s for s in shops if s['id'] == r['target'])
        lst = sorted([i for i in items if i['counter'] == shop['id']], key=lambda i: i['order'])
        want = []
        for code in r['value'].split(','):
            k = next(k for k, i in enumerate(lst) if i['item'].lower() == code.strip().lower())
            want.append((k, int(code, 16), lst[k]['price'], lst[k]['name']))
        out['buys'][r['id']] = (shop['shop'], want)
    g = by('grind')[0]
    out['grind'] = (next(s for s in shops if s['id'] == g['target'])['shop'], int(g['value'], 16))
    return out


def gen_sim_plan():
    """sheets/sim_players.json -> gamelauncher/Generated/SimPlan.g.cs: what the launcher's simulated players do."""
    s = sim_resolve()
    st = s['settings']
    f = lambda v: '%sf' % repr(float(v))
    out = ['// Generated from sheets/sim_players.json (with missions, zones, doors, block_doors, exits, shops, shop_items, class_picks) by tools/gen.py. Do not edit.',
           'namespace GameLauncher.Generated', '{',
           '    public sealed class SimMission { public string Id, Title; public int Counter; public uint Quest; public int[] Door; public int[][] Blocks; public uint EndQuest; public int[] End; }',
           '    public sealed class SimBuy { public int Shop; public int[] Index, Price; public uint[] Code; public string[] Name; }',
           '    public static class SimPlan', '    {',
           '        public const int StartDelaySeconds = %d, MostPlayers = %d, BetweenMs = %d, LingerLo = %d, LingerHi = %d;' % (
               int(st['start-delay']), int(st['most-players']), int(float(st['between-players']) * 1000), int(st['linger'].split(',')[0]), int(st['linger'].split(',')[1])),
           '        public static readonly float[] WalkArea = { %s }; public const float WalkSpeed = %s;' % (', '.join(f(v) for v in st['walk-area'].split(',')), f(st['walk-speed'])),
           '        public const string Template = %s, XuidPrefix = %s;' % (cs_str(st['template']), cs_str(st['xuid'])),
           '        public static readonly string[] Names = { %s };' % ', '.join(cs_str(n.strip()) for n in st['names'].split(',')),
           '        public static readonly int[] Jobs = { %s };' % ', '.join(str(j) for j, _ in s['jobs']),
           '        public static readonly string[] JobNames = { %s };' % ', '.join(cs_str(n) for _, n in s['jobs']),
           '        public static readonly SimMission[] Missions =', '        {']
    for m in s['missions']:
        out.append('            new SimMission { Id = %s, Title = %s, Counter = %d, Quest = %du, Door = new[] { %d, %d, %d }, Blocks = new[] { %s }, EndQuest = %du, End = new[] { %d, %d, %d } },' % (
            cs_str(m['id']), cs_str(m['title']), m['counter'], m['quest'], m['door'][0], m['door'][1], m['door'][2],
            ', '.join('new[] { %d, %d }' % b for b in m['blocks']), m['end'][0], m['end'][1], m['end'][2], m['end'][3]))
    out.append('        };')
    for rid, pts in s['routes'].items():
        out.append('        public static readonly float[][] %s = { %s };' % (pascal(rid), ', '.join('new[] { %s }' % ', '.join(f(v) for v in p) for p in pts)))
    for rid, (shop, want) in s['buys'].items():
        out.append('        public static readonly SimBuy %s = new SimBuy { Shop = %d, Index = new[] { %s }, Code = new[] { %s }, Price = new[] { %s }, Name = new[] { %s } };' % (
            pascal(rid), shop, ', '.join(str(w[0]) for w in want), ', '.join('0x%08Xu' % w[1] for w in want), ', '.join(str(w[2]) for w in want), ', '.join(cs_str(w[3]) for w in want)))
    out.append('        public const int GrindShop = %d; public const uint GrinderCode = 0x%08Xu;' % s['grind'])
    out += ['    }', '}']
    return '\n'.join(out) + '\n'


def gen_casino():
    """casino.json -> the casino's numbers, slot symbols, reels, machines, roulette squares, prizes and people (added 2026-12-23)."""
    d = [r for r in load('casino.json')['rows'] if load('casino.json')['foods_on'] or 'tools/used_items.py' not in r.get('source', '')]      # foods_on 0: the 33 drinks and sweets AOTI dropped are handed out nowhere; who has one keeps it (added 2026-12-26)
    of = lambda k: [r for r in d if r['kind'] == k]
    fl = lambda v: ', '.join('%sf' % x for x in v)
    il = lambda v: ', '.join('%d' % x for x in v)
    out = [HEADER.format('casino.json'), 'namespace PsuServer.Generated', '{', '    public static class CasinoRules', '    {']
    for r in of('setting'):
        out.append('        /// <summary>%s.</summary>' % r['purpose'].replace('&', 'and').replace('<', '').replace('>', ''))
        out.append('        public const int %s = %d;' % (pascal(r['id']), r['value']))
    out += ['        /// <summary>The kind byte of 0D04 that means the display at the top right (coin_box.json).</summary>', '        public const byte CounterKind = %d;' % next(r['value'] for r in load('coin_box.json')['rows'] if r['id'] == 'kind')]
    out += ['        public sealed class Symbol { public int Number, Pays, PaysFever, Chance, ChanceFever; public string Label; public bool Fever; }',
            '        public sealed class Machine { public int Number, Coin, Area; public float X, Y, Z; public string CoinName; }',
            '        public sealed class Square { public int Number, Pays; public string Label; public int[] Wins; public float[][] Spots; }',
            '        public sealed class Prize { public int Number, Price; public uint Code; public string Group, Name, Label; }',
            '        public sealed class Person { public string Object, Role; }',
            '        public static readonly Symbol[] Symbols =', '        {']
    out += ['            new Symbol { Number = %d, Label = %s, Pays = %d, PaysFever = %d, Chance = %d, ChanceFever = %d, Fever = %s },' % (
        r['number'], cs_str(r['label']), r['pays'], r['pays_fever'], r['chance'], r['chance_fever'], 'true' if r['fever'] else 'false') for r in of('symbol')]
    out += ['        };', '        public static readonly int[][] Reels = { %s };' % ', '.join('new int[] { %s }' % il(r['stops']) for r in of('reel')),
            '        public static readonly Machine[] Machines =', '        {']
    out += ['            new Machine { Number = %d, X = %sf, Y = %sf, Z = %sf, Coin = %d, CoinName = %s, Area = %d },' % (
        r['number'], r['pos'][0], r['pos'][1], r['pos'][2], r['coin'], cs_str(r['coin_name']), r['area']) for r in of('machine')]
    out += ['        };', '        public static readonly Square[] Squares =', '        {']
    out += ['            new Square { Number = %d, Label = %s, Pays = %d, Wins = new int[] { %s }, Spots = new float[][] { %s } },' % (
        r['number'], cs_str(r['label']), r['pays'], il(r['wins']), ', '.join('new float[] { %s }' % fl(x) for x in r['spots'])) for r in of('square')]
    out += ['        };', '        public static readonly Prize[] Prizes =', '        {']
    out += ['            new Prize { Number = %d, Group = %s, Code = 0x%s, Name = %s, Label = %s, Price = %d },' % (
        r['number'], cs_str(r['group']), r['item'].upper(), cs_str(r['name']), cs_str(r['label']), r['price']) for r in of('prize')]
    out += ['        };', '        public static readonly Person[] People =', '        {']
    out += ['            new Person { Object = %s, Role = %s },' % (cs_str(r['object']), cs_str(r['role'])) for r in of('person')]
    out += ['        };', '    }', '}', '']
    return '\n'.join(out)


def main():
    os.makedirs(OUT, exist_ok=True)
    files = {'Packets.g.cs': gen_packets(), 'Systems.g.cs': gen_systems(), 'GamePatch.g.cs': gen_game_patch(),
             'XeniaLaunch.g.cs': gen_xenia_launch(), 'XeniaApi.g.cs': gen_xenia_api(), 'Zones.g.cs': gen_zones(),
             'PlayerStats.g.cs': gen_player_stats(), 'RoomFile.g.cs': gen_room_data(), 'Counters.g.cs': gen_counters(), 'InfinityRanks.g.cs': gen_infinity_ranks(), 'InfinityDiscs.g.cs': gen_infinity_discs(), 'NewClass.g.cs': gen_new_class(), 'UnusedWeapons.g.cs': gen_unused_weapons(), 'Shops.g.cs': gen_shops(), 'Casino.g.cs': gen_casino()}
    pdir = os.path.join(ROOT, 'dist', 'pkg', 'patches')
    os.makedirs(pdir, exist_ok=True)
    with open(os.path.join(pdir, '534507E9 - PSU Private Server.patch.toml'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_patch_toml())
    print('wrote dist/pkg/patches/534507E9 - PSU Private Server.patch.toml')
    ldir = os.path.join(ROOT, 'gamelauncher', 'Generated')
    os.makedirs(ldir, exist_ok=True)
    with open(os.path.join(ldir, 'LauncherSettings.g.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_launcher_settings())
    print('wrote gamelauncher/Generated/LauncherSettings.g.cs')
    with open(os.path.join(ldir, 'SimPlan.g.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_sim_plan())
    print('wrote gamelauncher/Generated/SimPlan.g.cs')
    mdir = os.path.join(ROOT, 'memoryprofiler', 'Generated')
    os.makedirs(mdir, exist_ok=True)
    with open(os.path.join(mdir, 'Profiler.g.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_memory_profiler())
    print('wrote memoryprofiler/Generated/Profiler.g.cs')
    ddir = os.path.join(ROOT, 'dlcimporter', 'Generated')
    os.makedirs(ddir, exist_ok=True)
    with open(os.path.join(ddir, 'RollPatch.g.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_roll_patch())
    print('wrote dlcimporter/Generated/RollPatch.g.cs')
    tdir = os.path.join(ROOT, 'texturedumper', 'Generated')
    os.makedirs(tdir, exist_ok=True)
    with open(os.path.join(tdir, 'DumpSets.g.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(gen_texture_dump())
    print('wrote texturedumper/Generated/DumpSets.g.cs')
    for name, text in files.items():
        if text is None:
            continue
        with open(os.path.join(OUT, name), 'w', encoding='utf-8', newline='\n') as f:
            f.write(text)
        print('wrote', name)


if __name__ == '__main__':
    main()
