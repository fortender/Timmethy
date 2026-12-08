// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: MicroOperationCell.cs (Timmethy.Core)
// Timestamp: 11.08.2016 00:43
// ----------------------------------------------------------------

using System;

namespace Timmethy.Core.Memory {
    /// <summary>
    ///     Contains the basic cell information for the micro program memory.
    /// </summary>
    public struct MicroOperationCell : IEquatable<MicroOperationCell> {
        /// <summary>
        ///     The specified <see cref="MicroOperation" /> value containing the instruction information
        /// </summary>
        public MicroOperation Operation { get; set; }

        /// <summary>
        ///     The optional macro name.
        ///     Is only set for the macro introduction cell (every tenth cell in micro code).
        /// </summary>
        public string MacroName { get; set; }

        public bool Equals(MicroOperationCell other) {
            return Operation.Equals(other.Operation) && MacroName == other.MacroName;
        }
    }
}