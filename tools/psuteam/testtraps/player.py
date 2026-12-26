# the fake player of test/setbot.py for the trap tests: everything above its own runs. exec'd with NAME_ARG = the mission; sys.argv = [_, mode, database base, _, rank] (added 2026-12-25)
_f='E:/psu-work/psuteam/repo/tools/psuteam/test/setbot.py'; __file__=_f; _s=open(_f,encoding='utf-8').read(); _a=_s.index("if ';' in sys.argv[3]"); _b=_s.index('\n',_a); _s=_s[:_a]+_s[_b:]; _s=_s[:_s.index("X='feedface")]
exec(compile(_s,_f,'exec')); X='feedfacecaf%05x'%(int(time.time()*10)&0xFFFFF)
