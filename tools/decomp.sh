#!/bin/bash
# usage: decomp.sh out.c spec...   (see tools/ghidra/Decomp.java)
export JAVA_HOME="C:/Users/12175/psu-work/dl/jdk/jdk-25.0.5+8"; export PATH="$JAVA_HOME/bin:$PATH"
G=/c/Users/12175/psu-work/dl/ghidra/ghidra_12.2_PUBLIC
out="$1"; shift
"$G/support/analyzeHeadless.bat" "C:\Users\12175\psu-work\ghidra-proj" psu -process psu_demo.pe -noanalysis \
  -scriptPath "C:\Users\12175\Melty\xenia-psu-private-emu\tools\ghidra" -postScript Decomp.java "$out" "$@" > /c/Users/12175/psu-work/decomp-run.log 2>&1
grep -E "decompiled|ERROR|Exception" /c/Users/12175/psu-work/decomp-run.log | head -5
