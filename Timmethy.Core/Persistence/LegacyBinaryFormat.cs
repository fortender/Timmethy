// ----------------------------------------------------------------
// Author:  Tim Gubener (fortender)
// Filename: LegacyBinaryFormat.cs (Timmethy.Core)
// ----------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Formats.Nrbf;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using Timmethy.Core.Configuration;

namespace Timmethy.Core.Persistence {
    // Declared inside the namespace so that Memory<T> wins over System.Memory<T>
    using Timmethy.Core.Memory;

    /// <summary>
    ///     Reads and writes the files of the original .NET Framework desktop version of Timmethy.
    ///     Those files were written with <c>BinaryFormatter</c>, which no longer exists in modern .NET
    ///     (and never worked in the browser). The payload format is the .NET Remoting Binary Format (MS-NRBF):
    ///     reading is delegated to <see cref="NrbfDecoder" />, writing is done by hand and produces the exact
    ///     byte sequence <c>BinaryFormatter</c> produced, so files stay interchangeable with the desktop version.
    /// </summary>
    internal static class LegacyBinaryFormat {
        private const string AssemblyName = "Timmethy.Core, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        private const string SimulatorModeTypeName = "Timmethy.Core.Configuration.SimulatorMode";
        private const string MicroOperationCellTypeName = "Timmethy.Core.Memory.MicroOperationCell";
        private const string MicroProgramMemoryTypeName =
            "Timmethy.Core.Memory.Memory`1[[" + MicroOperationCellTypeName + ", " + AssemblyName + "]]";
        private const string ClippedIntegerMemoryTypeName = "Timmethy.Core.Memory.ClippedIntegerMemory";

        private const string EnumValueMember = "value__";
        private const string CellsMember = "_cells";
        private const string InheritedCellsMember = "Memory`1+_cells";
        private const string ValueMaximumMember = "<ValueMaximum>k__BackingField";
        private const string OperationIdMember = "operationId";
        private const string MacroNameMember = "macroName";

        private const int RootObjectId = 1;
        private const int LibraryId = 2;
        private const int ArrayObjectId = 3;

        private static readonly PayloadOptions DecoderOptions = new PayloadOptions();

        // MS-NRBF enumerations (2.1.2.2 BinaryTypeEnumeration, 2.1.2.3 PrimitiveTypeEnumeration,
        // 2.4.1.1 BinaryArrayTypeEnumeration); System.Formats.Nrbf does not expose them publicly.
        private enum BinaryType : byte {
            Primitive = 0,
            String = 1,
            Object = 2,
            Class = 4,
            PrimitiveArray = 7
        }

        private enum PrimitiveType : byte {
            Int32 = 8
        }

        private enum BinaryArrayType : byte {
            Single = 0
        }

        #region Reading

        public static SimulatorMode ReadSimulatorMode(Stream stream) {
            ClassRecord record = DecodeClass(stream, SimulatorModeTypeName);
            int value = record.GetInt32(EnumValueMember);
            if (!Enum.IsDefined(typeof(SimulatorMode), value))
                throw new SerializationException($"Unknown simulator mode '{value}'.");
            return (SimulatorMode) value;
        }

        public static Memory<MicroOperationCell> ReadMicroProgramMemory(Stream stream,
            IReadOnlyList<MicroOperation> instructionSet) {
            ClassRecord record = DecodeClass(stream, MicroProgramMemoryTypeName);
            if (record.GetArrayRecord(CellsMember) is not SZArrayRecord<SerializationRecord> cellsRecord)
                throw new SerializationException("Micro program memory cells are missing or malformed.");

            SerializationRecord[] cells = cellsRecord.GetArray();
            var memory = new Memory<MicroOperationCell>(cells.Length);
            for (var i = 0; i < cells.Length; i++)
            {
                if (cells[i] is not ClassRecord cell || !cell.TypeName.FullName.Equals(MicroOperationCellTypeName))
                    throw new SerializationException($"Micro program memory cell {i} is malformed.");
                int operationId = cell.GetInt32(OperationIdMember);
                if (operationId < 0 || operationId >= instructionSet.Count)
                    throw new SerializationException($"Micro program memory cell {i} refers to unknown instruction {operationId}.");
                memory.SetCell(i, new MicroOperationCell {
                    Operation = instructionSet[operationId],
                    MacroName = cell.GetString(MacroNameMember)
                });
            }
            return memory;
        }

        public static ClippedIntegerMemory ReadRandomAccessMemory(Stream stream) {
            ClassRecord record = DecodeClass(stream, ClippedIntegerMemoryTypeName);
            int valueMaximum = record.GetInt32(ValueMaximumMember);
            if (record.GetArrayRecord(InheritedCellsMember) is not SZArrayRecord<int> cellsRecord)
                throw new SerializationException("Random access memory cells are missing or malformed.");

            int[] cells = cellsRecord.GetArray();
            var memory = new ClippedIntegerMemory(cells.Length, valueMaximum);
            for (var i = 0; i < cells.Length; i++)
                memory.SetCell(i, cells[i]);
            return memory;
        }

        private static ClassRecord DecodeClass(Stream stream, string expectedTypeName) {
            if (stream.Position >= stream.Length)
                throw new SerializationException("Unexpected end of file.");
            ClassRecord record;
            try
            {
                record = NrbfDecoder.DecodeClassRecord(stream, DecoderOptions, leaveOpen: true);
            }
            catch (Exception ex) when (ex is not SerializationException)
            {
                throw new SerializationException("The file is not a valid Timmethy file.", ex);
            }
            if (!record.TypeName.FullName.Equals(expectedTypeName))
                throw new SerializationException(
                    $"Expected '{expectedTypeName}' but found '{record.TypeName.FullName}'.");
            return record;
        }

        #endregion

        #region Writing

        public static void WriteSimulatorMode(Stream stream, SimulatorMode mode) {
            using BinaryWriter w = CreateWriter(stream);
            WriteStreamStart(w);
            w.Write((byte) SerializationRecordType.ClassWithMembersAndTypes);
            w.Write(RootObjectId);
            w.Write(SimulatorModeTypeName);
            w.Write(1);
            w.Write(EnumValueMember);
            w.Write((byte) BinaryType.Primitive);
            w.Write((byte) PrimitiveType.Int32);
            w.Write(LibraryId);
            w.Write((int) mode);
            WriteStreamEnd(w);
        }

        public static void WriteMicroProgramMemory(Stream stream, Memory<MicroOperationCell> memory) {
            using BinaryWriter w = CreateWriter(stream);
            WriteStreamStart(w);

            // Memory<MicroOperationCell> { MicroOperationCell[] _cells }
            w.Write((byte) SerializationRecordType.ClassWithMembersAndTypes);
            w.Write(RootObjectId);
            w.Write(MicroProgramMemoryTypeName);
            w.Write(1);
            w.Write(CellsMember);
            w.Write((byte) BinaryType.Class);
            w.Write(MicroOperationCellTypeName + "[]");
            w.Write(LibraryId);
            w.Write(LibraryId);
            w.Write((byte) SerializationRecordType.MemberReference);
            w.Write(ArrayObjectId);

            // MicroOperationCell[]
            w.Write((byte) SerializationRecordType.BinaryArray);
            w.Write(ArrayObjectId);
            w.Write((byte) BinaryArrayType.Single);
            w.Write(1); // rank
            w.Write(memory.Length);
            w.Write((byte) BinaryType.Class);
            w.Write(MicroOperationCellTypeName);
            w.Write(LibraryId);

            // MicroOperationCell was ISerializable { int operationId; string macroName } and value types get negative ids.
            // BinaryFormatter only reuses the member metadata of ISerializable objects whose member value types are all
            // known: cells with a macro name refer to the metadata of the first such cell (ClassWithId), cells without
            // a macro name (null => unknown type) always repeat their full metadata.
            int nextId = ArrayObjectId + 1;
            int? namedCellMetadataId = null;
            foreach (MicroOperationCell cell in memory)
            {
                bool hasName = cell.MacroName != null;
                int objectId = -nextId++;
                if (hasName && namedCellMetadataId.HasValue)
                {
                    w.Write((byte) SerializationRecordType.ClassWithId);
                    w.Write(objectId);
                    w.Write(namedCellMetadataId.Value);
                }
                else
                {
                    if (hasName) namedCellMetadataId = objectId;
                    w.Write((byte) SerializationRecordType.ClassWithMembersAndTypes);
                    w.Write(objectId);
                    w.Write(MicroOperationCellTypeName);
                    w.Write(2);
                    w.Write(OperationIdMember);
                    w.Write(MacroNameMember);
                    w.Write((byte) BinaryType.Primitive);
                    w.Write((byte) (hasName ? BinaryType.String : BinaryType.Object));
                    w.Write((byte) PrimitiveType.Int32);
                    w.Write(LibraryId);
                }
                w.Write(cell.Operation.Id);
                if (hasName)
                {
                    w.Write((byte) SerializationRecordType.BinaryObjectString);
                    w.Write(nextId++);
                    w.Write(cell.MacroName);
                }
                else w.Write((byte) SerializationRecordType.ObjectNull);
            }

            WriteStreamEnd(w);
        }

        public static void WriteRandomAccessMemory(Stream stream, ClippedIntegerMemory memory) {
            using BinaryWriter w = CreateWriter(stream);
            WriteStreamStart(w);

            // ClippedIntegerMemory { int <ValueMaximum>k__BackingField; int[] Memory`1+_cells }
            w.Write((byte) SerializationRecordType.ClassWithMembersAndTypes);
            w.Write(RootObjectId);
            w.Write(ClippedIntegerMemoryTypeName);
            w.Write(2);
            w.Write(ValueMaximumMember);
            w.Write(InheritedCellsMember);
            w.Write((byte) BinaryType.Primitive);
            w.Write((byte) BinaryType.PrimitiveArray);
            w.Write((byte) PrimitiveType.Int32);
            w.Write((byte) PrimitiveType.Int32);
            w.Write(LibraryId);
            w.Write(memory.ValueMaximum);
            w.Write((byte) SerializationRecordType.MemberReference);
            w.Write(ArrayObjectId);

            // int[]
            w.Write((byte) SerializationRecordType.ArraySinglePrimitive);
            w.Write(ArrayObjectId);
            w.Write(memory.Length);
            w.Write((byte) PrimitiveType.Int32);
            foreach (int cell in memory)
                w.Write(cell);

            WriteStreamEnd(w);
        }

        private static BinaryWriter CreateWriter(Stream stream) => new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        private static void WriteStreamStart(BinaryWriter w) {
            // SerializedStreamHeader
            w.Write((byte) SerializationRecordType.SerializedStreamHeader);
            w.Write(RootObjectId);
            w.Write(-1); // header id
            w.Write(1); // major version
            w.Write(0); // minor version
            // BinaryLibrary
            w.Write((byte) SerializationRecordType.BinaryLibrary);
            w.Write(LibraryId);
            w.Write(AssemblyName);
        }

        private static void WriteStreamEnd(BinaryWriter w) {
            w.Write((byte) SerializationRecordType.MessageEnd);
        }

        #endregion
    }
}
