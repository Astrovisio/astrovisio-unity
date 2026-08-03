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

namespace Astrovisio
{
    /// <summary>
    /// A processed dataset, stored column-major.
    /// </summary>
    /// <remarks>
    /// One float array per column, which is the shape every consumer wants: each
    /// column is uploaded to its own GPU ComputeBuffer, and min/max scans run one
    /// axis at a time. Storing rows instead would mean transposing hundreds of
    /// millions of values on load and holding a second copy of the whole dataset.
    ///
    /// Splitting by column also keeps each allocation small (rows * 4 bytes), so a
    /// dataset larger than the 2 GB single-object limit still fits.
    /// </remarks>
    public class DataPack
    {
        public string[] Columns { get; set; }

        /// <summary>Values indexed as <c>ColumnValues[column][row]</c>.</summary>
        public float[][] ColumnValues { get; set; }

        public int RowCount { get; set; }

        public int ColumnCount => Columns?.Length ?? 0;

        public float[] Column(int index) => ColumnValues[index];

        public float Value(int row, int column) => ColumnValues[column][row];

        public int IndexOfColumn(string name)
        {
            return Columns == null ? -1 : Array.IndexOf(Columns, name);
        }
    }

}
