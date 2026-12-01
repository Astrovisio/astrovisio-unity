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
using NUnit.Framework;

namespace Astrovisio.Tests
{
    /// <summary>
    /// <see cref="DataPackReader"/>: reads the AstroAPI datapack (api/datapack.py) and rejects
    /// anything malformed with an <see cref="InvalidDataException"/> instead of a crash or
    /// a huge allocation.
    /// </summary>
    public class DataPackReaderTests
    {
        [Test]
        public void Read_ReturnsColumnsAndValues()
        {
            byte[] bytes = Encode(new[] { "x", "ρ" }, new[] { 1f, 2f, 3f }, new[] { -4.5f, float.MaxValue, 0f });

            DataPack pack = DataPackReader.Read(new MemoryStream(bytes));

            CollectionAssert.AreEqual(new[] { "x", "ρ" }, pack.Columns);
            Assert.AreEqual(3, pack.RowCount);
            CollectionAssert.AreEqual(new[] { 1f, 2f, 3f }, pack.ColumnValues[0]);
            CollectionAssert.AreEqual(new[] { -4.5f, float.MaxValue, 0f }, pack.ColumnValues[1]);
        }

        [Test]
        public void Read_WithNoRows_ReturnsEmptyColumns()
        {
            byte[] bytes = Encode(new[] { "x", "y" }, new float[0], new float[0]);

            DataPack pack = DataPackReader.Read(new MemoryStream(bytes));

            Assert.AreEqual(0, pack.RowCount);
            Assert.AreEqual(2, pack.ColumnCount);
            Assert.AreEqual(0, pack.ColumnValues[1].Length);
        }

        [Test]
        public void Read_AColumnLargerThanOneChunk_ReadsEveryValue()
        {
            // The reader copies through a 1 MB buffer: 300 000 floats take two passes.
            float[] values = new float[300_000];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = i;
            }

            DataPack pack = DataPackReader.Read(new MemoryStream(Encode(new[] { "x" }, values)));

            CollectionAssert.AreEqual(values, pack.ColumnValues[0]);
        }

        [Test]
        public void Read_WithAnotherMagic_Throws()
        {
            byte[] bytes = Encode(new[] { "x" }, new[] { 1f });
            bytes[3] = (byte)'0'; // "AVD0"

            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream(bytes)));
        }

        [Test]
        public void Read_AnEmptyStream_Throws()
        {
            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream()));
        }

        [TestCase(-1, 0)]
        [TestCase(0, -1)]
        public void Read_NegativeCounts_Throw(int columnCount, int rowCount)
        {
            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream(Header(columnCount, rowCount))));
        }

        [Test]
        public void Read_AColumnOver2GB_ThrowsBeforeAllocating()
        {
            int rowCount = int.MaxValue / sizeof(float) + 1;

            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream(Header(1, rowCount))));
        }

        [TestCase(-1)]
        [TestCase(4097)]
        public void Read_AColumnNameLengthOutOfRange_Throws(int nameLength)
        {
            MemoryStream stream = new MemoryStream();
            stream.Write(Header(1, 1), 0, 16);
            stream.Write(BitConverter.GetBytes(nameLength), 0, 4);
            stream.Position = 0;

            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(stream));
        }

        [Test]
        public void Read_ATruncatedColumnName_Throws()
        {
            byte[] bytes = Encode(new[] { "velocity" }, new float[0]);
            Array.Resize(ref bytes, bytes.Length - 3);

            Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream(bytes)));
        }

        [Test]
        public void Read_TruncatedValues_ThrowNamingTheColumn()
        {
            byte[] bytes = Encode(new[] { "x", "y" }, new[] { 1f, 2f }, new[] { 3f, 4f });
            Array.Resize(ref bytes, bytes.Length - 2);

            InvalidDataException error = Assert.Throws<InvalidDataException>(() => DataPackReader.Read(new MemoryStream(bytes)));
            StringAssert.Contains("'y'", error.Message);
        }

        /// <summary>The layout of api/datapack.py: header, column names, then each column's float32 values.</summary>
        private static byte[] Encode(string[] names, params float[][] columns)
        {
            MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Header(names.Length, columns.Length == 0 ? 0 : columns[0].Length));
                foreach (string name in names)
                {
                    byte[] utf8 = Encoding.UTF8.GetBytes(name);
                    writer.Write(utf8.Length);
                    writer.Write(utf8);
                }
                foreach (float[] column in columns)
                {
                    foreach (float value in column)
                    {
                        writer.Write(value);
                    }
                }
            }
            return stream.ToArray();
        }

        /// <summary>Magic, column count, row count, reserved: 16 bytes, little-endian.</summary>
        private static byte[] Header(int columnCount, int rowCount)
        {
            MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("AVD1"));
                writer.Write(columnCount);
                writer.Write(rowCount);
                writer.Write(0);
            }
            return stream.ToArray();
        }
    }
}
