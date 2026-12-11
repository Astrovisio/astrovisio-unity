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
using System.Collections.Generic;
using NUnit.Framework;
using static Astrovisio.Tests.TestData;

namespace Astrovisio.Tests
{
    /// <summary>
    /// <see cref="ProjectSession"/>: the reel holds only processed files of the project, in
    /// file order, steps through them wrapping around, and keeps pointing at the file the
    /// user is looking at while other files come and go.
    /// </summary>
    public class ProjectSessionTests
    {
        [Test]
        public void Constructor_RejectsANullProject()
        {
            Assert.Throws<ArgumentNullException>(() => new ProjectSession(null));
        }

        [Test]
        public void AnEmptyReel_HasNoCurrentDatasetAndNothingToStepTo()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));

            Assert.AreEqual(0, session.ReelCount);
            Assert.IsNull(session.CurrentFileId);
            Assert.IsNull(session.CurrentData);
            Assert.IsNull(session.CurrentFile);
            Assert.AreEqual(-1, session.MoveNext());
            Assert.AreEqual(-1, session.MovePrev());
        }

        [Test]
        public void SetData_OrdersTheReelLikeTheProjectFiles()
        {
            // Listed and loaded out of order: the reel follows File.Order only.
            ProjectSession session = new ProjectSession(MakeProject(1,
                MakeFile(10, order: 2), MakeFile(20, order: 0), MakeFile(30, order: 1)));

            session.SetData(10, Container());
            session.SetData(30, Container());
            session.SetData(20, Container());

            AssertReelCycle(session, 20, 30, 10);
        }

        [Test]
        public void SetData_ForAFileNotProcessed_DropsIt()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10, processed: false)));

            session.SetData(10, Container());

            Assert.AreEqual(0, session.ReelCount);
            Assert.IsFalse(session.TryGetData(10, out _));
        }

        [Test]
        public void SetData_ForAFileNotInTheProject_DropsIt()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));

            session.SetData(99, Container());

            Assert.AreEqual(0, session.ReelCount);
        }

        [Test]
        public void SetData_ForAFileAlreadyLoaded_ReplacesItsDataset()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));
            DataContainer newer = Container();

            session.SetData(10, Container());
            session.SetData(10, newer);

            Assert.AreEqual(1, session.ReelCount);
            Assert.IsTrue(session.TryGetData(10, out DataContainer data));
            Assert.AreSame(newer, data);
        }

        [Test]
        public void SyncReel_DropsTheDatasetOfAFileRemovedFromTheProject()
        {
            Project project = MakeProject(1, MakeFile(10, order: 0), MakeFile(20, order: 1));
            ProjectSession session = Loaded(project, 10, 20);

            project.Files.RemoveAll(f => f.Id == 10);
            session.SyncReel();

            Assert.AreEqual(1, session.ReelCount);
            Assert.IsFalse(session.TryGetData(10, out _));
        }

        [Test]
        public void SyncReel_DropsTheDatasetOfAFileNoLongerProcessed()
        {
            Project project = MakeProject(1, MakeFile(10, order: 0), MakeFile(20, order: 1));
            ProjectSession session = Loaded(project, 10, 20);

            project.GetFile(20).Processed = false;
            session.SyncReel();

            Assert.AreEqual(1, session.ReelCount);
            Assert.IsFalse(session.TryGetData(20, out _));
        }

        [Test]
        public void SyncReel_FollowsANewFileOrder()
        {
            Project project = MakeProject(1, MakeFile(10, order: 0), MakeFile(20, order: 1), MakeFile(30, order: 2));
            ProjectSession session = Loaded(project, 10, 20, 30);

            project.GetFile(10).Order = 2;
            project.GetFile(30).Order = 0;
            session.SyncReel();

            AssertReelCycle(session, 30, 20, 10);
        }

        [Test]
        public void MoveNext_AfterTheLastDataset_WrapsToTheFirst()
        {
            ProjectSession session = ThreeFilesLoaded();

            Assert.AreEqual(10, session.CurrentFileId);
            Assert.AreEqual(20, session.MoveNext());
            Assert.AreEqual(30, session.MoveNext());
            Assert.AreEqual(10, session.MoveNext());
            Assert.AreEqual(10, session.CurrentFileId);
        }

        [Test]
        public void MovePrev_BeforeTheFirstDataset_WrapsToTheLast()
        {
            ProjectSession session = ThreeFilesLoaded();

            Assert.AreEqual(30, session.MovePrev());
            Assert.AreEqual(30, session.CurrentFileId);
        }

        [Test]
        public void CurrentFile_IsTheFileOfTheCurrentDataset()
        {
            File file = MakeFile(10);
            Project project = MakeProject(1, file);
            ProjectSession session = new ProjectSession(project);

            session.SetData(10, new DataContainer(
                Pack(new[] { "x", "y", "z" }, new[] { 1f }, new[] { 2f }, new[] { 3f }), project, file));

            Assert.AreSame(file, session.CurrentFile);
        }

        [Test]
        public void RemoveData_OfTheCurrentDataset_MovesToAnotherOne()
        {
            ProjectSession session = ThreeFilesLoaded();
            session.MovePrev(); // on 30, the last

            session.RemoveData(30);

            Assert.AreEqual(2, session.ReelCount);
            Assert.IsNotNull(session.CurrentFileId);
            Assert.AreNotEqual(30, session.CurrentFileId);
        }

        [Test]
        public void RemoveData_OfAnotherDataset_KeepsTheCurrentOne()
        {
            // Saving file 10 drops its dataset while the user looks at 20.
            ProjectSession session = ThreeFilesLoaded();
            session.MoveNext(); // on 20

            session.RemoveData(10);

            Assert.AreEqual(20, session.CurrentFileId);
        }

        [Test]
        public void SyncReel_AfterAReorder_KeepsTheCurrentDataset()
        {
            Project project = MakeProject(1, MakeFile(10, order: 0), MakeFile(20, order: 1), MakeFile(30, order: 2));
            ProjectSession session = Loaded(project, 10, 20, 30);
            session.MoveNext(); // on 20

            project.GetFile(20).Order = 5;
            session.SyncReel();

            Assert.AreEqual(20, session.CurrentFileId);
        }

        [Test]
        public void RemoveData_OfAFileNotLoaded_ChangesNothing()
        {
            ProjectSession session = ThreeFilesLoaded();
            session.MoveNext(); // on 20

            session.RemoveData(99);

            Assert.AreEqual(3, session.ReelCount);
            Assert.AreEqual(20, session.CurrentFileId);
        }

        [Test]
        public void SetSettings_TheFirstTime_HoldsTheGivenInstance()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));
            Settings settings = new Settings { Variables = new List<Setting>() };

            Assert.AreSame(settings, session.SetSettings(10, settings));
            Assert.IsTrue(session.TryGetSettings(10, out Settings held));
            Assert.AreSame(settings, held);
        }

        [Test]
        public void SetSettings_Again_MergesIntoTheInstancesViewsHold()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));
            Settings first = new Settings { Variables = new List<Setting> { new Setting { Name = "x", ThrMinSel = 1 } } };
            session.SetSettings(10, first);
            Setting heldX = first.Variables[0];

            Settings returned = session.SetSettings(10, new Settings
            {
                Noise = 0.5f,
                Variables = new List<Setting> { new Setting { Name = "x", ThrMinSel = 4 } }
            });

            Assert.AreSame(first, returned);
            Assert.AreEqual(0.5f, first.Noise);
            Assert.AreSame(heldX, first.Variables[0]);
            Assert.AreEqual(4, heldX.ThrMinSel);
        }

        [Test]
        public void TryGetSettings_ForAFileWithoutSettings_IsFalse()
        {
            ProjectSession session = new ProjectSession(MakeProject(1, MakeFile(10)));

            Assert.IsFalse(session.TryGetSettings(10, out _));
        }

        [Test]
        public void Dispose_DropsDatasetsAndSettings()
        {
            ProjectSession session = ThreeFilesLoaded();
            session.SetSettings(10, new Settings());

            session.Dispose();

            Assert.AreEqual(0, session.ReelCount);
            Assert.IsNull(session.CurrentFileId);
            Assert.IsFalse(session.TryGetSettings(10, out _));
        }

        /// <summary>Files 10, 20, 30 in that order, all loaded, current on 10.</summary>
        private static ProjectSession ThreeFilesLoaded()
        {
            return Loaded(MakeProject(1, MakeFile(10, order: 0), MakeFile(20, order: 1), MakeFile(30, order: 2)), 10, 20, 30);
        }

        private static ProjectSession Loaded(Project project, params int[] fileIds)
        {
            ProjectSession session = new ProjectSession(project);
            foreach (int fileId in fileIds)
            {
                session.SetData(fileId, Container());
            }
            return session;
        }

        /// <summary>
        /// Stepping forward visits exactly <paramref name="expected"/>, in that order, starting
        /// wherever the cursor is: the reel wraps around, so only the cyclic order is observable.
        /// </summary>
        private static void AssertReelCycle(ProjectSession session, params int[] expected)
        {
            Assert.AreEqual(expected.Length, session.ReelCount);

            List<int> visited = new List<int>();
            for (int i = 0; i < expected.Length; i++)
            {
                visited.Add(session.MoveNext());
            }

            int start = visited.IndexOf(expected[0]);
            Assert.GreaterOrEqual(start, 0, $"File {expected[0]} not in the reel.");

            List<int> rotated = new List<int>();
            for (int i = 0; i < visited.Count; i++)
            {
                rotated.Add(visited[(start + i) % visited.Count]);
            }
            CollectionAssert.AreEqual(expected, rotated);
        }
    }
}
