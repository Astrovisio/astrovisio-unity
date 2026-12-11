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
using NUnit.Framework;
using UnityEngine;
using static Astrovisio.Tests.TestData;

namespace Astrovisio.Tests
{
    /// <summary>
    /// <see cref="DataContainer"/>: finds the axis columns, computes bounds and thresholds,
    /// and refuses a dataset it cannot draw instead of rendering garbage.
    /// </summary>
    public class DataContainerTests
    {
        [Test]
        public void WithoutAProject_TheFirstThreeColumnsAreTheAxes()
        {
            DataContainer data = new DataContainer(Pack(new[] { "a", "b", "c" },
                new[] { 1f, 3f, 2f },
                new[] { 5f, -1f, 2f },
                new[] { -2f, 4f, 0f }), null, null);

            Assert.AreEqual(0, data.XAxisIndex);
            Assert.AreEqual(1, data.YAxisIndex);
            Assert.AreEqual(2, data.ZAxisIndex);
            Assert.AreEqual(3, data.PointCount);
            Assert.AreEqual(new Vector3(1, -1, -2), data.MinPoint);
            Assert.AreEqual(new Vector3(3, 5, 4), data.MaxPoint);
            Assert.AreEqual(new Vector3(2, 2, 1), data.Center);
        }

        [Test]
        public void WithAProject_FindsTheAxesByVariableName()
        {
            File file = MakeFile(10);
            DataContainer data = new DataContainer(Pack(new[] { "mass", "z", "x", "y" },
                new[] { 100f, 100f },
                new[] { 7f, 8f },
                new[] { 1f, 2f },
                new[] { 4f, 5f }), MakeProject(1, file), file);

            Assert.AreEqual(2, data.XAxisIndex);
            Assert.AreEqual(3, data.YAxisIndex);
            Assert.AreEqual(1, data.ZAxisIndex);
            Assert.AreEqual(new Vector3(1, 4, 7), data.MinPoint);
            Assert.AreEqual(new Vector3(2, 5, 8), data.MaxPoint);
        }

        [Test]
        public void WithAProject_ThresholdsAreTheSelectionOrElseTheFullRange()
        {
            File file = MakeFile(10);
            file.GetVariable("x").ThrMinSel = 2;
            file.GetVariable("y").ThrMaxSel = 6;
            DataContainer data = new DataContainer(XYZ(), MakeProject(1, file), file);

            Assert.AreEqual(2f, data.XMinThreshold);
            Assert.AreEqual(10f, data.XMaxThreshold);
            Assert.AreEqual(0f, data.YMinThreshold);
            Assert.AreEqual(6f, data.YMaxThreshold);
        }

        [Test]
        public void AnAxisMissingFromTheData_ThrowsNamingIt()
        {
            // The server exports selected variables only: an unselected axis never arrives.
            File file = MakeFile(10);
            DataContainer Build() => new DataContainer(Pack(new[] { "x", "y" }, new[] { 1f }, new[] { 2f }), MakeProject(1, file), file);

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Build());
            StringAssert.Contains("Z ('z')", error.Message);
        }

        [Test]
        public void ADatasetWithNoRows_Throws()
        {
            Assert.Throws<InvalidOperationException>(() =>
                new DataContainer(Pack(new[] { "x", "y", "z" }, new float[0], new float[0], new float[0]), null, null));
        }

        [Test]
        public void ANullDataset_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new DataContainer(null, null, null));
        }

        [Test]
        public void TransposedData_IsTheDatasetItselfNotACopy()
        {
            DataPack pack = XYZ();

            Assert.AreSame(pack.ColumnValues, new DataContainer(pack, null, null).TransposedData);
        }

        private static DataPack XYZ()
        {
            return Pack(new[] { "x", "y", "z" }, new[] { 1f, 2f }, new[] { 3f, 4f }, new[] { 5f, 6f });
        }
    }
}
