// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: InstructionExecuter.cs (Timmethy.Core)
// Timestamp: 11.08.2016 00:43
// ----------------------------------------------------------------

using System;
using System.Threading;
using System.Threading.Tasks;
using Timmethy.Core.Helpers;
using Timmethy.Core.Memory.VisualizedCell;

namespace Timmethy.Core {
    // Declared inside the namespace so that Memory<T> wins over System.Memory<T>
    using Timmethy.Core.Memory;

    /// <summary>
    ///     Provides execution support for instructions, macros and program(s).
    /// </summary>
    public class InstructionExecuter : PropertyChangedNotifier {
        /// <summary>
        ///     Maximum amount of instructions a single macro may execute before it is considered to never return to the
        ///     fetch cycle (micro address 0). Prevents a faulty micro program from freezing the application.
        /// </summary>
        public const int MaxInstructionsPerMacro = 10000;

        private readonly IMemoryCellInfoProvider<MicroOperationCell> _cellContainer;
        private readonly object _lockObj = new object();
        private int _position;

        /// <summary>
        ///     Initializes a new instance of the <see cref="InstructionExecuter" /> class.
        /// </summary>
        /// <param name="cellContainer"></param>
        public InstructionExecuter(IMemoryCellInfoProvider<MicroOperationCell> cellContainer) {
            if (cellContainer == null)
                throw new ArgumentNullException(nameof(cellContainer));
            _cellContainer = cellContainer;
        }

        /// <summary>
        ///     Points at the current micro program memory cell/instruction.
        /// </summary>
        public int Position {
            get { return _position; }
            set {
                int clipped = value.ClipIn(0, _cellContainer.RelatedMemory.Length);
                if (_position == clipped) return;
                _position = clipped;
                OnPositionChanged();
            }
        }

        /// <summary>
        ///     Current MicroOperationCell reference pointed at.
        /// </summary>
        public MicroOperationCell Current => _cellContainer.RelatedMemory.GetCell(Position);

        /// <summary>
        ///     Executes the instruction currently pointed at.
        /// </summary>
        public void ExecuteCurrent() {
            lock (_lockObj)
            {
                //If the instruction does not perform a jump itself update position
                //example: instructions such as ins->mc and mc:=0 perform jumps themselves
                //=> there is no need to update (increment) the position
                int tempPos = Position;
                Current.Operation.MicroAction?.Invoke();
                if (Position == tempPos) Position++;
                else OnMacroExecuted(); //raising MacroExecuted event when a whole macro was executed
                OnInstructionExecuted();
            }
        }

        /// <summary>
        ///     Executes a whole macro.
        /// </summary>
        public void ExecuteMacro() {
            lock (_lockObj)
            {
                ExecuteCurrent();
                for (var executed = 1; Position != 0; executed++)
                {
                    if (executed >= MaxInstructionsPerMacro)
                        throw new InvalidOperationException(
                            $"The macro did not return to micro address 0 within {MaxInstructionsPerMacro} instructions.");
                    ExecuteCurrent();
                }
                OnMacroExecuted(); //obsolete/not needed anymore
            }
        }

        #region PositionChanged Support

        /// <summary>
        ///     Raises the PropertyChanged event for the Position property.
        ///     Is called by the Position-setter method when position has changed.
        /// </summary>
        protected virtual void OnPositionChanged() {
            RaisePropertyChanged(nameof(Position), nameof(Current));
        }

        #endregion

        #region Program Execution

        private CancellationTokenSource _programExecution;
        private int _macroExecutionInterval;

        /// <summary>
        ///     Starts the program execution: a macro is executed every <paramref name="interval" /> milliseconds until
        ///     <see cref="StopProgram" /> is called (e.g. by the "stop" instruction).
        ///     The macros are executed on the caller's synchronization context (the UI thread).
        /// </summary>
        /// <param name="interval">The macro execution interval in milliseconds.</param>
        public void StartProgram(int interval) {
            if (IsExecutingProgram) return;
            _macroExecutionInterval = Math.Max(1, interval);
            _programExecution = new CancellationTokenSource();
            IsExecutingProgram = true;
            _ = RunProgramAsync(_programExecution.Token);
        }

        /// <summary>
        ///     Stops the program execution.
        /// </summary>
        public void StopProgram() {
            if (!IsExecutingProgram) return;
            _programExecution.Cancel();
            _programExecution.Dispose();
            _programExecution = null;
            IsExecutingProgram = false;
        }

        /// <summary>
        ///     Changes the macro execution interval of a running program.
        /// </summary>
        /// <param name="interval">The macro execution interval in milliseconds.</param>
        public void ChangeMacroExecutionInterval(int interval) {
            _macroExecutionInterval = Math.Max(1, interval);
        }

        private bool _isExecutingProgram;

        /// <summary>
        ///     Gets whether a program is currently executed.
        /// </summary>
        public bool IsExecutingProgram {
            private set {
                if (_isExecutingProgram == value) return;
                _isExecutingProgram = value;
                RaisePropertyChanged(nameof(IsExecutingProgram));
            }
            get { return _isExecutingProgram; }
        }

        private async Task RunProgramAsync(CancellationToken cancellationToken) {
            try
            {
                while (true)
                {
                    await Task.Delay(_macroExecutionInterval, cancellationToken);
                    ExecuteMacro();
                    // "stop" cancels the token while the macro is executed
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Program was stopped
            }
            catch (Exception ex)
            {
                StopProgram();
                OnProgramFaulted(ex);
            }
        }

        /// <summary>
        ///     Occurs when the program execution was aborted because an instruction failed.
        /// </summary>
        public event EventHandler<ProgramFaultedEventArgs> ProgramFaulted;

        protected virtual void OnProgramFaulted(Exception exception) {
            ProgramFaulted?.Invoke(this, new ProgramFaultedEventArgs(exception));
        }

        #endregion

        #region InstructionExecuted Support

        /// <summary>
        ///     Occurs when a instruction was executed.
        /// </summary>
        public event EventHandler InstructionExecuted;

        /// <summary>
        ///     Raises the InstructionExecuted event
        /// </summary>
        protected virtual void OnInstructionExecuted() {
            InstructionExecuted?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region MacroExecuted Support

        /// <summary>
        ///     Occurs when a macro was executed.
        /// </summary>
        public event EventHandler MacroExecuted;

        /// <summary>
        ///     Raises the MacroExecuted event.
        /// </summary>
        protected virtual void OnMacroExecuted() {
            MacroExecuted?.Invoke(this, EventArgs.Empty);
        }

        #endregion
    }

    /// <summary>
    ///     Provides the exception that aborted a program execution.
    /// </summary>
    public class ProgramFaultedEventArgs : EventArgs {
        public ProgramFaultedEventArgs(Exception exception) {
            Exception = exception;
        }

        public Exception Exception { get; }
    }
}
