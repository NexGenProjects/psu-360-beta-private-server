// Pre-analysis setup for the PSU open beta basefile: import thunk labels + .pdata functions.
// args: imports.tsv
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.symbol.*;
import ghidra.app.cmd.disassemble.DisassembleCommand;
import java.io.*;
import java.nio.file.*;

public class PsuSetup extends GhidraScript {
    @Override
    protected void run() throws Exception {
        String tsv = getScriptArgs()[0];
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        int n = 0;
        for (String line : Files.readAllLines(Paths.get(tsv))) {
            String[] f = line.split("\t");
            if (f.length < 5) continue;
            Address a = sp.getAddress(Long.parseLong(f[0], 16));
            String name = f[4] + (f[3].equals("thunk") ? "" : "_ptr");
            createLabel(a, name, true, SourceType.IMPORTED);
            if (f[3].equals("thunk")) {
                new DisassembleCommand(a, null, true).applyTo(currentProgram);
                createFunction(a, name);
            }
            n++;
        }
        println("labels: " + n);
        // .pdata at 0x820E5400, size 0x295F8: {begin u32, flags u32} big endian
        Address pd = sp.getAddress(0x820E5400L);
        int count = 0x295F8 / 8, made = 0;
        for (int i = 0; i < count; i++) {
            long begin = getInt(pd.add(i * 8L)) & 0xFFFFFFFFL;
            if (begin < 0x82110000L || begin >= 0x82710000L) continue;
            Address a = sp.getAddress(begin);
            if (getFunctionAt(a) != null) continue;
            new DisassembleCommand(a, null, true).applyTo(currentProgram);
            if (createFunction(a, null) != null) made++;
        }
        println("pdata functions: " + made);
    }
}
