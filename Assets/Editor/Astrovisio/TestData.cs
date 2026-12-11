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

using System.Collections.Generic;
using System.Linq;

namespace Astrovisio.Tests
{
    /// <summary>Small datasets, files and projects shared by the tests.</summary>
    internal static class TestData
    {
        public static DataPack Pack(string[] columns, params float[][] values)
        {
            return new DataPack
            {
                Columns = columns,
                ColumnValues = values,
                RowCount = values.Length == 0 ? 0 : values[0].Length
            };
        }

        /// <summary>Two points, (0,0,0) and (1,1,1), with no project behind them.</summary>
        public static DataContainer Container()
        {
            return new DataContainer(
                Pack(new[] { "x", "y", "z" }, new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 0f, 1f }),
                null,
                null);
        }

        /// <summary>A file whose selected variables x, y and z are its X, Y and Z axes, range 0..10.</summary>
        public static File MakeFile(int id, int order = 0, bool processed = true)
        {
            return new File
            {
                Id = id,
                Name = $"file{id}",
                Path = $"data/file{id}.hdf5",
                Order = order,
                Processed = processed,
                Variables = new List<Variable>
                {
                    new Variable { Name = "x", ThrMin = 0, ThrMax = 10, Selected = true, XAxis = true },
                    new Variable { Name = "y", ThrMin = 0, ThrMax = 10, Selected = true, YAxis = true },
                    new Variable { Name = "z", ThrMin = 0, ThrMax = 10, Selected = true, ZAxis = true },
                }
            };
        }

        public static Project MakeProject(int id, params File[] files)
        {
            return new Project { Id = id, Name = $"Project {id}", Files = files.ToList() };
        }
    }
}
