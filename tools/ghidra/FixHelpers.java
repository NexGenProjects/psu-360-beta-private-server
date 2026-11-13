// Analysis copy only: replace calls to Xbox 360 __savegprlr_N with nop and tail-branches to
// __restgprlr_N with blr, so the decompiler keeps 'this' (r3) and sees normal returns.
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.mem.*;
import ghidra.app.cmd.disassemble.DisassembleCommand;
import java.util.*;

public class FixHelpers extends GhidraScript {
    @Override
    protected void run() throws Exception {
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        Memory mem = currentProgram.getMemory();
        long SAVE0 = 0x8263a550L, SAVE1 = 0x8263a59cL, REST0 = 0x8263a5a0L, REST1 = 0x8263a5f0L;
        List<Address> nops = new ArrayList<>(), blrs = new ArrayList<>();
        Address start = sp.getAddress(0x82110000L), end = sp.getAddress(0x82706100L);
        for (Address a = start; a.compareTo(end) < 0; a = a.add(4)) {
            int w = mem.getInt(a);
            if ((w >>> 26) != 18) continue;
            int li = w & 0x03FFFFFC;
            if ((li & 0x02000000) != 0) li |= 0xFC000000;
            boolean abs = (w & 2) != 0, lk = (w & 1) != 0;
            if (abs) continue;
            long tgt = (a.getOffset() + li) & 0xFFFFFFFFL;
            if (lk && tgt >= SAVE0 && tgt <= SAVE1) nops.add(a);
            else if (!lk && tgt >= REST0 && tgt <= REST1) blrs.add(a);
        }
        for (Address a : nops) { clearListing(a); mem.setInt(a, 0x60000000); new DisassembleCommand(a, null, false).applyTo(currentProgram); }
        for (Address a : blrs) { clearListing(a); mem.setInt(a, 0x4E800020); new DisassembleCommand(a, null, false).applyTo(currentProgram); }
        int fixed = 0;
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            if (f.hasNoReturn()) { f.setNoReturn(false); fixed++; }
        }
        println("nop " + nops.size() + " blr " + blrs.size() + " noreturn cleared " + fixed);
    }
}
