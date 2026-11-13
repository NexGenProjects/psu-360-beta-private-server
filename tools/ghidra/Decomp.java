// Decompile functions for reading. args: outFile spec...
//   spec = "f:<hex addr>"      function containing address
//          "x:<hex addr>"      every function referencing address (data or call)
//          "c:<symbol name>"   every function calling the named function
//          "s:<text>"          every function referencing a defined string containing text
//          "r:<hex>:<hex>"     every function in an address range
import ghidra.app.script.GhidraScript;
import ghidra.app.decompiler.*;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.symbol.*;
import ghidra.program.model.data.*;
import java.io.*;
import java.util.*;

public class Decomp extends GhidraScript {
    DecompInterface di;
    Set<Function> done = new LinkedHashSet<>();

    void addRefsTo(Address a, String why, List<Object[]> out) {
        for (Reference r : getReferencesTo(a)) {
            Function f = getFunctionContaining(r.getFromAddress());
            if (f != null) out.add(new Object[]{f, why + " @" + r.getFromAddress()});
        }
    }

    @Override
    protected void run() throws Exception {
        String[] args = getScriptArgs();
        PrintWriter pw = new PrintWriter(new FileWriter(args[0]));
        di = new DecompInterface();
        di.openProgram(currentProgram);
        AddressSpace sp = currentProgram.getAddressFactory().getDefaultAddressSpace();
        List<Object[]> todo = new ArrayList<>();
        for (int i = 1; i < args.length; i++) {
            String s = args[i];
            String kind = s.substring(0, 2), v = s.substring(2);
            if (kind.equals("f:")) {
                Address fa = sp.getAddress(Long.parseLong(v, 16));
                Function f = getFunctionContaining(fa);
                if (f == null) {
                    if (currentProgram.getListing().getInstructionAt(fa) == null)
                        new ghidra.app.cmd.disassemble.DisassembleCommand(fa, null, true).applyTo(currentProgram);
                    f = createFunction(fa, null);
                }
                if (f != null) todo.add(new Object[]{f, s});
            } else if (kind.equals("x:")) {
                addRefsTo(sp.getAddress(Long.parseLong(v, 16)), s, todo);
            } else if (kind.equals("c:")) {
                for (Symbol sym : currentProgram.getSymbolTable().getSymbols(v)) addRefsTo(sym.getAddress(), s, todo);
            } else if (kind.equals("v:")) {
                String[] parts = v.split(":");
                Address va = sp.getAddress(Long.parseLong(parts[0], 16));
                int cnt = Integer.parseInt(parts[1]);
                for (int k = 0; k < cnt; k++) {
                    long ptr = getInt(va.add(4L * k)) & 0xFFFFFFFFL;
                    Function f = getFunctionAt(sp.getAddress(ptr));
                    if (f != null) todo.add(new Object[]{f, s + "[" + k + "]"});
                    else pw.println("// " + s + "[" + k + "] = " + Long.toHexString(ptr) + " (no function)");
                }
            } else if (kind.equals("r:")) {
                String[] parts = v.split(":");
                AddressSet set = new AddressSet(sp.getAddress(Long.parseLong(parts[0], 16)), sp.getAddress(Long.parseLong(parts[1], 16)));
                for (Function f : currentProgram.getFunctionManager().getFunctions(set, true)) todo.add(new Object[]{f, s});
            } else if (kind.equals("s:")) {
                DataIterator it = currentProgram.getListing().getDefinedData(true);
                while (it.hasNext()) {
                    Data d = it.next();
                    if (d.hasStringValue() && String.valueOf(d.getValue()).contains(v)) addRefsTo(d.getAddress(), s + " (" + d.getAddress() + ")", todo);
                }
            }
        }
        for (Object[] t : todo) {
            Function f = (Function) t[0];
            if (!done.add(f)) { pw.println("// (also) " + t[1] + " -> " + f.getName()); continue; }
            DecompileResults r = di.decompileFunction(f, 120, monitor);
            pw.println("// ===== " + f.getName() + " @ " + f.getEntryPoint() + "   [" + t[1] + "]");
            if (r.decompileCompleted()) pw.println(r.getDecompiledFunction().getC());
            else pw.println("// decompile failed: " + r.getErrorMessage());
        }
        pw.close();
        println("decompiled " + done.size());
    }
}
