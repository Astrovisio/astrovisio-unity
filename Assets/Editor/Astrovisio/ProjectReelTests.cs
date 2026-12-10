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
using static Astrovisio.Tests.TestData;

namespace Astrovisio.Tests
{
    /// <summary><see cref="ProjectReel"/>: an ordered list of datasets keyed by file id.</summary>
    public class ProjectReelTests
    {
        [Test]
        public void AddOrUpdate_AppendsNewFilesInArrivalOrder()
        {
            ProjectReel reel = Reel(3, 1, 2);

            CollectionAssert.AreEqual(new[] { 3, 1, 2 }, reel.OrderedIds);
        }

        [Test]
        public void AddOrUpdate_ForAKnownFile_ReplacesTheDatasetInPlace()
        {
            ProjectReel reel = Reel(1, 2);
            DataContainer newer = Container();

            reel.AddOrUpdate(1, newer);

            CollectionAssert.AreEqual(new[] { 1, 2 }, reel.OrderedIds);
            Assert.IsTrue(reel.TryGet(1, out DataContainer data));
            Assert.AreSame(newer, data);
        }

        [Test]
        public void TryGet_AnUnknownFile_IsFalseWithNoData()
        {
            ProjectReel reel = Reel(1);

            Assert.IsFalse(reel.TryGet(99, out DataContainer data));
            Assert.IsNull(data);
        }

        [Test]
        public void Remove_TellsWhetherTheFileWasThere()
        {
            ProjectReel reel = Reel(1, 2);

            Assert.IsTrue(reel.Remove(1));
            Assert.IsFalse(reel.Remove(1));
            CollectionAssert.AreEqual(new[] { 2 }, reel.OrderedIds);
        }

        [Test]
        public void GetAt_OutsideTheReel_Throws()
        {
            ProjectReel reel = Reel(1, 2);

            Assert.Throws<ArgumentOutOfRangeException>(() => reel.GetAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => reel.GetAt(2));
        }

        [Test]
        public void SetOrder_PutsListedFilesFirstAndKeepsTheRestInTheirOrder()
        {
            ProjectReel reel = Reel(1, 2, 3, 4);

            // Unknown ids and repeats are ignored.
            reel.SetOrder(new[] { 3, 99, 1, 3 });

            CollectionAssert.AreEqual(new[] { 3, 1, 2, 4 }, reel.OrderedIds);
        }

        [Test]
        public void SetOrder_WithNoIds_ChangesNothing()
        {
            ProjectReel reel = Reel(2, 1);

            reel.SetOrder(new int[0]);
            reel.SetOrder(null);

            CollectionAssert.AreEqual(new[] { 2, 1 }, reel.OrderedIds);
        }

        [Test]
        public void OrderedIds_IsASnapshot_SoTheReelCanBeChangedWhileWalkingIt()
        {
            ProjectReel reel = Reel(1, 2, 3);

            foreach (int fileId in reel.OrderedIds)
            {
                reel.Remove(fileId);
            }

            Assert.AreEqual(0, reel.Count);
        }

        private static ProjectReel Reel(params int[] fileIds)
        {
            ProjectReel reel = new ProjectReel();
            foreach (int fileId in fileIds)
            {
                reel.AddOrUpdate(fileId, Container());
            }
            return reel;
        }
    }
}
