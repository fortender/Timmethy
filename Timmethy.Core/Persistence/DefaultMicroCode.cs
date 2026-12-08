// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: DefaultMicroCode.cs (Timmethy.Core)
// ----------------------------------------------------------------

using System.IO;
using Timmethy.Core.Configuration;

namespace Timmethy.Core {
    // Declared inside the namespace so that Memory<T> wins over System.Memory<T>
    using Timmethy.Core.Memory;

    /// <summary>
    ///     Provides the built-in micro code of the Bonsai and Johnny instruction sets.
    /// </summary>
    public static class DefaultMicroCode {
        /// <summary>
        ///     Creates a micro program memory holding the default micro code of the specified simulator mode.
        ///     The Timmethy mode uses the Johnny micro code.
        /// </summary>
        public static Memory<MicroOperationCell> Create(Simulator simulator, SimulatorMode mode) {
            string resourceName = mode == SimulatorMode.Bonsai ? "bonsai.tmpm" : "johnny.tmpm";
            using Stream stream = typeof(DefaultMicroCode).Assembly
                .GetManifestResourceStream("Timmethy.Core.Resources." + resourceName);
            return PersistenceHelper.ReadMicroCodeMemory(simulator, stream);
        }

        /// <summary>
        ///     Replaces the micro program memory of the simulator by the default micro code of its current mode.
        /// </summary>
        public static void Apply(Simulator simulator) {
            simulator.MicroProgramMemory = Create(simulator, simulator.Mode);
        }
    }
}
