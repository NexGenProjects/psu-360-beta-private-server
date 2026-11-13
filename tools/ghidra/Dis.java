// Disassembly listing for reading. args: outFile startHex endHex ...
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import java.io.*;
public class Dis extends GhidraScript {
    @Override protected void run() throws Exception {
        String[] a = getScriptArgs();
        PrintWriter pw = new PrintWriter(new FileWriter(a[0]));
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        for (int i = 1; i + 1 < a.length; i += 2) {
            Address s = sp.getAddress(Long.parseLong(a[i], 16)), e = sp.getAddress(Long.parseLong(a[i + 1], 16));
            pw.println("; ---- " + a[i]);
            for (Instruction ins : currentProgram.getListing().getInstructions(new AddressSet(s, e), true))
                pw.println(ins.getAddress() + "  " + ins.toString());
        }
        pw.close();
        println("dis done");
    }
}
