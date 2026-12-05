"""Builds the Jukebox's game patch from sheets/jukebox.json (used by gen.py and preflight.py): the changed slots' file names and
UTF-16 titles at data_address (titles UTF-16 big-endian, as the game reads text), the table slots pointed at them, a title routine at code_address, and the title call turned into a
call to it. The routine (r5 = the slot, from 82371B70 'or r5,r29,r29'): a title of ours for the slot -> r3 = it, else the game's
823617E8 (r11, r12 are scratch)."""
import struct


def build(sheet):
    code_at = int(sheet['code_address'], 16)
    data_at = int(sheet['data_address'], 16)
    titles_at = code_at + 0x40                 # 32 pointers, 0 = the game's own title
    text = int(sheet['label_text'], 16)
    names = bytearray()
    titles = [0] * 32
    files = {}
    for r in sheet['rows']:
        if not r['changed']:
            continue
        files[r['slot']] = data_at + len(names)
        names += r['file'].encode('ascii') + b'\0'
        while len(names) % 4: names += b'\0'
        titles[r['slot']] = data_at + len(names)
        names += r['title'].encode('utf-16-be') + b'\0\0'      # the game's wide text is big-endian (its own strings; the _AE files are swapped on load)
        while len(names) % 4: names += b'\0'
    w = []
    def at(): return code_at + len(w) * 4
    hi, lo = titles_at >> 16, titles_at & 0xFFFF
    w.append(15 << 26 | 11 << 21 | 0 << 16 | hi)                     # lis r11, titles@h
    w.append(24 << 26 | 11 << 21 | 11 << 16 | lo)                    # ori r11, r11, titles@l
    w.append(21 << 26 | 5 << 21 | 12 << 16 | 2 << 11 | 0 << 6 | 29 << 1)     # rlwinm r12, r5, 2, 0, 29 (slwi r12, r5, 2)
    w.append(31 << 26 | 12 << 21 | 11 << 16 | 12 << 11 | 23 << 1)    # lwzx r12, r11, r12
    w.append(11 << 26 | 6 << 23 | 0 << 21 | 12 << 16 | 0)            # cmplwi cr6, r12, 0
    w.append(16 << 26 | 12 << 21 | (24 + 2) << 16 | 12)             # beq cr6, +12 (to the b below)
    w.append(31 << 26 | 12 << 21 | 3 << 16 | 12 << 11 | 444 << 1)    # mr r3, r12
    w.append(19 << 26 | 20 << 21 | 16 << 1)                          # blr
    w.append(18 << 26 | (text - at()) & 0x03FFFFFC)                  # b 823617E8 (the game's own title)
    code = b''.join(struct.pack('>I', x) for x in w)
    table = b''.join(struct.pack('>I', t) for t in titles)
    return code, table, bytes(names), files


def call_word(sheet):
    """bl code_address at label_call."""
    a = int(sheet['label_call'], 16)
    return 18 << 26 | (int(sheet['code_address'], 16) - a) & 0x03FFFFFC | 1


def original_call(sheet):
    """What the beta has at label_call: bl 823617E8."""
    a = int(sheet['label_call'], 16)
    return 18 << 26 | (int(sheet['label_text'], 16) - a) & 0x03FFFFFC | 1


def rows(sheet):
    code, table, names, files = build(sheet)
    code_at = int(sheet['code_address'], 16)
    out = [{'id': 'jukebox-title-code', 'type': 'bytes', 'address': sheet['code_address'], 'value': code.hex().upper(), 'max_len': len(code),
            'purpose': "Jukebox titles (jukebox.json): a changed slot's title from the table below, else the game's own (823617E8)"},
           {'id': 'jukebox-title-table', 'type': 'bytes', 'address': '0x%08X' % (code_at + 0x40), 'value': table.hex().upper(), 'max_len': len(table),
            'purpose': "Jukebox titles: one pointer a slot, 0 = the game's own"},
           {'id': 'jukebox-names', 'type': 'bytes', 'address': sheet['data_address'], 'value': names.hex().upper(), 'max_len': len(names),
            'purpose': "Jukebox: the changed slots' music file names and UTF-16 titles"},
           {'id': 'jukebox-title-call', 'type': 'be32', 'address': sheet['label_call'], 'value': '0x%08X' % call_word(sheet), 'max_len': 4,
            'purpose': "The Jukebox list asks its titles through the routine above (bl 823617E8 becomes bl to it)"}]
    table_at = int(sheet['table_address'], 16)
    for slot, addr in sorted(files.items()):
        r = next(x for x in sheet['rows'] if x['slot'] == slot)
        out.append({'id': 'jukebox-slot-%02d' % slot, 'type': 'be32', 'address': '0x%08X' % (table_at + slot * 4), 'value': '0x%08X' % addr, 'max_len': 4,
                    'purpose': 'Jukebox slot %d plays %s (%s; was %s)' % (slot, r['file'], r['title'], r['was'])})
    return out
