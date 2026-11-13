// Create functions at every bl target and vtable-like pointer into .text that has none.
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.mem.*;
import ghidra.app.cmd.disassemble.DisassembleCommand;
import java.util.*;

public class MakeCallTargets extends GhidraScript {
    @Override
    protected void run() throws Exception {
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        Memory mem = currentProgram.getMemory();
        Set<Long> targets = new TreeSet<>();
        for (long a = 0x82110000L; a < 0x82706100L; a += 4) {
            int w = mem.getInt(sp.getAddress(a));
            if ((w >>> 26) != 18 || (w & 3) != 1) continue;
            int li = w & 0x03FFFFFC;
            if ((li & 0x02000000) != 0) li |= 0xFC000000;
            targets.add((a + li) & 0xFFFFFFFFL);
        }
        // pointers in .rdata/.data that point into .text (vtables, callbacks)
        for (long a = 0x82000400L; a < 0x82974b7cL; a += 4) {
            if (a >= 0x82110000L && a < 0x82710000L) continue;
            long v = mem.getInt(sp.getAddress(a)) & 0xFFFFFFFFL;
            if (v >= 0x82110000L && v < 0x82706100L && (v & 3) == 0) targets.add(v);
        }
        int made = 0;
        for (long t : targets) {
            Address a = sp.getAddress(t);
            if (getFunctionAt(a) != null) continue;
            if (getFunctionContaining(a) != null && getFunctionContaining(a).getEntryPoint().getOffset() != t) {
                // inside another function: only split if it's a real entry (data pointer or call)
            }
            if (currentProgram.getListing().getInstructionAt(a) == null)
                new DisassembleCommand(a, null, true).applyTo(currentProgram);
            if (currentProgram.getListing().getInstructionAt(a) == null) continue;
            try { if (createFunction(a, null) != null) made++; } catch (Exception e) {}
        }
        println("targets " + targets.size() + " new functions " + made);
    }
}
