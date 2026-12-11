/*
 * Astrovisio - Astrophysical Data Visualization Tool
 * Copyright (C) 2024-2025 Alkemy, Metaverso
 *
 * This file is part of the Astrovisio project.
 *
 * Astrovisio is free software: you can redistribute it and/or modify it under the terms
 * of the GNU Lesser General Public License (LGPL) as published by the Free Software
 * Foundation, either version 3 of the License, or (at your option) any later version.
 *
 * Astrovisio is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
 * without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR
 * PURPOSE. See the GNU Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public License along with
 * Astrovisio in the LICENSE file. If not, see <https://www.gnu.org/licenses/>.
 *
 */

using System;
using System.IO;
using System.Text;

namespace Astrovisio
{
    /// <summary>
    /// Reads the binary datapack produced by AstroAPI (see api/datapack.py, which
    /// documents the layout and must be kept in sync with this reader).
    /// </summary>
    /// <remarks>
    /// Streams straight from disk into the final per-column arrays: nothing larger
    /// than <see cref="ChunkSize"/> is buffered on top of the data itself.
    /// </remarks>
    public static class DataPackReader
    {
        public const string FileSuffix = ".avd";

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("AVD1");
        private const int ChunkSize = 1 << 20;
        private const int MaxColumnNameBytes = 4096;

        public static DataPack ReadFile(string path)
        {
            using (FileStream stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, ChunkSize))
            {
                return Read(stream);
            }
        }

        public static DataPack Read(Stream stream)
        {
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                byte[] magic = reader.ReadBytes(Magic.Length);
                if (!MatchesMagic(magic))
                {
                    throw new InvalidDataException(
                        "Not a datapack: expected magic 'AVD1'. The payload may have " +
                        "been produced by an older server version.");
                }

                int columnCount = reader.ReadInt32();
                int rowCount = reader.ReadInt32();
                reader.ReadInt32(); // reserved

                if (columnCount < 0 || rowCount < 0)
                {
                    throw new InvalidDataException(
                        $"Invalid datapack header: {columnCount} columns, {rowCount} rows.");
                }

                // One column is one array, so a column must stay inside the 2 GB
                // single-object limit. Splitting a column would need a chunked layout.
                if ((long)rowCount * sizeof(float) > int.MaxValue)
                {
                    throw new InvalidDataException(
                        $"Datapack has {rowCount} rows: a single column would exceed " +
                        "the 2 GB array limit.");
                }

                string[] columns = new string[columnCount];
                for (int i = 0; i < columnCount; i++)
                {
                    int nameLength = reader.ReadInt32();
                    if (nameLength < 0 || nameLength > MaxColumnNameBytes)
                    {
                        throw new InvalidDataException(
                            $"Invalid column name length {nameLength} at column {i}.");
                    }
                    columns[i] = Encoding.UTF8.GetString(ReadExactly(reader, nameLength));
                }

                float[][] columnValues = new float[columnCount][];
                byte[] scratch = new byte[Math.Min(ChunkSize, Math.Max(rowCount * sizeof(float), sizeof(float)))];
                for (int i = 0; i < columnCount; i++)
                {
                    columnValues[i] = new float[rowCount];
                    ReadFloats(reader, columnValues[i], scratch, columns[i]);
                }

                return new DataPack
                {
                    Columns = columns,
                    ColumnValues = columnValues,
                    RowCount = rowCount
                };
            }
        }

        private static bool MatchesMagic(byte[] candidate)
        {
            if (candidate == null || candidate.Length != Magic.Length)
            {
                return false;
            }
            for (int i = 0; i < Magic.Length; i++)
            {
                if (candidate[i] != Magic[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <remarks>
        /// The payload is little-endian float32, so the bytes can be block-copied
        /// straight into the destination on every platform Unity targets.
        /// </remarks>
        private static void ReadFloats(
            BinaryReader reader, float[] destination, byte[] scratch, string columnName)
        {
            long totalBytes = (long)destination.Length * sizeof(float);
            long copied = 0;

            while (copied < totalBytes)
            {
                int want = (int)Math.Min(scratch.Length, totalBytes - copied);
                int got = reader.Read(scratch, 0, want);
                if (got <= 0)
                {
                    throw new InvalidDataException(
                        $"Datapack truncated in column '{columnName}': expected " +
                        $"{totalBytes} bytes, got {copied}.");
                }
                Buffer.BlockCopy(scratch, 0, destination, (int)copied, got);
                copied += got;
            }
        }

        private static byte[] ReadExactly(BinaryReader reader, int count)
        {
            byte[] buffer = reader.ReadBytes(count);
            if (buffer.Length != count)
            {
                throw new InvalidDataException(
                    $"Datapack truncated: expected {count} bytes, got {buffer.Length}.");
            }
            return buffer;
        }
    }

}
