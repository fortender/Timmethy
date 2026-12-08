// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: Home.razor.cs (Timmethy.Web) - port of FrmMain.cs
// ----------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;
using System.Runtime.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Timmethy.Core;
using Timmethy.Core.Configuration;
using Timmethy.Core.Memory;
using Timmethy.Web.Components;
using static Timmethy.Core.Register.Type;
using RegisterType = Timmethy.Core.Register.Type;
using MicroProgramMemory = Timmethy.Core.Memory.Memory<Timmethy.Core.Memory.MicroOperationCell>;

namespace Timmethy.Web.Pages;

/// <summary>
///     Contains all necessary event handlers for the user interface.
/// </summary>
public partial class Home : IDisposable {
    private const int MacroAmount = 20;
    private const int VisualizationDelay = 800;
    private const long MaxFileSize = 1024 * 1024;

    private const string MessageMacroNameTooLong = "Due to visualization reasons the macro name should not be longer than six chars";
    private const string MessageMacroNameTooShort = "The macro name should be at least two chars long!";
    private const string MessageMacroOverride =
        "There is already a macro defined at the specified address.\nDo you really want to override it? (This can not be undone!)";
    private const string MessageEndOfMicroProgramMemoryReached =
        "End of micro program memory reached. Stopping the current record...";
    private const string MessageSerializationErrorOnLoad =
        "Either the file you are trying to load is corrupt or not compatible with this version of Timmethy.";

    private readonly Simulator _simulator;
    private readonly MacroRecorder _recorder;
    private readonly EventCallback<int> _ramRowClicked;

    private InputFile? _projectFileInput;
    private InputFile? _macroCodeFileInput;
    private InputFile? _microCodeFileInput;
    private RamCellEditor _ramCellEditor = default!;
    private SettingsDialog _settingsDialog = default!;
    private MessageBox _messageBox = default!;

    private bool _showControlUnit;
    private int _selectedMicroRow;
    private int _selectedRamRow;
    private bool _scrollMicroGrid;
    private bool _scrollRamGrid;
    private int _delay = 5;
    private string _addressBusInput = "000";
    private string _dataBusInput = "00000";
    private int _recordMacroAddress = 10;
    private string _recordMacroName = "NN";
    private MicroButton? _visualizedButton;
    private bool _visualizing;
    private bool _hasUnsavedChanges;
    private bool? _leaveWarningEnabled;
    private MicroProgramMemory? _hookedMicroProgramMemory;
    private ClippedIntegerMemory? _hookedRandomAccessMemory;

    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Home" /> page.
    /// </summary>
    public Home() {
        _simulator = new Simulator(MacroAmount) { Mode = SimulatorMode.Johnny };
        DefaultMicroCode.Apply(_simulator);
        _recorder = new MacroRecorder(_simulator);
        _ramRowClicked = EventCallback.Factory.Create<int>(this, OpenRamCellEditorAsync);
        SubscribeSimulatorEvents();
        HookMemories();
    }

    private InstructionExecuter Executer => _simulator.VisualizedMicroProgramMemory.Executer;

    protected override async Task OnAfterRenderAsync(bool firstRender) {
        if (_scrollMicroGrid)
        {
            _scrollMicroGrid = false;
            await JS.InvokeVoidAsync("timmethy.scrollRowIntoView", "micro-grid", _selectedMicroRow);
        }
        if (_scrollRamGrid)
        {
            _scrollRamGrid = false;
            await JS.InvokeVoidAsync("timmethy.scrollRowIntoView", "ram-grid", _selectedRamRow);
        }
        if (_leaveWarningEnabled != _hasUnsavedChanges)
        {
            _leaveWarningEnabled = _hasUnsavedChanges;
            await JS.InvokeVoidAsync("timmethy.setLeaveWarning", _hasUnsavedChanges);
        }
    }

    public void Dispose() {
        Executer.StopProgram();
    }

    #region Simulator events

    /// <summary>
    ///     Subscribes to the <see cref="Simulator" />'s events in order to establish the connection between Core and UI.
    /// </summary>
    private void SubscribeSimulatorEvents() {
        _simulator.SimulatorModeChanged += Simulator_SimulatorModeChanged;
        Executer.InstructionExecuted += (_, _) => SelectMicroRow(Executer.Position);
        Executer.MacroExecuted += (_, _) => {
            SelectRamRow(_simulator.Registers[PC]);
            if (Executer.IsExecutingProgram)
                _ = InvokeAsync(StateHasChanged);
        };
        Executer.PropertyChanged += Executer_PropertyChanged;
        Executer.ProgramFaulted += (_, e) => _ = InvokeAsync(async () => {
            StateHasChanged();
            await ShowErrorAsync("Program Execution Aborted", e.Exception);
        });
        _simulator.Registers.CellChanged += (_, e) => {
            if ((RegisterType) e.CellIndex == AB)
                SelectRamRow(_simulator.Registers[AB]);
        };
        _recorder.RecordingPositionChanged += (sender, _) => SelectMicroRow(((MacroRecording) sender!).Position);
    }

    private void Executer_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(InstructionExecuter.IsExecutingProgram))
            _ = InvokeAsync(StateHasChanged);
    }

    /// <summary>
    ///     Is called when the mode of the <see cref="Simulator" /> has changed: loads the micro code of the new mode
    ///     (when a file is loaded, its micro code replaces it right afterwards).
    /// </summary>
    private void Simulator_SimulatorModeChanged(object? sender, SimulatorModeChangedEventArgs e) {
        DefaultMicroCode.Apply(_simulator);
        HookMemories();
        _hasUnsavedChanges = true;
    }

    /// <summary>
    ///     Tracks changes of the memories to warn before the page is left with unsaved changes.
    ///     Has to be called whenever a memory instance is replaced.
    /// </summary>
    private void HookMemories() {
        if (_hookedMicroProgramMemory != _simulator.MicroProgramMemory)
        {
            if (_hookedMicroProgramMemory != null) _hookedMicroProgramMemory.CellChanged -= Memory_CellChanged;
            _hookedMicroProgramMemory = _simulator.MicroProgramMemory;
            _hookedMicroProgramMemory.CellChanged += Memory_CellChanged;
        }
        if (_hookedRandomAccessMemory != _simulator.RandomAccessMemory)
        {
            if (_hookedRandomAccessMemory != null) _hookedRandomAccessMemory.CellChanged -= Memory_CellChanged;
            _hookedRandomAccessMemory = _simulator.RandomAccessMemory;
            _hookedRandomAccessMemory.CellChanged += Memory_CellChanged;
        }
    }

    private void Memory_CellChanged(object? sender, CellChangedEventArgs e) => _hasUnsavedChanges = true;

    private void SelectMicroRow(int index) {
        _selectedMicroRow = index;
        _scrollMicroGrid = true;
    }

    private void SelectRamRow(int index) {
        _selectedRamRow = index;
        _scrollRamGrid = true;
    }

    #endregion

    #region Persistence Support

    private async Task OpenFilePickerAsync(PersistenceFileType type) {
        InputFile? input = type switch {
            PersistenceFileType.Project => _projectFileInput,
            PersistenceFileType.MacroCode => _macroCodeFileInput,
            _ => _microCodeFileInput
        };
        if (input?.Element is { } element)
            await JS.InvokeVoidAsync("timmethy.openFilePicker", element);
    }

    private async Task LoadAsync(InputFileChangeEventArgs e, PersistenceFileType type) {
        try
        {
            using var buffer = new MemoryStream();
            await using (Stream stream = e.File.OpenReadStream(MaxFileSize))
                await stream.CopyToAsync(buffer);
            buffer.Position = 0;

            PersistenceHelper.SaveLoadUnit(_simulator, buffer, type, PersistenceFileMode.Load);
            HookMemories();
            _hasUnsavedChanges = type != PersistenceFileType.Project;
            StateHasChanged();
            await _messageBox.ShowAsync($"{type} file loaded successfully!", "File Loaded");
        }
        catch (Exception ex) when (ex is SerializationException or IOException)
        {
            await _messageBox.ShowAsync(MessageSerializationErrorOnLoad, nameof(SerializationException),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task SaveAsync(PersistenceFileType type) {
        try
        {
            using var buffer = new MemoryStream();
            PersistenceHelper.SaveLoadUnit(_simulator, buffer, type, PersistenceFileMode.Save);
            buffer.Position = 0;

            string extension = PersistenceHelper.GetFileExtension(type);
            string fileName = type switch {
                PersistenceFileType.Project => "project",
                PersistenceFileType.MacroCode => "macrocode",
                _ => "microcode"
            } + extension;
            using var streamReference = new DotNetStreamReference(buffer, leaveOpen: true);
            bool saved = await JS.InvokeAsync<bool>("timmethy.saveFile", fileName, streamReference,
                PersistenceHelper.GetFileDescription(type), extension);
            if (!saved) return;

            if (type == PersistenceFileType.Project)
                _hasUnsavedChanges = false;
            await _messageBox.ShowAsync($"{type} file saved successfully!", "File Saved");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowErrorAsync("File Not Saved", ex);
        }
    }

    #endregion

    #region Misc

    /// <summary>
    ///     Launches the settings dialog.
    /// </summary>
    private async Task ShowSettingsAsync() {
        SimulatorMode? mode = await _settingsDialog.ShowAsync(_simulator.Mode);
        if (mode.HasValue)
            _simulator.Mode = mode.Value;
    }

    /// <summary>
    ///     Is called when the control unit toggle has changed its state.
    /// </summary>
    private void ToggleControlUnit() => _showControlUnit = !_showControlUnit;

    private string PanelBackground => !_showControlUnit
        ? "images/timmethypanelbgdis.png"
        : _simulator.Mode == SimulatorMode.Timmethy
            ? "images/timmethymodepanelbg.png"
            : "images/timmethypanelbg.png";

    /// <summary>
    ///     Opens the RAM cell editor for the clicked RAM grid row.
    /// </summary>
    private async Task OpenRamCellEditorAsync(int address) {
        _selectedRamRow = address;
        List<(int Id, string Name)> macros = _simulator.MicroProgramMemory
            .Select((cell, index) => (Id: index / 10, cell.MacroName))
            .Where(m => !string.IsNullOrEmpty(m.MacroName))
            .ToList()!;
        switch (await _ramCellEditor.ShowAsync(address, _simulator.RandomAccessMemory[address], macros))
        {
            case RamCellEditorResult.Apply:
                // Same order as setting HighLowValueCell.Hi and .Lo in the desktop version
                ClippedIntegerMemory ram = _simulator.RandomAccessMemory;
                ram[address] = _ramCellEditor.HiCode * 1000 + ram[address] % 1000;
                ram[address] = ram[address] / 1000 * 1000 + _ramCellEditor.LoCode;
                break;
            case RamCellEditorResult.SetZero:
                _simulator.RandomAccessMemory[address] = 0;
                break;
        }
    }

    private void OnBusKeyDown(KeyboardEventArgs e, RegisterType bus) {
        if (e.Key == "Enter")
            SetBusValue(bus);
    }

    /// <summary>
    ///     Sets the entered value to the chosen bus.
    /// </summary>
    private void SetBusValue(RegisterType bus) {
        string text = bus == AB ? _addressBusInput : _dataBusInput;
        if (text.Length == 0) return;
        _simulator.Registers[bus] = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            ? value
            : int.MaxValue; // clipped to the register's range
    }

    #endregion

    #region Instruction Execution

    /// <summary>
    ///     Is called when a micro step shall be performed by user interaction.
    /// </summary>
    private async Task MicroStep() {
        try
        {
            Executer.ExecuteCurrent();
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Micro Instruction Failed", ex);
        }
    }

    /// <summary>
    ///     Is called when a button which shall run a micro command is pressed:
    ///     visualizes the data path, blocks the user interaction for a moment and executes the instruction.
    /// </summary>
    private async Task ExecuteMicroCommandAsync(MicroButton button) {
        if (_visualizing) return;
        _visualizedButton = button;
        _visualizing = true;
        StateHasChanged();
        await Task.Delay(VisualizationDelay);
        _visualizedButton = null;
        _visualizing = false;

        MicroOperation instruction = _simulator.InstructionSet.SingleOrDefault(o => o.Name == button.Operation);
        try
        {
            instruction.MicroAction?.Invoke();
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Micro Instruction Failed", ex);
            return;
        }

        // Macro recording
        if (!_recorder.IsRecording) return;
        MacroRecording record = _recorder.Current;
        if (record.Position == _simulator.MicroProgramMemory.Length - 1)
        {
            StateHasChanged();
            await _messageBox.ShowAsync(MessageEndOfMicroProgramMemoryReached, "End Of Memory");
            StopRecording();
        }
        record.PlaceCell(instruction);
    }

    #endregion

    #region Macro Execution

    /// <summary>
    ///     Clears the RAM by initializing a new instance.
    /// </summary>
    private void ResetMacroCode() {
        ClippedIntegerMemory oldMemory = _simulator.RandomAccessMemory;
        _simulator.RandomAccessMemory = new ClippedIntegerMemory(oldMemory.Length, oldMemory.ValueMaximum);
        HookMemories();
        _hasUnsavedChanges = true;
    }

    /// <summary>
    ///     Executes the macro that the program counter is pointing at.
    /// </summary>
    private async Task MacroStep() {
        try
        {
            Executer.ExecuteMacro();
        }
        catch (Exception ex)
        {
            await ShowErrorAsync("Macro Execution Failed", ex);
        }
    }

    /// <summary>
    ///     Starts the program execution.
    /// </summary>
    private void RunProgram() => Executer.StartProgram(MacroExecutionInterval);

    /// <summary>
    ///     Pauses/Stops the program execution.
    /// </summary>
    private void PauseProgram() => Executer.StopProgram();

    private int MacroExecutionInterval => _delay * 200;

    private string DelayText => $"{_delay / 5.0} s";

    /// <summary>
    ///     Controls the macro execution interval (program execution).
    /// </summary>
    private void OnDelayChanged(ChangeEventArgs e) {
        if (!int.TryParse(e.Value?.ToString(), out int delay)) return;
        _delay = Math.Clamp(delay, 1, 10);
        if (Executer.IsExecutingProgram)
            Executer.ChangeMacroExecutionInterval(MacroExecutionInterval);
    }

    /// <summary>
    ///     Resets all registers.
    /// </summary>
    private void ResetRegisters() {
        for (var i = 0; i < _simulator.Registers.Length; i++)
            _simulator.Registers[i] = 0;
    }

    #endregion

    #region Macro Recording

    /// <summary>
    ///     Starts/Stops the recording when the RecordMacro button is pressed.
    /// </summary>
    private async Task ToggleRecordingAsync() {
        if (_recorder.IsRecording)
        {
            StopRecording();
            return;
        }
        if (!await ValidateMacroNameAsync()) return;
        int macroAddress = _recordMacroAddress;
        if (MacroRecording.Exists(_simulator, macroAddress) &&
            await _messageBox.ShowAsync(MessageMacroOverride, "Macro Override", MessageBoxButtons.YesNo) == MessageBoxResult.No)
            return;
        _recorder.Record(macroAddress, _recordMacroName);
        SelectMicroRow(_recorder.Current.Position);
    }

    private void StopRecording() {
        if (!_recorder.IsRecording) return;
        _recorder.Stop();
        SelectMicroRow(Executer.Position);
    }

    private void OnRecordAddressChanged(ChangeEventArgs e) {
        if (int.TryParse(e.Value?.ToString(), out int address))
            _recordMacroAddress = Math.Clamp(address, 10, _simulator.MicroProgramMemory.Length - 10);
    }

    private async Task OnRecordNameChangedAsync(ChangeEventArgs e) {
        _recordMacroName = e.Value?.ToString() ?? "";
        await ValidateMacroNameAsync();
    }

    /// <summary>
    ///     Checks the recording macro name: it has to be two to six chars long.
    /// </summary>
    private async Task<bool> ValidateMacroNameAsync() {
        if (_recordMacroName.Length > 6)
        {
            await _messageBox.ShowAsync(MessageMacroNameTooLong, "Macro name too long", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        if (_recordMacroName.Length < 2)
        {
            await _messageBox.ShowAsync(MessageMacroNameTooShort, "Macro name too short", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        return true;
    }

    #endregion

    #region Visualization

    private sealed record MicroButton(string Operation, int X, int Y, int Width, bool ControlUnit);

    private readonly record struct Highlight(int X, int Y, int Width, int Height, string Color);

    private readonly record struct MicroOperationCellView(string? MacroName, string InstructionName);

    private const string Red = "#ff0000";
    private const string DarkGreen = "#006400";
    private const string DarkRed = "#8b0000";
    private const string DarkBlue = "#00008b";

    /// <summary>
    ///     The micro instruction buttons. Control unit buttons are only visible when the control unit is shown.
    ///     Some buttons move depending on the simulator mode.
    /// </summary>
    private IEnumerable<MicroButton> MicroButtons {
        get {
            bool timmethy = _simulator.Mode == SimulatorMode.Timmethy;
            // control unit
            yield return new MicroButton("db->ins", 358, 208, 60, true);
            yield return new MicroButton("ins->ab", 469, 143, 60, true);
            yield return new MicroButton("ins->mc", 421, 274, 60, true);
            yield return new MicroButton("ins->pc", 528, timmethy ? 192 : 208, 60, true);
            yield return new MicroButton("ins+pc", 528, 226, 60, true);
            yield return new MicroButton("ins->acc", 528, 271, 60, true);
            yield return new MicroButton("pc->ab", 629, 143, 60, true);
            yield return new MicroButton("=0:pc++", 629, 266, 60, true);
            yield return new MicroButton("pc++", 629, 294, 60, true);
            yield return new MicroButton("mc:=0", timmethy ? 523 : 594, timmethy ? 337 : 499, 60, true);
            yield return new MicroButton("stop", timmethy ? 523 : 594, 533, 60, true);
            yield return new MicroButton("db->br", 599, 535, 60, true);
            yield return new MicroButton("br-db->db", 652, 506, 60, true);
            // memory
            yield return new MicroButton("ram->db", 203, 507, 60, false);
            yield return new MicroButton("db->ram", 130, 540, 60, false);
            // arithmetic logic unit
            yield return new MicroButton("acc:=0", 850, 96, 75, false);
            yield return new MicroButton("acc++", 850, 130, 75, false);
            yield return new MicroButton("acc--", 850, 164, 75, false);
            yield return new MicroButton("plus", 743, 392, 75, false);
            yield return new MicroButton("minus", 743, 426, 75, false);
            yield return new MicroButton("db->acc", 743, 460, 75, false);
            yield return new MicroButton("acc->db", 850, 460, 75, false);
        }
    }

    private IEnumerable<MicroButton> VisibleMicroButtons =>
        MicroButtons.Where(b => (_showControlUnit || !b.ControlUnit) && !IsHiddenByMode(b.Operation));

    /// <summary>
    ///     Gets whether a control is not available in the current simulator mode ("br" = basis register).
    /// </summary>
    private bool IsHiddenByMode(string operation) => _simulator.Mode switch {
        SimulatorMode.Bonsai => operation is "acc:=0" or "plus" or "minus" or "db->br" or "br-db->db" or "br"
            or "ins+pc" or "ins->acc",
        SimulatorMode.Johnny => operation is "db->br" or "br-db->db" or "br" or "ins+pc" or "ins->acc",
        _ => false
    };

    /// <summary>
    ///     The boxes drawn while an instruction is executed manually via user interface.
    /// </summary>
    private IEnumerable<Highlight> ActiveHighlights {
        get {
            if (_visualizedButton is not { } b) yield break;
            switch (b.Operation)
            {
                case "acc:=0" or "acc++" or "acc--" or "pc++" or "=0:pc++" or "mc:=0" or "stop":
                    yield return new Highlight(b.X - 3, b.Y - 3, b.Width + 6, 28 + 6, Red);
                    break;
                case "plus" or "minus" or "db->acc":
                    yield return new Highlight(764, 327, 32, 250, DarkGreen);
                    break;
                case "acc->db":
                    yield return new Highlight(871, 366, 32, 184, DarkGreen);
                    break;
                case "db->br":
                    yield return new Highlight(622, 504, 15, 74, DarkGreen);
                    break;
                case "br-db->db":
                    yield return new Highlight(677, 465, 9, 28, DarkGreen);
                    yield return new Highlight(665, 549, 9, 28, DarkGreen);
                    yield return new Highlight(694, 534, 9, 31, DarkGreen);
                    break;
                case "db->ins":
                    yield return new Highlight(360, 208, 25, 370, DarkGreen);
                    break;
                case "db->ram":
                    yield return new Highlight(145, 520, 32, 58, DarkGreen);
                    break;
                case "ram->db":
                    yield return new Highlight(217, 497, 32, 58, DarkGreen);
                    break;
                case "ins->mc":
                    yield return new Highlight(443, 240, 17, 60, DarkRed);
                    break;
                case "ins->ab":
                    yield return new Highlight(487, 110, 24, 88, DarkBlue);
                    break;
                case "ins->pc" or "ins+pc":
                    yield return new Highlight(525, 211, 65, 23, DarkBlue);
                    break;
                case "ins->acc":
                    yield return new Highlight(534, 235, 16, 56, DarkBlue);
                    yield return new Highlight(537, 277, 77, 18, DarkBlue);
                    yield return new Highlight(596, 277, 19, 66, DarkBlue);
                    yield return new Highlight(598, 325, 113, 18, DarkBlue);
                    break;
                case "pc->ab":
                    yield return new Highlight(645, 110, 24, 88, DarkBlue);
                    break;
            }
        }
    }

    private MicroOperationCellView MicroCell(int index) {
        MicroOperationCell cell = _simulator.MicroProgramMemory[index];
        return new MicroOperationCellView(cell.MacroName,
            string.IsNullOrWhiteSpace(cell.Operation.Name) ? "---" : cell.Operation.Name);
    }

    /// <summary>
    ///     The name of the instruction the micro code pointer points at.
    /// </summary>
    private string CurrentInstructionName => Executer.Position < _simulator.MicroProgramMemory.Length
        ? MicroCell(Executer.Position).InstructionName
        : "---";

    private string? RamMacroName(int value) {
        int hi = value / 1000;
        return hi > 0 && hi * 10 < _simulator.MicroProgramMemory.Length
            ? _simulator.MicroProgramMemory[hi * 10].MacroName
            : null;
    }

    private async Task ShowErrorAsync(string title, Exception ex) {
        await _messageBox.ShowAsync(ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static string Format(int value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    private static string DigitsOnly(object? value) => new((value?.ToString() ?? "").Where(char.IsAsciiDigit).ToArray());

    private static string Pos(int x, int y) => $"left:{x}px;top:{y}px;";

    private static string Box(int x, int y, int width, int height) =>
        $"left:{x}px;top:{y}px;width:{width}px;height:{height}px;";

    #endregion
}
