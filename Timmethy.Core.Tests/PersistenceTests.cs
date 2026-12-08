using System.Runtime.Serialization;
using Timmethy.Core.Configuration;
using Timmethy.Core.Memory;
using MicroProgramMemory = Timmethy.Core.Memory.Memory<Timmethy.Core.Memory.MicroOperationCell>;

namespace Timmethy.Core.Tests;

/// <summary>
///     The files in TestData were written by the original .NET Framework version (BinaryFormatter) after loading the
///     built-in Johnny micro code, switching to Timmethy mode and setting RAM cells 0=1010, 1=2011, 2=10000, 10=5, 999=19999.
/// </summary>
public class PersistenceTests {
    private static readonly Dictionary<int, int> ExpectedRam = new() {
        [0] = 1010, [1] = 2011, [2] = 10000, [10] = 5, [999] = 19999
    };

    private static byte[] TestFile(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", name));

    private static Simulator CreateReferenceSimulator() {
        var simulator = new Simulator(20);
        DefaultMicroCode.Apply(simulator);
        simulator.Mode = SimulatorMode.Timmethy;
        foreach ((int address, int value) in ExpectedRam)
            simulator.RandomAccessMemory[address] = value;
        return simulator;
    }

    private static byte[] Save(Simulator simulator, PersistenceFileType type) {
        using var ms = new MemoryStream();
        PersistenceHelper.SaveLoadUnit(simulator, ms, type, PersistenceFileMode.Save);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(PersistenceFileType.Project, "legacy.tproj")]
    [InlineData(PersistenceFileType.MacroCode, "legacy.tram")]
    [InlineData(PersistenceFileType.MicroCode, "legacy.tmpm")]
    public void Save_ProducesSameBytesAsBinaryFormatter(PersistenceFileType type, string file) {
        Assert.Equal(TestFile(file), Save(CreateReferenceSimulator(), type));
    }

    [Fact]
    public void LoadProject_ReadsLegacyFile() {
        var simulator = new Simulator(20);
        using var ms = new MemoryStream(TestFile("legacy.tproj"));

        PersistenceHelper.SaveLoadUnit(simulator, ms, PersistenceFileType.Project, PersistenceFileMode.Load);

        Assert.Equal(ms.Length, ms.Position);
        Assert.Equal(SimulatorMode.Timmethy, simulator.Mode);
        for (var i = 0; i < simulator.RandomAccessMemory.Length; i++)
            Assert.Equal(ExpectedRam.GetValueOrDefault(i), simulator.RandomAccessMemory[i]);
        Assert.Equal(19999, simulator.RandomAccessMemory.ValueMaximum);
        AssertJohnnyMicroCode(simulator);
    }

    [Fact]
    public void DefaultMicroCode_ReadsBuiltInFiles() {
        var simulator = new Simulator(20);
        DefaultMicroCode.Apply(simulator);
        AssertJohnnyMicroCode(simulator);

        MicroProgramMemory bonsai = DefaultMicroCode.Create(simulator, SimulatorMode.Bonsai);
        Assert.Equal("fetch", bonsai[0].MacroName);
        Assert.Equal("pc->ab", bonsai[0].Operation.Name);
        Assert.NotNull(bonsai[0].Operation.MicroAction);
    }

    [Fact]
    public void LoadMacroCode_ReplacesOnlyRam() {
        var simulator = new Simulator(20) { Mode = SimulatorMode.Bonsai };
        using var ms = new MemoryStream(TestFile("legacy.tram"));

        PersistenceHelper.SaveLoadUnit(simulator, ms, PersistenceFileType.MacroCode, PersistenceFileMode.Load);

        Assert.Equal(SimulatorMode.Bonsai, simulator.Mode);
        Assert.Equal(2011, simulator.RandomAccessMemory[1]);
    }

    [Theory]
    [InlineData(PersistenceFileType.Project)]
    [InlineData(PersistenceFileType.MacroCode)]
    [InlineData(PersistenceFileType.MicroCode)]
    public void RoundTrip_PreservesState(PersistenceFileType type) {
        Simulator source = CreateReferenceSimulator();
        source.MicroProgramMemory[57] = new MicroOperationCell { MacroName = "MY", Operation = source.InstructionSet[22] };
        source.MicroProgramMemory[58] = new MicroOperationCell { MacroName = "", Operation = source.InstructionSet[1] };
        byte[] data = Save(source, type);

        var target = new Simulator(20);
        using var ms = new MemoryStream(data);
        PersistenceHelper.SaveLoadUnit(target, ms, type, PersistenceFileMode.Load);

        if (type != PersistenceFileType.MacroCode)
        {
            Assert.Equal(source.Mode, target.Mode);
            for (var i = 0; i < source.MicroProgramMemory.Length; i++)
            {
                Assert.Equal(source.MicroProgramMemory[i].MacroName, target.MicroProgramMemory[i].MacroName);
                Assert.Equal(source.MicroProgramMemory[i].Operation.Id, target.MicroProgramMemory[i].Operation.Id);
            }
        }
        if (type != PersistenceFileType.MicroCode)
            Assert.Equal(source.RandomAccessMemory.ToArray(), target.RandomAccessMemory.ToArray());
    }

    [Theory]
    [InlineData(PersistenceFileType.Project, "legacy.tram")]
    [InlineData(PersistenceFileType.MacroCode, "legacy.tmpm")]
    [InlineData(PersistenceFileType.MicroCode, "legacy.tram")]
    public void Load_WrongFileType_Throws_AndLeavesSimulatorUntouched(PersistenceFileType type, string file) {
        var simulator = new Simulator(20);
        DefaultMicroCode.Apply(simulator);
        MicroProgramMemory mpm = simulator.MicroProgramMemory;
        ClippedIntegerMemory ram = simulator.RandomAccessMemory;
        using var ms = new MemoryStream(TestFile(file));

        Assert.Throws<SerializationException>(() =>
            PersistenceHelper.SaveLoadUnit(simulator, ms, type, PersistenceFileMode.Load));
        Assert.Same(mpm, simulator.MicroProgramMemory);
        Assert.Same(ram, simulator.RandomAccessMemory);
        Assert.Equal(SimulatorMode.Johnny, simulator.Mode);
    }

    [Fact]
    public void Load_Garbage_ThrowsSerializationException() {
        var simulator = new Simulator(20);
        using var ms = new MemoryStream("this is not a timmethy file"u8.ToArray());
        Assert.Throws<SerializationException>(() =>
            PersistenceHelper.SaveLoadUnit(simulator, ms, PersistenceFileType.Project, PersistenceFileMode.Load));
    }

    /// <summary>
    ///     The desktop version built this micro code by hand at startup (FrmMain.ManualChanges) and loaded johnny.tmpm
    ///     whenever the mode changed. The web version always uses johnny.tmpm, so both must be identical.
    /// </summary>
    [Fact]
    public void DefaultMicroCode_MatchesOriginalStartupMicroCode() {
        string[][] macros = [
            ["fetch", "pc->ab", "ram->db", "db->ins", "ins->mc"],
            ["TAKE", "acc:=0", "ins->ab", "ram->db", "plus", "pc++", "mc:=0"],
            ["ADD", "ins->ab", "ram->db", "plus", "pc++", "mc:=0"],
            ["SUB", "ins->ab", "ram->db", "minus", "pc++", "mc:=0"],
            ["SAVE", "ins->ab", "acc->db", "db->ram", "pc++", "mc:=0"],
            ["JMP", "ins->pc", "mc:=0"],
            ["TST", "ins->ab", "ram->db", "db->acc", "=0:pc++", "pc++", "mc:=0"],
            ["INC", "acc:=0", "ins->ab", "ram->db", "plus", "acc++", "acc->db", "db->ram", "pc++", "mc:=0"],
            ["DEC", "acc:=0", "ins->ab", "ram->db", "plus", "acc--", "acc->db", "db->ram", "pc++", "mc:=0"],
            ["NULL", "ins->ab", "acc:=0", "acc->db", "db->ram", "pc++", "mc:=0"],
            ["HLT", "stop", "mc:=0"]
        ];
        var simulator = new Simulator(20);
        MicroProgramMemory mpm = DefaultMicroCode.Create(simulator, SimulatorMode.Johnny);

        for (var cell = 0; cell < mpm.Length; cell++)
        {
            int macro = cell / 10, step = cell % 10;
            string[]? definition = macro < macros.Length ? macros[macro] : null;
            string expectedName = definition != null && step < definition.Length - 1 ? definition[step + 1] : "";
            Assert.Equal(expectedName, mpm[cell].Operation.Name ?? "");
            Assert.Equal(step == 0 ? definition?[0] : null, mpm[cell].MacroName);
        }
    }

    private static void AssertJohnnyMicroCode(Simulator simulator) {
        string[] expected = ["fetch", "TAKE", "ADD", "SUB", "SAVE", "JMP", "TST", "INC", "DEC", "NULL", "HLT"];
        for (var i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], simulator.MicroProgramMemory[i * 10].MacroName);
        string[] fetch = ["pc->ab", "ram->db", "db->ins", "ins->mc"];
        for (var i = 0; i < fetch.Length; i++)
            Assert.Equal(fetch[i], simulator.MicroProgramMemory[i].Operation.Name);
    }
}
