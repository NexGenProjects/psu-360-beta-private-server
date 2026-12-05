// Dump memory bytes for reading. args: outFile (startHex lengthHex)...
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.mem.*;
import java.io.*;
public class Mem extends GhidraScript {
    @Override protected void run() throws Exception {
        String[] a = getScriptArgs();
        try (PrintWriter w = new PrintWriter(new FileWriter(a[0]))) {
            for (int i = 1; i + 1 < a.length; i += 2) {
                Address s = toAddr(Long.parseLong(a[i], 16));
                int n = Integer.parseInt(a[i + 1], 16);
                w.println("; ---- " + a[i]);
                for (int o = 0; o < n; o += 16) {
                    StringBuilder sb = new StringBuilder(s.add(o).toString() + " ");
                    for (int k = 0; k < 16 && o + k < n; k++) {
                        try { sb.append(String.format("%02x ", currentProgram.getMemory().getByte(s.add(o + k)) & 0xff)); }
                        catch (MemoryAccessException e) { sb.append("?? "); }
                    }
                    w.println(sb);
                }
                MemoryBlock b = currentProgram.getMemory().getBlock(s);
                w.println("; block " + (b == null ? "none" : b.getName() + " " + b.getStart() + "-" + b.getEnd() + " init=" + b.isInitialized() + " exec=" + b.isExecute() + " write=" + b.isWrite()));
            }
        }
    }
}
