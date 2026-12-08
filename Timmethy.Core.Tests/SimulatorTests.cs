using Timmethy.Core.Memory;
using static Timmethy.Core.Register.Type;

namespace Timmethy.Core.Tests;

public class SimulatorTests {
    private static Simulator CreateJohnny() {
        var simulator = new Simulator(20);
        DefaultMicroCode.Apply(simulator);
        return simulator;
    }

    [Fact]
    public void Program_AddsTwoNumbers() {
        Simulator simulator = CreateJohnny();
        ClippedIntegerMemory ram = simulator.RandomAccessMemory;
        ram[0] = 1010; // TAKE 010
        ram[1] = 2011; // ADD 011
        ram[2] = 4012; // SAVE 012
        ram[3] = 10000; // HLT
        ram[10] = 3;
        ram[11] = 4;

        InstructionExecuter executer = simulator.VisualizedMicroProgramMemory.Executer;
        for (var i = 0; i < 3; i++)
            executer.ExecuteMacro();

        Assert.Equal(7, ram[12]);
        Assert.Equal(7, simulator.Registers[ACC]);
        Assert.Equal(3, simulator.Registers[PC]);
        Assert.Equal(0, executer.Position);
    }

    [Fact]
    public async Task StartProgram_RunsUntilHlt() {
        Simulator simulator = CreateJohnny();
        simulator.RandomAccessMemory[0] = 1005; // TAKE 005
        simulator.RandomAccessMemory[1] = 10000; // HLT
        simulator.RandomAccessMemory[5] = 42;
        InstructionExecuter executer = simulator.VisualizedMicroProgramMemory.Executer;

        executer.StartProgram(1);
        for (var i = 0; i < 200 && executer.IsExecutingProgram; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);

        Assert.False(executer.IsExecutingProgram);
        Assert.Equal(42, simulator.Registers[ACC]);
        Assert.Equal(0, executer.Position);
    }

    [Fact]
    public async Task StartProgram_FaultingMacro_StopsAndReports() {
        var simulator = new Simulator(20); // empty micro code: execution runs off the end of the memory
        InstructionExecuter executer = simulator.VisualizedMicroProgramMemory.Executer;
        Exception? fault = null;
        executer.ProgramFaulted += (_, e) => fault = e.Exception;

        executer.StartProgram(1);
        for (var i = 0; i < 200 && executer.IsExecutingProgram; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);

        Assert.False(executer.IsExecutingProgram);
        Assert.NotNull(fault);
    }

    [Fact]
    public void ExecuteMacro_EndlessMacro_Throws() {
        var simulator = new Simulator(20);
        // 0: ins->mc (IR = 01 000) => 10: pc++ => 11: ins->mc => 10 => 11 ... never returns to micro address 0
        MicroOperation insToMc = simulator.InstructionSet.Single(o => o.Name == "ins->mc");
        simulator.Registers[IR] = 1000;
        simulator.MicroProgramMemory[0] = new MicroOperationCell { MacroName = "fetch", Operation = insToMc };
        simulator.MicroProgramMemory[10] = new MicroOperationCell { MacroName = "LOOP", Operation = simulator.InstructionSet.Single(o => o.Name == "pc++") };
        simulator.MicroProgramMemory[11] = new MicroOperationCell { Operation = insToMc };
        Assert.Throws<InvalidOperationException>(() => simulator.VisualizedMicroProgramMemory.Executer.ExecuteMacro());
    }

    [Fact]
    public void MacroRecording_PlacesInstructions() {
        Simulator simulator = CreateJohnny();
        var recorder = new MacroRecorder(simulator);
        recorder.Record(110, "MY");
        recorder.Current.PlaceCell(simulator.InstructionSet.Single(o => o.Name == "acc:=0"));
        recorder.Current.PlaceCell(simulator.InstructionSet.Single(o => o.Name == "mc:=0"));
        recorder.Stop();

        Assert.Equal("MY", simulator.MicroProgramMemory[110].MacroName);
        Assert.Equal("acc:=0", simulator.MicroProgramMemory[110].Operation.Name);
        Assert.Equal("mc:=0", simulator.MicroProgramMemory[111].Operation.Name);
        Assert.True(MacroRecording.Exists(simulator, 110));
    }
}
