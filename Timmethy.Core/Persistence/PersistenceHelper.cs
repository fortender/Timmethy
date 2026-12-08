// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: PersistenceHelper.cs (Timmethy.Core)
// Timestamp: 11.08.2016 00:43
// ----------------------------------------------------------------

using System;
using System.IO;
using System.Runtime.Serialization;
using Timmethy.Core.Configuration;
using Timmethy.Core.Persistence;

namespace Timmethy.Core {
    // Declared inside the namespace so that Memory<T> wins over System.Memory<T>
    using Timmethy.Core.Memory;

    /// <summary>
    ///     Defines whether the function shall load or save the content.
    /// </summary>
    public enum PersistenceFileMode {
        Load,
        Save
    }

    /// <summary>
    ///     Covers all savable types such as micro/macro code and both combined (project file).
    /// </summary>
    public enum PersistenceFileType {
        MicroCode,
        MacroCode,
        Project
    }

    /// <summary>
    ///     Provides all the serialization and deserialization of specific components.
    ///     It is used to write and read files of the specific type.
    ///     The file format is compatible with the files of the original desktop version.
    /// </summary>
    public static class PersistenceHelper {
        /// <summary>
        ///     Gets the file extension (including the leading dot) of the specified file type.
        /// </summary>
        public static string GetFileExtension(PersistenceFileType type) {
            switch (type)
            {
                case PersistenceFileType.MicroCode:
                    return ".tmpm";
                case PersistenceFileType.MacroCode:
                    return ".tram";
                case PersistenceFileType.Project:
                    return ".tproj";
                default:
                    throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>
        ///     Gets a human readable description of the specified file type.
        /// </summary>
        public static string GetFileDescription(PersistenceFileType type) {
            switch (type)
            {
                case PersistenceFileType.MicroCode:
                    return "Micro Program Memory Files";
                case PersistenceFileType.MacroCode:
                    return "Random Access Memory Files";
                case PersistenceFileType.Project:
                    return "Timmethy Project Files";
                default:
                    throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>
        ///     Saving and loading the specified unit
        /// </summary>
        /// <param name="simulator">A micro code containing simulator instance</param>
        /// <param name="stream">Source or destination stream</param>
        /// <param name="type">Specific file type such as micro/macro code or project</param>
        /// <param name="mode">Save or load the unit</param>
        /// <exception cref="ArgumentNullException"></exception>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        /// <exception cref="SerializationException">The stream content is invalid or incompatible.</exception>
        public static void SaveLoadUnit(Simulator simulator, Stream stream, PersistenceFileType type,
            PersistenceFileMode mode) {
            switch (type)
            {
                case PersistenceFileType.MicroCode:
                    SaveLoadMicroCode(simulator, stream, mode);
                    break;
                case PersistenceFileType.MacroCode:
                    SaveLoadMacroCode(simulator, stream, mode);
                    break;
                case PersistenceFileType.Project:
                    SaveLoadProject(simulator, stream, mode);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>
        ///     Saving and loading the micro code (simulator mode + micro program memory)
        /// </summary>
        public static void SaveLoadMicroCode(Simulator simulator, Stream stream, PersistenceFileMode mode) {
            Validate(simulator, stream, mode);
            if (mode == PersistenceFileMode.Load)
            {
                SimulatorMode simulatorMode = LegacyBinaryFormat.ReadSimulatorMode(stream);
                Memory<MicroOperationCell> mpm = ReadMicroProgramMemory(simulator, stream);
                simulator.Mode = simulatorMode;
                simulator.MicroProgramMemory = mpm;
            }
            else
            {
                LegacyBinaryFormat.WriteSimulatorMode(stream, simulator.Mode);
                LegacyBinaryFormat.WriteMicroProgramMemory(stream, simulator.MicroProgramMemory);
            }
        }

        /// <summary>
        ///     Saving and loading the macro code (random access memory)
        /// </summary>
        public static void SaveLoadMacroCode(Simulator simulator, Stream stream, PersistenceFileMode mode) {
            Validate(simulator, stream, mode);
            if (mode == PersistenceFileMode.Load)
                simulator.RandomAccessMemory = ReadRandomAccessMemory(simulator, stream);
            else
                LegacyBinaryFormat.WriteRandomAccessMemory(stream, simulator.RandomAccessMemory);
        }

        /// <summary>
        ///     Saving and loading the project (simulator mode + micro program memory + random access memory)
        /// </summary>
        public static void SaveLoadProject(Simulator simulator, Stream stream, PersistenceFileMode mode) {
            Validate(simulator, stream, mode);
            if (mode == PersistenceFileMode.Load)
            {
                // Read everything first so that a corrupt file does not leave the simulator half-loaded.
                SimulatorMode simulatorMode = LegacyBinaryFormat.ReadSimulatorMode(stream);
                Memory<MicroOperationCell> mpm = ReadMicroProgramMemory(simulator, stream);
                ClippedIntegerMemory ram = ReadRandomAccessMemory(simulator, stream);
                simulator.Mode = simulatorMode;
                simulator.MicroProgramMemory = mpm;
                simulator.RandomAccessMemory = ram;
            }
            else
            {
                LegacyBinaryFormat.WriteSimulatorMode(stream, simulator.Mode);
                LegacyBinaryFormat.WriteMicroProgramMemory(stream, simulator.MicroProgramMemory);
                LegacyBinaryFormat.WriteRandomAccessMemory(stream, simulator.RandomAccessMemory);
            }
        }

        /// <summary>
        ///     Reads only the micro program memory of a micro code file (the stored simulator mode is skipped).
        /// </summary>
        public static Memory<MicroOperationCell> ReadMicroCodeMemory(Simulator simulator, Stream stream) {
            Validate(simulator, stream, PersistenceFileMode.Load);
            LegacyBinaryFormat.ReadSimulatorMode(stream);
            return ReadMicroProgramMemory(simulator, stream);
        }

        private static Memory<MicroOperationCell> ReadMicroProgramMemory(Simulator simulator, Stream stream) {
            Memory<MicroOperationCell> mpm = LegacyBinaryFormat.ReadMicroProgramMemory(stream, simulator.InstructionSet);
            if (mpm.Length != simulator.MicroProgramMemory.Length)
                throw new SerializationException(
                    $"The micro program memory has {mpm.Length} cells but {simulator.MicroProgramMemory.Length} are expected.");
            return mpm;
        }

        private static ClippedIntegerMemory ReadRandomAccessMemory(Simulator simulator, Stream stream) {
            ClippedIntegerMemory ram = LegacyBinaryFormat.ReadRandomAccessMemory(stream);
            if (ram.Length != simulator.RandomAccessMemory.Length)
                throw new SerializationException(
                    $"The random access memory has {ram.Length} cells but {simulator.RandomAccessMemory.Length} are expected.");
            return ram;
        }

        private static void Validate(Simulator simulator, Stream stream, PersistenceFileMode mode) {
            if (simulator == null)
                throw new ArgumentNullException(nameof(simulator));
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (mode != PersistenceFileMode.Load && mode != PersistenceFileMode.Save)
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }
}
