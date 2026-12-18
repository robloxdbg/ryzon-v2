// Decompile selected methods from the pinned Studio image using PE unwind ranges.
// @category Ryzon.Research
import ghidra.app.script.GhidraScript;
import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileResults;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.InstructionIterator;
import ghidra.program.model.symbol.SourceType;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;

public class TraceRccMethods extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length != 2) {
            throw new IllegalArgumentException("Expected target TSV and output directory");
        }
        Path output = Path.of(args[1]);
        Files.createDirectories(output);
        DecompInterface decompiler = new DecompInterface();
        decompiler.toggleCCode(true);
        decompiler.toggleSyntaxTree(true);
        if (!decompiler.openProgram(currentProgram)) {
            throw new IllegalStateException(decompiler.getLastMessage());
        }
        try {
            for (String line : Files.readAllLines(Path.of(args[0]), StandardCharsets.UTF_8)) {
                monitor.checkCancelled();
                if (line.isBlank()) continue;
                String[] fields = line.split("\t");
                String label = fields[0];
                Address start = currentProgram.getImageBase().add(Long.decode(fields[1]));
                Address end = currentProgram.getImageBase().add(Long.decode(fields[2]));
                AddressSet body = new AddressSet(start, end.subtract(1));
                new DisassembleCommand(start, body, true).applyTo(currentProgram, monitor);
                Function function = currentProgram.getFunctionManager().getFunctionAt(start);
                if (function == null) {
                    function = currentProgram.getFunctionManager().createFunction(label, start, body, SourceType.USER_DEFINED);
                }
                StringBuilder assembly = new StringBuilder();
                InstructionIterator instructions = currentProgram.getListing().getInstructions(body, true);
                while (instructions.hasNext()) {
                    var instruction = instructions.next();
                    assembly.append(instruction.getAddress()).append(" ").append(instruction).append("\n");
                }
                Files.writeString(output.resolve(label + ".asm"), assembly, StandardCharsets.UTF_8);
                DecompileResults result = decompiler.decompileFunction(function, 45, monitor);
                if (result.decompileCompleted() && result.getDecompiledFunction() != null) {
                    String header = "/* Studio 0.742 offline analysis label. Method purpose and field types require validation. */\n";
                    Files.writeString(output.resolve(label + ".c"), header + result.getDecompiledFunction().getC(), StandardCharsets.UTF_8);
                    println("DECOMPILED " + label + " RVA " + fields[1]);
                } else {
                    Files.writeString(output.resolve(label + ".error.txt"), result.getErrorMessage(), StandardCharsets.UTF_8);
                    println("DECOMPILATION_FAILED " + label + " " + result.getErrorMessage());
                }
            }
        } finally {
            decompiler.dispose();
        }
    }
}
